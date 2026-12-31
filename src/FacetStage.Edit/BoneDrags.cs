using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The selected bones of a model while they are dragged, as they were at the beginning. Each edit is made of that beginning with the whole amount until now, so nothing adds up. It
/// changes what the panels show and marks it as not registered; no key is set.
/// <para>
/// ASSUMED, as MMD was recorded with one bone alone: each one turns around itself, so that a finger curls. A bone that hangs on another one that is moved too goes along with it, and is
/// not moved a second time.
/// </para>
/// </summary>
public sealed class BoneDrags
{
    private readonly int _model;
    private readonly ImmutableArray<(int Bone, BoneDragStart Start)> _bones;

    private BoneDrags(int model, ImmutableArray<(int, BoneDragStart)> bones) => (_model, _bones) = (model, bones);

    /// <param name="pose">The last picture: only for how what the bones hang on stands.</param>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="moves">Whether they are to be moved; otherwise turned.</param>
    /// <returns>Null when nothing that is selected can be dragged so.</returns>
    public static BoneDrags? Take(PmmDocument document, PoseState pose, int model, bool moves)
    {
        if (pose.Models.FirstOrDefault(m => m.Index == model) is not { } shown || document.Models[model] is not { Data: { } data } source)
        {
            return null;
        }

        var meant = Draggable(source, moves).ToArray();
        if (moves)
        {
            var places = meant.Select(m => m.Place).ToHashSet();
            meant = [.. meant.Where(m => !HangsOnOne(data, m.Place, places))];
        }

        return meant.Length == 0 ? null : new BoneDrags(model, [.. meant.Select(m => (m.Bone, StartOf(source.Now.Bones[m.Bone], shown, m.Place)))]);
    }

    /// <summary>Whether any selected bone can be moved, or turned.</summary>
    public static bool Can(PmmModel model, bool moves) => Draggable(model, moves).Any();

    /// <param name="bone">Position in <see cref="PmmModel.BoneNames"/>. Selected or not.</param>
    /// <returns>Whether this bone can be moved, or turned. Without the file of the model nobody knows.</returns>
    public static bool Can(PmmModel model, int bone, bool moves) => model.Data is { } data && ProjectBones.PlacesInFile(model) is var (places, _) && places[bone] >= 0 && Can(data.Bones[places[bone]], moves);

    /// <param name="bone">Position in <see cref="PmmModel.BoneNames"/>.</param>
    /// <returns>The axis of a bone that can turn about one alone, of length 1; null for any other.</returns>
    public static Vector3? OnlyAxis(PmmModel model, int bone) => model.Data is { } data && ProjectBones.PlacesInFile(model) is var (places, _) && places[bone] >= 0 ? OnlyAxis(data.Bones[places[bone]]) : null;

    /// <summary>The same for a bone of a model file.</summary>
    internal static Vector3? OnlyAxis(Bone bone) => (bone.Flags & BoneFlags.FixedAxis) != 0 && bone.FixedAxis != Vector3.Zero ? Vector3.Normalize(bone.FixedAxis) : null;

    /// <summary>At which bone the handles stand: the one that the panel shows, or when that cannot be dragged so, the first that can.</summary>
    /// <returns>A position in <see cref="PmmModel.BoneNames"/>, or null when <see cref="Can"/> says no.</returns>
    public static int? Middle(PmmModel model, bool moves)
    {
        var shown = KeySelection.ShownBone(model);
        var able = Draggable(model, moves).Select(b => (int?)b.Bone).ToArray();
        return able.Contains(shown) ? shown : able.FirstOrDefault();
    }

    /// <summary>One of the marks at the lower right: see <see cref="BoneDrag.Apply"/>.</summary>
    /// <param name="document">As it was at the beginning.</param>
    public PmmDocument Along(PmmDocument document, DragAxis axis, float amount, DragSpace space) => With(document, start => BoneDrag.Apply(start, axis, amount, space));

    /// <param name="document">As it was at the beginning.</param>
    /// <param name="way">In the scene.</param>
    public PmmDocument Move(PmmDocument document, Vector3 way) => With(document, start => (way == Vector3.Zero ? start.Move : BoneDrag.Move(start, way), start.Turn));

    /// <param name="document">As it was at the beginning.</param>
    /// <param name="axis">In the scene, of length 1.</param>
    public PmmDocument Turn(PmmDocument document, Vector3 axis, float angle) => With(document, start => (start.Move, angle == 0 ? start.Turn : BoneDrag.Turn(start, axis, angle)));

    /// <summary>Hidden ones are not, though a click on the name of a group selects them too.</summary>
    private static IEnumerable<(int Bone, int Place)> Draggable(PmmModel model, bool moves)
    {
        if (model.Data is not { } data || ProjectBones.PlacesInFile(model) is not var (places, _))
        {
            yield break;
        }

        for (var i = 0; i < model.Now.Bones.Length; i++)
        {
            if (model.Now.Bones[i].IsSelected && places[i] >= 0 && Can(data.Bones[places[i]], moves))
            {
                yield return (i, places[i]);
            }
        }
    }

    private static bool Can(Bone bone, bool moves) => BonePicking.CanPick(bone) && (bone.Flags & (moves ? BoneFlags.Movable : BoneFlags.Rotatable)) != 0;

    private static bool HangsOnOne(ModelData data, int bone, HashSet<int> others)
    {
        // Counted, as the parents in a damaged file can go round in a circle.
        var parent = data.Bones[bone].Parent;
        for (var i = 0; i < data.Bones.Length && (uint)parent < (uint)data.Bones.Length; i++)
        {
            if (others.Contains(parent))
            {
                return true;
            }

            parent = data.Bones[parent].Parent;
        }

        return false;
    }

    private static BoneDragStart StartOf(PmmBoneNow now, ModelPose shown, int place)
    {
        return new BoneDragStart(now.Move, now.Turn, shown.Above[place], OnlyAxis(shown.Data.Bones[place])) { Axes = BoneAxes.Of(shown.Data, place) };
    }

    /// <returns>The same object when nothing is changed, so that a click leaves no step.</returns>
    private PmmDocument With(PmmDocument document, Func<BoneDragStart, (Vector3 Move, Quaternion Turn)> change)
    {
        var model = document.Models[_model];
        ImmutableArray<PmmBoneNow>.Builder? now = null;
        foreach (var (bone, start) in _bones)
        {
            var (move, turn) = change(start);
            if (move != start.Move || turn != start.Turn)
            {
                (now ??= model.Now.Bones.ToBuilder())[bone] = EditRules.Marked(model.Now.Bones[bone], true) with { Move = move, Turn = turn };
            }
        }

        return now is null ? document : document with { Models = document.Models.SetItem(_model, model with { Now = model.Now with { Bones = now.MoveToImmutable() } }) };
    }
}
