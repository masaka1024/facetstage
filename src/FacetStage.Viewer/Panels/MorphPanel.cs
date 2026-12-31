namespace FacetStage.Viewer;

/// <summary>表情操作: four parts, each with one expression of its list, its value and the button that registers it.</summary>
internal sealed class MorphPanel
{
    private const int Gap = 2, High = 20;

    private readonly Panel _body;

    public MorphPanel(CommandTable commands, Panel body)
    {
        _body = body;

        // Where MMD has them. The number is that of the part in the file, whose order is another.
        Parts =
        [
            new MorphPart(commands, 1, () => Texts.EyePart, Command.RegisterEyes), new MorphPart(commands, 2, () => Texts.LipPart, Command.RegisterLips),
            new MorphPart(commands, 0, () => Texts.BrowPart, Command.RegisterBrows), new MorphPart(commands, 3, () => Texts.OtherPart, Command.RegisterOtherMorph),
        ];
        body.Controls.AddRange([.. Parts.SelectMany(part => part.Controls)]);
    }

    /// <summary>From the upper left to the lower right.</summary>
    public MorphPart[] Parts { get; }

    public MorphPart this[Command register] => Parts.Single(part => part.Command == register);

    public void Place(float scale)
    {
        var (gap, room, line) = ((int)Math.Round(Gap * scale), _body.ClientSize, WindowFonts.LineOf(_body.Font));
        var (width, height) = ((room.Width - (3 * gap)) / 2, (room.Height - (3 * gap)) / 2);
        for (var i = 0; i < Parts.Length; i++)
        {
            Parts[i].Place(new Rectangle(gap + (i % 2 * (width + gap)), gap + (i / 2 * (height + gap)), width, height), gap, Math.Max((int)Math.Round(High * scale), line + gap));
        }
    }
}

/// <summary>One of the four parts.</summary>
internal sealed class MorphPart
{
    /// <summary>The slider has as many steps.</summary>
    public const int Steps = 1000;

    private readonly Label _title;

    /// <param name="part">Position in <see cref="Formats.PmmModelPanel.SelectedMorphs"/>.</param>
    /// <param name="register">Registers the expression that is shown.</param>
    public MorphPart(CommandTable commands, int part, Func<string> title, Command register)
    {
        (Part, Command) = (part, register);
        _title = new Label { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }.Says(label => label.Text = title());
        (Box, Names) = (new ValueBox(() => Texts.WeightName(title()), 3, 0, 1), new PanelCombo(title));
        Register = new PanelButton(commands, register);
        Before.Says(button => button.AccessibleName = Texts.MorphBefore(title()));
        After.Says(button => button.AccessibleName = Texts.MorphAfter(title()));
        Slider.Says(slider => slider.AccessibleName = Texts.SliderOf(title()));
        Before.Click += (_, _) => Step(-1);
        After.Click += (_, _) => Step(1);
        Names.Chosen += i => Chosen?.Invoke(i);
        Slider.Show(0, Steps);
    }

    /// <summary>By the user: the position in the list.</summary>
    public event Action<int>? Chosen;

    public int Part { get; }

    public Command Command { get; }

    public ValueBox Box { get; }

    public PanelCombo Names { get; }

    public PanelButton Register { get; }

    public PanelButton Before { get; } = new("<<") { Enabled = false };

    public PanelButton After { get; } = new(">>") { Enabled = false };

    public FrameSlider Slider { get; } = new() { SmallChange = Steps / 100, LargeChange = Steps / 10, Enabled = false };

    public IEnumerable<Control> Controls => [_title, Box, Register, Before, Names, After, Slider];

    /// <summary>Where the slider stands for a weight, which can lie between two steps.</summary>
    public static int StepOf(float weight) => (int)MathF.Round(Math.Clamp(weight, 0, 1) * Steps);

    /// <param name="names">All that this part has.</param>
    /// <param name="chosen">The position of one of them, or -1.</param>
    /// <param name="weight">Null when none is chosen.</param>
    public void Show(string[] names, int chosen, float? weight, bool canEdit)
    {
        Names.Show(names, chosen);
        Names.Enabled = canEdit && names.Length > 0;
        (Before.Enabled, After.Enabled) = (canEdit && chosen > 0, canEdit && chosen < names.Length - 1);
        Box.Show(weight);
        Slider.Show(StepOf(weight ?? 0), Steps);
        Box.Enabled = Slider.Enabled = canEdit && weight is not null;
    }

    public void Place(Rectangle room, int gap, int high)
    {
        var (register, step) = (TextRenderer.MeasureText(Register.Text, Register.Font).Width + gap, TextRenderer.MeasureText(After.Text, After.Font).Width);
        Register.Bounds = new Rectangle(room.Right - register, room.Top, register, high);
        var box = TextRenderer.MeasureText("0.0000", Box.Font).Width;
        Box.SetBounds(Register.Left - gap - box, room.Top + ((high - Box.PreferredHeight) / 2), box, Box.PreferredHeight);
        _title.Bounds = new Rectangle(room.Left, room.Top, Math.Max(Box.Left - room.Left, 0), high);

        var (top, tall) = (room.Top + Math.Max(high, Box.PreferredHeight) + gap, Names.PreferredHeight);
        Before.Bounds = new Rectangle(room.Left, top, step, tall);
        After.Bounds = new Rectangle(room.Right - step, top, step, tall);
        Names.SetBounds(Before.Right, top, After.Left - Before.Right, tall);
        Slider.Bounds = new Rectangle(room.Left, top + tall, room.Width, Math.Max(room.Bottom - top - tall, 0));
    }

    private void Step(int by)
    {
        if (Names.SelectedIndex + by is var to && to >= 0 && to < Names.Items.Count)
        {
            Chosen?.Invoke(to);
        }
    }
}
