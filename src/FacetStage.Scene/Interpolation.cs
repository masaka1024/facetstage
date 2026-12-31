using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>What MMD does between two keys. At the ends the result is exactly the key's own value.</summary>
public static class Interpolation
{
    /// <summary>How often MMD halves the time that it still has to search.</summary>
    private const int Halvings = 12;

    private const int Largest = 127;

    /// <summary>
    /// The part of the way that is done after the part <paramref name="t"/> of the time, both from 0 to 1. The curve goes from
    /// (0, 0) to (1, 1), its control points are given in 127ths; what is larger in a damaged file counts as 127.
    /// <para>
    /// MMD does not solve the curve exactly, and this does the same: it begins in the middle and goes 12 times half as far as before
    /// to the side where the time is. The rates of all curves in the recordings of move_basic, move_basic_60, camera, camera_60 and the
    /// samples are met by that to a millionth or as exactly as their matrices are. A curve that is straight passes the time on as it is.
    /// </para>
    /// </summary>
    /// <param name="unit">What one of the 127 is: <see cref="MmdAssumptions.BoneCurveUnit"/> or <see cref="MmdAssumptions.CameraCurveUnit"/>.</param>
    public static float Bezier(byte x1, byte y1, byte x2, byte y2, float t, double unit)
    {
        if (!(t > 0))    // also when it is no number
        {
            return 0;
        }

        if (t >= 1 || (x1 == y1 && x2 == y2))
        {
            return Math.Min(t, 1);
        }

        if (unit == MmdAssumptions.BoneCurveUnit)
        {
            return BoneBezier(Math.Min((int)x1, Largest), Math.Min((int)y1, Largest), Math.Min((int)x2, Largest), Math.Min((int)y2, Largest), t);
        }

        var (a, b) = (Math.Min((int)x1, Largest) * unit, Math.Min((int)x2, Largest) * unit);
        var (at, step) = (0.5, 0.25);
        for (var i = 0; i < Halvings; i++)
        {
            var off = Value(a, b, at) - t;
            if (off == 0)
            {
                break;
            }

            at += off < 0 ? step : -step;
            step /= 2;
        }

        return (float)Value(Math.Min((int)y1, Largest) * unit, Math.Min((int)y2, Largest) * unit, at);
    }

    /// <param name="unit">See <see cref="Bezier"/>.</param>
    public static float Along(KeyCurve curve, float t, double unit) => Bezier(curve.X1, curve.Y1, curve.X2, curve.Y2, t, unit);

    public static float Mix(float a, float b, float rate) => a == b || rate <= 0 ? a : rate >= 1 ? b : a + ((b - a) * rate);

    public static Vector3 Mix(Vector3 a, Vector3 b, float rate) => new(Mix(a.X, b.X, rate), Mix(a.Y, b.Y, rate), Mix(a.Z, b.Z, rate));

    /// <summary>Turns at a constant speed.</summary>
    public static Quaternion Turn(Quaternion a, Quaternion b, float rate) => rate <= 0 ? a : rate >= 1 ? b : MmdMath.Between(a, b, rate);

    /// <summary>
    /// The same search with the curves of bones, for which MMD calculates in single precision. All rates that the recordings of move_basic
    /// show are met to the last bit.
    /// </summary>
    private static float BoneBezier(float x1, float y1, float x2, float y2, float t)
    {
        var (at, step) = (0.5f, 0.25f);
        for (var i = 0; i < Halvings; i++)
        {
            var off = BoneValue(x1, x2, at) - t;
            if (off == 0)
            {
                break;
            }

            at += off < 0 ? step : -step;
            step /= 2;
        }

        return BoneValue(y1, y2, at);
    }

    /// <param name="a">In 127ths, like the other one.</param>
    private static float BoneValue(float a, float b, float at)
    {
        const float unit = (float)(3 * MmdAssumptions.BoneCurveUnit);
        var rest = 1 - at;
        return (rest * rest * at * a * unit) + (rest * at * at * b * unit) + (at * at * at);
    }

    /// <summary>The curve with the ends 0 and 1 and the control points a and b.</summary>
    private static double Value(double a, double b, double at) => ((((1 + (3 * a) - (3 * b)) * at) + (3 * b) - (6 * a)) * at + (3 * a)) * at;
}
