using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The bones that physics moves, and whether it moves them from a key on: the three entries at the end of MMD's menu 物理演算, as the recording physics_keys has them. Which bones these are only
/// the file of the model says; without it nothing is done.
/// </summary>
public static class PhysicsKeys
{
    /// <summary>Those that physics moves; none when the file of the model is missing.</summary>
    /// <returns>Positions in <see cref="PmmModel.BoneNames"/>.</returns>
    public static ImmutableArray<int> BonesOf(PmmModel model) =>
        ProjectBones.MovedByPhysics(model) is { } moved ? [.. moved.Index().Where(bone => bone.Item).Select(bone => bone.Index)] : [];

    /// <summary>物理影響ボーン選択: just these bones, and the panel shows the last of them (after). The keys stay as they are.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <returns>
    /// The same project when there are none. ASSUMED: MMD was not recorded with such a model, nor with a bone that physics moves and that is hidden; here such a one is selected, too, though
    /// nobody can pick it in the picture.
    /// </returns>
    public static PmmDocument SelectBones(PmmDocument document, int place) =>
        BonesOf(document.Models[place]) is [.. var others, var last] ? KeySelection.Bones(document, place, [last, .. others], SelectMode.Only) : document;

    /// <summary>
    /// 全ての物理ONフレーム(X印)選択: of all keys that the timeline shows just those from which on physics moves the bone, at all frames (after_2). ASSUMED: one with 物理オフ is left out, as the name
    /// says; in the recording there was none. So when all of them have it, nothing is selected afterwards.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <returns>The same project when no bone is moved by physics.</returns>
    public static PmmDocument SelectKeys(PmmDocument document, int place) => BonesOf(document.Models[place]) is { IsEmpty: false } bones
        ? Tracks.Edit(document, EditRules.TracksShown(document), new Selecting([.. bones.Select(bone => new TrackRef(TrackKind.Bone, place, bone))]), out _) : document;

    /// <summary>Whether <see cref="SelectKeys"/> finds any: a key from which on physics moves its bone.</summary>
    public static bool HasActive(PmmModel model) => BonesOf(model).Any(bone => model.Bones[bone].Any(key => !key.IsPhysicsOff));

    /// <summary>Whether <see cref="Convert"/> has anything to work on: a selected key of a bone that physics moves.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static bool HasSelected(PmmDocument document, int place) =>
        document.Models[place] is var model && BonesOf(model).Any(bone => KeyEdits.HasSelected(model.Bones[bone]));

    /// <summary>
    /// 物理ON/OFFフレーム変換 of the selected keys; those of bones that physics does not move stay. Confirmed by physics_keys, after_3 and after_4: what was changed without a key is lost, and
    /// 物理オフ of now is that of the keys again.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <returns>The same project when all of these keys are so already.</returns>
    public static PmmDocument Convert(PmmDocument document, int place, bool isOff) =>
        KeyEdits.EditShown(document, BonesOf(document.Models[place]).Select(bone => new TrackRef(TrackKind.Bone, place, bone)), new Converting(isOff));

    private sealed class Selecting(HashSet<TrackRef> meant) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            var isMeant = meant.Contains(track);
            for (var i = 0; i < keys.Length; i++)
            {
                var isSelected = isMeant && keys[i] is PmmBoneKey { IsPhysicsOff: false };
                if (keys[i].IsSelected != isSelected)
                {
                    (after ??= keys.ToBuilder())[i] = (T)((PmmKey)keys[i] with { IsSelected = isSelected });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }
    }

    private sealed class Converting(bool isOff) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            for (var i = 0; i < keys.Length; i++)
            {
                if (keys[i] is PmmBoneKey { IsSelected: true } key && key.IsPhysicsOff != isOff)
                {
                    (after ??= keys.ToBuilder())[i] = (T)(PmmKey)(key with { IsPhysicsOff = isOff });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }
    }
}
