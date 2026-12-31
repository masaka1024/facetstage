using System.Numerics;

namespace FacetStage.Scene;

/// <summary>Along or about what a bone is dragged.</summary>
public enum DragAxis
{
    MoveX, MoveY, MoveZ, TurnX, TurnY, TurnZ,

    /// <summary>As the mouse goes over the picture: see <see cref="BoneDrag.Move"/> and <see cref="BoneDrag.Turn"/>.</summary>
    Free,
}

public enum DragSpace { Local, Global }

/// <summary>A bone as it was when a drag began.</summary>
/// <param name="Move">What the panel shows, as <paramref name="Turn"/>.</param>
/// <param name="Parent">On top of what the bone moves: see <see cref="ModelPose.Above"/>.</param>
/// <param name="FixedAxis">The only one that it can turn about; null for any.</param>
public readonly record struct BoneDragStart(Vector3 Move, Quaternion Turn, Matrix4x4 Parent, Vector3? FixedAxis)
{
    /// <summary>The bone's own axes at rest, of which "local" speaks: see <see cref="BoneAxes"/>.</summary>
    public Matrix4x4 Axes { get; init; } = Matrix4x4.Identity;
}

/// <summary>
/// What a drag makes of a bone. The amounts are MMD's (編集の働き.md, chapter 13), confirmed by the recordings mouse_icons, mouse_free and mouse_local. Pixels are those of a screen
/// without scaling, as MMD knows of none.
/// <para>
/// ASSUMED: that global, and the directions of the picture, mean the scene when what the bone hangs on is turned, or belongs to another model. With the marks at the
/// lower right global was recorded for センター alone, where the scene and the parent have the same axes.
/// </para>
/// </summary>
public static class BoneDrag
{
    public const float MovePerPixel = 0.05f, TurnPerPixel = 0.01f;

    /// <summary>What the keys make of an amount. ASSUMED: both together make nothing of it.</summary>
    public static float Factor(bool shift, bool ctrl) => shift == ctrl ? 1 : shift ? 10 : 0.1f;

    /// <summary>One of the marks at the lower right was dragged.</summary>
    /// <param name="amount">Pixels upwards, with <see cref="Factor"/>.</param>
    public static (Vector3 Move, Quaternion Turn) Apply(BoneDragStart start, DragAxis axis, float amount, DragSpace space)
    {
        if (amount == 0)
        {
            return (start.Move, start.Turn);
        }

        // Upwards is away from whoever looks at a new project, towards smaller Z. The turns have no such exception.
        var (way, isTurn) = axis switch
        {
            DragAxis.MoveX => (Vector3.UnitX, false),
            DragAxis.MoveY => (Vector3.UnitY, false),
            DragAxis.MoveZ => (-Vector3.UnitZ, false),
            DragAxis.TurnX => (Vector3.UnitX, true),
            DragAxis.TurnY => (Vector3.UnitY, true),
            DragAxis.TurnZ => (Vector3.UnitZ, true),
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "It has a direction of its own."),
        };
        if (space == DragSpace.Global)
        {
            return isTurn ? (start.Move, Turn(start, way, amount * TurnPerPixel)) : (Move(start, way * amount * MovePerPixel), start.Turn);
        }

        var own = Vector3.TransformNormal(way, start.Axes);
        return !isTurn ? (start.Move + (Vector3.Transform(own, start.Turn) * amount * MovePerPixel), start.Turn)
            : (start.Move, start.FixedAxis is { } only ? About(start, only, amount * TurnPerPixel) : Quaternion.Normalize(start.Turn * Quaternion.CreateFromAxisAngle(own, amount * TurnPerPixel)));
    }

    /// <param name="way">In the scene.</param>
    public static Vector3 Move(BoneDragStart start, Vector3 way) => start.Move + InParent(start, way);

    /// <summary>A bone with one axis turns about that, by the same angle, whichever is asked for: so recorded with 左腕捩.</summary>
    /// <param name="axis">In the scene, of length 1.</param>
    public static Quaternion Turn(BoneDragStart start, Vector3 axis, float angle) =>
        start.FixedAxis is { } only ? About(start, only, angle) : Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(InParent(start, axis)), angle) * start.Turn);

    /// <summary>How far something has to go in the scene to go one pixel in the picture.</summary>
    /// <param name="height">Of the picture.</param>
    public static float UnitsPerPixel(Camera camera, Vector3 place, float height) =>
        2 * Vector4.Transform(place, camera.View * camera.Projection).W / (camera.Projection.M22 * height);

    private static Quaternion About(BoneDragStart start, Vector3 axis, float angle) => Quaternion.Normalize(start.Turn * Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle));

    /// <summary>A direction of the scene, as what the bone hangs on has it.</summary>
    private static Vector3 InParent(BoneDragStart start, Vector3 way) => Matrix4x4.Invert(start.Parent, out var back) ? Vector3.TransformNormal(way, back) : way;
}
