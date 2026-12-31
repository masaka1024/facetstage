using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// What the panel for the camera and the numbers below the picture do to the camera of the project, as MMD's panels show it: angle X the other way round than in the file, and the distance as
/// a number that grows. What the mouse does with it is in <see cref="PictureEditing"/>.
/// </summary>
internal sealed class CameraEditing
{
    private static readonly TrackRef Row = new(TrackKind.Camera, 0, 0);

    private readonly CameraPanel _panel;
    private readonly ValueStrip _values;
    private readonly Editor _editor;
    private readonly Pull _pull;
    private readonly BoneChooser _followed;
    private readonly Func<PmmDocument, PoseState?> _poseOf;
    private readonly Action<string> _say;
    private EditSession? _shown;

    /// <param name="poseOf">How the project stands; null when no picture says so yet.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public CameraEditing(
        CameraPanel panel, ValueStrip values, CommandTable commands, Editor editor, Func<RegisterOptions> options, Func<PmmDocument, PoseState?> poseOf, Action<string> say)
    {
        (_panel, _values, _editor, _pull, _poseOf, _say) = (panel, values, editor, new Pull(editor), poseOf, say);
        _followed = new BoneChooser(panel.Models, panel.Bones, () => Texts.FollowsNone);
        for (var i = 0; i < 3; i++)
        {
            var axis = i;
            values.CameraPlace[i].Entered += number => Enter(now => now with { Position = With(now.Position, axis, number) });
            values.CameraAngle[i].Entered += number => Enter(now => now with { Angle = With(now.Angle, axis, (axis == 0 ? 0 - number : number) * SceneEdits.Degree) });
        }

        // While it follows a bone the distance is Z of the place beside it.
        values.CameraDistance.Entered += number => Enter(now => now.Follow.IsBone ? now with { Position = now.Position with { Z = -number } } : now with { Eye = now.Eye with { Z = -number } });
        foreach (var box in values.CameraBoxes)
        {
            box.Refused += (least, most) => say(Texts.WrongNumber(least, most));
        }

        panel.ViewAngle.Bind(editor, _pull, Texts.ChangingViewAngle, document => document.View.ViewAngle,
            (document, angle) => SceneEdits.SetCamera(document, document.CameraNow, (int)MathF.Round(angle)), () => Show(editor.Edit?.Document, editor.CanEdit), say);
        panel.Models.Chosen += FollowModel;
        panel.Bones.Chosen += bone => Follow(document => document.CameraNow.Follow with { Bone = bone });
        commands.Attach(Command.Perspective, () => editor.Do(Texts.SwitchingPerspective,
            document => SceneEdits.ChangeCamera(document, now => now with { IsPerspectiveOff = !now.IsPerspectiveOff })), () => PanelEditing.IsForCamera(editor));
        commands.Attach(Command.ResetCamera, () => editor.Do(Texts.ResettingCamera, SceneEdits.ResetCamera), () => PanelEditing.IsForCamera(editor));
        commands.Attach(Command.RegisterCamera, () => editor.Do(Texts.Registering(Texts.CameraRow),
            document => KeyEdits.Register(document, [Row], document.Settings.CurrentFrame, options())), () => PanelEditing.IsForCamera(editor));
    }

    public void Show(PmmDocument? document, bool canEdit)
    {
        if (_shown != _editor.Edit)
        {
            // What is half typed was meant for another project.
            _shown = _editor.Edit;
            foreach (var box in _values.CameraBoxes.Append(_panel.ViewAngle.Box))
            {
                box.Drop();
            }
        }

        var now = document?.CameraNow;
        for (var i = 0; i < 3; i++)
        {
            _values.CameraPlace[i].Show(now?.Position[i]);
            _values.CameraAngle[i].Show(now is null ? null : (i == 0 ? 0 - now.Angle.X : now.Angle[i]) / SceneEdits.Degree);
        }

        _values.CameraDistance.Show(now is null ? null : now.Follow.IsBone ? 0 - now.Position.Z : 0 - now.Eye.Z);
        foreach (var box in _values.CameraBoxes)
        {
            box.Enabled = canEdit && now is not null;
        }

        _panel.ViewAngle.Show(document?.View.ViewAngle, canEdit);
        _panel[Command.Perspective].IsPressed = now is { IsPerspectiveOff: false };

        _followed.Show(document, now?.Follow, canEdit);
    }

    public bool End(bool isKept) => _pull.End(isKept);

    private static Vector3 With(Vector3 numbers, int axis, float number)
    {
        numbers[axis] = number;
        return numbers;
    }

    private void Enter(Func<PmmCameraNow, PmmCameraNow> change) => _editor.Do(Texts.EnteringNumber, document => SceneEdits.ChangeCamera(document, change));

    /// <param name="chosen">0 for none. Recorded (camera_follow): with a model it is first its センター.</param>
    private void FollowModel(int chosen)
    {
        if (chosen > 0)
        {
            Follow(document => BoneChooser.Chosen(document, document.CameraNow.Follow, chosen));
            return;
        }

        if (_editor is not { CanEdit: true, Edit.Document: { CameraNow.Follow: { IsBone: true } followed } document })
        {
            return;
        }

        // Without its file a model stands nowhere, and neither does a bone that the file has no more: then what the camera looks at is its own place alone.
        var place = document.CameraNow.Position;
        if (document.Models.Any(m => m.Number == followed.Model && m.Data is not null))
        {
            if (_poseOf(document) is not { } pose)
            {
                _say(Texts.BoneHasNoPlace);
                Show(_editor.Edit.Document, _editor.CanEdit);
                return;
            }

            place = SavedView.PlaceOf(pose, document, followed)?.Translation ?? place;
        }

        _editor.Do(Texts.ChangingFollowed, d => SceneEdits.Follow(d, PmmBoneRef.None, place));
    }

    private void Follow(Func<PmmDocument, PmmBoneRef> followed)
    {
        _editor.Do(Texts.ChangingFollowed, document => SceneEdits.Follow(document, followed(document), default));

        // Where nothing has changed the list still has to go back.
        Show(_editor.Edit?.Document, _editor.CanEdit);
    }
}
