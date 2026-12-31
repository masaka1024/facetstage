using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>補間曲線操作: how the movement comes to the selected keys.</summary>
internal sealed class CurvePanel
{
    private const int Gap = 2, High = 21, Side = 62, EnglishSide = 86;

    /// <summary>What the list offers for a bone and for the camera, in the order of MMD.</summary>
    private static readonly CurveTarget[] OfBones = [CurveTarget.X, CurveTarget.Y, CurveTarget.Z, CurveTarget.Rotation, CurveTarget.All],
        OfCamera = [CurveTarget.X, CurveTarget.Y, CurveTarget.Z, CurveTarget.Rotation, CurveTarget.Distance, CurveTarget.ViewAngle, CurveTarget.All];

    private static readonly Command[] Shown = [Command.AutomaticCurves, Command.CopyCurve, Command.PasteCurve, Command.StraightCurve];

    private readonly Panel _body;
    private readonly PanelButton[] _buttons;

    public CurvePanel(CommandTable commands, Panel body)
    {
        (_body, _buttons) = (body, [.. Shown.Select(command => new PanelButton(commands, command))]);
        body.Controls.AddRange([View, Targets, .. _buttons]);
        Targets.Chosen += i => TargetChosen?.Invoke((IsCamera ? OfCamera : OfBones)[i]);
        ShowTarget(false, CurveTarget.Rotation);
    }

    public event Action<CurveTarget>? TargetChosen;

    public CurveView View { get; } = new() { Enabled = false };

    public PanelCombo Targets { get; } = new(() => Texts.CurveTargetName);

    public PanelButton this[Command command] => _buttons[Array.IndexOf(Shown, command)];

    /// <summary>The names in the list, in the language of now.</summary>
    public void SayAgain() => ShowTarget(IsCamera, (IsCamera ? OfCamera : OfBones)[Targets.SelectedIndex]);

    private bool IsCamera { get; set; }

    public void ShowTarget(bool isCamera, CurveTarget target)
    {
        IsCamera = isCamera;
        var offered = isCamera ? OfCamera : OfBones;
        Targets.Show([.. offered.Select(Texts.NameOf)], Array.IndexOf(offered, target));
    }

    public void Place(float scale)
    {
        var (gap, room, side) = (Scaled(Gap), _body.ClientSize, Scaled(Speech.IsEnglish ? EnglishSide : Side));
        View.Rescale(scale);
        View.Bounds = new Rectangle(gap, gap, Math.Max(room.Width - side - (3 * gap), 0), Math.Max(room.Height - (2 * gap), 0));
        Targets.SetBounds(View.Right + gap, gap, side, Targets.PreferredHeight);

        // Below, as in MMD, with the switch apart from what works on the curve.
        var top = Targets.Bottom + (2 * gap);
        foreach (var button in _buttons)
        {
            button.Bounds = new Rectangle(View.Right + gap, top, side, Scaled(High));
            top = button.Bottom + (button == _buttons[0] ? 3 * gap : gap);
        }

        int Scaled(int length) => (int)Math.Round(length * scale);
    }
}
