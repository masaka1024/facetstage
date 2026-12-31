using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What コピー of the panel for the bones took: how some bones stood. It stays in this program and has nothing to do with the keys that the timeline copies.</summary>
public sealed class PoseCopy
{
    private const char Left = '左', Right = '右';

    private readonly PmmModel _model;

    private readonly ImmutableArray<(int Bone, Vector3 Move, Quaternion Turn)> _bones;

    private PoseCopy(PmmModel model, ImmutableArray<(int, Vector3, Quaternion)> bones) => (_model, _bones) = (model, bones);

    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bones">Positions in <see cref="PmmModel.BoneNames"/>.</param>
    public static PoseCopy Of(PmmDocument document, int place, IReadOnlyCollection<int> bones)
    {
        var model = document.Models[place];
        return new(model, [.. bones.Distinct().Order().Select(bone => (bone, model.Now.Bones[bone].Move, model.Now.Bones[bone].Turn))]);
    }

    /// <summary>
    /// The bones with these names stand so, without a key, and are the ones that are selected then. Confirmed by the recording pose_mirror: mirrored, 左 in a name is 右 and the other way round,
    /// X of the place and Y and Z of the turn change their sign, a bone in the middle is mirrored itself, and all get the mark, also where nothing changes. ASSUMED: that a bone without another side
    /// goes nowhere, and that it is the same without mirroring.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: any model.</param>
    /// <param name="missing">The names of those that this model does not have, or for which nobody can say which it is: see <see cref="ItemNames"/>.</param>
    /// <returns>The same project when it has none of the bones.</returns>
    public PmmDocument Paste(PmmDocument document, int place, bool isMirrored, out ImmutableArray<string> missing)
    {
        var model = document.Models[place];
        var (names, own, isOneFile) = (ItemNames.OfBones(_model), ItemNames.OfBones(model), ItemNames.AreOfOneFile(_model, model));
        var now = model.Now.Bones.ToBuilder();
        var (pasted, lost) = (new List<int>(), new List<string>());
        foreach (var (bone, move, turn) in _bones)
        {
            if (own.Find(names, bone, isMirrored, isOneFile) is not { } to)
            {
                lost.Add(TimelineRows.Shown(isMirrored ? OtherSide(names[bone]) : names[bone]));
                continue;
            }

            var (its, itsTurn) = isMirrored ? Mirrored(move, turn) : (move, turn);
            now[to] = EditRules.Marked(now[to], true) with { Move = its, Turn = itsTurn };
            pasted.Add(to);
        }

        missing = [.. lost];
        if (pasted.Count == 0)
        {
            return document;
        }

        document = document with { Models = document.Models.SetItem(place, model with { Now = model.Now with { Bones = now.MoveToImmutable() } }) };

        // MMD's panel then shows the last one.
        return KeySelection.Bones(document, place, [.. pasted.OrderDescending()], SelectMode.Only);
    }

    /// <inheritdoc cref="Paste(PmmDocument, int, bool, out ImmutableArray{string})"/>
    public PmmDocument Paste(PmmDocument document, int place, bool isMirrored) => Paste(document, place, isMirrored, out _);

    internal static (Vector3 Move, Quaternion Turn) Mirrored(Vector3 move, Quaternion turn) => (move with { X = -move.X }, new Quaternion(turn.X, -turn.Y, -turn.Z, turn.W));

    /// <summary>左 is 右 and the other way round. The same when it has no side.</summary>
    internal static string OtherSide(string name) => string.Create(name.Length, name, static (letters, name) =>
    {
        for (var i = 0; i < name.Length; i++)
        {
            letters[i] = name[i] switch { Left => Right, Right => Left, var letter => letter };
        }
    });
}
