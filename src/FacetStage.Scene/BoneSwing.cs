using System.Numerics;

namespace FacetStage.Scene;

/// <summary>A bone's movement as its parent sees it.</summary>
/// <param name="Move">Null for that of the keys, when physics only turns the bone.</param>
/// <param name="IsSwung">Whether it comes from physics; else keys have the bone out of it at that frame, and this is what they say there.</param>
public readonly record struct SwungBone(Vector3? Move, Quaternion Turn, bool IsSwung);

/// <summary>
/// What a model takes on from the picture before of the bones that physics moves (<see cref="MmdAssumptions.SwingsOnePictureLate"/>): for each bone its movement as its
/// parent saw it, or null when physics has no say in it. Both ends of the way between two whole frames, so that a picture between them lies between theirs.
/// </summary>
public sealed class BoneSwing(int bones)
{
    /// <summary>For the whole frame before.</summary>
    public SwungBone?[] From { get; private set; } = new SwungBone?[bones];

    /// <summary>For the whole frame after, or the one that is shown.</summary>
    public SwungBone?[] To { get; private set; } = new SwungBone?[bones];

    /// <summary>How far the time is from the one to the other, 0 to 1.</summary>
    public float Rate { get; set; } = 1;

    /// <summary>Takes the arrays themselves, for another part of the way.</summary>
    public void Set(SwungBone?[] from, SwungBone?[] to, float rate) => (From, To, Rate) = (from, to, rate);

    /// <summary>What was the second is the first now; the second is to be filled.</summary>
    public void TakeTurns() => (From, To) = (To, From);

    /// <param name="move">What the keys say; becomes what the bone does.</param>
    /// <returns>Whether physics has a say in it, now or at one end of the way.</returns>
    internal bool Apply(int bone, ref Vector3 move, ref Quaternion turn)
    {
        var (from, to) = (Rate >= 1 ? To[bone] : From[bone], To[bone]);
        if (from is not { IsSwung: true } && to is not { IsSwung: true })
        {
            return false;
        }

        var (ownMove, ownTurn) = (move, turn);
        var (firstMove, firstTurn) = from is { } a ? (a.Move ?? ownMove, a.Turn) : (ownMove, ownTurn);
        var (lastMove, lastTurn) = to is { } b ? (b.Move ?? ownMove, b.Turn) : (ownMove, ownTurn);
        (move, turn) = Rate >= 1 ? (lastMove, lastTurn) : (Vector3.Lerp(firstMove, lastMove, Rate), Quaternion.Slerp(firstTurn, lastTurn, Rate));
        return true;
    }
}
