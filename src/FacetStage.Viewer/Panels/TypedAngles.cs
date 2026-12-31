using System.Numerics;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>
/// The angles of a bone as the user sees them, the same in the boxes below the picture and in the window 数値入力. Many angles mean the same turn: while the bone stands as those that were typed
/// last have put it, these are shown and not others, and the next one that he types counts together with them.
/// </summary>
internal sealed class TypedAngles
{
    private (Quaternion Turn, Vector3 Angles)? _last;

    /// <summary>In degrees.</summary>
    public Vector3 Of(Quaternion turn) => _last is var (its, angles) && its == turn ? angles : BoneAngles.Of(turn);

    /// <summary>Whether the bone stands as the angles that were typed last have put it.</summary>
    public bool AreFor(Quaternion turn) => _last?.Turn == turn;

    /// <summary>These are typed. To be called before the project changes, as that shows them.</summary>
    /// <param name="only">The only axis about which the bone turns, or null.</param>
    /// <returns>The turn that they give.</returns>
    public Quaternion Take(Vector3 angles, Vector3? only)
    {
        var turn = BoneAngles.Turn(angles);
        if (only is { } its)
        {
            // ASSUMED: it keeps to its axis, as when it is dragged. What MMD does then was not recorded.
            turn = BoneAngles.About(turn, its);
            angles = BoneAngles.Of(turn);
        }

        _last = (turn, angles);
        return turn;
    }
}
