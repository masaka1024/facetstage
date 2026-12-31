using System.Diagnostics;
using System.Runtime.InteropServices;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What the drawing thread does with its time.</summary>
internal enum PlayPart
{
    /// <summary>Keys, bones and morphs, also what physics makes of the bones.</summary>
    Motion,

    /// <summary>The steps of physics.</summary>
    Physics,

    /// <summary>Finding out and recording what the GPU has to do.</summary>
    Drawing,

    /// <summary>Waiting for the screen, and handing it the picture. When the GPU is behind it is waited for here, too.</summary>
    Display,

    /// <summary>Waiting because the project wants no more pictures a second.</summary>
    Limit,
    Other,
}

/// <summary>
/// Measures how a project plays in the window, except for the start: opening it, and the first seconds of the film, in which .NET still improves its code. The numbers go into lists
/// that are there before, so that nothing of the measurement is seen in it. All is called by the thread that draws, except where it says otherwise.
/// </summary>
/// <param name="seconds">To measure, after the warm-up.</param>
/// <param name="size">Of the picture, in pixels.</param>
/// <param name="waitsForDisplay">False: as many pictures as the PC can make, also more than the project wants.</param>
internal sealed class PlayMeasure(Gpu gpu, double seconds, Size size, bool waitsForDisplay = true, double warmUp = PlayMeasure.WarmUpSeconds) : IDisposable
{
    public const double WarmUpSeconds = 10;

    /// <summary>The list never grows while it is filled up to this speed, for as long as it is not too large.</summary>
    private const int MostPerSecond = 3000, MostAtFirst = 1_000_000;

    private const int Parts = (int)PlayPart.Other + 1;

    private readonly List<PlayedPicture> _pictures = new((int)Math.Min(seconds * MostPerSecond, MostAtFirst));
    private readonly List<float> _gpu = new((int)Math.Min(seconds * MostPerSecond, MostAtFirst));
    private readonly List<PlaySample> _samples = new((int)seconds + 2);
    private readonly long[] _parts = new long[Parts];
    private readonly int[] _collections = new int[GC.MaxGeneration + 1];
    private long _lap = Stopwatch.GetTimestamp();
    private long _physics;
    private int _physicsSteps;

    /// <summary>When the first picture of the film was shown, when the measurement began, and when the last picture was shown.</summary>
    private long _first, _start, _last;
    private bool _isWarm;
    private bool _isStanding;
    private int _begins;
    private int _count, _unseen, _standing;
    private long _allocated, _allocatedByAll, _heapBefore;
    private TimeSpan _pauses, _pausesSeen, _longestPause;
    private int _collectionsSeen;
    private volatile bool _wantsRefreshes;
    private (uint Count, long At)? _refreshesAtFirst, _refreshesAtLast;
    private EachSecond? _sampler;

    public Size Size => size;

    public bool WaitsForDisplay => waitsForDisplay;

    /// <summary>To be given to what calculates physics.</summary>
    public StepTime Physics { get; } = new();

    /// <summary>The part of the window that shows the pictures; 0 when there is none. To be set before the first picture.</summary>
    public nint Window { get; set; }

    /// <summary>The most pictures a second that the project wants; 0 for no limit.</summary>
    public float Limit { get; set; }

    /// <summary>Null until the measurement is complete. Then for any thread.</summary>
    public PlayResult? Result { get; private set; }

    /// <summary>What was done since the last call was this.</summary>
    public void Lap(PlayPart part)
    {
        var now = Stopwatch.GetTimestamp();
        _parts[(int)part] += now - _lap;
        _lap = now;
        if (part == PlayPart.Motion)
        {
            // Physics is calculated in the middle of it.
            var physics = Physics.Ticks - _physics;
            _physics = Physics.Ticks;
            _parts[(int)PlayPart.Motion] -= physics;
            _parts[(int)PlayPart.Physics] += physics;
        }
    }

    public void AddGpuTime(double milliseconds)
    {
        if (_start != 0)
        {
            _gpu.Add((float)milliseconds);
        }
    }

    /// <summary>After each picture was handed over: how often the screen has begun a new one tells its true rate.</summary>
    /// <param name="couldBeSeen">What Windows says about the picture.</param>
    public void Presented(WindowOutput output, bool couldBeSeen)
    {
        _unseen += couldBeSeen ? 0 : 1;
        if (_wantsRefreshes)
        {
            _wantsRefreshes = false;
            if (output.CountRefreshes() is { } refreshes)
            {
                _refreshesAtFirst ??= refreshes;
                _refreshesAtLast = refreshes;
            }
        }
    }

    /// <summary>Ends a turn of the drawing thread.</summary>
    /// <param name="isShown">Whether there was a picture; there is none while the window is minimised. The time goes on all the same.</param>
    /// <param name="heard">The time of the sound that is heard now.</param>
    /// <returns>True once: when the measurement is complete.</returns>
    public bool Count(bool isShown, in PlayPoint point, TimeSpan? heard)
    {
        Lap(PlayPart.Other);
        var now = _lap;
        if (Result is not null || (_first == 0 && !point.IsPlaying))
        {
            Array.Clear(_parts);
            return false;
        }

        _first = _first == 0 ? now : _first;
        if (_start == 0)
        {
            WarmUp(now, point);
            return false;
        }

        if (isShown)
        {
            _pictures.Add(new PlayedPicture(
                (float)Seconds(now - _start), (float)point.Frame, Milliseconds(now - _last), Of(PlayPart.Motion), Of(PlayPart.Physics), Of(PlayPart.Drawing), Of(PlayPart.Display),
                Of(PlayPart.Limit), Of(PlayPart.Other), point.Begins != _begins, heard is { } time ? (float)((point.Frame / FrameTime.PerSecond * 1000) - time.TotalMilliseconds) : float.NaN));
            Volatile.Write(ref _count, _count + 1);
            _standing += _isStanding && !point.IsPlaying ? 1 : 0;
            _isStanding = !point.IsPlaying;
            (_last, _begins) = (now, point.Begins);
            Array.Clear(_parts);
        }

        LookForCollections();
        if (Seconds(now - _start) < seconds)
        {
            return false;
        }

        Finish(now);
        return true;

        float Of(PlayPart part) => Milliseconds(_parts[(int)part]);
    }

    /// <summary>Afterwards nothing is measured any more, and the <see cref="Gpu"/> may be released. For any thread, when nothing is drawn any more.</summary>
    public void Dispose() => _sampler?.Dispose();

    private static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;

    private static float Milliseconds(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);

    private void WarmUp(long now, in PlayPoint point)
    {
        Array.Clear(_parts);
        _begins = point.Begins;
        if (Seconds(now - _first) < warmUp)
        {
            return;
        }

        if (!_isWarm)
        {
            // Takes a moment, so the picture that comes after it does not count either.
            _isWarm = true;
            _heapBefore = GC.GetTotalMemory(true);
            return;
        }

        for (var i = 0; i < _collections.Length; i++)
        {
            _collections[i] = GC.CollectionCount(i);
        }

        (_collectionsSeen, _pauses, _pausesSeen) = (_collections[0], GC.GetTotalPauseDuration(), GC.GetTotalPauseDuration());
        (_physicsSteps, _unseen) = (Physics.Steps, 0);
        _allocatedByAll = GC.GetTotalAllocatedBytes();
        _start = _last = _lap = Stopwatch.GetTimestamp();
        _sampler = new EachSecond(Sample);
        _allocated = GC.GetAllocatedBytesForCurrentThread();
    }

    /// <summary>Costs nothing as long as there was none.</summary>
    private void LookForCollections()
    {
        var count = GC.CollectionCount(0);
        if (count != _collectionsSeen)
        {
            var pauses = GC.GetTotalPauseDuration();
            _longestPause = pauses - _pausesSeen > _longestPause ? pauses - _pausesSeen : _longestPause;
            (_collectionsSeen, _pausesSeen) = (count, pauses);
        }
    }

    /// <summary>By another thread.</summary>
    private void Sample()
    {
        var sample = new PlaySample(
            new MemorySample(Seconds(Stopwatch.GetTimestamp() - _start), WindowWatch.PrivateBytes(), GC.GetTotalMemory(false), gpu.VideoMemory), Volatile.Read(ref _count),
            Window == 0 ? 0 : WindowWatch.Hidden(Window), Window != 0 && WindowWatch.IsMinimised(Window));
        lock (_samples)
        {
            _samples.Add(sample);
        }

        _wantsRefreshes = true;
    }

    private void Finish(long now)
    {
        var (allocated, allocatedByAll) = (GC.GetAllocatedBytesForCurrentThread() - _allocated, GC.GetTotalAllocatedBytes() - _allocatedByAll);
        int[] collections = [.. _collections.Select((before, i) => GC.CollectionCount(i) - before)];
        var pauses = GC.GetTotalPauseDuration() - _pauses;
        _sampler!.Dispose();
        var (rate, isMeasured) = DisplayRate(Window == 0 ? 0 : WindowWatch.RefreshRate(Window));
        Result = PlayResult.Of(
            CollectionsMarshal.AsSpan(_pictures), _gpu, Seconds(now - _start), warmUp, waitsForDisplay ? rate : 0, waitsForDisplay ? Limit : 0) with
        {
            WaitsForDisplay = waitsForDisplay,
            DisplayRate = rate,
            DisplayRateIsMeasured = isMeasured,
            PhysicsSteps = Physics.Steps - _physicsSteps,
            Collections = collections,
            PauseMilliseconds = pauses.TotalMilliseconds,
            LongestPauseMilliseconds = _longestPause.TotalMilliseconds,
            AllocatedPerPicture = allocated / Math.Max(_count, 1),
            AllocatedPerPictureByAllThreads = allocatedByAll / Math.Max(_count, 1),
            HeapBefore = _heapBefore,
            HeapAfter = GC.GetTotalMemory(true),
            PicturesNobodySaw = _unseen,
            PicturesWhileStopped = _standing,
            Samples = [.. _samples],
        };
    }

    /// <param name="setting">What Windows says, in whole numbers.</param>
    /// <returns>As the screen has counted, when it has done so and that can be.</returns>
    private (double Rate, bool IsMeasured) DisplayRate(double setting)
    {
        if (_refreshesAtFirst is { } first && _refreshesAtLast is { } last && last.At > first.At)
        {
            var rate = unchecked(last.Count - first.Count) / Seconds(last.At - first.At);
            if (setting == 0 ? rate is > 10 and < 1000 : Math.Abs(rate - setting) < setting * 0.03)
            {
                return (rate, true);
            }
        }

        return (setting, false);
    }
}
