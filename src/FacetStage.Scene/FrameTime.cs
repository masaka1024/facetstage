namespace FacetStage.Scene;

/// <summary>
/// The only place that turns seconds into frames, for recordings and for playing. A time in seconds is hardly ever exact: 63 / 30
/// as a float comes back as 62.99999, which would still have the camera, the visibility and the parents of the key before.
/// </summary>
public static class FrameTime
{
    public const int PerSecond = 30;

    /// <summary>Rounding below a thousandth of a frame, or two steps of a large float.</summary>
    private const double Tolerance = 3e-5, RelativeTolerance = 2.4e-7;

    /// <summary>Frames from the start. A time that is a whole or half frame but for rounding is exactly that frame.</summary>
    public static float ToFrames(double seconds)
    {
        var frames = seconds * PerSecond;
        var nearest = Math.Round(frames * 2) / 2;
        return (float)(IsSame(seconds, nearest / PerSecond) ? nearest : frames);
    }

    public static float ToSeconds(float frame) => frame / PerSecond;

    /// <summary>Whether two times in seconds differ only by rounding.</summary>
    public static bool IsSame(double a, double b) => Math.Abs(a - b) <= Math.Max(Tolerance, Math.Abs(a) * RelativeTolerance);
}
