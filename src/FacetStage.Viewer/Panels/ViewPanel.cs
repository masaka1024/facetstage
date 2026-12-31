namespace FacetStage.Viewer;

/// <summary>視点操作: from where the picture is seen, and what stays in its middle. Below that is the button that plays.</summary>
internal sealed class ViewPanel
{
    private const int Gap = 2, High = 20, Columns = 3;

    private readonly Panel _body;
    private readonly PanelButton _play, _camera, _bottom, _model, _bone, _follow;
    private readonly PanelButton[] _buttons;

    public ViewPanel(CommandTable commands, Panel body)
    {
        _body = body;
        (_play, _camera, _bottom) = (Of(Command.Play), Of(Command.ViewCamera), Of(Command.ViewBottom));
        (_model, _bone) = (Of(Command.LookAtModel), Of(Command.LookAtBone));
        _follow = Of(Command.FollowCamera);

        // The whole names are wider than these buttons.
        _follow.Says(button => button.Text = Texts.FollowButton);
        _model.Says(button => button.Text = Texts.LookAtModelButton);
        _bone.Says(button => button.Text = Texts.LookAtBoneButton);

        // As in MMD: the last of the six is カメラ for a model and 下面 for the camera.
        _buttons = [Of(Command.ViewFront), Of(Command.ViewBack), Of(Command.ViewTop), Of(Command.ViewLeft), Of(Command.ViewRight), _camera, _model, _bone, _follow];
        body.Controls.AddRange([.. _buttons, _bottom, _play]);
        ShowFor(false);

        PanelButton Of(Command command) => new(commands, command);
    }

    public PanelButton Follow => _follow;

    public bool LooksAtModel => _model.IsPressed;

    public bool LooksAtBone => _bone.IsPressed;

    public void ShowFor(bool isCamera) => (_camera.Visible, _bottom.Visible) = (!isCamera, isCamera);

    public void ShowView(EditingView view) => (_model.IsPressed, _bone.IsPressed, _follow.IsPressed) = (view.LooksAtModel, view.LooksAtBone, view.FollowsCamera);

    public void Place(float scale)
    {
        PanelGrid.Place(_buttons, Columns, _body.ClientSize.Width, (int)Math.Round(Gap * scale), (int)Math.Round(High * scale));
        _bottom.Bounds = _camera.Bounds;
        var (top, room, size) = (PanelGrid.Bottom(_buttons), _body.ClientSize, _play.WantedSize(scale));
        _play.Bounds = new Rectangle((room.Width - size.Width) / 2, top + ((room.Height - top - size.Height) / 2), size.Width, size.Height);
    }
}
