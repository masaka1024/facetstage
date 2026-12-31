using System.Runtime.InteropServices;

namespace FacetStage.Render;

/// <summary>What was in a render target when the drawing went on to another one.</summary>
/// <param name="BeforeEvent">Number of the event in <see cref="FrameLog"/> that came next.</param>
/// <param name="Pixels">As <see cref="Gpu.ReadBack"/> gives them.</param>
public sealed record TargetDump(int BeforeEvent, GpuTexture Target, byte[] Pixels)
{
    /// <summary>The name in the folder and in the log.</summary>
    public static string FileName(int number) => $"rt_{number}.bin";

    /// <summary>Writes the form of tools/recorder: "MRT1", D3DFORMAT, width, height, bytes of a row, the rows.</summary>
    public void Save(string path)
    {
        using var file = File.Create(path);
        file.Write("MRT1"u8);
        file.Write(MemoryMarshal.AsBytes<int>([FrameLog.FormatNumber(Target.Format), Target.Width, Target.Height, Pixels.Length / Target.Height]));
        file.Write(Pixels);
    }
}

/// <summary>
/// Copies render targets while a frame is recorded, when tools/recorder does it with MMD: a target that was changed is copied
/// as soon as it is replaced by another one, and what is left at the end.
/// </summary>
internal sealed class TargetCopies(Gpu gpu, CommandContext context, FrameLog log) : IDisposable
{
    private readonly List<GpuTexture> _changed = [];
    private readonly List<(int BeforeEvent, GpuTexture Target, GpuTexture Copy)> _copies = [];

    public void Changed(GpuTexture target)
    {
        if (!_changed.Contains(target))
        {
            _changed.Add(target);
        }
    }

    /// <summary>The target is no longer drawn to.</summary>
    public void Leave(GpuTexture target)
    {
        if (!_changed.Remove(target))
        {
            return;
        }

        var copy = gpu.CreateTarget(target.Width, target.Height, target.Format, target.Levels);
        _copies.Add((log.Events.Count, target, copy));
        if (target.Samples > 1)
        {
            context.Resolve(target, copy);
        }
        else
        {
            context.Copy(target, copy);
        }
    }

    public void LeaveAll()
    {
        while (_changed.Count > 0)
        {
            Leave(_changed[0]);
        }
    }

    /// <summary>Only after the frame was sent.</summary>
    public TargetDump[] Read() => [.. _copies.Select(entry => new TargetDump(entry.BeforeEvent, entry.Target, gpu.ReadBack(entry.Copy)))];

    public void Dispose() => _copies.ForEach(entry => entry.Copy.Dispose());
}
