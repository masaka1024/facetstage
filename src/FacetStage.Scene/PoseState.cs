using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>From what the values of a frame are taken.</summary>
public enum PoseSource
{
    /// <summary>The keys, as while playing.</summary>
    Motion,

    /// <summary>What the panels show, be it registered or not: as MMD while it stands. Only of the frame <see cref="PmmSettings.CurrentFrame"/>.</summary>
    Now,
}

/// <summary>What a picture showed: where the bones and the camera were. A copy that nothing changes any more, for any thread.</summary>
/// <param name="Document">The project that the picture was made of, so also which edits are in it. Its numbers are those of <see cref="ModelPose"/>.</param>
/// <param name="Width">Of the picture.</param>
/// <param name="Models">Those that are there, in the order of the project.</param>
public sealed record PoseState(PmmDocument Document, float Frame, Camera Camera, int Width, int Height, ImmutableArray<ModelPose> Models);

/// <param name="Index">Position in <see cref="PmmDocument.Models"/>.</param>
/// <param name="Places">For each entry of <see cref="PmmModel.BoneNames"/> its position in <paramref name="Worlds"/>; -1 when the model file has the bone no more.</param>
/// <param name="Worlds">See <see cref="SceneModel.Worlds"/>: for each bone of <paramref name="Data"/>.</param>
/// <param name="Swung">
/// For each bone of <paramref name="Data"/> that physics moved, how it stood to its parent; null for all others. As the keys and panels have it, so that a key with 物理オフ made of
/// it holds the bone there. What morphs and append do to such a bone is in there too.
/// </param>
/// <param name="Above">For each bone of <paramref name="Data"/> what its own movement comes on top of: its parent, be it of this model or another, or the model as a whole.</param>
public sealed record ModelPose(
    int Index, ModelData Data, bool IsVisible, ImmutableArray<int> Places, ImmutableArray<Matrix4x4> Worlds, ImmutableArray<(Vector3 Move, Quaternion Turn)?> Swung, ImmutableArray<Matrix4x4> Above)
{
    /// <summary>Which movement of its own leads a bone to where it is here, when it comes on top of something else.</summary>
    /// <param name="bone">Position in <see cref="Worlds"/>.</param>
    /// <param name="above">Like an entry of <see cref="Above"/>.</param>
    /// <returns>Null when there is none in numbers.</returns>
    public (Vector3 Move, Quaternion Turn)? MovementOn(int bone, in Matrix4x4 above) => Skeleton.Movement(Data.Bones[bone].Position, SkinOf(bone), above);

    /// <summary>What a bone does to what hangs on it.</summary>
    public Matrix4x4 SkinOf(int bone) => Matrix4x4.CreateTranslation(-Data.Bones[bone].Position) * Worlds[bone];
}

/// <summary>
/// Keeps the pose of the last picture. The thread that draws writes it, any other can ask for it: only then a <see cref="PoseState"/> is made, so that a picture for which nobody asks
/// leaves nothing behind.
/// </summary>
public sealed class PoseKeeper
{
    /// <summary>Of one model. Used again for each picture.</summary>
    private sealed class Copy(SceneModel model)
    {
        public SceneModel Model => model;
        public bool IsVisible { get; set; }
        public Matrix4x4[] Worlds { get; } = new Matrix4x4[model.Worlds.Length];

        /// <summary>See <see cref="SceneModel.CopyPose"/>.</summary>
        public (Matrix4x4 Skin, Matrix4x4 Above)?[] Swung { get; } = new (Matrix4x4, Matrix4x4)?[model.Worlds.Length];

        public Matrix4x4[] Above { get; } = new Matrix4x4[model.Worlds.Length];
    }

    /// <summary>Held only while matrices are copied, so that nobody waits for more.</summary>
    private readonly Lock _gate = new();
    private Copy[] _copies = [];
    private Project? _project;
    private FrameState? _picture;
    private float _frame;
    private long _solved;
    private PoseState? _pose;

    /// <summary>For the thread that draws, after each picture. Copies nothing when it was the same as the last.</summary>
    /// <param name="project">Whose models have the pose of the picture.</param>
    /// <param name="solved">Another number whenever the models were calculated since.</param>
    public void Take(Project project, FrameState picture, float frame, long solved)
    {
        lock (_gate)
        {
            if (_project == project && _solved == solved && _frame == frame && _picture is { } last && (last.Width, last.Height) == (picture.Width, picture.Height)
                && IsSame(last.Camera, picture.Camera))
            {
                return;
            }

            (_project, _picture, _frame, _solved, _pose) = (project, picture, frame, solved, null);
            if (!Fits(project))
            {
                _copies = [.. project.Models.Select(m => new Copy(m.Model))];
            }

            foreach (var copy in _copies)
            {
                copy.IsVisible = copy.Model.Visible;
                copy.Model.CopyPose(copy.Worlds, copy.Swung, copy.Above);
            }
        }
    }

    /// <summary>Of the last picture; null before the first. The same object until there is another pose.</summary>
    public PoseState? Pose
    {
        get
        {
            Project project;
            FrameState picture;
            float frame;
            (bool IsVisible, ImmutableArray<Matrix4x4> Worlds, (Matrix4x4 Skin, Matrix4x4 Above)?[] Swung, ImmutableArray<Matrix4x4> Above)[] copies;
            lock (_gate)
            {
                if (_picture is null || _pose is not null)
                {
                    return _pose;
                }

                (project, picture, frame) = (_project!, _picture, _frame);
                copies = [.. _copies.Select(c => (c.IsVisible, ImmutableArray.Create(c.Worlds), c.Swung.ToArray(), ImmutableArray.Create(c.Above)))];
            }

            var pose = new PoseState(project.Document, frame, picture.Camera, picture.Width, picture.Height, [.. project.Models.Zip(copies, Make)]);
            lock (_gate)
            {
                // Meanwhile there can be another picture, or somebody else has made the same.
                return _picture == picture ? _pose ??= pose : pose;
            }
        }
    }

    private static ModelPose Make(PlayedModel model, (bool IsVisible, ImmutableArray<Matrix4x4> Worlds, (Matrix4x4 Skin, Matrix4x4 Above)?[] Swung, ImmutableArray<Matrix4x4> Above) copy)
    {
        var data = model.Model.Data;
        return new ModelPose(
            model.Index, data, copy.IsVisible, model.Motion.BonePlaces, copy.Worlds,
            [.. copy.Swung.Select((swung, i) => swung is var (skin, above) ? Skeleton.Movement(data.Bones[i].Position, skin, above) : null)], copy.Above);
    }

    /// <summary>A stopped project gets another object with each picture, and the user can turn the view without anything else being calculated.</summary>
    private static bool IsSame(Camera a, Camera b) => a == b || (a.View == b.View && a.Projection == b.Projection);

    private bool Fits(Project project)
    {
        var fits = _copies.Length == project.Models.Length;
        for (var i = 0; fits && i < _copies.Length; i++)
        {
            fits = _copies[i].Model == project.Models[i].Model;
        }

        return fits;
    }
}
