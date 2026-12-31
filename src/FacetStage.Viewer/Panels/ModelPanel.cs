namespace FacetStage.Viewer;

/// <summary>モデル操作: which model is worked on, or the camera; what is switched on of it; and the button that registers what is seen of it and its IK.</summary>
internal sealed class ModelPanel
{
    private const int Gap = 2, High = 21;

    private static readonly Command[] Shown =
    [
        Command.LoadModel, Command.RemoveModel, Command.ShowModel, Command.ModelShadow, Command.AdditiveModel, Command.OuterParent, Command.IkOn, Command.IkOff, Command.RegisterDisplay,
    ];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;

    public ModelPanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        body.Controls.AddRange([Models, .. _buttons[..5], Iks, .. _buttons[5..]]);
    }

    public PanelCombo Models { get; } = new(() => Texts.ModelListName);

    public PanelCombo Iks { get; } = new(() => Texts.IkListName);

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    public void Place(float scale)
    {
        var (gap, high, width) = ((int)Math.Round(Gap * scale), (int)Math.Round(High * scale), _body.ClientSize.Width);
        Models.SetBounds(gap, gap, width - (2 * gap), Models.PreferredHeight);
        var top = Row(Models.Bottom + gap, high, Command.LoadModel, Command.RemoveModel);
        top = Row(top, high, Command.ShowModel, Command.ModelShadow, Command.AdditiveModel) + (2 * gap);
        var outer = this[Command.OuterParent];
        var side = Math.Max(Iks.PreferredHeight, TextRenderer.MeasureText(outer.Text, outer.Font).Width);
        outer.Bounds = new Rectangle(width - gap - side, top, side, Iks.PreferredHeight);
        Iks.SetBounds(gap, top, outer.Left - (2 * gap), Iks.PreferredHeight);
        Row(Iks.Bottom + gap, high, Command.IkOn, Command.IkOff, Command.RegisterDisplay);

        int Row(int top, int high, params Command[] commands) => PanelGrid.Row([.. commands.Select(command => this[command])], width, gap, top, high);
    }
}
