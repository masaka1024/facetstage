using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>
/// How an ANIMATEDTEXTURE moves: which second of its file a draw shows. As recorded (effects_misc), Offset is taken away before Speed is multiplied.
/// UNDECIDED: whether both also count with a SeekVariable; here they do.
/// </summary>
internal sealed class Animation(EffectProgram program, FxParam parameter)
{
    private readonly float _offset = SemanticBinder.Numbers(parameter.Annotations, "Offset", 1, program.Warn)?[0] ?? 0;
    private readonly float _speed = SemanticBinder.Numbers(parameter.Annotations, "Speed", 1, program.Warn)?[0] ?? 1;
    private readonly string? _seek = parameter.Annotations.Find("SeekVariable") as string;

    public float Seconds(DrawState draw)
    {
        // MME: without a variable it follows the frame, also while MMD is stopped.
        var time = draw.Frame.Time;
        if (_seek is not null)
        {
            Span<float> numbers = stackalloc float[SemanticBinder.MaxNumbers];
            time = program.Value(_seek, draw, numbers) > 0 ? numbers[0] : 0;
        }

        return (time - _offset) * _speed;
    }
}

/// <summary>The pictures of an animation. It starts again when it is over.</summary>
/// <param name="ends">Second at which each picture ends.</param>
internal sealed class AnimatedTexture(GpuTexture[] pictures, double[] ends) : IDisposable
{
    /// <summary>Before the start it is the first picture (recorded).</summary>
    public GpuTexture At(float seconds)
    {
        var time = float.IsFinite(seconds) && seconds > 0 ? seconds % ends[^1] : 0;
        var index = 0;
        while (index < ends.Length - 1 && time >= ends[index])
        {
            index++;
        }

        return pictures[index];
    }

    public void Dispose()
    {
        foreach (var picture in pictures)
        {
            picture.Dispose();
        }
    }
}
