using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The view while a model is edited. The user turns it as he likes, and the camera of the project knows nothing of it. Until he does, and after カメラ, it is that camera itself, so that
/// going through the frames shows what the film shows.
/// </summary>
internal sealed class EditingView
{
    private CameraValues? _own, _behind;
    private bool _follows;

    /// <summary>It is another view now.</summary>
    public event Action? Changed;

    /// <summary>Null for the camera of the project.</summary>
    public CameraValues? Own
    {
        get => _own;
        set
        {
            if (!_follows && _own != value)
            {
                _own = value;
                if (value is null)
                {
                    (LooksAtModel, LooksAtBone) = (false, false);
                }

                Changed?.Invoke();
            }
        }
    }

    /// <summary>
    /// For the file: <see cref="Own"/>, and while the camera is followed the view that the user had before or that the project was saved with. He does not see that one now, so saving must not
    /// take it from him without a word; but see <see cref="SavedView.Write"/>. ASSUMED: what MMD writes then was not recorded.
    /// </summary>
    public CameraValues? Kept => _follows ? _behind : _own;

    /// <summary>
    /// ﾓﾃﾞﾙ編集時ｶﾒﾗ･照明追従: the model is seen through the camera of the project, as the readme says it, and <see cref="Own"/> stays null. ASSUMED: that the mouse and the buttons cannot turn it
    /// then. The light and the accessories follow the frame in this program anyway.
    /// </summary>
    public bool FollowsCamera => _follows;

    /// <summary>Switches <see cref="FollowsCamera"/>. Off, there is no view of the user until he gets one.</summary>
    /// <param name="seen">When it is switched on: <see cref="Own"/> as it was seen last, see <see cref="SavedView.Standing"/>.</param>
    public void Follow(bool isOn, CameraValues? seen)
    {
        if (_follows != isOn)
        {
            (_follows, _behind, _own, LooksAtModel, LooksAtBone) = (isOn, isOn ? seen : null, null, false, false);
            Changed?.Invoke();
        }
    }

    /// <summary>MMD's marks for the view: it stays with the model or with the chosen bone, whatever these do.</summary>
    public bool LooksAtModel { get; private set; }

    public bool LooksAtBone { get; private set; }

    /// <summary>All of it, to bring it back later. While the camera is followed it is only <see cref="Kept"/>.</summary>
    public (CameraValues? Own, bool LooksAtModel, bool LooksAtBone) State
    {
        get => (_own, LooksAtModel, LooksAtBone);
        set
        {
            if (_follows)
            {
                _behind = value.Own;
            }
            else if (State != value)
            {
                (_own, LooksAtModel, LooksAtBone) = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>The view as it is now. The picture can be behind it, so only what is not known here is taken from that: the camera of the project, and where a bone in the middle is.</summary>
    /// <param name="camera">Of the last picture.</param>
    public CameraValues At(Camera camera) => _own is not { } own ? new CameraValues(camera.Target, camera.Distance, camera.Rotation, camera.FieldOfView, camera.IsPerspective)
        : LooksAtModel || LooksAtBone ? own with { Target = camera.Target } : own;

    /// <summary>Switches one of the marks. The other one goes off, as only one thing can be in the middle.</summary>
    /// <param name="present">The view of the last picture, from which it goes on.</param>
    public void Look(bool atModel, bool isOn, CameraValues present)
    {
        if (_follows)
        {
            return;
        }

        (LooksAtModel, LooksAtBone) = (atModel && isOn, !atModel && isOn);
        _own = present;
        Changed?.Invoke();
    }

    /// <summary>What it looks at in a model, for <see cref="StandingLook.LookAt"/>.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    public (int Model, int Bone)? TargetIn(PmmDocument document, int? model)
    {
        if (model is not { } place || document.Models[place].BoneNames.IsEmpty)
        {
            return null;
        }

        return LooksAtBone && KeySelection.ShownBone(document.Models[place]) is { } bone ? (place, bone)
            : LooksAtModel ? (place, CentreOf(document.Models[place])) : null;
    }

    /// <summary>ASSUMED: the middle of a model is its centre bone, and its first bone when none has that name. The camera and the accessories take it too when a model is chosen for them.</summary>
    internal static int CentreOf(PmmModel model)
    {
        for (var i = 0; i < model.BoneNames.Length; i++)
        {
            if (model.BoneNames[i].Text == Texts.CentreBone)
            {
                return i;
            }
        }

        return 0;
    }
}
