namespace FacetStage.Viewer;

/// <summary>The part of the window that Direct3D draws to. Says what the mouse does there, also as movements of the camera.</summary>
internal sealed class PictureArea : Control
{
    private const int FirstOfMouse = 0x200, LastOfMouse = 0x20A, ShiftHeld = 4, CtrlHeld = 8;

    private MouseButtons _dragged;
    private Point _last;
    private bool _hasPicture;

    public PictureArea()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
        TabStop = true;
    }

    /// <summary>The mouse was moved by so many pixels with this button down.</summary>
    public event Action<MouseButtons, int, int>? Dragged;

    /// <summary>The wheel was turned, forwards if positive; <see cref="SystemInformation.MouseWheelScrollDelta"/> is a notch, and fine wheels say less.</summary>
    public event Action<int>? Turned;

    /// <summary>A button was pressed here. From then on the mouse belongs to the picture, wherever it goes.</summary>
    public event Action<MouseButtons, Point>? Pressed;

    /// <summary>The mouse was moved, with a button down or without.</summary>
    public event Action<Point>? Moved;

    public event Action<MouseButtons, Point>? LetGo;

    /// <summary>Windows wants the picture painted, which Direct3D has to do: a part of it was covered, for example.</summary>
    public event Action? Exposed;

    /// <summary>The mouse belongs to the picture no more, also after a button was let go.</summary>
    public event Action? Lost;

    /// <summary>The mouse went away with no button down.</summary>
    public event Action? WentAway;

    /// <summary>As the last message of the mouse said it.</summary>
    public (bool Shift, bool Ctrl) Held { get; private set; }

    /// <summary>Direct3D takes over; Windows must not paint here any more.</summary>
    public void HandOver() => _hasPicture = true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is >= FirstOfMouse and <= LastOfMouse)
        {
            Held = ((m.WParam & ShiftHeld) != 0, (m.WParam & CtrlHeld) != 0);
        }

        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_hasPicture)
        {
            e.Graphics.Clear(SystemColors.AppWorkspace);
        }
        else
        {
            Exposed?.Invoke();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button is MouseButtons.Right or MouseButtons.Middle)
        {
            (_dragged, _last) = (e.Button, e.Location);
        }

        Pressed?.Invoke(e.Button, e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragged != MouseButtons.None && e.Location != _last)
        {
            Dragged?.Invoke(_dragged, e.X - _last.X, e.Y - _last.Y);
            _last = e.Location;
        }

        Moved?.Invoke(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        WentAway?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == _dragged)
        {
            _dragged = MouseButtons.None;
        }

        LetGo?.Invoke(e.Button, e.Location);
    }

    /// <summary>Another window came to the front, for example.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            _dragged = MouseButtons.None;
            Lost?.Invoke();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Turned?.Invoke(e.Delta);
    }
}
