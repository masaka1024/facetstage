using System.Numerics;

namespace FacetStage.Render;

/// <summary>
/// Something effects draw to and may read later: the screen or a texture of an effect. Averages samples, makes the smaller
/// levels and copies only when somebody reads.
/// </summary>
internal sealed class RenderSurface : IDisposable
{
    private readonly Gpu _gpu;
    private readonly GpuTexture? _readable;
    private GpuTexture? _copy;
    private bool _isStale;

    /// <param name="mips">0 for all levels, 1 for none but the first.</param>
    public RenderSurface(Gpu gpu, int width, int height, D3D9Format format, int mips = 1, int samples = 1)
    {
        _gpu = gpu;
        Target = gpu.CreateTarget(width, height, format, samples > 1 ? 1 : mips, samples);
        try
        {
            _readable = samples > 1 ? gpu.CreateTarget(width, height, format, mips) : null;
        }
        catch
        {
            Target.Dispose();
            throw;
        }
    }

    public GpuTexture Target { get; }

    /// <summary>The contents were changed, or it is not known whether they were.</summary>
    public void Touch()
    {
        _isStale = true;
        Version++;
    }

    /// <summary>Another number after each <see cref="Touch"/>.</summary>
    public int Version { get; private set; }

    /// <summary>The numbers of the frames in which it was drawn to last, and in which somebody has read what was in it from before; see <see cref="FxRuntime.Frame"/>.</summary>
    public int WrittenIn { get; set; }

    /// <inheritdoc cref="WrittenIn"/>
    public int ReadIn { get; set; }

    /// <summary>The texture to read from.</summary>
    /// <param name="isTarget">It is drawn to at the same time: gives a copy of what is in it now.</param>
    public GpuTexture Read(CommandContext context, bool isTarget)
    {
        var texture = _readable ?? Target;
        if (_isStale)
        {
            if (_readable is not null)
            {
                context.Resolve(Target, _readable);
            }

            if (texture.Levels > 1)
            {
                context.GenerateMips(texture);
            }

            _isStale = false;
        }

        if (!isTarget || _readable is not null)
        {
            return texture;
        }

        _copy ??= _gpu.CreateTarget(Target.Width, Target.Height, Target.Format, Target.Levels);
        context.Copy(Target, _copy);
        return _copy;
    }

    public void Dispose()
    {
        Target.Dispose();
        _readable?.Dispose();
        _copy?.Dispose();
    }
}

/// <summary>What is drawn to when an effect does not say otherwise.</summary>
internal sealed record RenderTargets(RenderSurface?[] Colors, GpuTexture? Depth)
{
    public RenderTargets(RenderSurface color, GpuTexture? depth) : this([color, null, null, null], depth)
    {
    }

    /// <param name="depthSize">Null for the same size.</param>
    public static RenderTargets Create(
        Gpu gpu, int width, int height, D3D9Format format, int mips = 1, int samples = 1, D3D9Format depth = D3D9Format.D24S8, (int Width, int Height)? depthSize = null)
    {
        var color = new RenderSurface(gpu, width, height, format, mips, samples);
        try
        {
            return new RenderTargets(color, gpu.CreateDepth(depthSize?.Width ?? width, depthSize?.Height ?? height, depth, samples));
        }
        catch
        {
            color.Dispose();
            throw;
        }
    }

    /// <summary>For those made by <see cref="Create"/>; others only refer to what somebody else owns.</summary>
    public void Dispose()
    {
        Colors[0]!.Dispose();
        Depth!.Dispose();
    }

    public Vector2 Size => new(Colors[0]!.Target.Width, Colors[0]!.Target.Height);
}
