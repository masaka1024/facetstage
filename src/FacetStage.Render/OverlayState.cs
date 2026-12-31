using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Render;

public enum OverlayKind { Line, Ring, Disc, Triangle, Rectangle }

/// <summary>One mark, in pixels of the picture from its upper left corner. Lines have round ends. All but a rectangle get a thin dark edge, so that they are seen on anything.</summary>
/// <param name="A">The middle of a ring or disc.</param>
/// <param name="Radius">Of a ring or disc.</param>
/// <param name="Width">Of a line, also that of a ring.</param>
/// <param name="Color">Red, green, blue and how much of it, from 0 to 1.</param>
public readonly record struct OverlayShape(OverlayKind Kind, Vector2 A, Vector2 B, Vector2 C, float Radius, float Width, Vector4 Color)
{
    /// <summary>Without the dark edge. For what has a ground of its own, and for strokes that make up one mark: the edge of each would lie over the one before.</summary>
    public bool IsPlain { get; init; }

    public static OverlayShape Line(Vector2 a, Vector2 b, float width, Vector4 color) => new(OverlayKind.Line, a, b, default, 0, width, color);

    public static OverlayShape Ring(Vector2 middle, float radius, float width, Vector4 color) => new(OverlayKind.Ring, middle, default, default, radius, width, color);

    public static OverlayShape Disc(Vector2 middle, float radius, Vector4 color) => new(OverlayKind.Disc, middle, default, default, radius, 0, color);

    public static OverlayShape Triangle(Vector2 a, Vector2 b, Vector2 c, Vector4 color) => new(OverlayKind.Triangle, a, b, c, 0, 0, color);

    /// <param name="a">The upper left corner.</param>
    /// <param name="b">The lower right one.</param>
    public static OverlayShape Rectangle(Vector2 a, Vector2 b, Vector4 color) => new(OverlayKind.Rectangle, a, b, default, 0, 0, color);
}

/// <summary>What whoever edits sees over the finished picture: bones, handles, axes, the rectangle of a selection. No effect, no stored picture and no film ever has it; the axes of a film are drawn in its scene, see <see cref="FrameState.HasAxes"/>.</summary>
/// <param name="Shapes">The later ones over the earlier ones.</param>
public sealed record OverlayState(ImmutableArray<OverlayShape> Shapes)
{
    /// <summary>剛体表示, in the scene and not in the picture; below all shapes.</summary>
    public ImmutableArray<BodyMark> Bodies { get; init; } = [];
}
