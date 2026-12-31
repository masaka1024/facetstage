namespace FacetStage.Viewer;

/// <summary>In place of a box of Windows for a text that has no room there, as that would be higher than the screen: here it can be scrolled.</summary>
internal sealed class LongTextForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Wide = 520, High = 320, Around = 16, Gap = 8;

    /// <summary>A box of Windows with that many lines still stands well on a small screen. A line there has room for about so many Latin letters, or half as many Japanese ones.</summary>
    private const int MostLines = 16, LettersInLine = 64;

    private readonly Label _heading;
    private readonly ReadingBox _text;
    private readonly Button[] _buttons;

    /// <param name="heading">Empty for none.</param>
    /// <param name="isFirstUsual">Whether the Enter key means the first button; else it is the last. To close the window always means the last, which does nothing.</param>
    public LongTextForm(string heading, string text, bool isFirstUsual, string[] buttons)
    {
        Text = ProgramName.Shown;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        _heading = new Label { Text = heading, UseMnemonic = false };
        _text = new ReadingBox { AccessibleName = heading.Length > 0 ? heading : ProgramName.Shown };
        _text.Show(text);
        _buttons = [.. buttons.Select((name, i) =>
        {
            var button = new Button { Text = name, FlatStyle = FlatStyle.System };
            button.Click += (_, _) =>
            {
                Chosen = i;
                Close();
            };
            return button;
        })];
        Chosen = buttons.Length - 1;
        CancelButton = _buttons[^1];
        Controls.AddRange([_heading, _text, .. _buttons]);
        ActiveControl = _buttons[isFirstUsual ? 0 : ^1];
        Rescale(DeviceDpi);
    }

    /// <summary>Which of the buttons, from 0.</summary>
    public int Chosen { get; private set; }

    internal ReadingBox Content => _text;

    public static bool IsNeededFor(string text) => text.ReplaceLineEndings("\n").Split('\n').Sum(line => 1 + (line.Sum(letter => letter < 0x1100 ? 1 : 2) / LettersInLine)) > MostLines;

    /// <summary>What asks or tells instead of a box of Windows; null when that has room for the text.</summary>
    /// <inheritdoc cref="LongTextForm(string, string, bool, string[])"/>
    public static LongTextForm? InPlaceOfBox(string heading, string text, bool isFirstUsual, string[] buttons) =>
        IsNeededFor(text) ? new LongTextForm(heading, text, isFirstUsual, buttons) : null;

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, width) = (Scaled(Around), Scaled(Gap), Scaled(Wide));
        _heading.Bounds = new Rectangle(around, around, width, _heading.Text.Length == 0 ? 0 : _heading.GetPreferredSize(new Size(width, 0)).Height + gap);
        _text.Bounds = new Rectangle(around, _heading.Bottom, width, Scaled(High));
        var button = DialogButtons.SizeOf(Font, scale, _buttons);
        foreach (var (i, one) in _buttons.Index())
        {
            one.Bounds = new Rectangle(new Point(around + width - ((_buttons.Length - i) * (button.Width + gap)) + gap, _text.Bottom + (2 * gap)), button);
        }

        ClientSize = new Size(width + (2 * around), _buttons[0].Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }
}
