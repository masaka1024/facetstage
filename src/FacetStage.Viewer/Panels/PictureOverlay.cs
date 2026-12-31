using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>The kinds of marks over the picture.</summary>
[Flags]
internal enum PictureMarks
{
    None = 0,

    /// <summary>座標軸.</summary>
    Axes = 1,

    /// <summary>The bones of the model that is worked on, with the handles of the chosen one.</summary>
    Bones = 2,

    /// <summary>MMD's six marks at the lower right, and the word beside them.</summary>
    Icons = 4,

    /// <summary>情報表示.</summary>
    Information = 8,

    /// <summary>剛体表示. The session draws it, as it is there while a film plays, too.</summary>
    Bodies = 16,

    All = Axes | Bones | Icons | Information | Bodies,
}

/// <summary>What the marks over the picture depend on beside the pose. Compared by value: with the same one nothing is drawn anew.</summary>
/// <param name="Model">The model that is worked on; null for none, as in camera mode.</param>
/// <param name="Scale">1 for a screen without scaling.</param>
/// <param name="Part">What is under the mouse or held by it, as the next two.</param>
/// <param name="Box">In pixels of the picture; null while none is drawn.</param>
internal sealed record PictureLook(int? Model, BoneMode Mode, DragSpace Space, float Scale, PicturePart Part, DragAxis? Icon, bool IsOnLabel, RectangleF? Box)
{
    /// <summary>The others are not drawn, whatever is switched on.</summary>
    public PictureMarks Marks { get; init; } = PictureMarks.All;
}

/// <summary>Makes the marks over the picture: the bones of the model, the handles of the chosen one, MMD's marks at the lower right, the axes, the numbers at the upper left, and the rectangle of a selection.</summary>
internal static class PictureOverlay
{
    /// <summary>How far the axes go from the middle of the scene.</summary>
    private const float AxisLength = 50;

    /// <summary>In front of the camera, where a line is cut off.</summary>
    private const float Nearest = 0.5f;

    private static readonly Vector4 Bone = new(0.30f, 0.55f, 1, 1), BoneLine = new(0.30f, 0.55f, 1, 0.55f), Chosen = new(1, 0.42f, 0.25f, 1), Hot = new(1, 0.95f, 0.2f, 1);
    private static readonly Vector4 Red = new(0.95f, 0.2f, 0.2f, 1), Green = new(0.2f, 0.85f, 0.3f, 1), Blue = new(0.3f, 0.45f, 1, 1), Grey = new(0.62f, 0.62f, 0.62f, 1);
    private static readonly Vector4 Ground = new(0.08f, 0.08f, 0.1f, 0.72f), White = new(1, 1, 1, 1), BoxLine = new(1, 1, 1, 0.9f);

    /// <summary>The letters that are needed, as strokes in a field of 4 by 6.</summary>
    private static readonly Dictionary<char, (float X1, float Y1, float X2, float Y2)[]> Letters = new()
    {
        ['X'] = [(0, 0, 4, 6), (4, 0, 0, 6)],
        ['Y'] = [(0, 0, 2, 3), (4, 0, 2, 3), (2, 3, 2, 6)],
        ['Z'] = [(0, 0, 4, 0), (4, 0, 0, 6), (0, 6, 4, 6)],
        ['L'] = [(0, 0, 0, 6), (0, 6, 4, 6)],
        ['O'] = [(1, 0, 3, 0), (3, 0, 4, 1), (4, 1, 4, 5), (4, 5, 3, 6), (3, 6, 1, 6), (1, 6, 0, 5), (0, 5, 0, 1), (0, 1, 1, 0)],
        ['C'] = [(4, 1, 3, 0), (3, 0, 1, 0), (1, 0, 0, 1), (0, 1, 0, 5), (0, 5, 1, 6), (1, 6, 3, 6), (3, 6, 4, 5)],
        ['A'] = [(0, 6, 2, 0), (2, 0, 4, 6), (0.7f, 4, 3.3f, 4)],
        ['G'] = [(4, 1, 3, 0), (3, 0, 1, 0), (1, 0, 0, 1), (0, 1, 0, 5), (0, 5, 1, 6), (1, 6, 3, 6), (3, 6, 4, 5), (4, 5, 4, 3.4f), (4, 3.4f, 2.3f, 3.4f)],
        ['D'] = [(0, 0, 0, 6), (0, 0, 2.5f, 0), (2.5f, 0, 4, 1.5f), (4, 1.5f, 4, 4.5f), (4, 4.5f, 2.5f, 6), (2.5f, 6, 0, 6)],
        ['E'] = [(0, 0, 0, 6), (0, 0, 4, 0), (0, 3, 3, 3), (0, 6, 4, 6)],
        ['F'] = [(0, 0, 0, 6), (0, 0, 4, 0), (0, 3, 3, 3)],
        ['I'] = [(2, 0, 2, 6)],
        ['M'] = [(0, 0, 0, 6), (0, 0, 2, 3), (2, 3, 4, 0), (4, 0, 4, 6)],
        ['R'] = [(0, 0, 0, 6), (0, 0, 4, 0), (4, 0, 4, 3), (4, 3, 0, 3), (1.5f, 3, 4, 6)],
        ['S'] = [(4, 0, 0, 0), (0, 0, 0, 3), (0, 3, 4, 3), (4, 3, 4, 6), (4, 6, 0, 6)],
        ['T'] = [(0, 0, 4, 0), (2, 0, 2, 6)],
        ['V'] = [(0, 0, 2, 6), (2, 6, 4, 0)],
        ['0'] = [(0, 0, 4, 0), (4, 0, 4, 6), (4, 6, 0, 6), (0, 6, 0, 0)],
        ['1'] = [(1, 1, 2, 0), (2, 0, 2, 6)],
        ['2'] = [(0, 0, 4, 0), (4, 0, 4, 3), (4, 3, 0, 3), (0, 3, 0, 6), (0, 6, 4, 6)],
        ['3'] = [(0, 0, 4, 0), (4, 0, 4, 6), (0, 3, 4, 3), (0, 6, 4, 6)],
        ['4'] = [(0, 0, 0, 3), (0, 3, 4, 3), (4, 0, 4, 6)],
        ['5'] = [(4, 0, 0, 0), (0, 0, 0, 3), (0, 3, 4, 3), (4, 3, 4, 6), (4, 6, 0, 6)],
        ['6'] = [(4, 0, 0, 0), (0, 0, 0, 6), (0, 6, 4, 6), (4, 6, 4, 3), (4, 3, 0, 3)],
        ['7'] = [(0, 0, 4, 0), (4, 0, 2, 6)],
        ['8'] = [(0, 0, 4, 0), (4, 0, 4, 6), (4, 6, 0, 6), (0, 6, 0, 0), (0, 3, 4, 3)],
        ['9'] = [(4, 3, 0, 3), (0, 3, 0, 0), (0, 0, 4, 0), (4, 0, 4, 6), (4, 6, 0, 6)],
        [' '] = [],
        ['B'] = [(0, 0, 0, 6), (0, 0, 3, 0), (3, 0, 3.8f, 1.5f), (3.8f, 1.5f, 3, 3), (0, 3, 3, 3), (3, 3, 4, 4.5f), (4, 4.5f, 3, 6), (3, 6, 0, 6)],
    };

    public static OverlayState Make(PoseState pose, PictureLook look)
    {
        var shapes = ImmutableArray.CreateBuilder<OverlayShape>();
        if (pose.Document.Settings.ShowsAxes && look.Marks.HasFlag(PictureMarks.Axes))
        {
            AddAxes(shapes, pose, look.Scale);
        }

        if (look.Model is { } model && pose.Models.FirstOrDefault(m => m.Index == model) is { } shown)
        {
            var source = pose.Document.Models[model];
            if (look.Mode != BoneMode.None && look.Marks.HasFlag(PictureMarks.Bones))
            {
                AddBones(shapes, pose, shown, source, look.Scale);
            }

            if (look.Marks.HasFlag(PictureMarks.Bones) && MiddleOf(pose, pose.Document, model, look.Mode) is { } middle)
            {
                AddHandles(shapes, middle, look, source);
            }

            if (look.Marks.HasFlag(PictureMarks.Icons))
            {
                AddIcons(shapes, new Size(pose.Width, pose.Height), look, BoneDrags.Can(source, moves: true), BoneDrags.Can(source, moves: false));
            }
        }

        if (pose.Document.Settings.ShowsInformation && look.Marks.HasFlag(PictureMarks.Information))
        {
            AddInformation(shapes, pose, look.Scale);
        }

        if (look.Box is { } box)
        {
            AddRectangle(shapes, box, 1.5f * look.Scale, BoxLine);
        }

        return new OverlayState(shapes.ToImmutable());
    }

    /// <summary>Where the handles of a model are: at the one of the selected bones that <see cref="BoneDrags.Middle"/> says. Null when that is not in the picture.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="document">Says which bone; can be newer than the picture.</param>
    public static Vector2? MiddleOf(PoseState pose, PmmDocument document, int model, BoneMode mode) =>
        pose.Models.FirstOrDefault(m => m.Index == model) is { } shown && BoneDrags.Middle(document.Models[model], mode == BoneMode.Move) is { } bone && shown.Places[bone] is >= 0 and var place
        && BonePicking.InPicture(pose, shown.Worlds[place].Translation) is { } at ? new Vector2(at.X, at.Y) : null;

    /// <summary>
    /// 情報表示, at the upper left. ASSUMED: what MMD tells there was not recorded. These are numbers of the project; how fast it plays stands below the picture. Like all marks it is gone while a
    /// film plays.
    /// </summary>
    private static void AddInformation(ImmutableArray<OverlayShape>.Builder shapes, PoseState pose, float scale)
    {
        const float unit = 1.5f, step = 5.6f, line = 15, edge = 8, inside = 7;
        var (view, invariant) = (pose.Document.View, System.Globalization.CultureInfo.InvariantCulture);
        string[] words =
        [
            string.Create(invariant, $"FRAME {(int)pose.Frame}"), string.Create(invariant, $"SIZE {view.Width} X {view.Height}"), string.Create(invariant, $"MODELS {pose.Document.Models.Length}"),
            string.Create(invariant, $"ACCESSORIES {pose.Document.Accessories.Length}"), string.Create(invariant, $"VERTICES {pose.Models.Sum(m => (long)m.Data.Vertices.Length)}"),
        ];
        AddGround(shapes, new RectangleF(edge * scale, edge * scale, ((words.Max(word => word.Length) * step * unit) + (2 * inside)) * scale, ((words.Length * line) + inside) * scale));
        foreach (var (i, word) in words.Index())
        {
            AddWord(shapes, word, new Vector2(edge + inside, edge + inside + (i * line)) * scale, unit * scale, White, step);
        }
    }

    private static void AddAxes(ImmutableArray<OverlayShape>.Builder shapes, PoseState pose, float scale)
    {
        foreach (var (axis, color) in new[] { (Vector3.UnitX, Red), (Vector3.UnitY, Green), (Vector3.UnitZ, Blue) })
        {
            // Up from the ground only. The half that points against an axis is fainter.
            Add(axis, color with { W = 0.55f });
            if (axis != Vector3.UnitY)
            {
                Add(-axis, color with { W = 0.25f });
            }
        }

        void Add(Vector3 way, Vector4 color)
        {
            if (Seen(pose, Vector3.Zero, way * AxisLength) is var (a, b))
            {
                shapes.Add(OverlayShape.Line(a, b, 1.5f * scale, color));
            }
        }
    }

    /// <summary>A line of the scene as far as it is in front of the camera.</summary>
    private static (Vector2 A, Vector2 B)? Seen(PoseState pose, Vector3 a, Vector3 b)
    {
        var (near, far) = (Vector3.Transform(a, pose.Camera.View).Z, Vector3.Transform(b, pose.Camera.View).Z);
        if (near < Nearest || far < Nearest)
        {
            if (near < Nearest && far < Nearest)
            {
                return null;
            }

            var cut = Vector3.Lerp(a, b, (Nearest - near) / (far - near));
            (a, b) = near < Nearest ? (cut, b) : (a, cut);
        }

        return BonePicking.InPicture(pose, a) is { } from && BonePicking.InPicture(pose, b) is { } to ? (new Vector2(from.X, from.Y), new Vector2(to.X, to.Y)) : null;
    }

    private static void AddBones(ImmutableArray<OverlayShape>.Builder shapes, PoseState pose, ModelPose model, PmmModel source, float scale)
    {
        // The chosen ones over all others.
        foreach (var isChosen in new[] { false, true })
        {
            for (var i = 0; i < model.Places.Length; i++)
            {
                if (model.Places[i] is not (>= 0 and var place) || source.Now.Bones[i].IsSelected != isChosen || !BonePicking.CanPick(model.Data.Bones[place]))
                {
                    continue;
                }

                var (bone, world) = (model.Data.Bones[place], model.Worlds[place]);
                if (BonePicking.InPicture(pose, world.Translation) is not { } at)
                {
                    continue;
                }

                var (middle, color) = (new Vector2(at.X, at.Y), isChosen ? Chosen : Bone);
                if (TailOf(model, bone, world) is { } tail && Seen(pose, world.Translation, tail) is var (_, end) && (end - middle).Length() > PictureHandles.Circle * scale)
                {
                    // Two sides of a narrow triangle, from the circle to where the bone ends.
                    var way = Vector2.Normalize(end - middle);
                    var side = new Vector2(-way.Y, way.X) * (PictureHandles.Circle - 1) * scale;
                    var line = isChosen ? Chosen with { W = 0.75f } : BoneLine;
                    shapes.Add(OverlayShape.Line(middle + side, end, scale, line));
                    shapes.Add(OverlayShape.Line(middle - side, end, scale, line));
                }

                shapes.Add(OverlayShape.Ring(middle, PictureHandles.Circle * scale, 2 * scale, color));
                if ((bone.Flags & BoneFlags.FixedAxis) != 0 && bone.FixedAxis != Vector3.Zero
                    && BonePicking.InPicture(pose, world.Translation + Vector3.TransformNormal(Vector3.Normalize(bone.FixedAxis) * 0.1f, world)) is { } along
                    && new Vector2(along.X, along.Y) - middle is var step && step.Length() > 0.01f)
                {
                    // The axis that it keeps to goes through it.
                    step = Vector2.Normalize(step) * (PictureHandles.Circle + 5) * scale;
                    shapes.Add(OverlayShape.Line(middle - step, middle + step, 2 * scale, color));
                }
                else if ((bone.Flags & BoneFlags.Movable) != 0)
                {
                    shapes.Add(OverlayShape.Disc(middle, 2.5f * scale, color));
                }
            }
        }
    }

    private static Vector3? TailOf(ModelPose model, Bone bone, in Matrix4x4 world) =>
        (bone.Flags & BoneFlags.TailIsBone) != 0
            ? (uint)bone.TailBone < (uint)model.Worlds.Length && bone.TailBone != 0 ? model.Worlds[bone.TailBone].Translation : null
            : bone.TailOffset != Vector3.Zero ? Vector3.Transform(bone.TailOffset, world) : null;

    private static void AddHandles(ImmutableArray<OverlayShape>.Builder shapes, Vector2 middle, PictureLook look, PmmModel source)
    {
        var scale = look.Scale;
        if (look.Mode == BoneMode.Turn && BoneDrags.Can(source, moves: false))
        {
            shapes.Add(OverlayShape.Ring(middle, PictureHandles.Ring * scale, 3 * scale, Color(PicturePart.Ring, Green)));
            foreach (var side in new[] { -1, 1 })
            {
                Bar(new Vector2(0, side), PicturePart.RedBar, Red);
                Bar(new Vector2(side, 0), PicturePart.BlueBar, Blue);
            }
        }
        else if (look.Mode == BoneMode.Move && BoneDrags.Can(source, moves: true))
        {
            Arrow(Vector2.UnitX, PicturePart.RedArrow, Red);
            Arrow(-Vector2.UnitY, PicturePart.GreenArrow, Green);
            shapes.Add(OverlayShape.Ring(middle, (PictureHandles.Circle + 3) * scale, 2.5f * scale, Color(PicturePart.Circle, White)));
        }

        Vector4 Color(PicturePart part, Vector4 usual) => look.Part == part ? Hot : usual;

        void Bar(Vector2 way, PicturePart part, Vector4 color) =>
            shapes.Add(OverlayShape.Line(middle + (way * PictureHandles.BarFrom * scale), middle + (way * PictureHandles.BarTo * scale), 4 * scale, Color(part, color)));

        void Arrow(Vector2 way, PicturePart part, Vector4 color)
        {
            var (tip, side) = (middle + (way * PictureHandles.TipFrom * scale), new Vector2(way.Y, way.X) * PictureHandles.TipHalf * scale);
            shapes.Add(OverlayShape.Line(middle + (way * PictureHandles.ArrowFrom * scale), tip, 2.5f * scale, Color(part, color)));
            shapes.Add(OverlayShape.Triangle(tip + side, tip - side, middle + (way * PictureHandles.TipTo * scale), Color(part, color)));
        }
    }

    private static void AddIcons(ImmutableArray<OverlayShape>.Builder shapes, Size picture, PictureLook look, bool canMove, bool canTurn)
    {
        var scale = look.Scale;
        for (var axis = DragAxis.MoveX; axis <= DragAxis.TurnZ; axis++)
        {
            var turns = axis >= DragAxis.TurnX;
            var place = PictureHandles.IconOf(axis, picture, scale);
            var column = ((int)axis - (int)DragAxis.MoveX) % 3;
            var color = !(turns ? canTurn : canMove) ? Grey with { W = 0.5f } : look.Icon == axis ? Hot : column switch { 0 => Red, 1 => Green, _ => Blue };
            AddGround(shapes, place);
            var (left, middle, top, bottom) = (place.Left + (8 * scale), place.Top + (place.Height / 2), place.Top + (5 * scale), place.Bottom - (5 * scale));
            if (turns)
            {
                // An arc with a tip.
                Vector2? last = null;
                for (var i = 0; i <= 8; i++)
                {
                    var (sine, cosine) = MathF.SinCos(-2.4f + (i * 0.6f));
                    var next = new Vector2(left + (cosine * 4.5f * scale), middle + (sine * 7 * scale));
                    if (last is { } from)
                    {
                        shapes.Add(OverlayShape.Line(from, next, 1.8f * scale, color) with { IsPlain = true });
                    }

                    last = next;
                }

                var end = last!.Value;
                shapes.Add(OverlayShape.Triangle(end + new Vector2(0, -4 * scale), end + new Vector2(0, 4 * scale), end + new Vector2(-5 * scale, 0), color) with { IsPlain = true });
            }
            else
            {
                shapes.Add(OverlayShape.Line(new Vector2(left, top + (4 * scale)), new Vector2(left, bottom - (4 * scale)), 1.8f * scale, color) with { IsPlain = true });
                shapes.Add(OverlayShape.Triangle(new Vector2(left - (4 * scale), top + (5 * scale)), new Vector2(left + (4 * scale), top + (5 * scale)), new Vector2(left, top - scale), color) with { IsPlain = true });
                shapes.Add(OverlayShape.Triangle(new Vector2(left - (4 * scale), bottom - (5 * scale)), new Vector2(left + (4 * scale), bottom - (5 * scale)), new Vector2(left, bottom + scale), color) with { IsPlain = true });
            }

            AddWord(shapes, "XYZ"[column].ToString(), new Vector2(place.Left + (15.5f * scale), middle - (4.5f * scale)), 1.5f * scale, color);
        }

        var label = PictureHandles.LabelOf(picture, scale);
        AddGround(shapes, label);
        var word = look.Space == DragSpace.Local ? "LOCAL" : "GLOBAL";
        const float letter = 5.6f;
        var start = new Vector2(label.Left + ((label.Width - (((word.Length * letter) - 1.6f) * 1.5f * scale)) / 2), label.Top + (label.Height / 2) - (4.5f * scale));
        AddWord(shapes, word, start, 1.5f * scale, look.IsOnLabel ? Hot : White, letter);
    }

    /// <summary>What lies behind a mark is made darker, so that the mark is seen on anything.</summary>
    private static void AddGround(ImmutableArray<OverlayShape>.Builder shapes, RectangleF place) =>
        shapes.Add(OverlayShape.Rectangle(new Vector2(place.Left, place.Top), new Vector2(place.Right, place.Bottom), Ground));

    /// <param name="unit">Pixels for one part of the field of a letter.</param>
    private static void AddWord(ImmutableArray<OverlayShape>.Builder shapes, string word, Vector2 at, float unit, Vector4 color, float step = 5.6f)
    {
        foreach (var letter in word)
        {
            foreach (var (x1, y1, x2, y2) in Letters[letter])
            {
                shapes.Add(OverlayShape.Line(at + (new Vector2(x1, y1) * unit), at + (new Vector2(x2, y2) * unit), 1.1f * unit, color) with { IsPlain = true });
            }

            at.X += step * unit;
        }
    }

    private static void AddRectangle(ImmutableArray<OverlayShape>.Builder shapes, RectangleF box, float width, Vector4 color)
    {
        Vector2[] corners = [new(box.Left, box.Top), new(box.Right, box.Top), new(box.Right, box.Bottom), new(box.Left, box.Bottom)];
        for (var i = 0; i < corners.Length; i++)
        {
            shapes.Add(OverlayShape.Line(corners[i], corners[(i + 1) % corners.Length], width, color));
        }
    }
}
