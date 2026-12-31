namespace FacetStage.Viewer;

/// <summary>Above the picture: what is worked on, a frame to come back to, and switches for the picture.</summary>
internal sealed class HeadStrip : Panel
{
    private const int Gap = 4, WideGap = 16;

    private readonly Label _name = new() { TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
    private readonly (Command Command, PanelButton Button)[] _switches;
    private readonly DragMark[] _marks;
    private readonly ToolTip _tips = new() { AutoPopDelay = 6000 };
    private float _scale = 1;

    public HeadStrip(CommandTable commands)
    {
        BackColor = SystemColors.Control;
        (KeepButton, GoButton) = (new PanelButton(commands, Command.KeepFrame), new PanelButton(commands, Command.GoToKept));
        _switches =
        [
            Switch(Command.FineShadow, () => Texts.FineShadowButton), Switch(Command.ShowInformation, () => Texts.InformationButton), Switch(Command.SaveEnergy, () => Texts.EnergyButton),
            Switch(Command.ShowAxes, () => Texts.AxesButton),
        ];
        _marks = [ZoomMark, SlideMark];
        KeptBox.Says(box => box.AccessibleName = Texts.KeptName);
        KeepButton.Says(control => _tips.SetToolTip(control, Texts.KeepTip));
        GoButton.Says(control => _tips.SetToolTip(control, Texts.GoTip));
        ZoomMark.Says(control => _tips.SetToolTip(control, Texts.ZoomMarkTip));
        SlideMark.Says(control => _tips.SetToolTip(control, Texts.SlideMarkTip));
        Controls.AddRange([_name, KeepButton, KeptBox, GoButton, .. _switches.Select(item => item.Button), .. _marks]);

        (Command, PanelButton) Switch(Command command, Func<string> text) => (command, new PanelButton(commands, command, text));
    }

    public PanelButton KeepButton { get; }

    public NumberBox KeptBox { get; } = new() { Enabled = false };

    public PanelButton GoButton { get; }

    /// <summary>To be dragged: the camera nearer or farther, or what is behind the scene larger or smaller.</summary>
    public DragMark ZoomMark { get; } = new DragMark(isLens: true).SaysName(() => Texts.ZoomMarkName);

    /// <summary>The same for the place.</summary>
    public DragMark SlideMark { get; } = new DragMark(isLens: false).SaysName(() => Texts.SlideMarkName);

    /// <param name="name">What is worked on.</param>
    public void ShowName(string name) => _name.Text = name;

    public void ShowSwitches(Func<Command, bool> isOn) => Array.ForEach(_switches, item => item.Button.IsPressed = isOn(item.Command));

    public void ShowMarks(bool canDrag) => Array.ForEach(_marks, mark => mark.Enabled = canDrag);

    public int WantedHeight => Math.Max(KeptBox.PreferredSize.Height, KeepButton.WantedSize(_scale).Height) + (2 * Scaled(Gap / 2));

    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var x = ClientSize.Width;
        var side = KeepButton.WantedSize(_scale).Height;
        foreach (var mark in Enumerable.Reverse(_marks))
        {
            Place(mark, new Size(side, side), Gap);
        }

        foreach (var (_, button) in Enumerable.Reverse(_switches))
        {
            Place(button, button.WantedSize(_scale), Gap);
        }

        Place(GoButton, GoButton.WantedSize(_scale), WideGap);
        Place(KeptBox, new Size(TextRenderer.MeasureText("000000", Font).Width + SystemInformation.VerticalScrollBarWidth + Scaled(10), KeptBox.PreferredSize.Height), Gap);
        Place(KeepButton, KeepButton.WantedSize(_scale), Gap);
        _name.Bounds = new Rectangle(Scaled(Gap), 0, Math.Max(x - Scaled(2 * Gap), 0), ClientSize.Height);

        void Place(Control control, Size size, int gap)
        {
            x -= size.Width + Scaled(gap);
            control.Bounds = new Rectangle(new Point(x, (ClientSize.Height - size.Height) / 2), size);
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

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}

/// <summary>
/// Below the picture: the way from the models to the camera and back, and the place and angle of the bone that the panel shows, or of the camera with its distance. In a narrow window it has more than one line,
/// and scrolls where these would leave nothing of the picture.
/// </summary>
internal sealed class ValueStrip : Panel
{
    private const int Gap = 4, WideGap = 14;
    private const string Widest = "-0000.000";

    /// <summary>In their order: each word or letter with the box behind it, if it has one.</summary>
    private readonly (Label Label, ValueBox? Box)[] _fields, _cameraFields;
    private float _scale = 1;
    private bool _isCamera;

    public ValueStrip(CommandTable commands)
    {
        BackColor = SystemColors.Control;
        ModeButton = new PanelButton(commands, Command.SwitchMode);
        ModeButton.Says(button => button.Text = _isCamera ? Texts.ToModels : Texts.ToCamera);
        (Place, Angle) = (Boxes(() => Texts.PlaceLabel), Boxes(() => Texts.AngleLabel));
        _fields = [Word(() => Texts.PlaceLabel), .. Place.Select(Named), Word(() => Texts.AngleLabel), .. Angle.Select(Named)];
        (CameraPlace, CameraAngle, CameraDistance) = (Boxes(() => Texts.CameraCentre, 2), Boxes(() => Texts.Angle, 2), new ValueBox(() => Texts.Distance, 2));
        _cameraFields = [Word(() => Texts.CameraCentre), .. CameraPlace.Select(Named), Word(() => Texts.Angle), .. CameraAngle.Select(Named), (NewLabel(() => Texts.Distance), CameraDistance)];
        Controls.Add(ModeButton);
        Controls.AddRange([.. _fields.Concat(_cameraFields).SelectMany(field => field.Box is null ? [field.Label] : new Control[] { field.Label, field.Box })]);

        // Only now, as it lays out what is there.
        AutoScroll = true;

        static ValueBox[] Boxes(Func<string> name, int digits = 3) => [.. "XYZ".Select(axis => new ValueBox(() => Texts.OfAxis(name(), axis), digits))];

        static (Label, ValueBox?) Word(Func<string> text) => (NewLabel(text), null);

        static (Label, ValueBox?) Named(ValueBox box) => (NewLabel(() => box.Name[^1..]), box);

        static Label NewLabel(Func<string> text) => new Label { TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false }.Says(label => label.Text = text());
    }

    public PanelButton ModeButton { get; }

    /// <summary>X, Y and Z.</summary>
    public ValueBox[] Place { get; }

    /// <inheritdoc cref="Place"/>
    public ValueBox[] Angle { get; }

    /// <summary>What the camera looks at.</summary>
    public ValueBox[] CameraPlace { get; }

    /// <summary>In degrees, as MMD shows them.</summary>
    public ValueBox[] CameraAngle { get; }

    public ValueBox CameraDistance { get; }

    public IEnumerable<ValueBox> CameraBoxes => [.. CameraPlace, .. CameraAngle, CameraDistance];

    /// <summary>The least that is of use.</summary>
    public int OneLine => Arrange(int.MaxValue, false);

    /// <summary>With this nothing has to be scrolled.</summary>
    public int HeightFor(int width) => Arrange(width, false);

    /// <summary>The button says where it leads, as in MMD.</summary>
    public void ShowFor(bool isCamera)
    {
        _isCamera = isCamera;
        ModeButton.Text = isCamera ? Texts.ToModels : Texts.ToCamera;
        foreach (var ((label, box), isShown) in _fields.Select(field => (field, !isCamera)).Concat(_cameraFields.Select(field => (field, isCamera))))
        {
            label.Visible = isShown;
            if (box is not null)
            {
                box.Visible = isShown;
            }
        }
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        // Before too: where something still lay outside a narrower strip, it would get a bar to scroll sideways.
        Arrange(ClientSize.Width, true);
        AutoScrollMinSize = new Size(0, Arrange(ClientSize.Width, false));
        base.OnLayout(levent);
        Arrange(ClientSize.Width, true);
    }

    /// <returns>The height that it takes. The same for the camera, so that the picture does not jump.</returns>
    private int Arrange(int width, bool places) => Math.Max(Arrange(_fields, width, places), Arrange(_cameraFields, width, places));

    private int Arrange((Label Label, ValueBox? Box)[] fields, int width, bool places)
    {
        var (gap, size, tall) = (Scaled(Gap), ModeButton.WantedSize(_scale), _fields[1].Box!.PreferredHeight);
        var high = Math.Max(size.Height, tall);
        var (x, y, box) = (gap, gap / 2, TextRenderer.MeasureText(Widest, Font).Width);
        Put(ModeButton, size.Width, size.Height);
        foreach (var (label, value) in fields)
        {
            var wide = TextRenderer.MeasureText(label.Text, Font).Width;
            var space = value is null ? Scaled(WideGap) : gap;

            // A word stays with its first box.
            if (x + space + wide + (value is null ? (2 * gap) + wide : 0) + box > width && x > gap)
            {
                (x, y, space) = (gap, y + high + gap, 0);
            }

            x += space;
            Put(label, wide, high);
            if (value is not null)
            {
                Put(value, box, tall);
            }
        }

        return y + high + (gap / 2);

        void Put(Control control, int wide, int its)
        {
            if (places)
            {
                control.SetBounds(x, y + ((high - its) / 2) + AutoScrollPosition.Y, wide, its);
            }

            x += wide;
        }
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
