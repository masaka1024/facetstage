using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Changes what the panels of a model show, without a key: it is lost when the frame changes, unless <see cref="KeyEdits.Register"/> makes keys of it.</summary>
public static class PoseEdits
{
    internal const float ShortestTurn = 1e-6f;

    private const float OneTurn = 1e-5f;

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bone">Position in <see cref="PmmModel.BoneNames"/>.</param>
    /// <param name="turn">Of any length but 0, unless the bone has such a one already.</param>
    /// <exception cref="EditException">It is no number.</exception>
    public static PmmDocument SetBone(PmmDocument document, int model, int bone, Vector3 move, Quaternion turn)
    {
        var source = document.Models[model];
        var old = source.Now.Bones[bone];
        // A damaged file can have no turn at all, and then it comes back here when only the place is changed.
        turn = turn == default && old.Turn == default ? Quaternion.Identity : turn;
        var length = turn.Length();
        if (!float.IsFinite(move.X) || !float.IsFinite(move.Y) || !float.IsFinite(move.Z) || !float.IsFinite(length) || length < ShortestTurn)
        {
            throw new EditException(Speech.Say($"ボーン「{ListedNames.Bones(source)[bone]}」の位置か角度が、正しい数ではありません。変えませんでした。", $"The position or the angle of the bone \"{SpokenNames.OfBone(source, bone)}\" is not a correct number. Nothing was changed."));
        }

        // One from the file stays to the last bit.
        turn = MathF.Abs(length - 1) < OneTurn ? turn : Quaternion.Normalize(turn);
        if (old.Move == move && old.Turn == turn)
        {
            return document;
        }

        var now = EditRules.Marked(old with { Move = move, Turn = turn }, true);
        return With(document, model, source.Now with { Bones = source.Now.Bones.SetItem(bone, now) });
    }

    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="morph">Position in <see cref="PmmModel.MorphNames"/>.</param>
    /// <exception cref="EditException">It is no number.</exception>
    public static PmmDocument SetMorph(PmmDocument document, int model, int morph, float weight)
    {
        var source = document.Models[model];
        if (!float.IsFinite(weight))
        {
            throw new EditException(Speech.Say($"表情「{ListedNames.Morphs(source)[morph]}」の量が、正しい数ではありません。変えませんでした。", $"The weight of the facial expression \"{SpokenNames.OfMorph(source, morph)}\" is not a correct number. Nothing was changed."));
        }

        return source.Now.Morphs[morph] == weight ? document : With(document, model, source.Now with { Morphs = source.Now.Morphs.SetItem(morph, weight) });
    }

    /// <summary>
    /// Gives how these bones stand to those on the other side, as コピー and 反転ペースト do it: 左 in a name is 右 there, and left and right are exchanged in the value. A bone in the middle
    /// is mirrored itself.
    /// </summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bones">Positions in <see cref="PmmModel.BoneNames"/>.</param>
    public static PmmDocument Mirror(PmmDocument document, int model, IReadOnlyCollection<int> bones) => PoseCopy.Of(document, model, bones).Paste(document, model, isMirrored: true);

    /// <summary>初期化: the bones stand as the model has them, without a key. ASSUMED, as nobody recorded it: they get the mark, as with any other way to change them.</summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bones">Positions in <see cref="PmmModel.BoneNames"/>.</param>
    public static PmmDocument Reset(PmmDocument document, int model, IReadOnlyCollection<int> bones) =>
        bones.Aggregate(document, (d, bone) => SetBone(d, model, bone, Vector3.Zero, Quaternion.Identity));

    private static PmmDocument With(PmmDocument document, int model, PmmModelNow now) =>
        document with { Models = document.Models.SetItem(model, document.Models[model] with { Now = now }) };
}
