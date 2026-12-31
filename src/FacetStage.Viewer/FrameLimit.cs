using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FacetStage.Viewer;

/// <summary>
/// Lets pictures through at most so many times a second, evenly. That is how the limit of MMD's menu (30, 60 or none) is understood here; the film itself does not become slower.
/// For one thread.
/// </summary>
internal sealed partial class FrameLimit : IDisposable
{
    /// <summary>Of the time between two pictures. A picture may come so much earlier: a screen that shows exactly as many must not lose one for a tiny difference.</summary>
    private const double Slack = 0.25;

    private readonly Timer _timer = new();

    /// <summary>When the next picture is due, by <see cref="Stopwatch"/>.</summary>
    private double _due;

    /// <param name="perSecond">Anything that is no usual number of pictures means no limit.</param>
    public void Wait(float perSecond)
    {
        if (!(perSecond >= 1))
        {
            return;
        }

        var step = Stopwatch.Frequency / (double)perSecond;
        double now = Stopwatch.GetTimestamp();
        if (now - _due > step)
        {
            // What was missed is not made up for.
            _due = now;
        }
        else if (_due - now > step * Slack)
        {
            _timer.Wait(TimeSpan.FromSeconds((_due - now) / Stopwatch.Frequency));
        }

        _due += step;
    }

    public void Dispose() => _timer.Dispose();

    /// <summary>Thread.Sleep only knows steps of 15 milliseconds, as long as a picture lasts.</summary>
    private sealed class Timer : WaitHandle
    {
        public Timer()
        {
            const uint highResolution = 2, allAccess = 0x1F0003;
            SafeWaitHandle = new SafeWaitHandle(CreateWaitableTimerExW(0, 0, highResolution, allAccess), true);
        }

        public void Wait(TimeSpan time)
        {
            // Negative: from now on. Windows before 10 version 1803 does not have it.
            var ticks = -time.Ticks;
            if (SafeWaitHandle.IsInvalid || !SetWaitableTimer(SafeWaitHandle, in ticks, 0, 0, 0, false))
            {
                Thread.Sleep(time);
                return;
            }

            WaitOne();
        }
    }

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint completion, nint argument, [MarshalAs(UnmanagedType.Bool)] bool wakes);
}
