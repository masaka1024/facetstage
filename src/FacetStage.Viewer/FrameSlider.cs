using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>
/// The slider for the frame. A click on its line goes there at once, and the thumb can be dragged on from there. While the user holds it, by mouse or by a key, the film does not
/// move it.
/// </summary>
internal sealed partial class FrameSlider : TrackBar
{
    private const int KeyPressed = 0x100, KeyLetGo = 0x101, MouseMoved = 0x200, LeftDown = 0x201, LeftUp = 0x202, KillFocus = 0x8, CaptureChanged = 0x215;
    private const int GetThumb = 0x419, GetChannel = 0x41A;

    private bool _isShowing;

    /// <summary>What it showed when the mouse took hold of it, and where the thumb was then. Null while the mouse does not hold it.</summary>
    private (int Value, int Left)? _from;

    public FrameSlider()
    {
        (AutoSize, TickStyle) = (false, TickStyle.None);

        // Five seconds of the film.
        (SmallChange, LargeChange) = (1, 150);
    }

    /// <summary>The user takes hold of it, moves it to a frame, and lets go. Each move lies between the two others.</summary>
    public event Action? Grabbed;

    public event Action<int>? Moved;

    public event Action? LetGo;

    public bool IsHeld { get; private set; }

    /// <summary>With this height the thumb is in the middle: Windows puts it at the top.</summary>
    public int WantedHeight
    {
        get
        {
            var thumb = Thumb;
            return thumb.Top + thumb.Bottom;
        }
    }

    private Place Thumb
    {
        get
        {
            SendMessageW(Handle, GetThumb, 0, out var thumb);
            return thumb;
        }
    }

    /// <summary>What the film shows. Does nothing while the user holds it.</summary>
    public void Show(int frame, int last)
    {
        if (IsHeld)
        {
            return;
        }

        _isShowing = true;
        (Maximum, Value) = (Math.Max(last, 1), Math.Clamp(frame, 0, Math.Max(last, 1)));
        _isShowing = false;
    }

    protected override void OnValueChanged(EventArgs e)
    {
        base.OnValueChanged(e);
        if (_isShowing)
        {
            return;
        }

        // The wheel moves it without holding it.
        var wasHeld = IsHeld;
        Hold();
        Moved?.Invoke(Value);
        if (!wasHeld)
        {
            Release();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (WheelTurn.PassesBy(this, m))
        {
            return;
        }

        switch (m.Msg)
        {
            case LeftDown:
                Hold();
                _from = (Value, Thumb.Left);
                if (!GoTo((short)(m.LParam & 0xFFFF)))
                {
                    // Windows would now go a page on.
                    Focus();
                    Release();
                    return;
                }

                break;
            case KeyPressed when (Keys)m.WParam is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End:
                Hold();
                break;
        }

        base.WndProc(ref m);
        if (m.Msg is LeftDown or MouseMoved or LeftUp && _from is var (value, left) && IsHeld && Value != value && Thumb.Left == left)
        {
            // Back at the same pixel it is what it was, also where a pixel is more than one step.
            Value = value;
        }

        if (m.Msg is LeftUp or KeyLetGo or KillFocus || (m.Msg == CaptureChanged && m.LParam != Handle))
        {
            Release();
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Release();
    }

    private void Hold()
    {
        if (!IsHeld)
        {
            IsHeld = true;
            Grabbed?.Invoke();
        }
    }

    private void Release()
    {
        _from = null;
        if (IsHeld)
        {
            IsHeld = false;
            LetGo?.Invoke();
        }
    }

    /// <summary>Puts the thumb under the mouse, so that what Windows does next is to drag it.</summary>
    /// <returns>False when it is not there: in a very short film the frames lie far from each other.</returns>
    private bool GoTo(int x)
    {
        var thumb = Thumb;
        SendMessageW(Handle, GetChannel, 0, out var channel);
        var way = channel.Right - channel.Left - (thumb.Right - thumb.Left);
        if ((x < thumb.Left || x >= thumb.Right) && way > 0)
        {
            var part = (x - channel.Left - ((thumb.Right - thumb.Left) / 2.0)) / way;
            Value = (int)Math.Round(Math.Clamp(part, 0, 1) * Maximum);
            thumb = Thumb;
        }

        return x >= thumb.Left && x < thumb.Right;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SendMessageW(nint window, int message, nint w, out Place place);
}
