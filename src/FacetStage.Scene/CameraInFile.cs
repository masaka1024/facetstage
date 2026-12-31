using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// How MMD writes the camera of now. In camera mode <see cref="PmmCameraNow.Eye"/> is counted from the middle, normally (0, 0, -distance). While a model is edited it is counted from the
/// middle of the scene instead: R * middle + (0, 0, -distance), where R turns the scene as the picture has it, and on opening MMD draws from the angle and this eye alone. Confirmed by
/// testdata\trial_view, mouse_far after_3 and after_4, mouse_local and model_add; with all three angles by model_delete after_2; and with a camera that follows a bone by
/// keys_tab_numpad. So both are one rule: the eye is counted from what is the origin in that mode. Everything in this program but the files has the one of camera mode, whatever is edited.
/// </summary>
public static class CameraInFile
{
    /// <summary>In what way the file has the eye. Without a model MMD is always in camera mode.</summary>
    public static bool IsEditingModel(PmmDocument document) => !document.View.IsEditingCamera && !document.Models.IsEmpty;

    /// <summary>
    /// What a file has, as this program has it. What is to be seen stays the same. ASSUMED: in the file of a camera that follows a bone the eye says nothing that the middle does not say; what
    /// MMD draws of files where it does was not recorded.
    /// </summary>
    public static PmmDocument Read(PmmDocument document) => !IsEditingModel(document) ? document
        : document.CameraNow is var now && now.Follow.IsBone ? document with { CameraNow = now with { Eye = now.Position } }
        : document with { CameraNow = now with { Eye = now.Eye - AsSeen(now.Position, RotationOf(now.Angle)) } };

    /// <summary>The eye as it stands in the file while a model is edited.</summary>
    public static Vector3 EyeOf(in CameraValues view) => AsSeen(view.Target, view.Rotation) - new Vector3(0, 0, view.Distance);

    /// <summary>What is to be seen with these values, of a camera that follows no bone.</summary>
    /// <param name="now">With the eye as this program has it. Beside the line to the middle it moves the target: recorded with sample 2, which was saved in camera mode.</param>
    /// <param name="viewAngle">In degrees.</param>
    public static CameraValues ViewOf(PmmCameraNow now, float viewAngle)
    {
        var rotation = RotationOf(now.Angle);
        return new CameraValues(
            (now.Eye.X, now.Eye.Y) == (0, 0) ? now.Position : now.Position + Vector3.Transform(now.Eye with { Z = 0 }, MmdAssumptions.CameraTurn(rotation)),
            -now.Eye.Z, rotation, viewAngle * MathF.PI / 180, MmdAssumptions.IsPerspective(now.IsPerspectiveOff));
    }

    /// <summary>Files hold X the other way round, as recordings of stage 1 show.</summary>
    public static Vector3 RotationOf(Vector3 angle) => new(-angle.X, angle.Y, angle.Z);

    /// <summary>A place of the scene, turned as the picture has it.</summary>
    private static Vector3 AsSeen(Vector3 place, Vector3 rotation) => Vector3.Transform(place, Matrix4x4.Transpose(MmdAssumptions.CameraTurn(rotation)));
}
