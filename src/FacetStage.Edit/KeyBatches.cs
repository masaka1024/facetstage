using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What 拡縮 and the four entries for whole frames mean. The names are those of a model; ASSUMED: what they stand for in camera mode, where only inserting and removing was recorded.</summary>
[Flags]
public enum KeyParts
{
    None = 0,

    /// <summary>In camera mode the camera.</summary>
    Bones = 1,

    /// <summary>In camera mode the light.</summary>
    Morphs = 2,

    /// <summary>In camera mode self shadow, gravity and accessories.</summary>
    Display = 4,
    All = Bones | Morphs | Display,
}

/// <summary>
/// Moves or removes many keys at once, whether they are selected or not, of all that the timeline shows. The first key of each track stays at the beginning. What was changed without a key is
/// lost, once something changes.
/// </summary>
public static class KeyBatches
{
    /// <summary>
    /// 時間の拡大縮小: the keys from one frame to another come to from + (frame - from) × factor without what is behind the point, and those behind go as far as the end goes. Where two come to
    /// one frame the later one is left. Bones and expressions lose their selection, and the keys of the display from there on get it. All confirmed: scale_shrink, scale_grow.
    /// ASSUMED: that a key which comes to the first one takes its place, as when frames are removed; and that the numbers are those that were typed, not the nearest that a float can have.
    /// </summary>
    /// <param name="to">ASSUMED: when it is the smaller one, the two are exchanged.</param>
    /// <exception cref="EditException">Such a range or factor there cannot be, or a key would come behind the last frame. Nothing was changed.</exception>
    public static PmmDocument Scale(PmmDocument document, int from, int to, decimal factor, KeyParts parts = KeyParts.All)
    {
        var refusal = Speech.Say("範囲にできません", "use a range with");
        KeyEdits.CheckFrame(from, refusal);
        KeyEdits.CheckFrame(to, refusal);
        if (factor is <= 0 or > KeyEdits.LastFrame)
        {
            throw new EditException(Speech.Say($"倍率 {factor} では拡大縮小できません。0より大きい数にしてください。", $"The factor {factor} is not possible. Please use a number above 0."));
        }

        (from, to) = (Math.Min(from, to), Math.Max(from, to));
        var behind = Scaled(to) - to;
        var scaling = new Retiming(f => f < from ? f : f <= to ? Scaled(f) : f + behind) { ScaledFrom = from };
        return EditRules.WithReach(document, Retime(document, parts, scaling), scaling.Last);

        long Scaled(int frame) => from + (long)decimal.Truncate((frame - from) * factor);
    }

    /// <summary>空フレーム挿入: the keys at a frame and behind it go one on. Confirmed: columns, columns_camera. ASSUMED: at frame 0 the first key stays.</summary>
    /// <param name="parts">Bones or morphs in MMD; the display and what is like it never move there.</param>
    /// <exception cref="EditException">A key would come behind the last frame. Nothing was changed.</exception>
    public static PmmDocument InsertFrame(PmmDocument document, int frame, KeyParts parts) => MoveColumns(document, parts, new Retiming(f => f < frame ? f : f + 1L));

    /// <summary>列フレーム削除: the key at a frame goes, and those behind come one back; the next of a bone gets linear curves. The first key goes only when there is one behind it on the next frame. Confirmed: columns, columns_camera.</summary>
    /// <param name="parts">As for <see cref="InsertFrame"/>.</param>
    public static PmmDocument RemoveFrame(PmmDocument document, int frame, KeyParts parts) => MoveColumns(document, parts, new Retiming(f => f < frame ? f : f == frame ? null : f - 1L));

    private static PmmDocument MoveColumns(PmmDocument document, KeyParts parts, Retiming edit)
    {
        var after = Retime(document, parts, edit);
        return EditRules.WithReachOfStage(document, after, edit.Last);
    }

    /// <summary>
    /// 不要フレーム削除: removes the keys that have the same values as the one before and the one behind. Then no key is selected any more, and the next of a bone gets linear curves.
    /// Confirmed: remove_needless. ASSUMED: that a key stays when 物理オフ is another there, and the same in camera mode.
    /// </summary>
    public static PmmDocument RemoveNeedless(PmmDocument document, out int removed)
    {
        // Only when there is something to remove the selection goes: else nothing at all is done.
        var removing = new Removing();
        var after = Tracks.Edit(document, EditRules.TracksShown(document), removing, out _);
        removed = removing.Count;
        return removed == 0 ? document : NowEdits.Shown(KeySelection.None(after));
    }

    /// <summary>
    /// Moves all keys of some tracks but the first of each. What comes before the first frame is gone. MMD leaves <see cref="PmmModel.LastFrame"/> and the scroll bar as they were, however far the keys
    /// go (shift_huge).
    /// </summary>
    /// <param name="tracks">Of those that the timeline shows, each once.</param>
    /// <exception cref="EditException">A key would come behind the last frame. Nothing was changed.</exception>
    internal static PmmDocument Shift(PmmDocument document, IEnumerable<TrackRef> tracks, int frames)
    {
        var after = Retime(document, tracks, new Retiming(f => f + (long)frames is >= 0 and var to ? to : null));
        return ReferenceEquals(after, document) ? document
            : after with { Models = [.. after.Models.Zip(document.Models, (model, old) => model.LastFrame == old.LastFrame ? model : model with { LastFrame = old.LastFrame })] };
    }

    private static PmmDocument Retime(PmmDocument document, KeyParts parts, Retiming edit) =>
        Retime(document, EditRules.TracksShown(document).Where(t => parts.HasFlag(PartOf(t.Kind))), edit);

    private static PmmDocument Retime(PmmDocument document, IEnumerable<TrackRef> tracks, Retiming edit)
    {
        var after = KeyEdits.EditShown(document, tracks, edit);
        return edit.TooFar is not { } frame ? edit.HasMoved ? after : document
            : throw new EditException(Speech.Say($"フレーム {frame:N0} のキーが、フレーム {KeyEdits.LastFrame:N0} より後になります。キーは動かしませんでした。", $"The key at frame {frame:N0} would come after frame {KeyEdits.LastFrame:N0}. No keys were moved."));
    }

    private static KeyParts PartOf(TrackKind kind) => kind switch
    {
        TrackKind.Bone or TrackKind.Camera => KeyParts.Bones,
        TrackKind.Morph or TrackKind.Light => KeyParts.Morphs,
        _ => KeyParts.Display,
    };

    /// <summary>With linear curves, if it is of a bone. MMD does so with the key behind one that a batch removes; that of the camera keeps its own (columns_camera).</summary>
    private static T Straight<T>(T key) where T : PmmKey =>
        key is PmmBoneKey bone && EditRules.CurvesWithoutSetting(null, isCamera: false) is var linear && !bone.Interpolation.AsSpan().SequenceEqual(linear.AsSpan())
            ? (T)(PmmKey)(bone with { Interpolation = linear }) : key;

    /// <param name="to">Where a frame goes, never past the one before it; null when its key goes away.</param>
    private sealed class Retiming(Func<int, long?> to) : ITrackEdit
    {
        /// <summary>For 拡縮, where it begins: MMD then also changes the selection, and the curve of the first key of a bone, which leads nowhere.</summary>
        public int? ScaledFrom { get; init; }

        /// <summary>Whether a key has another frame, or is gone. ASSUMED: without that nothing at all is done, though MMD lets the selection go then too.</summary>
        public bool HasMoved { get; private set; }

        /// <summary>The last frame that a key came to from another; 0 without any.</summary>
        public int Last { get; private set; }

        /// <summary>The first of the keys that would come behind the last frame, or null.</summary>
        public int? TooFar { get; private set; }

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            var after = new List<T>(keys.Length);
            var (isSame, isBehindRemoved) = (true, false);
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                var frame = i == 0 ? key.Frame : to(key.Frame);
                if (frame > KeyEdits.LastFrame && frame != key.Frame)
                {
                    TooFar = Math.Min(TooFar ?? int.MaxValue, key.Frame);
                    return keys;
                }

                HasMoved |= frame != key.Frame;
                if (frame is not { } place)
                {
                    (isSame, isBehindRemoved) = (false, true);
                    continue;
                }

                Last = place != key.Frame ? Math.Max(Last, (int)place) : Last;

                var put = Changed(track, isBehindRemoved ? Straight(key) : key, (int)place, i == 0);
                isBehindRemoved = false;
                isSame &= ReferenceEquals(put, key);
                if (after.Count > 0 && after[^1].Frame == place)
                {
                    // A key that takes the place of the first one, when frame 0 is removed, is removed itself for MMD.
                    after[^1] = KeyPlaces.At(put, after.Count - 1);
                    (isSame, isBehindRemoved) = (false, ScaledFrom is null);
                }
                else
                {
                    after.Add(put);
                }
            }

            return isSame ? keys : ImmutableCollectionsMarshal.AsImmutableArray(after.ToArray());
        }

        private T Changed<T>(TrackRef track, T key, int frame, bool isFirst) where T : PmmKey
        {
            var isSelected = (ScaledFrom, track.Kind) switch
            {
                (not null, TrackKind.Bone or TrackKind.Morph) => false,
                ({ } from, TrackKind.Display) => key.IsSelected || (!isFirst && key.Frame >= from),
                _ => key.IsSelected,
            };
            key = ScaledFrom is not null && isFirst ? Straight(key) : key;
            return key.Frame == frame && key.IsSelected == isSelected ? key : (T)((PmmKey)key with { Frame = frame, IsSelected = isSelected });
        }
    }

    private sealed class Removing : ITrackEdit
    {
        public int Count { get; private set; }

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            List<T>? after = null;
            for (var i = 1; i < keys.Length; i++)
            {
                if (i + 1 < keys.Length && SaysTheSame(keys[i], keys[i - 1]) && SaysTheSame(keys[i], keys[i + 1]))
                {
                    after ??= [.. keys[..i]];
                    Count++;
                }
                else if (after is not null)
                {
                    after.Add(SaysTheSame(keys[i], keys[i - 1]) && after[^1].Frame != keys[i - 1].Frame ? Straight(keys[i]) : keys[i]);
                }
            }

            return after is null ? keys : [.. after];
        }

        /// <summary>Just the same numbers. What is nearly so stays, as in MMD.</summary>
        private static bool SaysTheSame(PmmKey a, PmmKey b) => (a, b) switch
        {
            (PmmBoneKey x, PmmBoneKey y) => (x.Move, x.Turn, x.IsPhysicsOff) == (y.Move, y.Turn, y.IsPhysicsOff),
            (PmmMorphKey x, PmmMorphKey y) => x.Weight == y.Weight,
            (PmmDisplayKey x, PmmDisplayKey y) => x.IsVisible == y.IsVisible && x.Ik.SequenceEqual(y.Ik) && x.Parents.SequenceEqual(y.Parents),
            (PmmCameraKey x, PmmCameraKey y) => (x.Distance, x.Position, x.Angle, x.Follow, x.IsPerspectiveOff, x.ViewAngle) == (y.Distance, y.Position, y.Angle, y.Follow, y.IsPerspectiveOff, y.ViewAngle),
            _ => a with { Frame = 0, IsSelected = false, Place = 0 } == b with { Frame = 0, IsSelected = false, Place = 0 },
        };
    }
}
