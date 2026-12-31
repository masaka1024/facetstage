namespace FacetStage.Viewer;

/// <summary>ボーン操作: what the mouse does with bones, which are selected, and what is done to those.</summary>
internal sealed class BonePanel
{
    private const int Gap = 2, High = 22, Columns = 3;

    /// <summary>As in MMD, row by row.</summary>
    private static readonly Command[] Shown =
    [
        Command.SelectBones, Command.TurnBones, Command.MoveBones, Command.SelectBox, Command.SelectAllBones, Command.SelectUnregistered, Command.CopyPose, Command.PastePose,
        Command.PastePoseMirrored, Command.Register, Command.ResetBones, Command.WithPhysics,
    ];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;

    public BonePanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        body.Controls.AddRange([.. _buttons]);
    }

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    public void ShowMode(BoneMode mode)
    {
        this[Command.SelectBones].IsPressed = mode == BoneMode.Select;
        this[Command.SelectBox].IsPressed = mode == BoneMode.Box;
        this[Command.TurnBones].IsPressed = mode == BoneMode.Turn;
        this[Command.MoveBones].IsPressed = mode == BoneMode.Move;
    }

    public void Place(float scale) => PanelGrid.Place(_buttons, Columns, _body.ClientSize.Width, (int)Math.Round(Gap * scale), (int)Math.Round(High * scale));
}
