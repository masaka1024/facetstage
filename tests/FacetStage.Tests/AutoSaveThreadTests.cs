using System.Diagnostics;
using FacetStage.Edit;

namespace FacetStage.Tests;

/// <summary>While these run no other test does: they take away all threads of the pool, and count those of the program.</summary>
[Collection(nameof(AutoSaveThreadTests))]
[CollectionDefinition(nameof(AutoSaveThreadTests), DisableParallelization = true)]
public sealed class AutoSaveThreadTests
{
    private const string Project = @"D:\作品\a.pmm";
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(20), Patience = TimeSpan.FromSeconds(10);

    private static string[] Copies(TempFolder folder) => [.. Directory.GetFiles(folder.Path, "*.pmm", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The program compiles shaders or loads a large project just when a copy is due: each thread of the pool is at work, and there comes no other. The copy is written all the same,
    /// and goes again.
    /// </summary>
    [Fact]
    public void AutoSave_NoThreadOfThePoolIsFree_IsWritten()
    {
        using var folder = new TempFolder();
        using var pool = new BusyPool();
        using (var auto = new AutoSave(folder.Path, Every, TimeProvider.System))
        {
            auto.Offer(Project, EditProjects.Small(), null);
            Assert.True(SpinWait.SpinUntil(() => Copies(folder) is ["1-1.pmm"], Patience), $"{string.Join(", ", Copies(folder))}; {auto.Problem}");
            auto.Forget(Project);
            Assert.True(SpinWait.SpinUntil(() => Copies(folder) is [], Patience), $"{string.Join(", ", Copies(folder))}; {auto.Problem}");
        }

        Assert.True(pool.IsBusy);
    }

    /// <summary>Timers ring in the order of their times, in one thread that is none of the pool, and each only as often as it is set. After Dispose there is no thread and no ringing.</summary>
    [Fact]
    public void OwnTimers_RingInTheirThread_UntilDisposed()
    {
        var rung = new List<(string Name, Thread Thread)>();
        using var three = new CountdownEvent(3);
        var timers = new OwnTimers();
        ITimer Timer(string name, double milliseconds) => timers.CreateTimer(
            _ =>
            {
                lock (rung)
                {
                    rung.Add((name, Thread.CurrentThread));
                }

                three.Signal();
            },
            null, milliseconds < 0 ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(milliseconds), Timeout.InfiniteTimeSpan);
        var late = Timer("late", 100_000);
        Timer("never", -1);
        Timer("stopped", 100_000).Dispose();
        Timer("first", 0);
        Timer("second", 150);
        late.Change(TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan);
        Assert.True(three.Wait(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(["first", "second", "late"], rung.Select(r => r.Name));
        var thread = Assert.Single(rung.Select(r => r.Thread).Distinct());
        Assert.False(thread.IsThreadPoolThread);
        Assert.True(thread.IsAlive);

        // One that rings just now is waited for.
        using var isRinging = new ManualResetEventSlim();
        var isOver = false;
        timers.CreateTimer(
            _ =>
            {
                isRinging.Set();
                Thread.Sleep(100);
                isOver = true;
            },
            null, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        Assert.True(isRinging.Wait(Patience, TestContext.Current.CancellationToken));
        late.Change(TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan);
        timers.Dispose();
        Assert.True(isOver);
        Assert.False(thread.IsAlive);
        Assert.Equal(3, rung.Count);
        late.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        timers.Dispose();
    }

    /// <summary>The thread can be put aside at any moment, so that the time is over when it looks. -1 ms would be for ever, and less than that an error.</summary>
    [Theory]
    [InlineData(-10_000_000, 0)]
    [InlineData(-2, 0)]
    [InlineData(-1.5, 0)]
    [InlineData(-1, 0)]
    [InlineData(-0.5, 0)]
    [InlineData(0, 0)]
    [InlineData(0.5, 1)]
    [InlineData(20, 20)]
    [InlineData(1e12, int.MaxValue)]
    public void OwnTimers_WaitIsNeverNegative(double left, double wait)
    {
        var now = Stopwatch.GetTimestamp();
        Assert.Equal(TimeSpan.FromMilliseconds(wait), OwnTimers.TimeTo(now + (long)(left / 1000 * Stopwatch.Frequency), now));
        Assert.Equal(Timeout.InfiniteTimeSpan, OwnTimers.TimeTo(null, now));
    }

    /// <summary>The time comes just between two looks at the clock.</summary>
    [Fact]
    public void OwnTimers_TimePassesWhileItLooks_Rings()
    {
        using var hasRung = new ManualResetEventSlim();
        using var timers = new SlowTimers();
        timers.CreateTimer(_ => hasRung.Set(), null, TimeSpan.FromMilliseconds(5), Timeout.InfiniteTimeSpan);
        Assert.True(hasRung.Wait(Patience, TestContext.Current.CancellationToken));
    }

    /// <summary>Whenever it looks at the clock 3 ms are gone, and never otherwise.</summary>
    private sealed class SlowTimers : OwnTimers
    {
        private long _looks;

        public override long GetTimestamp() => Interlocked.Increment(ref _looks) * 3 * TimestampFrequency / 1000;
    }

    /// <summary>Holds all threads of the pool, and lets it have no more of them, until it is disposed.</summary>
    private sealed class BusyPool : IDisposable
    {
        private readonly ManualResetEventSlim _end = new();
        private readonly (int Workers, int Others) _most;
        private readonly Timer _probe;
        private int _held;
        private bool _hasRung;

        public BusyPool()
        {
            ThreadPool.GetMaxThreads(out _most.Workers, out _most.Others);
            ThreadPool.GetMinThreads(out var least, out _);
            var count = Math.Max(least, Environment.ProcessorCount);
            Assert.True(ThreadPool.SetMaxThreads(count, _most.Others));
            _probe = new Timer(_ => Volatile.Write(ref _hasRung, true));
            for (var i = 0; i < count; i++)
            {
                Interlocked.Increment(ref _held);
                ThreadPool.UnsafeQueueUserWorkItem(_ =>
                {
                    _end.Wait();
                    Interlocked.Decrement(ref _held);
                }, null);
            }

            // The threads begin one after the other. As long as one is free, a timer rings at once.
            do
            {
                _hasRung = false;
                _probe.Change(0, Timeout.Infinite);
            }
            while (SpinWait.SpinUntil(() => Volatile.Read(ref _hasRung), TimeSpan.FromSeconds(0.5)));
        }

        /// <summary>No timer of .NET has rung since the beginning.</summary>
        public bool IsBusy => !Volatile.Read(ref _hasRung);

        public void Dispose()
        {
            _end.Set();
            ThreadPool.SetMaxThreads(_most.Workers, _most.Others);
            _probe.Dispose();
            if (SpinWait.SpinUntil(() => Volatile.Read(ref _held) == 0, Patience))
            {
                _end.Dispose();
            }
        }
    }
}
