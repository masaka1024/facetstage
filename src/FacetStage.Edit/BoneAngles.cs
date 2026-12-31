using System.Numerics;

namespace FacetStage.Edit;

/// <summary>
/// The three angles in degrees that MMD's panel shows for the turn of a bone. The bone turns about Z first, then X, then Y, and Y and Z count the other way round than in the file: confirmed by
/// the recording pose_numbers, where 20, 30 and 40 were typed, and by the angles beside the bones in parent_none and parent_keep. X lies between -90 and 90 degrees, the others between -180
/// and 180.
/// </summary>
public static class BoneAngles
{
    private const double Degree = Math.PI / 180;

    /// <summary>So near to 90 degrees Y and Z turn about the same axis. Then Z is 0 and Y has it all. ASSUMED: which of them MMD takes.</summary>
    private const double Upright = 1e-5;

    /// <param name="turn">Of any length; without one there is no angle.</param>
    public static Vector3 Of(Quaternion turn)
    {
        // Doubles, as the last bits decide near 90 degrees.
        var length = Math.Sqrt(((double)turn.X * turn.X) + ((double)turn.Y * turn.Y) + ((double)turn.Z * turn.Z) + ((double)turn.W * turn.W));
        if (length == 0)
        {
            return Vector3.Zero;
        }

        var (x, y, z, w) = (turn.X / length, turn.Y / length, turn.Z / length, turn.W / length);
        var (sine, cosine) = (2 * ((x * z) + (w * y)), 1 - (2 * ((x * x) + (y * y))));
        var flat = Math.Sqrt((sine * sine) + (cosine * cosine));

        // Not from the sine alone, which hardly changes near 90 degrees.
        var pitch = Math.Atan2(2 * ((w * x) - (y * z)), flat);
        return flat < Upright
            ? Shown(pitch, 2 * Math.Atan2(y, w), 0)
            : Shown(pitch, Math.Atan2(sine, cosine), Math.Atan2(2 * ((x * y) + (w * z)), 1 - (2 * ((x * x) + (z * z)))));

        static Vector3 Shown(double pitch, double yaw, double roll) => new(Round(pitch), Round(-yaw), Round(-roll));

        // Without a minus before a zero, and once around is nothing.
        static float Round(double angle) => (float)Math.IEEERemainder(angle / Degree, 360) + 0f;
    }

    public static Quaternion Turn(Vector3 degrees)
    {
        var (sinX, cosX) = Math.SinCos(degrees.X * Degree / 2);
        var (sinY, cosY) = Math.SinCos(-degrees.Y * Degree / 2);
        var (sinZ, cosZ) = Math.SinCos(-degrees.Z * Degree / 2);
        return new Quaternion(
            (float)((cosY * sinX * cosZ) + (sinY * cosX * sinZ)), (float)((sinY * cosX * cosZ) - (cosY * sinX * sinZ)),
            (float)((cosY * cosX * sinZ) - (sinY * sinX * cosZ)), (float)((cosY * cosX * cosZ) + (sinY * sinX * sinZ)));
    }

    /// <summary>What a turn has of an axis: the turn about that alone which is nearest to it.</summary>
    /// <param name="axis">Of length 1.</param>
    /// <returns>None when it has nothing of it.</returns>
    public static Quaternion About(Quaternion turn, Vector3 axis)
    {
        var along = Vector3.Dot(new Vector3(turn.X, turn.Y, turn.Z), axis);
        return new Quaternion(axis * along, turn.W) is var part && part.LengthSquared() > 1e-12f ? Quaternion.Normalize(part) : Quaternion.Identity;
    }
}
