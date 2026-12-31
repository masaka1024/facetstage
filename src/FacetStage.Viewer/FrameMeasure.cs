using System.Diagnostics;
using System.Text.Json;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>What a program needs at one moment, in bytes.</summary>
/// <param name="Seconds">Since the start of the measurement.</param>
/// <param name="ManagedHeap">With what nobody uses any more but was not collected yet.</param>
internal sealed record MemorySample(double Seconds, long PrivateBytes, long ManagedHeap, long VideoMemory);

/// <summary>A measurement could not be done to its end. The message tells the user why.</summary>
internal sealed class MeasureException(string message) : Exception(message);

/// <summary>
/// Measures speed and memory while a scene is drawn, except for the start: loading, and the first seconds in which .NET still
/// improves its code. Called by the thread that draws.
/// </summary>
internal sealed class FrameMeasure(Gpu gpu, double seconds, double warmUp = FrameMeasure.WarmUpSeconds) : IDisposable
{
    /// <summary>What is left out at the start.</summary>
    private const double WarmUpSeconds = 10;

    /// <summary>Lists that never grow while they are filled up to this speed.</summary>
    private const int MostFramesPerSecond = 3000;

    private readonly List<double> _frames = new((int)(seconds * MostFramesPerSecond));
    private readonly List<double> _cpu = new((int)(seconds * MostFramesPerSecond));
    private readonly List<double> _gpu = new((int)(seconds * MostFramesPerSecond));
    private readonly List<MemorySample> _memory = new((int)seconds + 2);
    private readonly int[] _collections = new int[GC.MaxGeneration + 1];
    private long _first;
    private long _start;
    private long _last;
    private long _allocated;
    private long _heapBefore;
    private EachSecond? _sampler;

    /// <summary>For tests: bytes in the memory of the graphics card. Normally those of the <see cref="Gpu"/>.</summary>
    public Func<long>? VideoMemory { get; init; }

    /// <summary>Null until the measurement is complete.</summary>
    public MeasureResult? Result { get; private set; }

    /// <summary>A picture was shown.</summary>
    /// <param name="cpu">What the program needed for it, without waiting for the screen.</param>
    /// <returns>False when the time is over.</returns>
    public bool AddFrame(TimeSpan cpu)
    {
        var now = Stopwatch.GetTimestamp();
        _first = _first == 0 ? now : _first;
        if (_start == 0)
        {
            if (Stopwatch.GetElapsedTime(_first, now).TotalSeconds >= warmUp)
            {
                Start();
            }

            return true;
        }

        _frames.Add(Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds);
        _cpu.Add(cpu.TotalMilliseconds);
        _last = now;
        if (Stopwatch.GetElapsedTime(_start, now).TotalSeconds < seconds)
        {
            return true;
        }

        Finish(now);
        return false;
    }

    public void AddGpuTime(double milliseconds)
    {
        if (_start != 0)
        {
            _gpu.Add(milliseconds);
        }
    }

    /// <summary>Afterwards nothing is measured any more, and the <see cref="Gpu"/> may be released.</summary>
    public void Dispose() => _sampler?.Dispose();

    private void Start()
    {
        _heapBefore = GC.GetTotalMemory(true);
        for (var i = 0; i < _collections.Length; i++)
        {
            _collections[i] = GC.CollectionCount(i);
        }

        _start = _last = Stopwatch.GetTimestamp();
        _sampler = new EachSecond(Sample);
        _allocated = GC.GetAllocatedBytesForCurrentThread();
    }

    private void Sample()
    {
        using var process = Process.GetCurrentProcess();
        var sample = new MemorySample(Stopwatch.GetElapsedTime(_start).TotalSeconds, process.PrivateMemorySize64, GC.GetTotalMemory(false), VideoMemory?.Invoke() ?? gpu.VideoMemory);
        lock (_memory)
        {
            _memory.Add(sample);
        }
    }

    private void Finish(long now)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread() - _allocated;
        int[] collections = [.. _collections.Select((before, i) => GC.CollectionCount(i) - before)];
        _sampler!.Dispose();
        Result = new MeasureResult(
            gpu.AdapterName, Stopwatch.GetElapsedTime(_start, now).TotalSeconds, warmUp, _frames.Count,
            _frames.Count / Stopwatch.GetElapsedTime(_start, now).TotalSeconds, Spread.Of(_frames), Spread.Of(_cpu), Spread.Of(_gpu),
            allocated / _frames.Count, collections, _heapBefore, GC.GetTotalMemory(true), [.. _memory]);
    }
}

/// <summary>Of times in milliseconds: so many percent are not longer.</summary>
internal sealed record Spread(double Mean, double Median, double P95, double P99, double Worst)
{
    public static Spread Of(IReadOnlyCollection<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? new Spread(0, 0, 0, 0, 0) : new Spread(sorted.Average(), At(0.5), At(0.95), At(0.99), sorted[^1]);

        double At(double part) => sorted[Math.Max((int)Math.Ceiling(part * sorted.Length) - 1, 0)];
    }
}

/// <param name="Frame">From one picture to the next, in milliseconds.</param>
/// <param name="Cpu">To find out and record what is to be drawn.</param>
/// <param name="Gpu">To draw it.</param>
/// <param name="AllocatedPerFrame">Managed bytes, by the thread that draws.</param>
/// <param name="Collections">By generation.</param>
/// <param name="HeapBefore">Managed bytes in use after a complete collection just before the measurement.</param>
/// <param name="HeapAfter">The same after it.</param>
internal sealed record MeasureResult(
    string Adapter, double Seconds, double WarmUpSeconds, int Frames, double FramesPerSecond, Spread Frame, Spread Cpu, Spread Gpu,
    long AllocatedPerFrame, int[] Collections, long HeapBefore, long HeapAfter, MemorySample[] Memory)
{
    /// <summary>
    /// More than what moves in a scene that keeps nothing. A program that keeps a kilobyte of each frame is over it after a few
    /// thousand frames.
    /// </summary>
    private const long AllowedGrowth = 4 << 20;

    /// <summary>For each third of the time. Fewer say nothing.</summary>
    private const int LeastSamples = 3;

    /// <summary>
    /// What grows by more than 4 MB, in two ways at once: the median of the last third of the time is so much above that of the first, and it goes on: the speed in the last two thirds,
    /// the median of the slopes between each two samples there, makes as much in the whole time. So neither peaks count nor that a program settles, which takes memory in some large
    /// steps, also late ones, and then stays. For the managed heap, which goes up and down, what is in use after a complete collection counts.
    /// Null when the time was too short to judge.
    /// </summary>
    public string[]? Growing => FindGrowth(Memory, HeapAfter - HeapBefore);

    public string ToJson(string scene, string build, int width, int height, bool antialias) => JsonSerializer.Serialize(
        new { scene, build, width, height, antialias, measured = this }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    /// <param name="heapGrowth">Of what is in use after a complete collection.</param>
    internal static string[]? FindGrowth(MemorySample[] memory, long heapGrowth)
    {
        return memory.Length < LeastSamples * 3 ? null : [.. new[]
        {
            ("プログラム全体", Growth(sample => sample.PrivateBytes)), ("GPUのメモリー", Growth(sample => sample.VideoMemory)), (".NETのメモリー", heapGrowth),
        }.Where(entry => entry.Item2 > AllowedGrowth).Select(entry => entry.Item1)];

        long Growth(Func<MemorySample, long> value)
        {
            var third = memory.Length / 3;
            var last = memory[third..];
            var slopes = new List<double>(last.Length * (last.Length - 1) / 2);
            for (var i = 0; i < last.Length; i++)
            {
                for (var k = i + 1; k < last.Length; k++)
                {
                    slopes.Add((value(last[k]) - value(last[i])) / (last[k].Seconds - last[i].Seconds));
                }
            }

            slopes.Sort();
            var goesOn = slopes[slopes.Count / 2] * (memory[^1].Seconds - memory[0].Seconds);
            return (long)Math.Min(goesOn, Median(memory[^third..]) - Median(memory[..third]));

            long Median(MemorySample[] samples) => samples.Select(value).Order().ElementAt(samples.Length / 2);
        }
    }
}
