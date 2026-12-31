using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>セルフ影操作: which kind of self shadow there is, and how far it reaches.</summary>
internal sealed class ShadowPanel
{
    private const int Gap = 2, High = 22;

    /// <summary>In the order of <see cref="Formats.PmmSelfShadowKey.Mode"/>.</summary>
    public static readonly Command[] Modes = [Command.ShadowOff, Command.ShadowMode1, Command.ShadowMode2];

    private readonly Panel _body;
    private readonly PanelButton[] _modes;
    private readonly Label _fine = new Label { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }.Says(label => label.Text = Texts.FineShadows);
    private readonly Label _far = new Label { TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false }.Says(label => label.Text = Texts.FarShadows);

    public ShadowPanel(CommandTable commands, Panel body)
    {
        (_body, _modes, Register) = (body, [.. Modes.Select(command => new PanelButton(commands, command))], new PanelButton(commands, Command.RegisterSelfShadow));
        body.Controls.AddRange([.. _modes, .. Range.Controls, _fine, _far, Register]);
    }

    public SliderField Range { get; } = new(() => Texts.ShadowRangeLabel, () => Texts.ShadowRangeLabel, 0, 0, SceneEdits.MostShadowRange, SceneEdits.MostShadowRange);

    public PanelButton Register { get; }

    public PanelButton this[Command mode] => _modes[Array.IndexOf(Modes, mode)];

    public void Place(float scale)
    {
        var (gap, high, line, width) = ((int)Math.Round(Gap * scale), (int)Math.Round(High * scale), WindowFonts.LineOf(_body.Font), _body.ClientSize.Width);
        var top = PanelGrid.Row(_modes, width, gap, gap, high) + gap;
        var (box, tall) = (TextRenderer.MeasureText("000000", _body.Font).Width, Range.Box.PreferredHeight);
        Range.Box.SetBounds(width - gap - box, top, box, tall);
        Range.Mark.Bounds = new Rectangle(gap, top, Math.Max(width - (3 * gap) - box, 0), tall);
        Range.Slider.Bounds = new Rectangle(gap, top + tall, width - (2 * gap), high);
        top += tall + high;
        _fine.Bounds = new Rectangle(gap, top, (width / 2) - gap, line);
        _far.Bounds = new Rectangle(width / 2, top, width - (width / 2) - gap, line);
        PanelGrid.Row([Register], width, gap, top + line + gap, high);
    }
}
