using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>A project as the player gives it to a renderer, without physics, for comparisons with MMD.</summary>
internal sealed class ProjectScene
{
    private readonly ProjectPlayer _player;
    private double _now;

    /// <param name="withEffects">As its .emm says.</param>
    public ProjectScene(Project project, bool withEffects)
    {
        _player = new ProjectPlayer(project, PhysicsMode.Off, () => _now);
        Objects = _player.Evaluate(0, playing: true).Objects;
        foreach (var item in withEffects ? [] : Objects)
        {
            item.Effects = [];
        }
    }

    public ObjectState[] Objects { get; }

    /// <summary>In the size of the recorded picture, which need not be the one that the project keeps for its window.</summary>
    /// <param name="clock">What effects see while the project is stopped; null while it plays.</param>
    public FrameState At(int frame, int width, int height, float elapsed = 1 / 30f, ClockTime? clock = null)
    {
        _player.Size = (width, height);
        if (clock is { } time)
        {
            _now = time.Time - time.Elapsed;
            _player.Evaluate(frame, playing: false);
            _now = time.Time;
        }

        var state = _player.Evaluate(frame, playing: clock is null);
        return state.With(state.Camera, width, height, state.Time, elapsed);
    }
}
