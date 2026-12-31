namespace FacetStage.Viewer;

/// <summary>
/// The controls below the picture: one row, and in a narrow window what does not fit goes below it. It places them itself, for any scaling of Windows. What they do is the business
/// of <see cref="PlaybackControl"/>.
/// </summary>
internal sealed class PlayBar : Panel
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Gap = 6, NarrowGap = 2, WideGap = 14, SmallestSlider = 140, Around = 8;

    /// <summary>They lie over other controls, and have to go. With the usual 5000 Windows 11 leaves them there for as long as the mouse rests.</summary>
    private readonly ToolTip _tips = new() { AutoPopDelay = 6000 };
    private readonly Label _lastLabel = NewLabel();
    private readonly Label _fps = NewLabel();

    /// <summary>What stands in the row, with the space before it. The slider takes the rest of the first line.</summary>
    private readonly (Control Control, int Space)[] _first, _second;
    private float _scale = 1;
    private bool _isPlaying;
    private Func<string> _rate = () => "";

    public PlayBar()
    {
        this.SaysName(() => Texts.PlayBarName);
        FirstLabel = NewLabel().Says(label => label.Text = Texts.FirstLabel);
        EndLabel = NewLabel().Says(label => label.Text = Texts.LastLabel);
        _first = [(PlayButton, 0), (Slider, Gap), (FrameBox, Gap), (_lastLabel, NarrowGap)];
        _second =
        [
            (FirstLabel, WideGap), (FirstBox, NarrowGap), (EndLabel, Gap), (LastBox, NarrowGap), (Repeats, WideGap), (StartsAtShown, Gap), (Stays, Gap), (Sound, WideGap),
            (_fps, Gap), (Warnings, Gap),
        ];
        Describe(PlayButton, () => Texts.PlayName, () => Texts.PlayTip);
        Describe(Slider, () => Texts.SliderName, () => Texts.SliderTip);
        Describe(FrameBox, () => Texts.FrameName, () => Texts.FrameTip);
        Describe(FirstBox, () => Texts.FirstName, () => Texts.FirstTip);
        Describe(LastBox, () => Texts.LastName, () => Texts.LastTip);
        Describe(Repeats, () => Texts.RepeatName, () => Texts.RepeatTip);
        Describe(StartsAtShown, () => Texts.FromShownName, () => Texts.FromShownTip);
        Describe(Stays, () => Texts.StaysName, () => Texts.StaysTip);
        Describe(Sound, () => Texts.SoundName, () => Texts.SoundTip);
        Describe(Warnings, () => Texts.WarningsName, () => Texts.WarningsTip);

        // In the order of the tab key.
        Controls.AddRange([.. _first.Concat(_second).Select(item => item.Control)]);
        foreach (var (control, index) in Controls.Cast<Control>().Select((control, index) => (control, index)))
        {
            control.TabIndex = index;
        }

        PlayButton.Says(button => button.Text = _isPlaying ? Texts.StopText : Texts.PlayText);
        ShowWarnings(0);
        _fps.Says(label => label.Text = _rate());
        Empty();

        void Describe(Control control, Func<string> name, Func<string> tip) => control.Says(c =>
        {
            (c.AccessibleName, c.AccessibleDescription) = (name(), tip());
            _tips.SetToolTip(c, tip());
        });
    }

    public Button PlayButton { get; } = new() { FlatStyle = FlatStyle.System };

    public FrameSlider Slider { get; } = new();

    public NumberBox FrameBox { get; } = new();

    public NumberBox FirstBox { get; } = new();

    public NumberBox LastBox { get; } = new();

    public CheckBox Repeats { get; } = NewMark().Says(mark => mark.Text = Texts.RepeatName);

    public CheckBox StartsAtShown { get; } = NewMark().Says(mark => mark.Text = Texts.FromShownMark);

    public CheckBox Stays { get; } = NewMark().Says(mark => mark.Text = Texts.StaysMark);

    public CheckBox Sound { get; } = NewMark().Says(mark => mark.Text = Texts.SoundName);

    public CheckBox Warnings { get; } = new() { Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.System };

    private Label FirstLabel { get; }

    private Label EndLabel { get; }

    public string Rate => _fps.Text;

    /// <param name="scale">1 for a screen without scaling.</param>
    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    /// <summary>Without a project there is nothing to play.</summary>
    public void Empty()
    {
        foreach (var control in Controls.Cast<Control>().Where(control => control != Warnings))
        {
            control.Enabled = false;
        }

        ShowFrame(0, 0, false);
        ShowRate(() => "");
    }

    /// <param name="hasSound">Whether the project has a sound that could be read.</param>
    public void Fill(bool hasSound)
    {
        foreach (var control in Controls.Cast<Control>().Where(control => control != Warnings))
        {
            control.Enabled = control != Sound || hasSound;
        }

        // It was meant for the project before.
        foreach (var box in Controls.OfType<NumberBox>())
        {
            box.Drop();
        }
    }

    /// <summary>The project has got another sound, or none.</summary>
    public void ShowSound(bool hasSound) => Sound.Enabled = hasSound;

    public void ShowFrame(double frame, double last, bool isPlaying)
    {
        _isPlaying = isPlaying;
        Set(PlayButton, isPlaying ? Texts.StopText : Texts.PlayText);
        Slider.Show((int)frame, (int)last);
        FrameBox.Show(frame);
        Set(_lastLabel, $"/ {last:0}");
    }

    public void ShowRate(Func<string> text)
    {
        _rate = text;
        Set(_fps, text());
    }

    public void ShowWarnings(int count)
    {
        Warnings.Enabled = count > 0;
        Warnings.Checked &= count > 0;
        Set(Warnings, Texts.WarningCount(count));
    }

    /// <summary>The height that it needs in a window of this width.</summary>
    public int HeightFor(int width) => Arrange(width, false);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange(ClientSize.Width, true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    private static Label NewLabel() => new() { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };

    private static CheckBox NewMark() => new() { FlatStyle = FlatStyle.System };

    private static void Set(Control control, string text)
    {
        if (control.Text != text)
        {
            control.Text = text;
        }
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);

    /// <returns>The height of all.</returns>
    private int Arrange(int width, bool isReal)
    {
        var around = Scaled(Around);
        var line = _first.Concat(_second).Max(item => WantedSize(item.Control).Height);
        var right = width - around;
        var second = Length(_second);
        var isWide = around + Length(_first) + second <= right;

        // The slider gets what is left over in its line.
        var slider = Math.Max(right - around - (isWide ? second : 0) - (Length(_first) - Scaled(SmallestSlider)), Scaled(SmallestSlider));
        var (x, y) = (around, around);
        Place(_first);
        if (!isWide)
        {
            (x, y) = (around, y + line + Scaled(Gap));
        }

        Place(_second);
        return y + line + around;

        int Length((Control Control, int Space)[] items) => items.Sum(item => Scaled(item.Space) + WantedSize(item.Control).Width);

        void Place((Control Control, int Space)[] items)
        {
            foreach (var (control, space) in items)
            {
                var size = control == Slider ? new Size(slider, WantedSize(control).Height) : WantedSize(control);
                x += x == around ? 0 : Scaled(space);
                if (x + size.Width > right && x > around)
                {
                    (x, y) = (around, y + line + Scaled(Gap));
                }

                if (isReal)
                {
                    control.Bounds = new Rectangle(x, y + ((line - size.Height) / 2), size.Width, size.Height);
                }

                x += size.Width;
            }
        }
    }

    /// <summary>From the texts, those which change included, so that nothing moves while it plays.</summary>
    private Size WantedSize(Control control)
    {
        var line = WindowFonts.LineOf(Font);
        var button = line + Scaled(12);
        return control switch
        {
            FrameSlider slider => new Size(Scaled(SmallestSlider), slider.WantedHeight),
            NumberBox => new Size(TextOf("0000000").Width + SystemInformation.VerticalScrollBarWidth + Scaled(10), control.PreferredSize.Height),
            Button => new Size(TextOf(Texts.PlayText).Width + Scaled(28), button),
            CheckBox { Appearance: Appearance.Button } => new Size(TextOf(Texts.WarningCount(888)).Width + Scaled(16), button),
            CheckBox => new Size(Math.Max(TextOf(control.Text).Width + Scaled(22), control.PreferredSize.Width), Math.Max(line + Scaled(4), control.PreferredSize.Height)),
            _ when control == _fps => new Size(TextOf(Texts.Preparing + " ").Width, line),
            _ when control == _lastLabel => new Size(TextOf("/ 000000").Width, line),
            _ => TextOf(control.Text),
        };

        Size TextOf(string text) => TextRenderer.MeasureText(text, Font);
    }
}
