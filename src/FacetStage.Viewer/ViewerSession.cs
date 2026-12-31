using System.Diagnostics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// Draws a scene into a window again and again, on a thread of its own, so that the window answers however long a picture
/// takes. While it runs nobody else may use the <see cref="Gpu"/>.
/// </summary>
internal sealed class ViewerSession : IDisposable
{
    /// <summary>Milliseconds between two looks whether a window that nobody can see is there again.</summary>
    private const int HiddenPause = 100;

    /// <summary>When the GPU is lost once more after so many times within <see cref="LossPeriod"/>, drawing ends: something loses it again and again.</summary>
    private const int MostLosses = 3;

    /// <summary>While Windows changes the driver there is no GPU for a few seconds.</summary>
    private const int ReopenTries = 20;
    private const int ReopenPause = 500;

    private static readonly TimeSpan LossPeriod = TimeSpan.FromMinutes(1);

    private Gpu _gpu;
    private readonly FrameState _scene;
    private readonly IntPtr _window;
    private readonly Thread _thread;
    private readonly Stopwatch _clock = new();

    /// <summary>Guards the size, the view and whether to stop, which the window sets.</summary>
    private readonly object _gate = new();
    private Size _size;
    private ViewPoint _view;
    private bool _isStopping;
    private bool _hasStarted;
    private bool _isReopened;

    /// <param name="window">Handle of what to draw to. It must exist until this is disposed.</param>
    public ViewerSession(Gpu gpu, FrameState scene, IntPtr window)
    {
        (_gpu, _scene, _window) = (gpu, scene, window);
        _view = ViewPoint.Of(scene.Camera);
        _thread = new Thread(Run) { Name = "描画", IsBackground = true };
    }

    /// <summary>All events come from the drawing thread. This one after each new warning, with all of them, and before the first picture.</summary>
    public event Action<string[]>? Warned;

    /// <summary>The drawing has ended by itself: with a <see cref="Failure"/>, or because the measurement is done.</summary>
    public event Action? Ended;

    /// <summary>Null to draw as often as the screen shows a picture.</summary>
    public FrameMeasure? Measure { get; init; }

    /// <summary>For tests: seconds since the first picture. Normally the real time.</summary>
    public Func<float>? Clock { get; init; }

    /// <summary>For tests: gets each picture as it is about to be shown.</summary>
    public Action<GpuTexture>? Showing { get; init; }

    public Exception? Failure { get; private set; }

    /// <summary>Another one after the first was lost; this object then releases it.</summary>
    internal Gpu Gpu => _gpu;

    /// <summary>For effects.</summary>
    public PictureMouse Mouse { get; } = new();

    /// <summary>Pictures shown so far.</summary>
    public long Shown => Interlocked.Read(ref _shown);

    private long _shown;

    /// <summary>For tests: nobody can see the window, and the last picture that was begun before is shown.</summary>
    internal bool IsResting => Volatile.Read(ref _isResting);

    private bool _isResting;

    /// <summary>Does nothing after <see cref="Dispose"/>.</summary>
    public void Start()
    {
        if (!_isStopping)
        {
            _hasStarted = true;
            _thread.Start();
        }
    }

    /// <summary>From where the next picture is seen.</summary>
    public ViewPoint View
    {
        get
        {
            lock (_gate)
            {
                return _view;
            }
        }

        set
        {
            lock (_gate)
            {
                _view = value;
            }
        }
    }

    /// <summary>The size of the next picture. Nothing is drawn while it is empty.</summary>
    public void Resize(Size size)
    {
        lock (_gate)
        {
            _size = size;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Waits for the picture that is being drawn, then releases everything.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _isStopping = true;
            Monitor.PulseAll(_gate);
        }

        if (_hasStarted)
        {
            _thread.Join();
        }

        if (_isReopened)
        {
            _gpu.Dispose();
        }
    }

    private void Run()
    {
        try
        {
            DrawAlsoAfterLoss();
        }
        catch (Exception error)
        {
            // The window tells the user, or passes on what nobody expects.
            Failure = error;
        }

        Ended?.Invoke();
    }

    /// <summary>
    /// When the GPU is lost, by a new driver or because Windows has reset it, everything that belongs to it is made anew and the scene goes on at the time where it
    /// would be. What effects have kept starts again as in a new window. A measurement ends instead: it would measure the pause.
    /// </summary>
    private void DrawAlsoAfterLoss()
    {
        var losses = new List<long>();
        while (true)
        {
            try
            {
                Draw();
                return;
            }
            catch (GpuException error) when (error.Problem == GpuProblem.DeviceLost && Measure is null && losses.Count(time => Stopwatch.GetElapsedTime(time) < LossPeriod) < MostLosses)
            {
                losses.Add(Stopwatch.GetTimestamp());
            }

            // Only here has Draw released all that it had.
            if (!Reopen())
            {
                return;
            }
        }
    }

    /// <returns>False when it is time to stop.</returns>
    private bool Reopen()
    {
        for (var i = 1; ; i++)
        {
            try
            {
                _gpu = _gpu.Reopen(mayBeAnother: i == ReopenTries);
                _isReopened = true;
                return true;
            }
            catch (GpuException) when (i < ReopenTries)
            {
                Pause(ReopenPause);
                lock (_gate)
                {
                    if (_isStopping)
                    {
                        return false;
                    }
                }
            }
        }
    }

    private void Draw()
    {
        if (WaitForSize(out _) is not { } size)
        {
            return;
        }

        using var renderer = new FrameRenderer(_gpu, watchesFiles: true) { KeepsLog = false };
        using var output = new WindowOutput(_gpu, _window, size.Width, size.Height);
        using var timer = Measure is null ? null : new GpuTimer(_gpu, Measure.AddGpuTime);
        var warnings = -1;
        var last = 0f;
        var elapsed = 0f;
        var isNew = true;
        while (true)
        {
            output.WaitForTurn();
            if (WaitForSize(out var wasHidden) is not { } wanted)
            {
                return;
            }

            if (wanted != new Size(output.Width, output.Height))
            {
                output.Resize(wanted.Width, wanted.Height);
                isNew = true;
            }

            var start = Stopwatch.GetTimestamp();
            var camera = View.ToCamera(output.Width, output.Height);
            var time = Clock?.Invoke() ?? (float)_clock.Elapsed.TotalSeconds;

            // For effects the time in which nothing was drawn counts as one ordinary frame. What MMD does here was not recorded.
            elapsed = isNew ? 0 : wasHidden ? elapsed : time - last;
            last = time;
            if (isNew)
            {
                // What effects keep from frame to frame has to settle first, as for a picture that is written to a file.
                isNew = false;
                for (var i = 1; i < FrameRenderer.FramesUntilStill; i++)
                {
                    renderer.Render(_scene.With(camera, output.Width, output.Height, time, 0));
                }
            }

            var state = _scene.With(camera, output.Width, output.Height, time, elapsed);
            state.Mouse = Mouse.Next(state.Clock?.Time ?? state.Time);
            renderer.Render(state, output, timer);
            var cpu = Stopwatch.GetElapsedTime(start);
            if (renderer.Warnings.Count != warnings)
            {
                warnings = renderer.Warnings.Count;
                Warned?.Invoke([.. new[] { Texts.SlowCard(_gpu)?.ToString() }.OfType<string>(), .. _scene.Warnings, .. renderer.Warnings]);
            }

            Showing?.Invoke(output.Next);
            var isSeen = output.Present(Measure is null);
            Interlocked.Increment(ref _shown);
            _clock.Start();
            if (Measure?.AddFrame(cpu) == false)
            {
                return;
            }

            if (!isSeen && Measure is null)
            {
                Pause(HiddenPause);
            }
        }
    }

    /// <summary>The size to draw in, as soon as there is one. Null when it is time to stop.</summary>
    /// <param name="wasHidden">There was none at first.</param>
    /// <exception cref="MeasureException">There is none during a measurement: nobody knows when it would go on, and the pause would be measured.</exception>
    private Size? WaitForSize(out bool wasHidden)
    {
        wasHidden = false;
        lock (_gate)
        {
            while (!_isStopping && (_size.Width < 1 || _size.Height < 1))
            {
                if (Measure is not null)
                {
                    throw new MeasureException("窓が最小化されて絵が見えなくなったため、測れませんでした。窓を開いたままにして、もう一度測ってください。");
                }

                wasHidden = true;
                Volatile.Write(ref _isResting, true);
                Monitor.Wait(_gate);
            }

            Volatile.Write(ref _isResting, false);

            return _isStopping ? null : _size;
        }
    }

    private void Pause(int milliseconds)
    {
        lock (_gate)
        {
            if (!_isStopping)
            {
                Monitor.Wait(_gate, milliseconds);
            }
        }
    }
}
