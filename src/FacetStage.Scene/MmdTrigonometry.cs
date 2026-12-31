namespace FacetStage.Scene;

/// <summary>
/// Sine, cosine and their inverses in single precision, to the last bit as MMD gets them. IK that is nearly at its goal makes a visible
/// turn out of a difference in the last bit, and <see cref="MathF"/> gives different last bits on different computers.
/// <para>
/// All follow from published formulas: the series of sine and cosine up to the 9th and 10th power, and the polynomials of the arccosine
/// that AMD has published for its math library (see THIRD-PARTY-NOTICES.md). Each was compared with 20 million values of the C library that MMD is linked to.
/// <see cref="Exact"/> and <see cref="Angle"/> are for the places where MMD has the number nearest to the right one.
/// </para>
/// <para>Only sums, products, quotients and roots are used, which every computer rounds in the same way.</para>
/// </summary>
internal static class MmdTrigonometry
{
    /// <summary>A quarter turn in two parts, so that taking some of them away loses nothing.</summary>
    private const double Quarter = 1.57079632673412561417e+00, QuarterRest = 6.07710050650619224932e-11;

    /// <summary>Below this the series ends with the third power.</summary>
    private const double Tiny = 1.0 / 128;

    /// <summary>Beyond this many radians quarter turns can no longer be counted.</summary>
    private const double Farthest = 1e9;

    /// <returns>0 when the angle is no number or beyond 1e9.</returns>
    public static float Sin(float angle)
    {
        double x = angle, size = Math.Abs(x);
        if (size <= Math.PI / 4)
        {
            return (float)(size < Tiny ? x - (x * x * x * (1.0 / 6)) : SineSeries(x));
        }

        var (rest, quarters) = Reduce(size);
        var sine = (quarters & 1) == 0 ? SineSeries(rest) : CosineSeries(rest);
        return (float)(quarters >= 2 == x < 0 ? sine : -sine);
    }

    /// <returns>1 when the angle is no number or beyond 1e9.</returns>
    public static float Cos(float angle)
    {
        var size = Math.Abs((double)angle);
        if (size <= Math.PI / 4)
        {
            return (float)CosineSeries(size);
        }

        var (rest, quarters) = Reduce(size);
        var cosine = (quarters & 1) == 0 ? CosineSeries(rest) : SineSeries(rest);
        return (float)(quarters is 1 or 2 ? -cosine : cosine);
    }

    /// <param name="cosine">From -1 to 1; the caller has to see to that. Everything else gives no number.</param>
    public static float Acos(float cosine)
    {
        if (MathF.Abs(cosine) == 1)
        {
            return cosine > 0 ? 0 : MathF.PI;
        }

        if (MathF.Abs(cosine) < 0.5f)
        {
            return (float)((Math.PI / 2) - ((double)cosine + (cosine * ArcRest(cosine * cosine))));
        }

        var square = 0.5f * (1 - MathF.Abs(cosine));
        var root = MathF.Sqrt(square);
        var more = root * ArcRest(square);
        if (cosine < 0)
        {
            return (float)(Math.PI - (2 * ((double)root + more)));
        }

        var (head, tail) = Split(root, square);
        return (2 * head) + ((2 * tail) + (2 * root * ArcRest(square)));
    }

    /// <param name="sine">As for <see cref="Acos"/>.</param>
    public static float Asin(float sine)
    {
        const float half = 1.5707963705f, eighth = 7.8539812565e-01f, tailOfHalf = 7.5497894159e-08f;
        var size = MathF.Abs(sine);
        if (size < 1.0f / 8192)
        {
            return sine;
        }

        float angle;
        if (size == 1)
        {
            angle = half;
        }
        else if (size < 0.5f)
        {
            angle = size + (size * ArcRest(size * size));
        }
        else
        {
            var square = 0.5f * (1 - size);
            var root = MathF.Sqrt(square);
            var (head, tail) = Split(root, square);
            var less = (2 * root * ArcRest(square)) - (tailOfHalf - (2 * tail));
            angle = eighth - (less - (eighth - (2 * head)));
        }

        return sine < 0 ? -angle : angle;
    }

    /// <summary>Sine and cosine rounded to the nearest number.</summary>
    /// <returns>As <see cref="Sin"/> and <see cref="Cos"/> when the angle is no number or beyond 1e9.</returns>
    public static (float Sine, float Cosine) Exact(float angle)
    {
        var (sine, cosine) = Precise(Math.Abs((double)angle));
        return ((float)(angle < 0 ? -sine : sine), (float)cosine);
    }

    /// <summary>The angle from -pi to pi that has this sine and cosine, or any multiple of both, rounded to the nearest number.</summary>
    /// <param name="sine">Finite, like the other; otherwise the result is no number.</param>
    public static float Angle(float sine, float cosine)
    {
        double y = Math.Abs((double)sine), x = cosine, radius = Math.Sqrt((x * x) + (y * y));
        if (radius == 0)
        {
            return MathF.CopySign(float.IsNegative(cosine) ? MathF.PI : 0, sine);
        }

        // From the angle in single precision, the little that is missing.
        double about = Acos((float)(x / radius));
        var (s, c) = Precise(about);
        var rest = ((y * c) - (x * s)) / radius;
        return MathF.CopySign((float)(about + rest + (rest * rest * rest / 6)), sine);
    }

    /// <summary>With all powers that matter in double precision.</summary>
    /// <param name="size">At least 0.</param>
    private static (double Sine, double Cosine) Precise(double size)
    {
        var (x, quarters) = Reduce(size);
        var z = x * x;
        var sine = 1.0;
        for (var n = 17; n > 1; n -= 2)
        {
            sine = 1 - (z / (n * (n - 1)) * sine);
        }

        var cosine = 1.0;
        for (var n = 16; n > 0; n -= 2)
        {
            cosine = 1 - (z / (n * (n - 1)) * cosine);
        }

        sine *= x;
        return quarters switch { 0 => (sine, cosine), 1 => (cosine, -sine), 2 => (-sine, -cosine), _ => (-cosine, sine) };
    }

    /// <summary>The angle from 0 to a quarter turn either way, and in which quarter it is.</summary>
    private static (double Left, int Quarters) Reduce(double size)
    {
        if (!(size < Farthest))    // also when it is no number
        {
            return (0, 0);
        }

        var count = (int)((size * (2 / Math.PI)) + 0.5);
        return (size - (count * Quarter) - (count * QuarterRest), count & 3);
    }

    private static double SineSeries(double x)
    {
        var z = x * x;
        return x + (x * z * ((-1.0 / 6) + (z * ((1.0 / 120) + (z * ((-1.0 / 5040) + (z * (1.0 / 362880))))))));
    }

    private static double CosineSeries(double x)
    {
        var z = x * x;
        return (1 - (0.5 * z)) + (z * z * ((1.0 / 24) + (z * ((-1.0 / 720) + (z * ((1.0 / 40320) + (z * (-1.0 / 3628800))))))));
    }

    /// <summary>What the arcsine of x is more than x, as a part of x.</summary>
    /// <param name="r">x * x, at most a quarter.</param>
    private static float ArcRest(float r) =>
        r * (0.184161606965100694821398249421f
            + ((-0.0565298683201845211985026327361f + ((-0.0133819288943925804214011424456f - (0.00396137437848476485201154797087f * r)) * r)) * r))
        / (1.10496961524520294485512696706f - (0.836411276854206731913362287293f * r));

    /// <summary>The root in two parts, of which the first squares without rounding.</summary>
    private static (float Head, float Tail) Split(float root, float square)
    {
        var head = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(root) & unchecked((int)0xffff0000));
        return (head, (square - (head * head)) / (root + head));
    }
}
