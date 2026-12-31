using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>
/// How MMD looks at the scene from the light for its self shadow. Found from the matrices that MMD gave its shaders in
/// recordings with three cameras and two lights, which these formulas repeat to 1e-6: x and y are turned so that the camera
/// looks along +y, and the map starts at the camera and gets coarser with the distance from it.
/// </summary>
internal static class LightMatrices
{
    /// <summary>
    /// How much of the scene the map shows, for MMD's shadow range as it is stored in motions. Measured in the matrices with 0.01125, the usual one;
    /// that it follows the range was then seen in pictures with 0.09 and 0.03.
    /// </summary>
    private const float Range = 2;

    /// <summary>Depth of the map for one unit, also for the shadow range. The matrices have 0.0016875 with the usual one; kept constant, frame 300 of sample 3 is over the limit (worst block 14.3).</summary>
    private const float Depth = 0.15f;

    /// <summary>The light's place is so many times its direction, as it was entered, away from the camera.</summary>
    private const float Distance = 50;

    /// <summary>z along the light, y as near as possible to where the camera looks, the light's place at the origin.</summary>
    public static Matrix4x4 View(Light light, Camera camera)
    {
        var z = light.Direction;
        var forward = new Vector3(camera.View.M13, camera.View.M23, camera.View.M33);
        var across = Vector3.Cross(forward, z);

        // Looking exactly along the light leaves y open; what MMD does then was not recorded.
        var x = Vector3.Normalize(across.Length() > 1e-4f ? across : Vector3.Cross(MathF.Abs(z.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ, z));
        var y = Vector3.Cross(z, x);
        return Matrix4x4.CreateTranslation((z * (Distance * light.Length)) - camera.Position) * new Matrix4x4(
            x.X, y.X, z.X, 0,
            x.Y, y.Y, z.Y, 0,
            x.Z, y.Z, z.Z, 0,
            0, 0, 0, 1);
    }

    /// <summary>
    /// From there to clip space: a box in which things get smaller with y, so that near ones have more of the map. In mode 2
    /// the box is smaller and the effect stronger.
    /// </summary>
    /// <param name="distance">The shadow range as motions store it.</param>
    public static Matrix4x4 Projection(ShadowMode mode, float distance)
    {
        var (scale, slope) = mode == ShadowMode.Mode2 ? (Range * distance * 1.5f, 1f) : (Range * distance, 0.5f);

        // Before the division: y runs from -1 at the camera, w = 1 + slope * (y + 1), and z has 0.5 * (w - 1) added.
        return new Matrix4x4(
            scale, 0, 0, 0,
            0, scale, scale * slope / 2, scale * slope,
            0, 0, Depth * distance, 0,
            0, -1, 0, 1);
    }
}
