using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>
/// A small button with text on MMD's panels. It draws itself: the buttons of Windows and .NET keep so much room around the text that they break it into lines or cut it in the places
/// that MMD has for them.
/// </summary>
internal sealed class PanelButton : Button
{
    private const int Beside = 6, Above = 3;

    private bool _isUnderMouse, _isDown, _isPressed;

    public PanelButton(string text)
    {
        (Text, Name, UseMnemonic) = (text, text, false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
    }

    /// <param name="commands">Has what the button does.</param>
    /// <param name="text">Null for the name of the command.</param>
    public PanelButton(CommandTable commands, Command command, Func<string>? text = null)
        : this(Speech.In(Language.Japanese, text ?? (() => Texts.NameOf(command))))
    {
        commands.Bind(this, command);
        this.Says(button => button.Text = text?.Invoke() ?? Texts.NameOf(command));
    }

    /// <summary>Whether what it stands for is on: then it looks held down.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool IsPressed
    {
        get => _isPressed;
        set
        {
            if (_isPressed != value)
            {
                _isPressed = value;
                Invalidate();
            }
        }
    }

    /// <summary>What its text needs.</summary>
    public Size WantedSize(float scale) => TextRenderer.MeasureText(Text, Font) + new Size((int)Math.Round(Beside * scale), (int)Math.Round(Above * 2 * scale));

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var place = ClientRectangle;
        var isPressed = Enabled && _isDown && _isUnderMouse;
        using var ground = new SolidBrush(!Enabled ? SystemColors.Control : isPressed ? SystemColors.ControlDark : _isPressed ? SystemColors.GradientActiveCaption : _isUnderMouse ? SystemColors.GradientInactiveCaption : SystemColors.ControlLightLight);
        pevent.Graphics.FillRectangle(ground, place);
        using var edge = new Pen(Focused && ShowFocusCues ? SystemColors.Highlight : SystemColors.ControlDark, Focused && ShowFocusCues ? 3 : 1);
        pevent.Graphics.DrawRectangle(edge, 0, 0, place.Width - 1, place.Height - 1);
        TextRenderer.DrawText(pevent.Graphics, Text, Font, place, Enabled ? SystemColors.ControlText : SystemColors.GrayText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override void OnMouseMove(MouseEventArgs mevent)
    {
        base.OnMouseMove(mevent);
        Look(ClientRectangle.Contains(mevent.Location), _isDown);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Look(false, false);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        base.OnMouseDown(mevent);
        Look(true, mevent.Button == MouseButtons.Left);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        base.OnMouseUp(mevent);
        Look(_isUnderMouse, false);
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
