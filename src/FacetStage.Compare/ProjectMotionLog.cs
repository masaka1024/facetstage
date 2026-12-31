using System.Numerics;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Compare;

/// <summary>
/// Writes down the motion of a project as we calculate it, with or without physics, in the form in which tools/recorder writes that of MMD.
/// </summary>
public sealed class ProjectMotionLog
{
    private readonly Project _project;
    private readonly ProjectPhysics? _physics;
    private readonly MotionModel[] _models;
    private readonly Dictionary<SceneModel, int> _places = [];
    private readonly int[] _modelOrder, _accessoryOrder;

    /// <param name="physics">Of the same project; null for a motion without physics. What it stands at is where the log goes on.</param>
    public ProjectMotionLog(Project project, ProjectPhysics? physics = null)
    {
        _physics = physics;
        _project = project;
        _models = [.. project.Models.Select(m => new MotionModel(m.File, [.. m.Model.Data.Bones.Select(b => b.Name)], [.. m.Model.Data.Morphs.Select(p => p.Name)]))];
        foreach (var (place, model) in project.Models.Index())
        {
            _places.Add(model.Model, place);
        }

        // MMD counts through what is drawn: accessories, models, accessories. The first ones get negative numbers.
        var models = Ranks(project.Models.Select(m => m.Source.DrawOrder));
        var accessories = Ranks(project.Accessories.Select(a => a.Source.DrawOrder));
        var before = Math.Clamp(project.Document.Settings.FirstAccessoryAfterModels, 0, accessories.Length);
        _modelOrder = [.. models.Select(rank => before + rank + 1)];
        _accessoryOrder = [.. accessories.Select(rank => rank < before ? -rank - 1 : models.Length + rank + 1)];
    }

    /// <summary>The bones of a recorded frame, for what hangs on them. Its models must be those of the project.</summary>
    public BoneWorldSource BonesOf(MotionFrame recorded) => (model, bone) => bone < 0 ? Matrix4x4.Identity : recorded.Models[_places[model]].Bones[bone];

    /// <summary>Whether in some frame so far the IK of a model was given up because its file asks for too much.</summary>
    public bool IsCutShort { get; private set; }

    public MotionFrame Frame(float frame) => Frame(frame, FrameTime.ToSeconds(frame), BoneWorlds.Solved);

    /// <summary>All pictures up to the last key.</summary>
    /// <param name="picturesPerSecond">30 or 60, as when MMD writes a film.</param>
    public MotionLog All(int picturesPerSecond = FrameTime.PerSecond) => new()
    {
        Frames = [.. Enumerable.Range(0, (_project.LastFrame * picturesPerSecond / FrameTime.PerSecond) + 1)
            .Select(i => Frame((float)i * FrameTime.PerSecond / picturesPerSecond))],
    };

    /// <summary>
    /// The times of a recording. The bones are ours, but camera and accessories hang on the recorded ones, so that a mistake in the bones
    /// does not show in them again.
    /// </summary>
    /// <exception cref="FormatException">The recording is of other models.</exception>
    public MotionLog Like(IReadOnlyList<MotionFrame> recorded)
    {
        if (recorded.FirstOrDefault(f => !f.Models.Select(m => m.Bones.Length).SequenceEqual(_models.Select(m => m.Bones.Length))) is { } other)
        {
            throw new FormatException($"記録のフレーム {other.Number} のモデルが、PMMのモデルと違います。");
        }

        return new MotionLog { Frames = [.. recorded.Select(f => Frame(FrameTime.ToFrames(f.Time), f.Time, BonesOf(f)))] };
    }

    /// <param name="hanging">The bones on which the camera and accessories hang.</param>
    private MotionFrame Frame(float frame, float time, BoneWorldSource hanging)
    {
        if (_physics is null)
        {
            _project.Solve(frame);
        }
        else
        {
            _physics.Play(frame);
        }

        IsCutShort |= _project.IsCutShort;
        var models = _project.Models.Select((m, i) => new MotionModelState(
            _models[i], m.Index, _modelOrder[i], m.Model.Visible, m.Model.Worlds.ToArray(), m.Model.Morphs.ToArray())).ToArray();

        var values = _project.Camera.At(frame, hanging);
        var camera = values.ToCamera((float)_project.Width / _project.Height);

        // As MMD divides it: only the distance is in the view, the rest in the world.
        var far = Matrix4x4.CreateTranslation(0, 0, values.Distance);
        var world = camera.View * Matrix4x4.CreateTranslation(0, 0, -values.Distance);

        var light = _project.Light.At(frame);
        var (diffuse, ambient, specular) = MmdAssumptions.RecordedLightColors(light.Color);
        return new MotionFrame(
            time, time + (1f / FrameTime.PerSecond),
            Array.Exists(models, m => m.Displayed) ? new MotionCamera(world, far, camera.Projection) : null,
            new MotionLight(diffuse, ambient, specular, MmdAssumptions.RecordedLightDirection(light.Direction, camera.View)),
            models, [.. _project.Accessories.Select((a, i) => State(a, _accessoryOrder[i], a.At(frame, hanging)))]);
    }

    private static MotionAccessoryState State(ProjectAccessory accessory, int order, in AccessoryValues at) => new(
        accessory.NamedFile, accessory.Index, order, at.IsVisible, at.World,
        [at.Position.X, at.Position.Y, at.Position.Z, at.Turn.X, at.Turn.Y, at.Turn.Z, at.Size * ProjectAccessory.Scale, at.Opacity]);

    /// <summary>For each the number of those before it.</summary>
    private static int[] Ranks(IEnumerable<int> orders)
    {
        var sorted = orders.Index().OrderBy(o => o.Item).Select(o => o.Index).ToArray();
        var ranks = new int[sorted.Length];
        foreach (var (rank, place) in sorted.Index())
        {
            ranks[place] = rank;
        }

        return ranks;
    }
}
