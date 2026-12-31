namespace FacetStage.Viewer;

/// <summary>照明操作: the colour of the light and where it shines to.</summary>
internal sealed class LightPanel
{
    /// <summary>What MMD's panel has for the brightest.</summary>
    public const int Brightest = 255;

    /// <summary>A hundredth each, from -1 to 1. ASSUMED: MMD's slider for Y stands at its left end with -1.0, and so seems to go that far.</summary>
    private const int Steps = 200;

    private const int Gap = 2, High = 20;

    private static readonly Command[] Shown = [Command.ResetLight, Command.RegisterLight];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;

    public LightPanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        body.Controls.AddRange([.. Color.Concat(Direction).SelectMany(field => field.Controls), .. _buttons]);
        foreach (var field in Color.Concat(Direction))
        {
            // There are six below each other, as in MMD, and a box would be taller than its row.
            field.Box.AutoSize = false;
        }
    }

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    /// <summary>Red, green and blue.</summary>
    public SliderField[] Color { get; } = Array.ConvertAll<Func<string>, SliderField>([() => Texts.Red, () => Texts.Green, () => Texts.Blue], mark => new SliderField(mark, () => Texts.FieldName(Texts.LightColor, mark()), 0, 0, Brightest, Brightest));

    public SliderField[] Direction { get; } = Array.ConvertAll(Texts.Axes, mark => new SliderField(() => mark, () => Texts.FieldName(Texts.LightDirection, mark), 2, -1, 1, Steps));

    public void Place(float scale)
    {
        var (gap, high, room) = ((int)Math.Round(Gap * scale), (int)Math.Round(High * scale), _body.ClientSize);
        var (mark, box) = (Color.Max(field => TextRenderer.MeasureText(field.Mark.Text, _body.Font).Width), TextRenderer.MeasureText("-0.000", _body.Font).Width);
        var (top, row) = (gap / 2, (room.Height - high - (2 * gap)) / (Color.Length + Direction.Length));
        foreach (var field in Color.Concat(Direction))
        {
            field.Mark.Bounds = new Rectangle(gap, top, mark, row);
            field.Slider.Bounds = new Rectangle(gap + mark, top, Math.Max(room.Width - (3 * gap) - mark - box, 0), row);
            field.Box.Bounds = new Rectangle(room.Width - gap - box, top, box, row);
            top += row;
        }

        PanelGrid.Row(_buttons, room.Width, gap, room.Height - gap - high, high);
    }
}
