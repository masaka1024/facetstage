namespace FacetStage.Viewer;

/// <summary>カメラ操作: the view angle, whether there is perspective, and what the camera follows. Its place, angle and distance stand below the picture, see <see cref="ValueStrip"/>.</summary>
internal sealed class CameraPanel
{
    private const int Gap = 2, High = 20;

    private static readonly Command[] Shown = [Command.ResetCamera, Command.Perspective, Command.RegisterCamera];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;
    private readonly Label _follow = new Label { TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }.Says(label => label.Text = Texts.FollowLabel);

    public CameraPanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        body.Controls.AddRange([.. _buttons, .. ViewAngle.Controls, _follow, Models, Bones]);
    }

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    public SliderField ViewAngle { get; } = new(() => Texts.ViewAngle, () => Texts.ViewAngle, 0, Edit.SceneEdits.LeastViewAngle, Edit.SceneEdits.MostViewAngle,
        Edit.SceneEdits.MostViewAngle - Edit.SceneEdits.LeastViewAngle);

    /// <summary>First none.</summary>
    public PanelCombo Models { get; } = new(() => Texts.FollowedModelName);

    public PanelCombo Bones { get; } = new(() => Texts.FollowedBoneName);

    public void Place(float scale)
    {
        var (gap, high, line, width) = ((int)Math.Round(Gap * scale), (int)Math.Round(High * scale), WindowFonts.LineOf(_body.Font), _body.ClientSize.Width);
        var top = PanelGrid.Row(_buttons, width, gap, gap, high);
        var (box, tall) = (TextRenderer.MeasureText("0000", _body.Font).Width, ViewAngle.Box.PreferredHeight);
        ViewAngle.Box.SetBounds(width - gap - box, top, box, tall);
        ViewAngle.Mark.Bounds = new Rectangle(gap, top, Math.Max(width - (3 * gap) - box, 0), tall);
        ViewAngle.Slider.Bounds = new Rectangle(gap, top + tall, width - (2 * gap), high);
        top += tall + high;
        _follow.Bounds = new Rectangle(gap, top, width - (2 * gap), line);
        Models.SetBounds(gap, top + line, width - (2 * gap), Models.PreferredHeight);
        Bones.SetBounds(gap, Models.Bottom + gap, width - (2 * gap), Bones.PreferredHeight);
    }
}
