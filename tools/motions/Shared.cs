using System.Globalization;
using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Motions;

/// <summary>Short forms for the scenes, and the tables that tell how to read an answer from a recording.</summary>
internal static class Shared
{
    // Four curves that differ clearly from each other all the way.
    public static readonly Curve A = new(127, 0, 127, 0);
    public static readonly Curve B = new(0, 127, 0, 127);
    public static readonly Curve C = new(127, 0, 0, 127);
    public static readonly Curve D = new(0, 60, 127, 67);

    // And four whose two control points are not mirror images, so that a swap of the points or of x and y shows.
    public static readonly Curve E = new(10, 50, 90, 60);
    public static readonly Curve F = new(40, 5, 60, 120);
    public static readonly Curve G = new(64, 0, 127, 64);
    public static readonly Curve H = new(0, 64, 64, 127);

    public static readonly (string Name, Curve Curve)[] All =
        [("A", A), ("B", B), ("C", C), ("D", D), ("E", E), ("F", F), ("G", G), ("H", H)];

    public static BoneKey Move(int frame, float x, float y, float z) => new(frame, new Vector3(x, y, z), Quaternion.Identity);

    public static BoneKey Turn(int frame, Vector3 axis, float degrees) => new(frame, Vector3.Zero, Around(axis, degrees));

    /// <summary>Not brought into the shorter half: beyond 180 degrees w is negative, as MMD's own sum of turns would give.</summary>
    public static Quaternion Around(Vector3 axis, float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), Radians(degrees));

    public static float Radians(float degrees) => degrees * MathF.PI / 180;

    /// <summary>For each curve the part of the way after some frames between two keys, as MMD calculates it.</summary>
    /// <param name="unit">Of a bone's curves or of the camera's, see <see cref="MmdAssumptions"/>.</param>
    public static string CurveTable(string curves, double unit, int start, int length, params int[] after)
    {
        var lines = new List<string> { "  フレーム  " + string.Join("  ", curves.Select(c => $"   {c}   ")) };
        lines.AddRange(after.Select(n => $"  {start + n,6}    " + string.Join("  ", curves.Select(c =>
        {
            var (x1, y1, x2, y2) = All.First(a => a.Name == c.ToString()).Curve;
            return Interpolation.Bezier(x1, y1, x2, y2, (float)n / length, unit).ToString("F4", CultureInfo.InvariantCulture).PadLeft(7);
        }))));
        return string.Join("\n", lines);
    }
}

/// <summary>A project to write, with what the person who records needs to know.</summary>
/// <param name="Notes">What happens at which frame and how to read the open questions.</param>
/// <param name="Emm">The assignments of effects, or null for none.</param>
/// <param name="Images">Frames whose pictures are recorded.</param>
public sealed record TestProject(string Name, Project Project, string Notes, string? Emm = null, bool WriteVmd = false, params int[] Images);
