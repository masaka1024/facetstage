using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What the left button of the mouse does with the bones in the picture.</summary>
internal enum BoneMode
{
    Select, Box, Turn, Move,

    /// <summary>No button is pressed: the bones have no marks and cannot be clicked. The marks at the lower right work all the same, as in the recording mouse_icons.</summary>
    None,
}

/// <summary>What the user can take hold of at the chosen bone.</summary>
internal enum PicturePart { None, Circle, RedArrow, GreenArrow, Ring, RedBar, BlueBar }

/// <summary>
/// Where the handles are in the picture, for the mouse and for whoever draws them. All lengths are of a screen without scaling. What the handles do is as in MMD (編集の働き.md, chapter 13);
/// their sizes are ASSUMED, but for the ring, whose edge was found 41 pixels from its middle.
/// </summary>
internal static class PictureHandles
{
    /// <summary>Radius of the circle at a bone, and of the ring around it.</summary>
    public const float Circle = 6, Ring = 41;

    /// <summary>The bars go from here to there on both sides of the middle.</summary>
    public const float BarFrom = 13, BarTo = 33;

    /// <summary>An arrow is a line up to its tip, a triangle that alone can be taken hold of.</summary>
    public const float ArrowFrom = 10, TipFrom = 38, TipTo = 52, TipHalf = 7;

    /// <summary>So far away a click still finds a bone.</summary>
    public const float Reach = 10;

    private const float Beside = 6, IconSize = 26, IconGap = 3, IconEdge = 10, LabelHeight = 20;

    /// <param name="point">In the picture, as <paramref name="bone"/>.</param>
    /// <param name="bone">The middle of the handles; null for none.</param>
    public static PicturePart Find(Vector2 point, Vector2? bone, BoneMode mode, float scale)
    {
        if (bone is not { } middle)
        {
            return PicturePart.None;
        }

        var (x, y) = ((point.X - middle.X) / scale, (point.Y - middle.Y) / scale);
        var length = MathF.Sqrt((x * x) + (y * y));
        return mode switch
        {
            BoneMode.Move when length <= Circle + Beside => PicturePart.Circle,
            BoneMode.Move when x is >= TipFrom - 2 and <= TipTo + 2 && MathF.Abs(y) <= TipHalf + 2 => PicturePart.RedArrow,
            BoneMode.Move when -y is >= TipFrom - 2 and <= TipTo + 2 && MathF.Abs(x) <= TipHalf + 2 => PicturePart.GreenArrow,
            BoneMode.Turn when MathF.Abs(length - Ring) <= Beside => PicturePart.Ring,
            BoneMode.Turn when MathF.Abs(x) <= Beside && MathF.Abs(y) is >= BarFrom - 2 and <= BarTo + 2 => PicturePart.RedBar,
            BoneMode.Turn when MathF.Abs(y) <= Beside && MathF.Abs(x) is >= BarFrom - 2 and <= BarTo + 2 => PicturePart.BlueBar,
            _ => PicturePart.None,
        };
    }

    /// <summary>One of the six marks at the lower right: above those that turn, below those that move, each X, Y and Z.</summary>
    public static RectangleF IconOf(DragAxis axis, Size picture, float scale)
    {
        var turns = axis is DragAxis.TurnX or DragAxis.TurnY or DragAxis.TurnZ;
        var column = (int)axis - (int)(turns ? DragAxis.TurnX : DragAxis.MoveX);
        var x = (picture.Width / scale) - IconEdge - ((3 - column) * IconSize) - ((2 - column) * IconGap);
        var y = (picture.Height / scale) - IconEdge - ((turns ? 2 : 1) * IconSize) - (turns ? IconGap : 0);
        return new RectangleF(x * scale, y * scale, IconSize * scale, IconSize * scale);
    }

    public static DragAxis? IconAt(Vector2 point, Size picture, float scale)
    {
        for (var axis = DragAxis.MoveX; axis <= DragAxis.TurnZ; axis++)
        {
            if (IconOf(axis, picture, scale).Contains(point.X, point.Y))
            {
                return axis;
            }
        }

        return null;
    }

    /// <summary>The word above the marks, which says and changes whose axes are meant.</summary>
    public static RectangleF LabelOf(Size picture, float scale)
    {
        var (from, to) = (IconOf(DragAxis.TurnX, picture, scale), IconOf(DragAxis.TurnZ, picture, scale));
        return RectangleF.FromLTRB(from.Left, from.Top - ((LabelHeight + IconGap) * scale), to.Right, from.Top - (IconGap * scale));
    }
}
