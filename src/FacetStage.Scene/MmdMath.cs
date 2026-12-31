using System.Numerics;
using System.Runtime.Intrinsics;

namespace FacetStage.Scene;

/// <summary>
/// The arithmetic of bones, in single precision and in the order in which MMD calculates. <see cref="System.Numerics"/> gives the same
/// but for the last bits; IK that is nearly at its goal would turn differently then.
/// Vectors are rows: what is on the left acts first.
/// </summary>
internal static class MmdMath
{
    /// <summary>MMD's 2 pi, which it takes from an angle to go the other way round.</summary>
    private const float FullTurn = 6.28f;

    public static Matrix4x4 Matrix(in Quaternion q)
    {
        var (x, y, z, w) = (q.X, q.Y, q.Z, q.W);
        return new Matrix4x4(
            1 - (2 * y * y) - (2 * z * z), 2 * ((x * y) + (z * w)), 2 * ((x * z) - (y * w)), 0,
            2 * ((x * y) - (z * w)), 1 - (2 * x * x) - (2 * z * z), 2 * ((y * z) + (x * w)), 0,
            2 * ((x * z) + (y * w)), 2 * ((y * z) - (x * w)), 1 - (2 * x * x) - (2 * y * y), 0,
            0, 0, 0, 1);
    }

    /// <summary>The turn of a matrix that only turns: with W above 0, or, when that would be small, with the largest of the others above 0.</summary>
    public static Quaternion Turn(in Matrix4x4 m)
    {
        var trace = m.M11 + m.M22 + m.M33;
        if (trace > 0)
        {
            var (large, part) = Large(trace + 1);
            return new Quaternion((m.M23 - m.M32) * part, (m.M31 - m.M13) * part, (m.M12 - m.M21) * part, large);
        }

        if (m.M11 >= m.M22 && m.M11 >= m.M33)
        {
            var (large, part) = Large(((m.M11 - m.M22) - m.M33) + 1);
            return new Quaternion(large, (m.M12 + m.M21) * part, (m.M13 + m.M31) * part, (m.M23 - m.M32) * part);
        }

        if (m.M22 >= m.M33)
        {
            var (large, part) = Large(((m.M22 - m.M11) - m.M33) + 1);
            return new Quaternion((m.M12 + m.M21) * part, large, (m.M23 + m.M32) * part, (m.M31 - m.M13) * part);
        }
        else
        {
            var (large, part) = Large((m.M33 - (m.M11 + m.M22)) + 1);
            return new Quaternion((m.M13 + m.M31) * part, (m.M23 + m.M32) * part, large, (m.M12 - m.M21) * part);
        }

        static (float Large, float Part) Large(float square)
        {
            var root = MathF.Sqrt(square);
            return (root * 0.5f, 0.5f / root);
        }
    }

    public static Matrix4x4 TurnAboutX(float angle)
    {
        var (sine, cosine) = MmdTrigonometry.Exact(angle);
        return new Matrix4x4(1, 0, 0, 0, 0, cosine, sine, 0, 0, -sine, cosine, 0, 0, 0, 0, 1);
    }

    public static Matrix4x4 TurnAboutY(float angle)
    {
        var (sine, cosine) = MmdTrigonometry.Exact(angle);
        return new Matrix4x4(cosine, 0, -sine, 0, 0, 1, 0, 0, sine, 0, cosine, 0, 0, 0, 0, 1);
    }

    public static Matrix4x4 TurnAboutZ(float angle)
    {
        var (sine, cosine) = MmdTrigonometry.Exact(angle);
        return new Matrix4x4(cosine, sine, 0, 0, -sine, cosine, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
    }

    /// <summary>The first one acts first.</summary>
    public static Matrix4x4 Multiply(in Matrix4x4 a, in Matrix4x4 b)
    {
        Matrix4x4 r = default;
        r.X = Row(a.M11, a.M12, a.M13, b);
        r.Y = Row(a.M21, a.M22, a.M23, b);
        r.Z = Row(a.M31, a.M32, a.M33, b);
        r.W = Row(a.M41, a.M42, a.M43, b) + b.W;
        return r;
    }

    public static Vector3 Transform(Vector3 point, in Matrix4x4 m) => (Row(point.X, point.Y, point.Z, m) + m.W).AsVector3();

    /// <summary>The matrix of a bone for what hangs on it: around its place, moved, and then what its parent does.</summary>
    /// <param name="turn">Without movement.</param>
    public static Matrix4x4 Skin(Vector3 position, Vector3 shift, Matrix4x4 turn, in Matrix4x4 above)
    {
        turn.Translation = Row(-position.X, -position.Y, -position.Z, turn).AsVector3() + shift + position;
        return Multiply(turn, above);
    }

    public static Vector3 Unit(Vector3 v)
    {
        var (x, y, z) = (v.X * v.X, v.Y * v.Y, v.Z * v.Z);
        return new Vector3(v.X * (1 / MathF.Sqrt((x + y) + z)), v.Y * (1 / MathF.Sqrt((y + z) + x)), v.Z * (1 / MathF.Sqrt((z + x) + y)));
    }

    public static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static Vector3 Cross(Vector3 a, Vector3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    /// <summary>A direction as the axes of a matrix see it that only turns and moves.</summary>
    public static Vector3 Into(in Matrix4x4 m, Vector3 v) => new(
        (v.X * m.M11) + (v.Y * m.M12) + (v.Z * m.M13), (v.X * m.M21) + (v.Y * m.M22) + (v.Z * m.M23), (v.X * m.M31) + (v.Y * m.M32) + (v.Z * m.M33));

    /// <param name="axis">Of length 1.</param>
    public static Quaternion About(Vector3 axis, float angle)
    {
        var half = angle * 0.5f;
        var sine = MmdTrigonometry.Sin(half);
        return new Quaternion(axis.X * sine, axis.Y * sine, axis.Z * sine, MmdTrigonometry.Cos(half));
    }

    /// <summary>One turn after another: <paramref name="b"/> acts first, as with the operator.</summary>
    public static Quaternion Multiply(Quaternion a, Quaternion b) => new(
        (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y) + (a.W * b.X), -(a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X) + (a.W * b.Y),
        (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W) + (a.W * b.Z), -(a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z) + (a.W * b.W));

    /// <summary>From one turn to the other at a constant speed, the shorter way round.</summary>
    public static Quaternion Between(Quaternion a, Quaternion b, float rate)
    {
        var dot = (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W);
        var sign = dot < 0 ? -1f : 1f;
        dot = MathF.Abs(dot);
        if (dot > 1)
        {
            dot = 0.999999f;    // MMD does so when rounding made it more than 1; it shows in the last bits
        }

        if (1 - dot <= 1e-8f)
        {
            return a;
        }

        var whole = MmdTrigonometry.Acos(dot);
        var part = 1 / MmdTrigonometry.Sin(whole);
        var u = MmdTrigonometry.Sin((1 - rate) * whole) * part;
        var v = sign * (MmdTrigonometry.Sin(rate * whole) * part);
        return new Quaternion((a.X * u) + (b.X * v), (a.Y * u) + (b.Y * v), (a.Z * u) + (b.Z * v), (a.W * u) + (b.W * v));
    }

    /// <summary>
    /// The same axis with <paramref name="rate"/> times the angle. The rate can be negative or more than 1. The angle is taken from the matrix of
    /// the turn; more than 180 degrees count as the way back. What cannot be calculated is no turn.
    /// </summary>
    /// <param name="turn">Of length 1.</param>
    public static Quaternion Part(Quaternion turn, float rate)
    {
        turn = Turn(Matrix(turn));
        var length = MathF.Sqrt((turn.X * turn.X) + (turn.Y * turn.Y) + (turn.Z * turn.Z));
        var angle = 2 * MmdTrigonometry.Acos(Math.Clamp(turn.W, -1, 1));
        if (!(length > 0) || !float.IsFinite(angle * rate))
        {
            return Quaternion.Identity;
        }

        var half = (angle > MathF.PI ? angle - FullTurn : angle) * rate * 0.5f;
        var part = MmdTrigonometry.Sin(half) / length;
        return new Quaternion(turn.X * part, turn.Y * part, turn.Z * part, MmdTrigonometry.Cos(half));
    }

    private static Vector4 Row(float x, float y, float z, in Matrix4x4 m) => ((m.X * x) + (m.Y * y)) + (m.Z * z);

    /// <summary>
    /// Whether the length of a turn is 1 but for the rounding of a file, which stays, as in MMD. Anything else would make all bones below larger or smaller.
    /// </summary>
    public static bool IsTurn(Quaternion q) => MathF.Abs(q.LengthSquared() - 1) < 2e-4f;
}
