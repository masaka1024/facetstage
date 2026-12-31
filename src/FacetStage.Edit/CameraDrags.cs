using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>From where the buttons of the view show the scene. Left and right are those of whoever stands in it.</summary>
public enum ViewSide { Front, Back, Top, Bottom, Left, Right }

/// <summary>
/// What the mouse and the buttons of the view do to a view, be it that of the project or one of its own. The amounts are MMD's: recordings mouse_camera and view_buttons. Pixels are those
/// of a screen without scaling, to the right and down.
/// </summary>
public static class CameraDrags
{
    public const float TurnPerPixel = 0.01f, SlidePerPixel = 0.05f;

    private const float FarPerPixel = 0.1f, FarPerNotch = 6, FarFromSide = 45;

    /// <summary>What MMD writes for half a turn.</summary>
    private const float Half = 3.141592f;

    /// <summary>The right button. Shift makes no difference to it.</summary>
    /// <param name="ctrl">Then up and down changes the distance alone.</param>
    public static CameraValues Turned(CameraValues view, float x, float y, bool ctrl) =>
        ctrl ? view with { Distance = view.Distance + (y * FarPerPixel) } : view with { Rotation = view.Rotation + new Vector3(y * TurnPerPixel, -x * TurnPerPixel, 0) };

    /// <summary>The middle button: the scene goes with the mouse.</summary>
    /// <param name="factor">See <see cref="BoneDrag.Factor"/>.</param>
    public static CameraValues Slid(CameraValues view, float x, float y, float factor) =>
        view with { Target = view.Target + Vector3.TransformNormal(new Vector3(-x, y, 0) * SlidePerPixel * factor, MmdAssumptions.CameraTurn(view.Rotation)) };

    /// <param name="notches">Of the wheel, away from the user: nearer.</param>
    public static CameraValues Zoomed(CameraValues view, float notches) => view with { Distance = view.Distance - (notches * FarPerNotch) };

    /// <summary>What it looks at stays. The distance does not: recorded was 45 instead of 52, with a centre that was in no key either.</summary>
    public static CameraValues From(CameraValues view, ViewSide side) => view with
    {
        Distance = FarFromSide,
        Rotation = side switch
        {
            ViewSide.Back => new Vector3(0, Half, 0),
            ViewSide.Top => new Vector3(MathF.PI / 2, 0, 0),
            ViewSide.Bottom => new Vector3(-MathF.PI / 2, 0, 0),
            ViewSide.Left => new Vector3(0, MathF.PI / 2, 0),
            ViewSide.Right => new Vector3(0, -MathF.PI / 2, 0),
            _ => Vector3.Zero,
        },
    };

    /// <summary>
    /// The buttons of the view for what the panel of the camera shows; no key is set. ASSUMED, as view_buttons was recorded without one: with a camera that follows a bone they set the angle
    /// and the distance too, and the place beside the bone stays.
    /// </summary>
    public static PmmDocument Look(PmmDocument document, ViewSide side) => Change(document, view => From(view, side), setsAngle: true);

    /// <summary>
    /// The same for what the panel of the camera shows; no key is set. ASSUMED: with a camera that follows a bone the numbers mean what they mean there, a place beside the bone along the
    /// picture and a distance.
    /// </summary>
    public static PmmDocument Change(PmmDocument document, Func<CameraValues, CameraValues> change) => Change(document, change, setsAngle: false);

    /// <param name="setsAngle">Whether the angle that comes is a new one. Otherwise it is what the present one is turned by, as far as <paramref name="change"/> does not know that one.</param>
    private static PmmDocument Change(PmmDocument document, Func<CameraValues, CameraValues> change, bool setsAngle)
    {
        var now = document.CameraNow;
        var follows = now.Follow.IsBone;
        var before = new CameraValues(
            follows ? new Vector3(now.Position.X, now.Position.Y, 0) : now.Position, follows ? -now.Position.Z : -now.Eye.Z, new Vector3(-now.Angle.X, now.Angle.Y, now.Angle.Z),
            document.View.ViewAngle * MathF.PI / 180, !now.IsPerspectiveOff);

        // The place beside the bone is along the picture already.
        var after = change(follows ? before with { Rotation = Vector3.Zero } : before);
        if (follows && !setsAngle)
        {
            after = after with { Rotation = after.Rotation + before.Rotation };
        }

        if (after == before)
        {
            return document;
        }

        // Only what is another is written, so that the rest keeps its very numbers.
        var angle = after.Rotation == before.Rotation ? now.Angle : new Vector3(0 - after.Rotation.X, after.Rotation.Y, after.Rotation.Z);
        var place = follows ? new Vector3(after.Target.X, after.Target.Y, -after.Distance) : after.Target;
        return document with { CameraNow = now with { Position = place, Eye = follows ? place : now.Eye with { Z = -after.Distance }, Angle = angle } };
    }
}
