using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// Where the user looks from, moved with the mouse as in MMD: the scene follows the mouse, whether it is turned, moved or
/// brought nearer. Whatever is done, all numbers stay finite.
/// </summary>
/// <param name="Rotation">Radians, as <see cref="Camera"/> has them.</param>
internal readonly record struct ViewPoint(Vector3 Target, float Distance, Vector3 Rotation, float FieldOfView)
{
    /// <summary>For one pixel of the mouse.</summary>
    private const float Turn = 0.3f * MathF.PI / 180;

    /// <summary>For one notch of the wheel, as a part of the distance.</summary>
    private const float Step = 0.1f;

    /// <summary>Close to the target the steps no longer get smaller, so that the camera can go through it, as in MMD.</summary>
    private const float SmallestReach = 5;

    /// <summary>Half of what the camera can see.</summary>
    private const float Farthest = 50_000;

    public static ViewPoint Of(Camera camera) => new(camera.Target, camera.Distance, camera.Rotation, camera.FieldOfView);

    /// <param name="dx">To the right, in pixels.</param>
    /// <param name="dy">Down.</param>
    public ViewPoint Rotated(float dx, float dy) =>
        this with { Rotation = new Vector3(Wrap(Rotation.X + (dy * Turn)), Wrap(Rotation.Y - (dx * Turn)), Rotation.Z) };

    /// <summary>What is at the distance of the target stays under the mouse.</summary>
    /// <param name="height">Of the picture.</param>
    public ViewPoint Moved(float dx, float dy, int height)
    {
        var view = ToCamera(1, 1).View;
        var pixel = 2 * Reach * MathF.Tan(FieldOfView / 2) / Math.Max(height, 1);
        var target = Target + (((new Vector3(view.M12, view.M22, view.M32) * dy) - (new Vector3(view.M11, view.M21, view.M31) * dx)) * pixel);
        return this with { Target = Vector3.Clamp(target, new Vector3(-Farthest), new Vector3(Farthest)) };
    }

    /// <param name="notches">Of the wheel; forwards brings the scene nearer.</param>
    public ViewPoint Zoomed(float notches) => this with { Distance = Math.Clamp(Distance - (notches * Step * Reach), -Farthest, Farthest) };

    public Camera ToCamera(int width, int height) => new(Target, Distance, Rotation, FieldOfView, (float)width / height);

    private float Reach => Math.Max(Math.Abs(Distance), SmallestReach);

    private static float Wrap(float angle) => MathF.IEEERemainder(angle, MathF.Tau);
}
