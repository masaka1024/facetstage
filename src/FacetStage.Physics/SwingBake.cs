#nullable enable
using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>
/// ベイク: plays a project from frame 0 as a film with 30 pictures a second and takes down with which keys, but without physics, everything that physics moves would be at the same place.
/// Poses the models of the project that it is given, so nobody else may be playing that one.
/// </summary>
public static class SwingBake
{
    /// <summary>The one with which a film would be written.</summary>
    public static PhysicsMode ModeOf(Project project, PlayOptions options) => options.OnOffWhilePlaying ? PhysicsMode.PlayingOnly : ProjectPhysics.ModeOf(project);

    /// <param name="models">Positions in <see cref="PmmDocument.Models"/>. The others swing as well, as all touch each other.</param>
    /// <param name="last">The last frame.</param>
    /// <param name="progress">Gets how many frames are done.</param>
    /// <param name="warnings">Gets, for the user, what physics had to say, and which bones had no usable numbers.</param>
    /// <returns>One for each asked model, in their order in the project; without bones where physics moves none.</returns>
    /// <exception cref="ArgumentException">There is no physics (<see cref="ModeOf"/>), or a model is not there or its file is missing.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public static ImmutableArray<BakedModel> Run(Project project, IReadOnlyCollection<int> models, int last, PlayOptions options,
        Action<int> progress, ICollection<string> warnings, CancellationToken cancel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(last);
        if (ModeOf(project, options) == PhysicsMode.Off)
        {
            throw new ArgumentException("The project has no physics.", nameof(project));
        }

        Taking[] taken = [.. models.Distinct().Order().Select(index =>
            new Taking(ModelAt(project, index, nameof(models)), last + 1))];
        var player = new ProjectPlayer(project) { PerSecond = FrameTime.PerSecond, Options = options, Cancel = cancel };
        var baked = taken.Select(model => model.Model).ToHashSet();
        for (var frame = 0; frame <= last; frame++)
        {
            cancel.ThrowIfCancellationRequested();
            player.Evaluate(frame, playing: true);
            foreach (var model in taken)
            {
                model.TakePlaces(frame);
            }

            player.Physics.SolveWithoutDelay(baked.Contains);
            foreach (var model in taken)
            {
                model.Take(frame, warnings);
            }

            progress(frame + 1);
        }

        foreach (var warning in player.Physics.Warnings)
        {
            warnings.Add(warning);
        }

        return [.. taken.Select(model => model.Result())];
    }

    /// <summary>
    /// Plays the project that has the keys and tells the user, once for each model, when bones that physics moved are not where it had them. In a few models keys cannot do that: MMD takes some bones from the frame
    /// before, or shows them a picture late. It is measured, as one cannot see it from how the bones hang together.
    /// Poses the models of the project that it is given, as <see cref="Run"/>.
    /// </summary>
    /// <param name="bakedProject">With the keys, and without physics or, when other models go on swinging, with it.</param>
    /// <param name="baked">What <see cref="Run"/> gave.</param>
    /// <param name="progress">Gets how many frames are done.</param>
    /// <exception cref="ArgumentException">A model is not there or its file is missing.</exception>
    /// <exception cref="OperationCanceledException">It was cancelled.</exception>
    public static void Check(Project bakedProject, ImmutableArray<BakedModel> baked, PlayOptions options, Action<int> progress, ICollection<string> warnings, CancellationToken cancel)
    {
        Checking[] all = [.. baked.Select(model => new Checking(ModelAt(bakedProject, model.Model, nameof(baked)), model))];
        var frames = baked.SelectMany(model => model.Bones).Select(track => track.Places.Length).DefaultIfEmpty().Max();
        var player = new ProjectPlayer(bakedProject) { PerSecond = FrameTime.PerSecond, Options = options, Cancel = cancel };
        for (var frame = 0; frame < frames; frame++)
        {
            cancel.ThrowIfCancellationRequested();
            player.Evaluate(frame, playing: true);
            foreach (var model in all)
            {
                model.Look(frame);
            }

            progress(frame + 1);
        }

        foreach (var warning in all.Select(model => model.Warning()).OfType<string>())
        {
            warnings.Add(warning);
        }
    }

    private static PlayedModel ModelAt(Project project, int index, string name) =>
        project.Models.FirstOrDefault(m => m.Index == index) ?? throw new ArgumentException($"There is no model {index} with a file.", name);

    /// <summary>What becomes the key: written the way that is nearer to the frame before, as a turn can be written in two.</summary>
    /// <returns>The pose of the frame before, and false, when these are no usable numbers.</returns>
    internal static (BakedPose Pose, bool IsGood) Checked(BakedPose pose, BakedPose? before)
    {
        if (!float.IsFinite(pose.Move.LengthSquared()) || !(MathF.Abs(pose.Turn.LengthSquared() - 1) < 0.01f))
        {
            return (before ?? new BakedPose(default, Quaternion.Identity), false);
        }

        return (before is { } last && Quaternion.Dot(last.Turn, pose.Turn) < 0 ? pose with { Turn = -pose.Turn } : pose, true);
    }

    /// <summary>How far the bones of one model are off at most.</summary>
    private sealed class Checking(PlayedModel model, BakedModel baked)
    {
        /// <summary>From here on it is told.</summary>
        private const float Limit = 0.001f;

        private const int MostNames = 5;

        private readonly int[] _places = ProjectBones.PlacesInFile(model.Source)!.Value.Bones;
        private readonly (float Distance, int Frame)[] _worst = new (float, int)[baked.Bones.Length];

        public void Look(int frame)
        {
            foreach (var (i, track) in baked.Bones.Index())
            {
                if (frame < track.Places.Length && Vector3.Distance(track.Places[frame], model.Model.Worlds[_places[track.Bone]].Translation) is var distance && distance > _worst[i].Distance)
                {
                    _worst[i] = (distance, frame);
                }
            }
        }

        /// <returns>Null when all are in place.</returns>
        public string? Warning()
        {
            var far = _worst.Index().Where(b => b.Item.Distance > Limit).OrderByDescending(b => b.Item.Distance).ToArray();
            if (far.Length == 0)
            {
                return null;
            }

            var names = far.Take(MostNames).Select(b => model.Model.Data.Bones[_places[baked.Bones[b.Index].Bone]].Name).ToArray();
            var (distance, frame) = far[0].Item;
            var number = distance.ToString("0.###", CultureInfo.InvariantCulture);
            var isMore = far.Length > MostNames;
            return Notice.Of(
                $"この作品では、ベイクした動きに、元と違う所があります。モデル「{model.Source.ShownName}」のボーン{string.Join("、", names.Select(n => $"「{n}」"))}{(isMore ? $"など {far.Length} 本" : "")}の場所がずれます。いちばん大きいずれは {number}（{frame} フレーム）です。",
                $"In this project there are places where the baked motion differs from the original. In the model \"{model.Source.ShownNameEnglish}\" these bones are out of place: {string.Join(", ", names.Select(Notice.Named))}{(isMore ? $" and {far.Length - MostNames} more" : "")}. The largest difference is {number} at frame {frame}.");
        }
    }

    /// <summary>What was taken of one model.</summary>
    private sealed class Taking
    {
        /// <param name="Bone">Position in the project.</param>
        /// <param name="Place">In the file of the model.</param>
        /// <param name="Iks">Null for a bone that physics moves; for others the bones of the IKs that turn it, and only when one of these works it needs keys.</param>
        private sealed record Track(int Bone, int Place, int[]? Iks, BakedPose[] Poses, Vector3[] Places)
        {
            public bool IsNeeded { get; set; } = Iks is null;
        }

        private readonly PlayedModel _model;

        public PlayedModel Model => _model;

        private readonly ImmutableArray<int> _ikOff;
        private readonly Track[] _tracks;
        private bool _hasToldBroken;

        public Taking(PlayedModel model, int frames)
        {
            _model = model;
            _ikOff = ProjectBones.IkOnPhysics(model.Source);
            _tracks = [.. ProjectBones.InSwing(model.Source).Select(b => new Track(b.Bone, b.Place, b.Iks, new BakedPose[frames], b.Iks is null ? new Vector3[frames] : []))];
        }

        /// <summary>As the film shows them, so before anything is solved without the delay: what physics only turns is elsewhere then.</summary>
        public void TakePlaces(int frame)
        {
            foreach (var track in _tracks.Where(t => t.Places.Length > 0))
            {
                track.Places[frame] = _model.Model.Worlds[track.Place].Translation;
            }
        }

        public void Take(int frame, ICollection<string> warnings)
        {
            var pose = _model.Model;
            foreach (var track in _tracks)
            {
                track.IsNeeded |= track.Iks?.Any(pose.IsIkWorking) == true;
                (track.Poses[frame], var isGood) = Checked(pose.KeyOf(track.Place), frame > 0 ? track.Poses[frame - 1] : null);
                if (!isGood && !_hasToldBroken)
                {
                    _hasToldBroken = true;
                    var bone = pose.Data.Bones[track.Place];
                    warnings.Add(Notice.Of(
                        $"モデル「{_model.Source.ShownName}」のボーン「{bone.Name}」などに、揺れをキーにできなかったフレームがあります（最初は {frame} フレーム）。そこでは、前のフレームの姿勢を使いました。",
                        $"In the model \"{_model.Source.ShownNameEnglish}\" there are frames whose swing could not be made into keys, first for the bone {Notice.Named(bone.Name)} at frame {frame}. They have the pose of the frame before."));
                }
            }
        }

        public BakedModel Result() => new(_model.Index, [.. _tracks.Where(t => t.IsNeeded).Select(t => new BakedTrack(t.Bone, ImmutableArray.Create(t.Poses), ImmutableArray.Create(t.Places)))], _ikOff);
    }
}
