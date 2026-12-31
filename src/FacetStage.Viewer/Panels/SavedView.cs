using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The view in the file. MMD has one place there for the camera of now, and while a model is edited it writes the view into it from which the user sees the model: recorded with the wheel,
/// testdata\trial_view. In カメラ編 it goes back to the keys. So on opening such a file the view is the user's own when the camera of the project stands elsewhere at that frame.
/// </summary>
/// <param name="Document">With the camera of the project as the camera of now.</param>
/// <param name="Own">See <see cref="EditingView.Own"/>.</param>
/// <param name="AsRead">Just what the file has; null when that is not of a view of a model.</param>
internal sealed record SavedView(PmmDocument Document, CameraValues? Own, PmmCameraNow? AsRead)
{
    /// <summary>MMD has calculated in its own way, and what differs less is the same.</summary>
    private const float SamePlace = 0.001f, SameAngle = 0.00001f;

    /// <param name="document">As a <see cref="Project"/> has it.</param>
    /// <param name="asRead">See <see cref="Project.CameraAsRead"/>.</param>
    public static SavedView Of(PmmDocument document, PmmCameraNow? asRead)
    {
        if (asRead is null || !CameraInFile.IsEditingModel(document))
        {
            return new SavedView(document, null, null);
        }

        // ASSUMED: with a camera that follows a bone it is that camera. A view of its own beside such a one was not recorded; this program writes it without the bone.
        var now = document.CameraNow;
        if (now.Follow.IsBone)
        {
            return new SavedView(document, null, asRead);
        }

        var film = new NowValues(document with { CameraNow = now with { Eye = new Vector3(0, 0, now.Eye.Z) } }).Camera(document.Settings.CurrentFrame).Now with { IsPerspectiveOff = now.IsPerspectiveOff };
        return new SavedView(document with { CameraNow = film }, IsSame(film, now) ? null : CameraInFile.ViewOf(now, document.View.ViewAngle), asRead);
    }

    /// <summary>
    /// The camera of now for the file: the user's own view, or without one the camera of the project. While that is followed and he has moved it without a key, he sees that, and the view behind it
    /// gives way: there is one place for both.
    /// </summary>
    /// <param name="opened">What was read, as long as the user has not been in カメラ編 since then: what is still the same is written as it was, to the last bit.</param>
    /// <param name="findPose">
    /// How the project stands, just as it is written: only that knows where the bones are. Asked for only when it is needed, as it may have to be waited for. When it says null, a view that looks at
    /// something is written with the last middle that is known, and the eye of a camera that follows a bone as in camera mode: in MMD the first picture then stands elsewhere, until カメラ編 or a
    /// button of the view. No key and no number of the camera depends on it.
    /// </param>
    public static PmmCameraNow Write(PmmDocument document, EditingView view, Func<PoseState?> findPose, SavedView? opened)
    {
        var now = document.CameraNow;
        if (!CameraInFile.IsEditingModel(document))
        {
            return now;
        }

        var (kept, goesAlong) = (view.FollowsCamera && !IsSame(new NowValues(document).Camera(document.Settings.CurrentFrame).Now, now) ? null : view.Kept, view.LooksAtModel || view.LooksAtBone);
        if (opened is { AsRead: { } read, Document: var old } && !goesAlong && kept == opened.Own && now == old.CameraNow
            && (kept is not null || !now.Follow.IsBone || (document.Models == old.Models && document.Settings.CurrentFrame == old.Settings.CurrentFrame)))
        {
            return read;
        }

        if ((view.FollowsCamera ? kept : Standing(document, view, findPose)) is { } own)
        {
            // ASSUMED: where it goes along with a model or a bone, it is written as it stands. And without the bone that the camera of the project follows, so that angle and eye mean what
            // they mean in all recordings; in カメラ編 both programs go back to the keys, and so to the bone.
            return now with { Position = own.Target, Angle = new Vector3(0 - own.Rotation.X, own.Rotation.Y, own.Rotation.Z), Eye = CameraInFile.EyeOf(own), Follow = PmmBoneRef.None };
        }

        if (!now.Follow.IsBone)
        {
            return now with { Eye = CameraInFile.EyeOf(CameraInFile.ViewOf(now, document.View.ViewAngle)) };
        }

        return PlaceOf(findPose(), document, now.Follow) is { } place && MmdAssumptions.Followed(now.Position, CameraInFile.RotationOf(now.Angle), place) is var (target, distance, rotation)
            ? now with { Eye = CameraInFile.EyeOf(new CameraValues(target, distance, rotation, 0, true)) } : now;
    }

    /// <summary><see cref="EditingView.Own"/> with what it looks at in its middle, also in カメラ編, where it is not to be seen.</summary>
    /// <param name="findPose">Asked for only when it looks at something. When it says null, the last middle that is known stays.</param>
    public static CameraValues? Standing(PmmDocument document, EditingView view, Func<PoseState?> findPose) => view.Own is not { } own ? null
        : view.TargetIn(document, document.View.SelectedModel is var place && (uint)place < (uint)document.Models.Length ? place : null) is var (model, bone)
            && BoneIn(findPose(), model, bone) is { } middle ? own with { Target = middle.Translation } : own;

    private static bool IsSame(PmmCameraNow a, PmmCameraNow b) => a.Follow == b.Follow && Vector3.Distance(a.Position, b.Position) < SamePlace && Vector3.Distance(a.Eye, b.Eye) < SamePlace
        && Vector3.Distance(a.Angle, b.Angle) < SameAngle;

    /// <summary>Where a bone is in the scene.</summary>
    public static Matrix4x4? PlaceOf(PoseState? pose, PmmDocument document, PmmBoneRef bone) =>
        BoneIn(pose, document.Models.Index().FirstOrDefault(m => m.Item.Number == bone.Model, (Index: -1, Item: null!)).Index, bone.Bone);

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    private static Matrix4x4? BoneIn(PoseState? pose, int model, int bone) =>
        pose?.Models.FirstOrDefault(m => m.Index == model) is { } shown && (uint)bone < (uint)shown.Places.Length && shown.Places[bone] is >= 0 and var place ? shown.Worlds[place] : null;
}
