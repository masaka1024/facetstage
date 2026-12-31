namespace FacetStage.Render;

/// <summary>What a <see cref="GpuException"/> is about, where a caller may want to react to it.</summary>
public enum GpuProblem
{
    Other,

    /// <summary>The debug layer was asked for but is not installed.</summary>
    NoDebugLayer,

    /// <summary>The PC has no GPU that can do DX12.</summary>
    NoAdapter,

    /// <summary>The GPU stopped working. Nothing can be drawn any more.</summary>
    DeviceLost,

    /// <summary>The memory of the graphics card, or of Windows, is used up.</summary>
    OutOfMemory,
}

/// <summary>A failure of the graphics part, with a message meant for the user.</summary>
public sealed class GpuException(string message, Exception? inner = null) : Exception(message, inner)
{
    public GpuProblem Problem { get; init; }

    /// <summary>
    /// Whether an error can come from what is written in an effect or lies in its files, so that the rest of the scene
    /// can be drawn without it. Everything else is a fault of this program, the end of the GPU or of
    /// its memory, which the whole scene fills and not one effect, and must be seen.
    /// </summary>
    internal static bool IsAboutContent(Exception error) => error is Fx.FxException or GpuException { Problem: not (GpuProblem.DeviceLost or GpuProblem.OutOfMemory) };
}
