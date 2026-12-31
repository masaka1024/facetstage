namespace FacetStage.Viewer;

/// <summary>The right edge of the timeline, which the user drags to make it wider, as in MMD. It only says how far: the window knows how much room there is.</summary>
internal sealed class WidthGrip : Control
{
    private const int MouseMoved = 0x200, LeftDown = 0x201, LeftUp = 0x202, LeftDoubleClick = 0x203, CaptureLost = 0x215;

    /// <summary>On the screen, as the edge itself moves along with the mouse.</summary>
    private int _from;

    public WidthGrip()
    {
        // It never has the focus, so all keys go on meaning the project.
        SetStyle(ControlStyles.Selectable, false);
        (TabStop, Cursor, BackColor) = (false, Cursors.SizeWE, SystemColors.ControlDark);
        this.Says(grip => grip.AccessibleName = Texts.WidthGripName);
    }

    /// <summary>The user takes hold of it.</summary>
    public event Action? Grabbed;

    /// <summary>So many pixels to the right of where it was grabbed.</summary>
    public event Action<int>? Dragged;

    /// <summary>The width from before is wanted back.</summary>
    public event Action? GivenUp;

    public bool IsDragging { get; private set; }

    /// <returns>Whether there was something to give up.</returns>
    public bool GiveUp()
    {
        if (!IsDragging)
        {
            return false;
        }

        End();
        GivenUp?.Invoke();
        return true;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case LeftDown or LeftDoubleClick:
                (_from, IsDragging) = (OnScreen(m.LParam), true);
                Capture = true;
                Grabbed?.Invoke();
                break;
            case MouseMoved when IsDragging:
                Dragged?.Invoke(OnScreen(m.LParam) - _from);
                break;
            case LeftUp:
                End();
                break;
            case CaptureLost when m.LParam != Handle:
                GiveUp();
                break;
        }

        base.WndProc(ref m);

        int OnScreen(nint place) => PointToScreen(new Point((short)(place & 0xFFFF), 0)).X;
    }

    private void End()
    {
        // First this: to let the mouse go tells the control that it has lost it.
        IsDragging = false;
        Capture = false;
    }
}
