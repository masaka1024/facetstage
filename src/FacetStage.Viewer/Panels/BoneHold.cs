using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The way of the mouse in pixels of a screen without scaling, X to the right and Y down. The pixels gone with Shift, with Ctrl and without them are counted apart and as whole ones, so
/// that the same way back leaves exactly nothing.
/// </summary>
internal sealed class MouseWay(Vector2 from, float scale)
{
    private Vector2 _last = from, _plain, _large, _small;

    /// <returns>The whole way until now, each part with the <see cref="BoneDrag.Factor"/> that it was gone with.</returns>
    public Vector2 To(Vector2 at, bool shift, bool ctrl)
    {
        ref var part = ref _plain;
        if (shift != ctrl)
        {
            part = ref shift ? ref _large : ref _small;
        }

        part += at - _last;
        _last = at;
        return (_plain + (_large * BoneDrag.Factor(true, false)) + (_small * BoneDrag.Factor(false, true))) / scale;
    }
}

/// <summary>
/// One of the marks at the lower right, or a handle at the bone, in the hand of the user: says what the way of the mouse makes of the bones. It knows no window, so that the drags recorded
/// with MMD can go through it.
/// </summary>
internal sealed class BoneHold
{
    private readonly Func<Vector2, (bool Shift, bool Ctrl), Func<PmmDocument, PmmDocument>> _change;

    private BoneHold(Func<Vector2, (bool Shift, bool Ctrl), Func<PmmDocument, PmmDocument>> change) => _change = change;

    /// <summary>One of the marks at the lower right. Only up and down counts, as in MMD.</summary>
    /// <param name="from">Where the button was pressed, in the picture as all places here.</param>
    public static BoneHold Icon(BoneDrags bones, DragAxis axis, DragSpace space, Vector2 from, float scale)
    {
        var way = new MouseWay(from, scale);
        return new BoneHold((at, held) =>
        {
            var amount = -way.To(at, held.Shift, held.Ctrl).Y;
            return document => bones.Along(document, axis, amount, space);
        });
    }

    /// <summary>A handle at the bone. What it moves stays under the mouse.</summary>
    /// <param name="camera">Of the picture, as <paramref name="height"/>.</param>
    /// <param name="place">Of the bone, in the scene.</param>
    /// <param name="middle">The same in the picture.</param>
    public static BoneHold Handle(BoneDrags bones, PicturePart part, Camera camera, Vector3 place, float height, Vector2 middle, Vector2 from, float scale)
    {
        var units = BoneDrag.UnitsPerPixel(camera, place, height);
        var (right, up, into) = (Way(0), Way(1), Way(2));
        return new BoneHold((at, _) =>
        {
            var (x, y) = (at.X - from.X, from.Y - at.Y);
            return document => part switch
            {
                PicturePart.Circle => bones.Move(document, ((right * x) + (up * y)) * units),
                PicturePart.RedArrow => bones.Move(document, right * x * units),
                PicturePart.GreenArrow => bones.Move(document, up * y * units),
                PicturePart.RedBar => bones.Turn(document, right, y / scale * BoneDrag.TurnPerPixel),
                PicturePart.BlueBar => bones.Turn(document, up, -x / scale * BoneDrag.TurnPerPixel),

                // Whole turns make no difference.
                PicturePart.Ring => bones.Turn(document, into, MathF.IEEERemainder(Angle(at) - Angle(from), MathF.Tau)),
                _ => throw new ArgumentOutOfRangeException(nameof(part), part, "There is nothing to hold."),
            };
        });

        // To the right, up and into the picture, as directions of the scene.
        Vector3 Way(int i) => new(camera.View[0, i], camera.View[1, i], camera.View[2, i]);

        float Angle(Vector2 at) => MathF.Atan2(middle.Y - at.Y, at.X - middle.X);
    }

    /// <summary>The mouse is there now.</summary>
    /// <returns>What it makes of the project as that was at the beginning.</returns>
    public Func<PmmDocument, PmmDocument> To(Vector2 at, (bool Shift, bool Ctrl) held) => _change(at, held);
}
