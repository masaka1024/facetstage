using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>One entry of the list beside 範囲選択: whose keys are meant.</summary>
/// <param name="Tracks">Those of now: for 選択ﾎﾞｰﾝ they change with the selection.</param>
/// <param name="Replaces">What is selected elsewhere in the timeline is let go: only 全ﾌﾚｰﾑ does so.</param>
/// <param name="IsInMmd">MMD's list has it too. The place of another one means nothing to MMD and must not be written into a file. All of those are at the end.</param>
public sealed record RangeTarget(string Name, ImmutableArray<TrackRef> Tracks, bool Replaces, bool IsInMmd = true);

/// <summary>Selects many keys at once: 範囲選択 and 縦選択. Nothing of this edits the project, so it belongs into <see cref="EditSession.Select"/>.</summary>
public static class KeyRanges
{
    /// <summary>選択ﾎﾞｰﾝ, which is chosen for a model that was just added or opened: position in <see cref="Targets"/>.</summary>
    public const int UsualTarget = 3;

    /// <summary>
    /// What MMD's list has, in its order, so that the numbers in a file mean the same: confirmed by the recordings range_model and range_camera, and by range_order entry by entry for two models,
    /// as far as their first 200. The second entry is the first bone of the group without a title; when that has more of them, MMD leaves those out, though they have rows. What MMD's list does not
    /// have is added at the end: see <see cref="RangeTarget.IsInMmd"/>. ASSUMED: in a model without such a group the second entry is the first bone of all.
    /// </summary>
    /// <param name="morph">For 選択表情: the one that the user chose last, a position in <see cref="PmmModel.MorphNames"/>; null for none yet. The four that the panel shows are not meant: MMD
    /// selected none of their keys in a project that was just opened (range_model, after_5). ASSUMED: that it is the last chosen one then.</param>
    public static ImmutableArray<RangeTarget> Targets(PmmDocument document, int? morph = null)
    {
        if (document.View.IsEditingCamera || (uint)document.View.SelectedModel >= (uint)document.Models.Length)
        {
            return [.. TimelineRows.Of(document with { View = document.View with { IsEditingCamera = true } }).Select(row => new RangeTarget(row.Name, row.Tracks, false))];
        }

        var place = document.View.SelectedModel;
        var model = document.Models[place];
        var all = TimelineRows.Each(document, place).ToArray();
        var bones = all.Where(t => t.Track.Kind == TrackKind.Bone).ToArray();
        var morphs = all.Where(t => t.Track.Kind == TrackKind.Morph).ToArray();
        var centre = bones.Where(b => b.IsAlone).Concat(bones).Take(1).ToArray();
        return
        [
            new(TimelineTexts.AllKeys, [.. EditRules.TracksShown(document)], true),
            new(centre is [var first] ? first.Name : TimelineTexts.NoName, [.. centre.Select(b => b.Track)], false),
            new(TimelineTexts.DisplayKeys, [new TrackRef(TrackKind.Display, place, 0)], false),
            new(TimelineTexts.SelectedBones, [.. bones.Where(b => model.Now.Bones[b.Track.Item].IsSelected).Select(b => b.Track)], false),
            new(TimelineTexts.SelectedMorphs, [.. morphs.Where(m => m.Track.Item == morph).Select(m => m.Track)], false),

            // ASSUMED: that these two add to the selection, as all others but the first do. It was not recorded.
            new(TimelineTexts.AllMorphKeys, [.. morphs.Select(m => m.Track)], false),
            .. morphs.Where(m => !m.IsHidden).Select(One),
            new(TimelineTexts.AllBoneKeys, [.. bones.Select(b => b.Track)], false),
            .. bones.Where(b => !b.IsHidden && !b.IsAlone && !centre.Contains(b)).Select(One),

            // Of the bones above all groups only the first has an entry in MMD.
            .. all.Where(t => (t.IsHidden || (t.IsAlone && t.Track.Kind == TrackKind.Bone)) && !centre.Contains(t)).Select(t => One(t) with { IsInMmd = false }),
        ];

        static RangeTarget One((TrackRef Track, string Name, bool, bool) row) => new(row.Name, [row.Track], false);
    }

    /// <summary>
    /// Selects the keys of a target from one frame to another, both included. For a model they come to those that are selected already; in camera mode those of the same row outside go. Both
    /// confirmed: range_model, range_camera.
    /// </summary>
    /// <param name="to">ASSUMED: when it is the smaller one, the two are exchanged.</param>
    public static PmmDocument Select(PmmDocument document, RangeTarget target, int from, int to)
    {
        (from, to) = (Math.Min(from, to), Math.Max(from, to));
        return document.View.IsEditingCamera ? KeySelection.JustIn(document, target.Tracks, from, to)
            : KeySelection.Keys(document, target.Tracks, from, to, target.Replaces ? SelectMode.Only : SelectMode.Add);
    }

    /// <summary>All keys of some tracks that the timeline shows, beside those that are selected already. ASSUMED, for the entries of the menu 編集 that say 全…選択: no recording has them.</summary>
    public static PmmDocument SelectAll(PmmDocument document, Func<TrackRef, bool> isMeant) =>
        KeySelection.Keys(document, [.. EditRules.TracksShown(document).Where(isMeant)], 0, int.MaxValue, SelectMode.Add);

    /// <summary>縦選択: all keys that the timeline shows at the frames that have a selected one. Confirmed by the recording column_select.</summary>
    public static PmmDocument SelectColumns(PmmDocument document)
    {
        var tracks = EditRules.TracksShown(document).ToArray();
        var finding = new Finding();
        Tracks.Edit(document, tracks, finding, out _);
        return finding.Frames.Count == 0 ? document : Tracks.Edit(document, tracks, new Adding(finding.Frames), out _);
    }

    /// <summary>Changes nothing.</summary>
    private sealed class Finding : ITrackEdit
    {
        public HashSet<int> Frames { get; } = [];

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            foreach (var key in keys)
            {
                if (key.IsSelected)
                {
                    Frames.Add(key.Frame);
                }
            }

            return keys;
        }
    }

    private sealed class Adding(HashSet<int> frames) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            for (var i = 0; i < keys.Length; i++)
            {
                if (!keys[i].IsSelected && frames.Contains(keys[i].Frame))
                {
                    (after ??= keys.ToBuilder())[i] = (T)((PmmKey)keys[i] with { IsSelected = true });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }
    }
}
