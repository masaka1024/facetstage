using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>Shows the pictures of a <see cref="PlayerSession"/> in a window.</summary>
/// <param name="window">Handle of what to draw to, asked for with each picture; 0 while there is none. When it is another one, what shows the pictures is made anew, here on the drawing thread.</param>
/// <param name="size">The size of it, asked for by the drawing thread; empty when nobody can see it.</param>
/// <param name="showing">For tests: gets each picture as it is about to be shown.</param>
/// <param name="measure">Null, as usual, to measure nothing.</param>
internal sealed class PlayerScreen(Gpu gpu, Func<nint> window, Func<Size> size, Action<Gpu, GpuTexture>? showing = null, PlayMeasure? measure = null) : IPlayerScreen
{
    /// <summary>Milliseconds between two looks whether a window that nobody can see is there again.</summary>
    private const int HiddenPause = 100;

    private readonly GpuTimer? _timer = measure is null ? null : new GpuTimer(gpu, measure.AddGpuTime);
    private WindowOutput? _output;

    /// <summary>What <see cref="_output"/> belongs to.</summary>
    private nint _window;
    private bool _isCovered;

    public bool NeedsPicture { get; private set; }

    public Size? WaitForTurn()
    {
        if (_isCovered || Seen() is null)
        {
            Thread.Sleep(HiddenPause);
            _isCovered = false;
            return Seen();
        }

        _output?.WaitForTurn();
        return Seen();

        Size? Seen() => size() is { Width: > 0, Height: > 0 } seen ? seen : null;
    }

    public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
    {
        var now = window();
        if (_window != now)
        {
            Release();
        }

        if (now == 0)
        {
            NeedsPicture = true;
            return;
        }

        _window = now;
        try
        {
            ShowIn(now, renderer, state, overlay);
        }
        catch (GpuException error) when (error.Problem != GpuProblem.DeviceLost && window() != now)
        {
            // It has gone just now. That is no fault of the project, and there is another one with the next picture.
            Release();
            NeedsPicture = true;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Release();
    }

    private void Release()
    {
        _output?.Dispose();
        (_output, _window) = (null, 0);
    }

    private void ShowIn(nint now, FrameRenderer renderer, FrameState state, OverlayState? overlay)
    {
        if (_output is null)
        {
            _output = new WindowOutput(gpu, now, state.Width, state.Height);
        }
        else if ((_output.Width, _output.Height) != (state.Width, state.Height))
        {
            _output.Resize(state.Width, state.Height);
        }

        renderer.Render(state, _output, _timer, overlay);
        measure?.Lap(PlayPart.Drawing);
        showing?.Invoke(gpu, _output.Next);
        var isSeen = _output.Present(vsync: measure?.WaitsForDisplay ?? true);
        measure?.Lap(PlayPart.Display);
        measure?.Presented(_output, isSeen);
        NeedsPicture = !isSeen;

        // Whoever wants as many pictures as the PC can make gets them, too, when nobody looks.
        _isCovered = !isSeen && measure?.WaitsForDisplay != false;
    }
}
