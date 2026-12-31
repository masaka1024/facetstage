using System.Collections.Immutable;
using System.Drawing.Drawing2D;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// The picture of a curve: time goes to the right, the movement up, both from 0 to 127. When there is one curve its two points can be dragged; a point that is pulled out stays at the edge. When
/// there are several there are only lines, as in MMD.
/// </summary>
internal sealed class CurveView : Control
{
    private const int Largest = 127, Around = 6, Radius = 4, Reach = 11;

    private ImmutableArray<KeyCurve> _curves = [];
    private float _scale = 1;

    /// <summary>Which point the mouse holds, how far beside its middle, and the curve as it was.</summary>
    private (int Point, Size Beside, KeyCurve Start)? _held;

    public CurveView()
    {
        this.SaysName(() => Texts.CurveName);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    /// <summary>The user takes hold of a point, drags it, and lets go. Each drag gives the whole curve.</summary>
    public event Action? Grabbed;

    public event Action<KeyCurve>? Dragged;

    public event Action? LetGo;

    public ImmutableArray<KeyCurve> Curves => _curves;

    /// <summary>Where the values lie.</summary>
    private Rectangle Field
    {
        get
        {
            var around = (int)Math.Round(Around * _scale);
            var size = Math.Max(Math.Min(Width, Height) - (2 * around) - 1, 1);
            return new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
        }
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        Invalidate();
    }

    public void Show(ImmutableArray<KeyCurve> curves)
    {
        if (!curves.AsSpan().SequenceEqual(_curves.AsSpan()))
        {
            _curves = curves;
            Invalidate();
        }
    }

    /// <summary>The middle of a point.</summary>
    /// <param name="point">0 for that at the beginning, 1 for that at the end.</param>
    public Point PlaceOf(KeyCurve curve, int point) => point == 0 ? At(curve.X1, curve.Y1) : At(curve.X2, curve.Y2);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled || _held is not null || _curves is not [var curve])
        {
            return;
        }

        var (first, second) = (Far(0), Far(1));

        // When both lie on each other, the one that has somewhere to go.
        var point = first == second ? (curve.X1 + curve.Y1 > Largest ? 0 : 1) : first < second ? 0 : 1;
        if (Math.Min(first, second) <= Reach * _scale)
        {
            _held = (point, new Size(PlaceOf(curve, point)) - new Size(e.Location), curve);
            Capture = true;
            Grabbed?.Invoke();
            Invalidate();
        }

        float Far(int point)
        {
            var place = PlaceOf(curve, point);
            return MathF.Sqrt(((place.X - e.X) * (place.X - e.X)) + ((place.Y - e.Y) * (place.Y - e.Y)));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_held is not var (point, beside, start))
        {
            return;
        }

        var (field, place, old) = (Field, e.Location + beside, PlaceOf(start, point));

        // Back at the same pixel it is what it was, also where a pixel is more than one step.
        var (x, y) = (place.X == old.X ? null : (byte?)Value(place.X - field.Left), place.Y == old.Y ? null : (byte?)Value(field.Bottom - place.Y));
        Dragged?.Invoke(point == 0 ? start with { X1 = x ?? start.X1, Y1 = y ?? start.Y1 } : start with { X2 = x ?? start.X2, Y2 = y ?? start.Y2 });

        byte Value(int pixels) => (byte)Math.Clamp((int)Math.Round((double)pixels * Largest / field.Width), 0, Largest);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            End();
        }
    }

    /// <summary>Another window came to the front, for example.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture)
        {
            End();
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        End();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var (graphics, field) = (e.Graphics, Field);
        graphics.Clear(Enabled ? SystemColors.Window : SystemColors.Control);
        using (var grid = new Pen(SystemColors.ControlLight))
        using (var edge = new Pen(SystemColors.ControlDark))
        {
            for (var i = 1; i < 4; i++)
            {
                var (x, y) = (field.Left + (field.Width * i / 4), field.Top + (field.Height * i / 4));
                graphics.DrawLine(grid, x, field.Top, x, field.Bottom);
                graphics.DrawLine(grid, field.Left, y, field.Right, y);
            }

            graphics.DrawLine(grid, field.Left, field.Bottom, field.Right, field.Top);
            graphics.DrawRectangle(edge, field);
        }

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(Enabled ? Color.FromArgb(200, 50, 40) : SystemColors.GrayText, (_curves.Length > 1 ? 1 : 1.6f) * _scale);
        foreach (var curve in _curves)
        {
            graphics.DrawBezier(line, At(0, 0), PlaceOf(curve, 0), PlaceOf(curve, 1), At(Largest, Largest));
        }

        if (_curves is not [var one] || !Enabled)
        {
            return;
        }

        using var arm = new Pen(Color.FromArgb(90, 120, 200), _scale);
        graphics.DrawLine(arm, At(0, 0), PlaceOf(one, 0));
        graphics.DrawLine(arm, At(Largest, Largest), PlaceOf(one, 1));
        for (var i = 0; i < 2; i++)
        {
            using var fill = new SolidBrush(_held?.Point == i ? Color.FromArgb(250, 170, 40) : Color.FromArgb(50, 90, 210));
            var (place, radius) = (PlaceOf(one, i), Radius * _scale);
            graphics.FillEllipse(fill, place.X - radius, place.Y - radius, 2 * radius, 2 * radius);
        }
    }

    private Point At(byte x, byte y)
    {
        var field = Field;
        return new Point(field.Left + (int)Math.Round((double)x * field.Width / Largest), field.Bottom - (int)Math.Round((double)y * field.Height / Largest));
    }

    private void End()
    {
        if (_held is not null)
        {
            _held = null;
            Capture = false;
            LetGo?.Invoke();
            Invalidate();
        }
    }
}
