namespace FacetStage.Viewer;

/// <summary>The left side of the window, from above: undo and redo, the frame with the ways to other ones, and the timeline.</summary>
internal sealed class SideColumn : Panel
{
    /// <summary>What its buttons need, of a screen without scaling. The user can make it wider, for more frames.</summary>
    public const int Wide = 264;

    private const int Gap = 4;

    private readonly Label _undoTitle = NewTitle(Color.FromArgb(122, 52, 52)).Says(title => title.Text = Texts.UndoPanel), _frameTitle = NewTitle(Color.FromArgb(72, 72, 78)).Says(title => title.Text = Texts.FramePanel);
    private readonly ToolTip _tips = new() { AutoPopDelay = 6000 };
    private readonly PanelButton[] _before, _behind;
    private float _scale = 1;

    public SideColumn(CommandTable commands)
    {
        // Its parts are not all there yet.
        SuspendLayout();
        (AutoScroll, BackColor) = (true, SystemColors.Control);
        UndoButton = new PanelButton(commands, Command.Undo);
        RedoButton = new PanelButton(commands, Command.Redo);
        FirstButton = Step(Command.FirstFrame, () => Texts.FirstFrameTip);
        LastButton = Step(Command.LastFrame, () => Texts.LastFrameTip);
        _before = [FirstButton, Step(Command.KeyBefore, () => Texts.KeyBeforeTip), Step(Command.PreviousFrame, () => Texts.PreviousFrameTip)];
        _behind = [Step(Command.NextFrame, () => Texts.NextFrameTip), Step(Command.NextKey, () => Texts.NextKeyTip), LastButton];
        FrameBox.Says(box =>
        {
            box.AccessibleName = Texts.FrameName;
            _tips.SetToolTip(box, Texts.FrameTip);
        });
        Timeline = new TimelineBox(commands);
        Controls.AddRange([_undoTitle, UndoButton, RedoButton, _frameTitle, .. _before, FrameBox, .. _behind, Timeline]);
        ResumeLayout(performLayout: false);

        PanelButton Step(Command command, Func<string> tip)
        {
            return new PanelButton(commands, command).Says(button =>
            {
                (button.AccessibleName, button.AccessibleDescription) = (tip(), tip());
                _tips.SetToolTip(button, tip());
            });
        }
    }

    public PanelButton UndoButton { get; }

    public PanelButton RedoButton { get; }

    public PanelButton FirstButton { get; }

    public PanelButton LastButton { get; }

    public NumberBox FrameBox { get; } = new() { Enabled = false };

    /// <summary>With the buttons below it.</summary>
    public TimelineBox Timeline { get; }

    /// <summary>What <see cref="UndoButton"/> says below the mouse.</summary>
    public string UndoTip => _tips.GetToolTip(UndoButton) ?? "";

    /// <param name="undo">The steps, for the user; null when there is none.</param>
    public void ShowSteps(string? undo, string? redo)
    {
        Set(UndoButton, Texts.UndoTip(undo));
        Set(RedoButton, Texts.RedoTip(redo));

        void Set(Button button, string tip)
        {
            if (_tips.GetToolTip(button) != tip)
            {
                _tips.SetToolTip(button, tip);
            }
        }
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        Timeline.Rescale(scale);
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var (gap, line) = (Scaled(Gap), WindowFonts.LineOf(Font) + Scaled(2));
        var (undo, redo) = (UndoButton.WantedSize(_scale), RedoButton.WantedSize(_scale));
        var height = Math.Max(FrameBox.PreferredSize.Height, undo.Height);

        // In a very low window it scrolls up and down, but never to the side.
        var needed = (2 * line) + undo.Height + height + (4 * gap) + Timeline.LeastHeight;
        var width = Width - (needed > Height ? SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi) : 0);
        var y = AutoScrollPosition.Y;
        _undoTitle.Bounds = new Rectangle(0, y, width, line);
        y += line + gap;
        UndoButton.Bounds = new Rectangle(new Point((width / 2) - (2 * gap) - undo.Width, y), undo);
        RedoButton.Bounds = new Rectangle(new Point((width / 2) + (2 * gap), y), redo);
        y += undo.Height + gap;
        _frameTitle.Bounds = new Rectangle(0, y, width, line);
        y += line + gap;

        // The box gets what the buttons leave. In a wide column they stay together in the middle.
        var button = TextRenderer.MeasureText(Texts.PreviousMark, Font).Width + Scaled(4);
        var steps = Math.Min(width, Scaled(Wide));
        var x = ((width - steps) / 2) + gap;
        foreach (var step in _before)
        {
            Place(step, button, height);
        }

        Place(FrameBox, Math.Max(steps - (6 * button) - (8 * gap), Scaled(40)), FrameBox.PreferredSize.Height);
        foreach (var step in _behind)
        {
            Place(step, button, height);
        }

        y += height + gap;
        Timeline.Bounds = new Rectangle(0, y, width, Math.Max(Height - y, Timeline.LeastHeight));
        AutoScrollMinSize = new Size(0, needed);
        base.OnLayout(levent);

        void Place(Control control, int wide, int high)
        {
            control.Bounds = new Rectangle(x, y + ((height - high) / 2), wide, high);
            x += wide + gap;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Label NewTitle(Color color) =>
        new() { BackColor = color, ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
