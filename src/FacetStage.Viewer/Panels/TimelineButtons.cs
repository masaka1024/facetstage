namespace FacetStage.Viewer;

/// <summary>
/// What stands below the rows of the timeline. All of it is in a panel of its own, so that Windows has
/// only one thing to move when the height of the window or of a notice changes: to move each of them takes several milliseconds.
/// </summary>
internal sealed class TimelineButtons : Panel
{
    private const int Gap = 4, NumberWidth = 62;

    private readonly Label _between = new Label { TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false }.Says(label => label.Text = Texts.RangeMark);
    private readonly PanelButton[] _keyButtons;
    private readonly PanelButton _selectButton, _scaleButton;
    private float _scale = 1;

    public TimelineButtons(CommandTable commands)
    {
        // Its parts are not all there yet.
        SuspendLayout();
        BackColor = SystemColors.Control;
        ShowCurrent = new PanelButton(commands, Command.ShowCurrentFrame);
        Delete = new PanelButton(commands, Command.Delete);
        _keyButtons =
        [
            new PanelButton(commands, Command.Copy), new PanelButton(commands, Command.Paste), new PanelButton(commands, Command.PasteMirrored), new PanelButton(commands, Command.SelectColumns),
            Delete,
        ];
        (_selectButton, _scaleButton) = (new PanelButton(commands, Command.SelectRange), new PanelButton(commands, Command.ScaleRange));
        Controls.AddRange([ShowCurrent, Frames, .. _keyButtons, Target, FromBox, _between, ToBox, _selectButton, _scaleButton]);
        ResumeLayout(performLayout: false);
    }

    public PanelButton ShowCurrent { get; }

    public PanelButton Delete { get; }

    /// <summary>Scrolls through the frames.</summary>
    public HScrollBar Frames { get; } = new HScrollBar { TabStop = false }.Says(bar => bar.AccessibleName = Texts.FrameScrollName);

    /// <summary>For the range: which keys are meant, and from where to where.</summary>
    public PanelCombo Target { get; } = new(() => Texts.RangeTargetName);

    public NumberBox FromBox { get; } = new NumberBox { Enabled = false }.Says(box => box.AccessibleName = Texts.RangeFirstName);

    public NumberBox ToBox { get; } = new NumberBox { Enabled = false }.Says(box => box.AccessibleName = Texts.RangeLastName);

    /// <summary>The height that it needs.</summary>
    public int Tall { get; private set; }

    private int BoxHeight => Math.Max(Target.PreferredHeight, FromBox.PreferredSize.Height);

    public void Rescale(float scale)
    {
        _scale = scale;
        Tall = (3 * Delete.WantedSize(_scale).Height) + BoxHeight + (5 * Scaled(Gap));
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var (gap, y, button) = (Scaled(Gap), Scaled(Gap), Delete.WantedSize(_scale).Height);
        var first = ShowCurrent.WantedSize(_scale).Width;
        ShowCurrent.Bounds = new Rectangle(gap, y, first, button);
        Frames.Bounds = new Rectangle(ShowCurrent.Right + gap, y, Math.Max(ClientSize.Width - first - (3 * gap), 0), button);
        y += button + gap;

        // Below a wide timeline they stay where the user knows them. They get what they need, and what is left lies between them.
        var width = Math.Min(ClientSize.Width, Scaled(SideColumn.Wide));
        var wanted = Array.ConvertAll(_keyButtons, b => b.WantedSize(_scale).Width);
        var (x, free) = (gap, width - (2 * gap) - wanted.Sum());
        foreach (var (i, key) in _keyButtons.Index())
        {
            key.Bounds = new Rectangle(x + (free * i / (_keyButtons.Length - 1)), y, wanted[i], button);
            x += wanted[i];
        }

        y += button + gap;
        var (box, height, mark) = (Scaled(NumberWidth), BoxHeight, TextRenderer.MeasureText(_between.Text, Font).Width);
        ToBox.Bounds = new Rectangle(width - gap - box, y, box, height);
        _between.Bounds = new Rectangle(ToBox.Left - mark, y, mark, height);
        FromBox.Bounds = new Rectangle(_between.Left - box, y, box, height);
        Target.Bounds = new Rectangle(gap, y, Math.Max(FromBox.Left - (2 * gap), 0), height);
        y += height + gap;
        var (select, scale) = (_selectButton.WantedSize(_scale).Width, _scaleButton.WantedSize(_scale).Width);
        _scaleButton.Bounds = new Rectangle(width - gap - scale, y, scale, button);
        _selectButton.Bounds = new Rectangle(_scaleButton.Left - gap - select, y, select, button);
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
