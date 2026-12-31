using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// Compares the render targets of a frame with those recorded from MMD, each time the drawing goes on to another one.
/// Found are faults that vanish in the picture, or that a scene with more light would show.
/// </summary>
internal static class RecordedTargets
{
    /// <param name="Number">Of the dump, in the order of the frame.</param>
    /// <param name="Pass">Effect and pass of the last draw to it, or "Clear".</param>
    /// <param name="Share">Of the pixels, those with a component that is off. Null for what MMD drew to its window.</param>
    public sealed record Found(int Number, string Pass, double? Share);

    public static string FolderOf(string scene) => Path.Combine(TestPaths.Require("reference:"), scene, "run1");

    public static Found[] Compare(string scene, List<TargetDump> dumps, FrameLog log, FrameState state)
    {
        // As many as in the recording: none was left out.
        Assert.Equal(Directory.GetFiles(FolderOf(scene), "rt_*.bin").Length, dumps.Count);

        // As numbers they take several times the memory, so only some at a time.
        var result = new List<Found>();
        foreach (var some in Enumerable.Range(0, dumps.Count).Chunk(32))
        {
            result.AddRange(some.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(i => Compare(i, dumps[i])));
            GC.Collect();
        }

        return [.. result];

        Found Compare(int i, TargetDump dump) =>
            new(i, PassOf(dump, log), ShareOff(Path.Combine(FolderOf(scene), TargetDump.FileName(i)), dump, IsPackedNormal(dump, log), state));
    }

    /// <summary>Components of a target that are no number.</summary>
    public static int NotFinite(D3D9Format format, ReadOnlySpan<byte> pixels)
    {
        var count = 0;
        switch (format)
        {
            case D3D9Format.A16B16G16R16F:
                foreach (var value in MemoryMarshal.Cast<byte, ushort>(pixels))
                {
                    count += (value & 0x7C00) == 0x7C00 ? 1 : 0;
                }

                return count;
            case D3D9Format.R32F:
                foreach (var value in MemoryMarshal.Cast<byte, float>(pixels))
                {
                    count += float.IsFinite(value) ? 0 : 1;
                }

                return count;
            case D3D9Format.A8R8G8B8 or D3D9Format.A8B8G8R8 or D3D9Format.A8 or D3D9Format.L8:
                return 0;
            default:
                throw new ArgumentException($"Not known whether {format} can hold NaN.");
        }
    }

    private static string PassOf(TargetDump dump, FrameLog log) => LastDraw(dump, log) is { } draw ? $"{draw.Effect}/{draw.Pass}" : "Clear";

    /// <summary>The last draw before a dump, whatever it drew to.</summary>
    public static LogDraw? LastDraw(TargetDump dump, FrameLog log) => log.Events.Take(dump.BeforeEvent).OfType<LogDraw>().LastOrDefault();

    /// <summary>The second of the four targets a material of ray-mmd draws to.</summary>
    private static bool IsPackedNormal(TargetDump dump, FrameLog log) =>
        LastDraw(dump, log) is { Pass: "DrawObject" or "DrawAlphaObject" } draw && draw.Targets[3] is not null && draw.Targets[1] == dump.Target;

    private static double? ShareOff(string file, TargetDump dump, bool isPackedNormal, FrameState state)
    {
        var recorded = File.ReadAllBytes(file);
        var header = MemoryMarshal.Cast<byte, int>(recorded.AsSpan(4, 12)).ToArray();
        var target = dump.Target;
        if (header is [_, 2048, 1152])
        {
            // MMD's whole window, with its handles: other tests compare the picture.
            Assert.Equal((state.Width, state.Height), (target.Width, target.Height));
            return null;
        }

        Assert.Equal([FrameLog.FormatNumber(target.Format), target.Width, target.Height], header);
        return isPackedNormal
            ? ShareOff(target.Format, Unpacked(recorded.AsSpan(20)), Unpacked(dump.Pixels), target.Width * target.Height)
            : ShareOff(target.Format, Numbers(target.Format, recorded.AsSpan(20)), Numbers(target.Format, dump.Pixels), target.Width * target.Height);
    }

    /// <summary>
    /// The share of the pixels with a component that is off by more than 1/64: of 255 in 8 bits; with floats of what the component
    /// covers in the recording, but at most of 1, or of the number itself if that is above. A component that is the same
    /// everywhere covers what it is.
    /// </summary>
    public static double ShareOff(D3D9Format format, float[] expected, float[] actual, int pixels)
    {
        Assert.Equal(expected.Length, actual.Length);
        var components = expected.Length / pixels;
        var ranges = Enumerable.Repeat(1f, components).ToArray();
        for (var c = 0; c < components && format is (D3D9Format.R32F or D3D9Format.A16B16G16R16F); c++)
        {
            var (low, high) = (float.MaxValue, float.MinValue);
            for (var i = c; i < expected.Length; i += components)
            {
                (low, high) = (MathF.Min(low, expected[i]), MathF.Max(high, expected[i]));
            }

            ranges[c] = MathF.Min(1, high > low ? high - low : MathF.Abs(high));
        }

        var count = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            // Written so that NaN counts.
            if (!(MathF.Abs(expected[i] - actual[i]) <= MathF.Max(ranges[i % components], MathF.Abs(expected[i])) / 64))
            {
                count++;
                i += components - 1 - (i % components);
            }
        }

        return (double)count / pixels;
    }

    /// <summary>
    /// Two numbers of 12 bits, as ray-mmd packs a normal: their upper 8 bits are red and green, the lower 4 are in blue. The bytes
    /// themselves say nothing about a distance, as a step of blue is one of the last bit or of the fifth. And alpha.
    /// </summary>
    private static float[] Unpacked(ReadOnlySpan<byte> bgra)
    {
        var result = new float[bgra.Length / 4 * 3];
        for (var i = 0; i < bgra.Length / 4; i++)
        {
            var (blue, green, red, alpha) = (bgra[i * 4], bgra[(i * 4) + 1], bgra[(i * 4) + 2], bgra[(i * 4) + 3]);
            result[i * 3] = ((red << 4) + (blue >> 4)) / 4095f;
            result[(i * 3) + 1] = ((green << 4) + (blue & 15)) / 4095f;
            result[(i * 3) + 2] = alpha / 255f;
        }

        return result;
    }

    private static float[] Numbers(D3D9Format format, ReadOnlySpan<byte> pixels)
    {
        switch (format)
        {
            case D3D9Format.R32F:
                return MemoryMarshal.Cast<byte, float>(pixels).ToArray();
            case D3D9Format.A16B16G16R16F:
                return Array.ConvertAll(MemoryMarshal.Cast<byte, Half>(pixels).ToArray(), value => (float)value);
            case D3D9Format.A8R8G8B8 or D3D9Format.A8B8G8R8 or D3D9Format.A8 or D3D9Format.L8:
                return Array.ConvertAll(pixels.ToArray(), value => value / 255f);
            default:
                throw new ArgumentException($"{format} is not compared yet.");
        }
    }
}
