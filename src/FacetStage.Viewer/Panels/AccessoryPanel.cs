namespace FacetStage.Viewer;

/// <summary>アクセサリ操作: one accessory of the list, on what it hangs, where, how large and how much of it is to be seen.</summary>
internal sealed class AccessoryPanel
{
    private const int Gap = 2, High = 20, Columns = 3;

    private static readonly Command[] Shown =
        [Command.LoadAccessory, Command.RemoveAccessory, Command.ShowAccessory, Command.AccessoryShadow, Command.AdditiveAccessory, Command.RegisterAccessory];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;
    private readonly (Label Mark, ValueBox Box)[] _fields;

    public AccessoryPanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        _fields =
        [
            .. Position.Zip(Texts.Axes, (box, axis) => (NewLabel(axis), box)), .. Turn.Zip(Texts.Axes, (box, axis) => (NewLabel(Texts.TurnMark + axis.ToLowerInvariant()), box)),
            (NewLabel(Texts.SizeMark), Scale), (NewLabel(Texts.OpacityMark), Opacity),
        ];
        body.Controls.AddRange([Accessories, .. _buttons[..5], Models, Bones, .. _fields.SelectMany(field => new Control[] { field.Mark, field.Box }), _buttons[5]]);
        foreach (var box in Boxes)
        {
            // As in the panel for the light.
            box.AutoSize = false;
        }

        static Label NewLabel(string text) => new() { Text = text, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false };
    }

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    public PanelCombo Accessories { get; } = new(() => Texts.AccessoryListName);

    /// <summary>First the ground.</summary>
    public PanelCombo Models { get; } = new(() => Texts.AccessoryParentName);

    public PanelCombo Bones { get; } = new(() => Texts.AccessoryBoneName);

    /// <summary>X, Y and Z.</summary>
    public ValueBox[] Position { get; } = Array.ConvertAll(Texts.Axes, axis => new ValueBox(() => Texts.FieldName(Texts.AccessoryPlace, axis), 3));

    /// <summary>X, Y and Z, in degrees.</summary>
    public ValueBox[] Turn { get; } = Array.ConvertAll(Texts.Axes, axis => new ValueBox(() => Texts.FieldName(Texts.AccessoryAngle, axis), 2));

    public ValueBox Scale { get; } = new(() => Texts.AccessorySize, 3);

    /// <summary>From 0, not to be seen, to 1.</summary>
    public ValueBox Opacity { get; } = new(() => Texts.AccessoryOpacity, 2, 0, 1);

    public IEnumerable<ValueBox> Boxes => [.. Position, .. Turn, Scale, Opacity];

    public void Place(float scale)
    {
        var (gap, high, room) = ((int)Math.Round(Gap * scale), (int)Math.Round(High * scale), _body.ClientSize);
        Accessories.SetBounds(gap, gap, room.Width - (2 * gap), Accessories.PreferredHeight);
        var top = PanelGrid.Row(_buttons[..5], room.Width, gap, Accessories.Bottom + gap, high);
        var half = (room.Width - (3 * gap)) / 2;
        Models.SetBounds(gap, top, half, Models.PreferredHeight);
        Bones.SetBounds(room.Width - gap - half, top, half, Bones.PreferredHeight);

        // What is left is for three rows of three; the last place has the button.
        top = Models.Bottom + gap;
        var (row, mark) = ((room.Height - top) / 3, _fields.Max(field => TextRenderer.MeasureText(field.Mark.Text, _body.Font).Width));
        for (var i = 0; i < _fields.Length; i++)
        {
            var (left, right, y) = (Edge(i % Columns), Edge((i % Columns) + 1), top + (i / Columns * row));
            _fields[i].Mark.Bounds = new Rectangle(left, y, mark, row);
            _fields[i].Box.Bounds = new Rectangle(left + mark, y, Math.Max(right - left - mark - gap, 0), row - (gap / 2));
        }

        this[Command.RegisterAccessory].Bounds = new Rectangle(Edge(Columns - 1) + gap, top + (2 * row), Edge(Columns) - Edge(Columns - 1) - (2 * gap), row - (gap / 2));

        int Edge(int column) => (gap / 2) + ((room.Width - (gap / 2)) * column / Columns);
    }
}
