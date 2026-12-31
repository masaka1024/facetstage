using System.Diagnostics;

namespace FacetStage.Edit;

/// <summary>
/// The time of Windows with timers that ring in one thread of their own, one after the other. Those of .NET need a free thread of its pool. When all of them are at work, as while the
/// shaders of a project are compiled, they can come more than half a minute late. The thread begins with the first timer and ends with <see cref="Dispose"/>.
/// </summary>
internal class OwnTimers : TimeProvider, IDisposable
{
    /// <summary>For all fields, and to wake the thread. Not held while a timer rings.</summary>
    private readonly object _gate = new();

    private readonly List<Timer> _timers = [];
    private Thread? _thread;
    private bool _isEnded;

    /// <param name="period">Only infinite: a timer rings once, until it is set again.</param>
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, () => callback(state));
        timer.Change(dueTime, period);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isEnded, this);
            _timers.Add(timer);
            if (_thread is null)
            {
                _thread = new Thread(Run) { Name = "Auto-save", IsBackground = true };
                _thread.Start();
            }
        }

        return timer;
    }

    /// <summary>Waits for one that is ringing.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _isEnded = true;
            Monitor.Pulse(_gate);
        }

        if (_thread != Thread.CurrentThread)
        {
            _thread?.Join();
        }
    }

    private void Run()
    {
        while (true)
        {
            Action ring;
            lock (_gate)
            {
                Timer? next;
                TimeSpan left;

                // One look at the clock for both: whether it is time, and how long to wait if not.
                while ((left = TimeTo((next = _timers.Where(t => t.Due is not null).MinBy(t => t.Due))?.Due, GetTimestamp())) != TimeSpan.Zero)
                {
                    if (_isEnded)
                    {
                        return;
                    }

                    Monitor.Wait(_gate, left);
                }

                if (_isEnded)
                {
                    return;
                }

                next!.Due = null;
                ring = next.Ring;
            }

            ring();
        }
    }

    /// <summary>How long to wait: rather a little too long than again and again.</summary>
    /// <returns>Zero when it is time or past it, never less; infinite only without a time.</returns>
    internal static TimeSpan TimeTo(long? due, long now) =>
        due is not { } time ? Timeout.InfiniteTimeSpan : TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(Stopwatch.GetElapsedTime(now, time).TotalMilliseconds), 0, int.MaxValue));

    private sealed class Timer(OwnTimers owner, Action ring) : ITimer
    {
        public Action Ring { get; } = ring;

        /// <summary>By <see cref="TimeProvider.GetTimestamp"/>, which does not jump with the clock; null when it is not to ring.</summary>
        public long? Due { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual(period, Timeout.InfiniteTimeSpan);
            lock (owner._gate)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner.GetTimestamp() + (long)(dueTime.TotalSeconds * owner.TimestampFrequency);
                Monitor.Pulse(owner._gate);
            }

            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}
