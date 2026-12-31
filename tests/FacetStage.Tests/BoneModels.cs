using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Small models for the tests of bones, and what those tests measure.</summary>
internal static class BoneModels
{
    public static Bone Bone(string name, Vector3 position, int parent = -1, int layer = 0) => new() { Name = name, Position = position, Parent = parent, Layer = layer };

    public static Bone Append(this Bone bone, int source, float rate, BoneFlags what = BoneFlags.AppendRotation)
    {
        (bone.AppendParent, bone.AppendRate) = (source, rate);
        bone.Flags |= what;
        return bone;
    }

    public static Bone Ik(this Bone bone, int target, int loops, float limit, params IkLink[] links)
    {
        bone.Ik = new IkData { Target = target, LoopCount = loops, LimitAngle = limit, Links = links };
        bone.Flags |= BoneFlags.Ik;
        return bone;
    }

    public static IkLink Free(int bone) => new(bone, false, default, default);

    /// <param name="min">Degrees.</param>
    public static IkLink Limited(int bone, Vector3 min, Vector3 max) => new(bone, true, min * (MathF.PI / 180), max * (MathF.PI / 180));

    public static ModelData Model(params Bone[] bones) => Model(ModelFormat.Pmx, bones);

    public static ModelData Model(ModelFormat format, params Bone[] bones) =>
        new() { Format = format, Bones = bones, IkOrder = [.. Enumerable.Range(0, bones.Length).Where(i => bones[i].Ik is not null)] };

    public static Quaternion Around(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees * MathF.PI / 180);

    public static void SolveAll(this SceneModel model)
    {
        model.SolveBeforePhysics();
        model.SolveAfterPhysics();
    }

    public static int IndexOf(this SceneModel model, string bone)
    {
        var index = Array.FindIndex(model.Data.Bones, b => b.Name == bone);
        Assert.True(index >= 0, bone);
        return index;
    }

    public static Matrix4x4 World(this SceneModel model, string bone) => model.Worlds[model.IndexOf(bone)];

    public static Vector3 Place(this SceneModel model, string bone) => model.World(bone).Translation;

    /// <summary>Where a direction points after a matrix; from the rows, not from a quaternion.</summary>
    public static Vector3 Direction(Matrix4x4 m, Vector3 v) =>
        new((v.X * m.M11) + (v.Y * m.M21) + (v.Z * m.M31), (v.X * m.M12) + (v.Y * m.M22) + (v.Z * m.M32), (v.X * m.M13) + (v.Y * m.M23) + (v.Z * m.M33));

    /// <summary>By Rodrigues' formula in double precision, so that a turn is not checked with the library that made it. Left-handed, as in MMD.</summary>
    public static Vector3 Turned(Vector3 v, Vector3 axis, double degrees)
    {
        var length = Math.Sqrt(((double)axis.X * axis.X) + ((double)axis.Y * axis.Y) + ((double)axis.Z * axis.Z));
        var (x, y, z) = (axis.X / length, axis.Y / length, axis.Z / length);
        var (sine, cosine) = Math.SinCos(degrees * Math.PI / 180);
        var along = ((x * v.X) + (y * v.Y) + (z * v.Z)) * (1 - cosine);
        return new Vector3(
            (float)((v.X * cosine) + (((y * v.Z) - (z * v.Y)) * sine) + (x * along)),
            (float)((v.Y * cosine) + (((z * v.X) - (x * v.Z)) * sine) + (y * along)),
            (float)((v.Z * cosine) + (((x * v.Y) - (y * v.X)) * sine) + (z * along)));
    }

    /// <summary>The matrix turns every direction as this axis and angle do.</summary>
    public static void IsTurned(Matrix4x4 actual, Vector3 axis, double degrees, float tolerance = 0.0001f)
    {
        foreach (var v in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        {
            Near(Turned(v, axis, degrees), Direction(actual, v), tolerance);
        }
    }

    public static void Near(Vector3 expected, Vector3 actual, float tolerance = 0.0001f) =>
        Assert.True((expected - actual).Length() <= tolerance, $"expected {expected}, actual {actual}");

    /// <summary>The largest distance between the places of the bone or of the points one unit from it, as Bones_MatchMmd judges.</summary>
    public static float Distance(Matrix4x4 a, Matrix4x4 b) => new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ }
        .Max(v => (Direction(a, v) + a.Translation - Direction(b, v) - b.Translation).Length());

    public static bool IsFinite(SceneModel model) =>
        model.Worlds.ToArray().Concat(model.Skin.ToArray()).All(m => Enumerable.Range(0, 16).All(i => float.IsFinite(m[i / 4, i % 4])));
}
