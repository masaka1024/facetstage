using System.Collections.Immutable;
using System.Drawing;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>Which bones are where in a picture, for the mouse. Places are in pixels of the picture, from its upper left corner; bones are positions in <see cref="PmmModel.BoneNames"/>.</summary>
public static class BonePicking
{
    /// <summary>Bones closer together than this many pixels lie one behind the other, and the one in front is meant.</summary>
    private const float SamePlace = 1;

    /// <summary>Whether the user may take hold of it: the model shows it, and lets it be changed.</summary>
    public static bool CanPick(Bone bone) => (bone.Flags & (BoneFlags.Visible | BoneFlags.Operable)) == (BoneFlags.Visible | BoneFlags.Operable);

    /// <summary>Where a place of the scene is, and how far in front of the camera.</summary>
    /// <returns>Null for what is behind the camera.</returns>
    public static Vector3? InPicture(PoseState pose, Vector3 place)
    {
        var seen = Vector3.Transform(place, pose.Camera.View);
        var clip = Vector4.Transform(seen, pose.Camera.Projection);

        // Without perspective W is 1 everywhere.
        return seen.Z <= 0 || clip.W <= 0 ? null : new Vector3(((clip.X / clip.W) + 1) / 2 * pose.Width, (1 - (clip.Y / clip.W)) / 2 * pose.Height, seen.Z);
    }

    /// <summary>The bone nearest to a point.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="reach">How far away it may be.</param>
    public static int? Find(PoseState pose, int model, Vector2 point, float reach)
    {
        var near = Seen(pose, model).Where(b => Vector2.Distance(b.At, point) <= reach).ToArray();
        if (near.Length == 0)
        {
            return null;
        }

        var nearest = near.MinBy(b => Vector2.Distance(b.At, point)).At;
        return near.Where(b => Vector2.Distance(b.At, nearest) <= SamePlace).MinBy(b => b.Depth).Bone;
    }

    /// <summary>All bones in a rectangle, in the order of the model.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    public static ImmutableArray<int> Inside(PoseState pose, int model, RectangleF area) =>
        [.. Seen(pose, model).Where(b => area.Contains(b.At.X, b.At.Y)).Select(b => b.Bone)];

    private static IEnumerable<(int Bone, Vector2 At, float Depth)> Seen(PoseState pose, int model)
    {
        if (pose.Models.FirstOrDefault(m => m.Index == model) is not { } shown)
        {
            yield break;
        }

        for (var i = 0; i < shown.Places.Length; i++)
        {
            if (shown.Places[i] is >= 0 and var place && CanPick(shown.Data.Bones[place]) && InPicture(pose, shown.Worlds[place].Translation) is { } at)
            {
                yield return (i, new Vector2(at.X, at.Y), at.Z);
            }
        }
    }
}
