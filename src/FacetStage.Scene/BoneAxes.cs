using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>The axes of a bone at rest, which "local" means.</summary>
public static class BoneAxes
{
    private static readonly string[] Arm = ["肩", "腕", "ひじ", "手首", "親指", "人指", "人差指", "中指", "薬指", "小指"];

    /// <summary>
    /// Those that the file has. Without any, the bones of an arm have X along the bone and Z as the model: recorded with 左腕 of a model whose file has none (mouse_icons, mouse_local).
    /// ASSUMED: it is the same with the rest of the arm and with the right one. All others have the axes of the model.
    /// </summary>
    /// <param name="bone">Position in <see cref="ModelData.Bones"/>.</param>
    /// <returns>X, Y and Z as rows.</returns>
    public static Matrix4x4 Of(ModelData model, int bone)
    {
        var it = model.Bones[bone];
        if ((it.Flags & BoneFlags.LocalAxis) != 0)
        {
            return Made(it.LocalAxisX, it.LocalAxisZ);
        }

        if (it.Name is not ['左' or '右', .. var part] || !Arm.Any(name => part.StartsWith(name, StringComparison.Ordinal)))
        {
            return Matrix4x4.Identity;
        }

        var along = (it.Flags & BoneFlags.TailIsBone) == 0 ? it.TailOffset
            : (uint)it.TailBone < (uint)model.Bones.Length ? model.Bones[it.TailBone].Position - it.Position : default;
        return Made(along with { Z = 0 }, Vector3.UnitZ);
    }

    private static Matrix4x4 Made(Vector3 x, Vector3 z)
    {
        var y = Vector3.Cross(z, x);
        if (y.LengthSquared() < 1e-12f)
        {
            // Nothing that axes could be made of.
            return Matrix4x4.Identity;
        }

        (x, y) = (Vector3.Normalize(x), Vector3.Normalize(y));
        z = Vector3.Cross(x, y);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
    }
}
