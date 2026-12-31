using System.Drawing.Drawing2D;

namespace FacetStage.Viewer;

/// <summary>A small picture beside the buttons that is not clicked but dragged: a lens, or arrows to all sides. From when it is pressed on the mouse belongs to it, wherever it goes. It never has the keys.</summary>
internal sealed class DragMark : Control
{
    private const int FirstOfMouse = 0x200, LastOfMouse = 0x20A, ShiftHeld = 4, CtrlHeld = 8;

    /// <summary>The marks are drawn on a square of so many units.</summary>
    private const float Units = 16;

    private readonly bool _isLens;
    private bool _isUnderMouse, _isDown;

    public DragMark(bool isLens)
    {
        _isLens = isLens;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        SetStyle(ControlStyles.Selectable, false);
        (TabStop, AccessibleRole, Cursor) = (false, AccessibleRole.Indicator, isLens ? Cursors.SizeNS : Cursors.SizeAll);
    }

    /// <summary>The left button was pressed here.</summary>
    public event Action<Point>? Pressed;

    /// <summary>Only while it is held.</summary>
    public event Action<Point>? Moved;

    public event Action? LetGo;

    /// <summary>The mouse was taken away, for example by another window; also after the button was let go.</summary>
    public event Action? Lost;

    /// <summary>As the last message of the mouse said it.</summary>
    public (bool Shift, bool Ctrl) Held { get; private set; }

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
        var (graphics, place) = (e.Graphics, ClientRectangle);
        using var ground = new SolidBrush(!Enabled ? SystemColors.Control : _isDown ? SystemColors.GradientActiveCaption : _isUnderMouse ? SystemColors.GradientInactiveCaption : SystemColors.ControlLightLight);
        graphics.FillRectangle(ground, place);
        using var edge = new Pen(SystemColors.ControlDark);
        graphics.DrawRectangle(edge, 0, 0, place.Width - 1, place.Height - 1);

        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var side = Math.Min(place.Width, place.Height);
        graphics.TranslateTransform((place.Width - side) / 2f, (place.Height - side) / 2f);
        graphics.ScaleTransform(side / Units, side / Units);
        var color = Enabled ? SystemColors.ControlText : SystemColors.GrayText;
        if (_isLens)
        {
            DrawLens(graphics, color);
        }
        else
        {
            DrawArrows(graphics, color);
        }

        graphics.Restore(state);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _isDown = false;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        Look(true, _isDown);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Look(false, _isDown);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Look(true, true);
            Pressed?.Invoke(e.Location);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDown)
        {
            Moved?.Invoke(e.Location);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            Look(_isUnderMouse, false);
            LetGo?.Invoke();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            Look(_isUnderMouse, false);
            Lost?.Invoke();
        }
    }

    private static void DrawLens(Graphics graphics, Color color)
    {
        using var ring = new Pen(color, 1.4f);
        using var handle = new Pen(color, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        graphics.DrawEllipse(ring, 3, 3, 7, 7);
        graphics.DrawLine(handle, 9.9f, 9.9f, 12.4f, 12.4f);
    }

    private static void DrawArrows(Graphics graphics, Color color)
    {
        using var line = new Pen(color, 1.4f);
        using var brush = new SolidBrush(color);
        graphics.DrawLine(line, 8, 4, 8, 12);
        graphics.DrawLine(line, 4, 8, 12, 8);
        PointF[] head = [new(8, 2), new(10.2f, 5), new(5.8f, 5)];
        for (var i = 0; i < 4; i++)
        {
            graphics.FillPolygon(brush, head);

            // To the next side, around the middle.
            head = [.. head.Select(p => new PointF(16 - p.Y, p.X))];
        }
    }

    private void Look(bool isUnderMouse, bool isDown)
    {
        if ((isUnderMouse, isDown) != (_isUnderMouse, _isDown))
        {
            (_isUnderMouse, _isDown) = (isUnderMouse, isDown);
            Invalidate();
        }
    }
}
