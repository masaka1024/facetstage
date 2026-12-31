using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>The two control points of an interpolation curve, from 0 to 127. The curve belongs to the key at its end.</summary>
public readonly record struct KeyCurve(byte X1, byte Y1, byte X2, byte Y2);

/// <summary>What each of a bone's curves is for, in the order of the bytes.</summary>
public enum BoneCurve { X, Y, Z, Rotation }

/// <summary>What each of the camera's curves is for, in the order of the bytes.</summary>
public enum CameraCurve { X, Y, Z, Rotation, Distance, ViewAngle }

/// <summary>
/// Finds the curves in the bytes that the keys hold as they stand in the files, and puts them there. This is the only place that knows the order.
/// Confirmed by recordings of MMD in which every curve is another one: the order of the two enums above and that within one curve, for a bone by
/// move_basic, 右髪ＩＫ, frames 0 to 60, and for the camera by camera, frames 170 to 230.
/// </summary>
public static class KeyCurves
{
    /// <summary>PMM, 16 bytes: x1 y1 x2 y2 for each curve.</summary>
    public static KeyCurve Of(PmmBoneKey key, BoneCurve curve) => Pmm(key.Interpolation.AsSpan(), (int)curve);

    /// <summary>PMM, 24 bytes: x1 y1 x2 y2 for each curve.</summary>
    public static KeyCurve Of(PmmCameraKey key, CameraCurve curve) => Pmm(key.Interpolation.AsSpan(), (int)curve);

    /// <summary>
    /// VMD, 64 bytes: a row of 16 for each curve, with x1, y1, x2, y2 at every fourth byte. The first row alone holds all of
    /// them too, but MMD writes "physics off" over its third and fourth byte.
    /// </summary>
    public static KeyCurve Of(VmdBoneKey key, BoneCurve curve)
    {
        var row = key.Interpolation.AsSpan(16 * (int)curve, 16);
        return new KeyCurve(row[0], row[4], row[8], row[12]);
    }

    /// <summary>VMD, 24 bytes: x1 x2 y1 y2 for each curve, other than in PMM.</summary>
    public static KeyCurve Of(VmdCameraKey key, CameraCurve curve)
    {
        var bytes = key.Interpolation.AsSpan(4 * (int)curve, 4);
        return new KeyCurve(bytes[0], bytes[2], bytes[1], bytes[3]);
    }

    /// <summary>The bytes for a key of a PMM.</summary>
    /// <param name="curves">One for each <see cref="BoneCurve"/> or each <see cref="CameraCurve"/>, in that order.</param>
    public static ImmutableArray<byte> ToPmm(params ReadOnlySpan<KeyCurve> curves)
    {
        var bytes = ImmutableArray.CreateBuilder<byte>(4 * curves.Length);
        foreach (var curve in curves)
        {
            bytes.AddRange(curve.X1, curve.Y1, curve.X2, curve.Y2);
        }

        return bytes.MoveToImmutable();
    }

    /// <summary>
    /// The 64 bytes for a bone's key of a VMD. The first row has x1 of all four curves, then y1, x2 and y2; each further row is the
    /// one above without its first byte. MMD leaves rubbish at their ends, here there are zeros.
    /// </summary>
    /// <param name="curves">One for each <see cref="BoneCurve"/>, in that order.</param>
    public static ImmutableArray<byte> ToVmdBone(ReadOnlySpan<KeyCurve> curves, bool isPhysicsOff)
    {
        const int size = 16;
        var bytes = new byte[size * 4];
        for (var i = 0; i < 4; i++)
        {
            (bytes[i], bytes[4 + i], bytes[8 + i], bytes[12 + i]) = (curves[i].X1, curves[i].Y1, curves[i].X2, curves[i].Y2);
        }

        for (var row = 1; row < 4; row++)
        {
            bytes.AsSpan(row, size - row).CopyTo(bytes.AsSpan(size * row));
        }

        (bytes[2], bytes[3]) = isPhysicsOff ? VmdBoneKey.PhysicsOff : ((byte)0, (byte)0);
        return [.. bytes];
    }

    /// <summary>The 24 bytes for a camera's key of a VMD.</summary>
    /// <param name="curves">One for each <see cref="CameraCurve"/>, in that order.</param>
    public static ImmutableArray<byte> ToVmdCamera(ReadOnlySpan<KeyCurve> curves)
    {
        var bytes = ImmutableArray.CreateBuilder<byte>(4 * curves.Length);
        foreach (var curve in curves)
        {
            bytes.AddRange(curve.X1, curve.X2, curve.Y1, curve.Y2);
        }

        return bytes.MoveToImmutable();
    }

    private static KeyCurve Pmm(ReadOnlySpan<byte> bytes, int curve)
    {
        bytes = bytes.Slice(4 * curve, 4);
        return new KeyCurve(bytes[0], bytes[1], bytes[2], bytes[3]);
    }
}
