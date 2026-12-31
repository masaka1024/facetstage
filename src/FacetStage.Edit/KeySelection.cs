using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What becomes of the keys that were selected before.</summary>
public enum SelectMode
{
    /// <summary>Nothing else that the timeline shows stays selected.</summary>
    Only,
    Add,
    Remove,
}

/// <summary>What the user selects in the timeline. Nothing of this edits the project, so it belongs into <see cref="EditSession.Select"/>.</summary>
public static class KeySelection
{
    /// <summary>Selects the keys of these tracks from one frame to another, both included.</summary>
    /// <param name="to">Before <paramref name="from"/> when there is none.</param>
    public static PmmDocument Keys(PmmDocument document, IReadOnlyCollection<TrackRef> tracks, int from, int to, SelectMode mode) =>
        Tracks.Edit(document, Tracks.InOrder(mode == SelectMode.Only ? [.. EditRules.TracksShown(document), .. tracks] : tracks), new Selecting([.. tracks], from, to, mode), out _);

    /// <summary>In these tracks just the keys from one frame to another stay selected, both included. The others are left as they are.</summary>
    internal static PmmDocument JustIn(PmmDocument document, IReadOnlyCollection<TrackRef> tracks, int from, int to) =>
        Tracks.Edit(document, Tracks.InOrder(tracks), new Selecting([.. tracks], from, to, SelectMode.Only), out _);

    /// <summary>No key that the timeline shows. Recorded: what a click does where no key is.</summary>
    public static PmmDocument None(PmmDocument document) => Keys(document, [], 0, -1, SelectMode.Only);

    /// <summary>A click with Shift: the keys of one frame come to the others, or go when all of them are selected already.</summary>
    public static PmmDocument Toggle(PmmDocument document, IReadOnlyCollection<TrackRef> tracks, int frame) =>
        Keys(document, tracks, frame, frame, SelectMode.Add) is var added && ReferenceEquals(added, document) ? Keys(document, tracks, frame, frame, SelectMode.Remove) : added;

    /// <summary>
    /// The name of a row was clicked. Recorded (mouse_local, pose_numbers): just this bone is selected, also when it was already. A group stands for all its bones. An expression becomes the
    /// one that its panel shows, and an accessory that of its panel. The keys stay as they are.
    /// </summary>
    public static PmmDocument Row(PmmDocument document, TimelineRow row)
    {
        var bones = row.Tracks.Where(t => t.Kind == TrackKind.Bone).ToArray();
        if (bones.Length > 0)
        {
            return Bones(document, bones[0].Owner, [.. bones.Select(t => t.Item)], SelectMode.Only);
        }

        return row.Tracks is not [var track] ? document : track.Kind switch
        {
            TrackKind.Morph => Morph(document, track.Owner, track.Item),
            TrackKind.Accessory when document.AccessoryPanel.Selected != track.Owner => document with { AccessoryPanel = document.AccessoryPanel with { Selected = track.Owner } },
            _ => document,
        };
    }

    /// <summary>Selects bones, in the picture or by their names. The panel then shows the first of those that came, or when they go one that is left.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="bones">Positions in <see cref="PmmModel.BoneNames"/>, at least one. ASSUMED: the first of them is the one that the panel shows.</param>
    public static PmmDocument Bones(PmmDocument document, int place, IReadOnlyCollection<int> bones, SelectMode mode)
    {
        var model = document.Models[place];
        var meant = bones.ToHashSet();
        var now = model.Now.Bones.ToBuilder();
        var isSame = true;
        for (var i = 0; i < now.Count; i++)
        {
            var isSelected = mode switch { SelectMode.Only => meant.Contains(i), SelectMode.Add => now[i].IsSelected || meant.Contains(i), _ => now[i].IsSelected && !meant.Contains(i) };
            if (now[i].IsSelected != isSelected)
            {
                (now[i], isSame) = (now[i] with { IsSelected = isSelected }, false);
            }
        }

        var shown = mode != SelectMode.Remove ? bones.First() : !meant.Contains(model.Panel.SelectedBone) ? model.Panel.SelectedBone
            : now.Index().Where(b => b.Item.IsSelected).Select(b => (int?)b.Index).FirstOrDefault() ?? model.Panel.SelectedBone;
        return isSame && model.Panel.SelectedBone == shown ? document : With(document, place, model with
        {
            Now = isSame ? model.Now : model.Now with { Bones = now.MoveToImmutable() }, Panel = model.Panel with { SelectedBone = shown },
        });
    }

    /// <summary>
    /// 全て選択: all that can be chosen in the picture too, and those that an IK leads, though they are hidden. No other hidden ones, and the panel goes on showing the same bone. Confirmed by the
    /// recording remove_needless, after_2.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static PmmDocument AllBones(PmmDocument document, int place)
    {
        var model = document.Models[place];
        var places = Scene.ProjectBones.PlacesInFile(model)?.Bones;
        var led = model.Data?.Bones.Select(b => b.Ik?.Target ?? -1).ToHashSet();
        int[] all = [.. Enumerable.Range(0, model.Now.Bones.Length).Where(i => places is null || (places[i] >= 0 && (Scene.BonePicking.CanPick(model.Data!.Bones[places[i]]) || led!.Contains(places[i]))))];
        return all.Length == 0 ? Many(document, place, []) : Bones(document, place, all.Contains(model.Panel.SelectedBone) ? [model.Panel.SelectedBone, .. all] : all, SelectMode.Only);
    }

    /// <summary>未登録選択: just those that were changed without a key.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static PmmDocument Unregistered(PmmDocument document, int place) =>
        Many(document, place, [.. document.Models[place].Now.Bones.Index().Where(b => b.Item.IsEdited).Select(b => b.Index)]);

    /// <summary>The one of the selected bones that the panel shows. A file can say another one there than it says is selected; then the first selected one counts.</summary>
    /// <returns>Null when none is selected.</returns>
    public static int? ShownBone(PmmModel model)
    {
        var (bones, shown) = (model.Now.Bones, model.Panel.SelectedBone);
        return (uint)shown < (uint)bones.Length && bones[shown].IsSelected ? shown : bones.Index().Where(b => b.Item.IsSelected).Select(b => (int?)b.Index).FirstOrDefault();
    }

    /// <summary>
    /// Just these bones. The file then names none of them for the panel: recorded for 未登録選択 (pose_numbers, after_2); <see cref="ShownBone"/> takes the first.
    /// </summary>
    private static PmmDocument Many(PmmDocument document, int place, ImmutableArray<int> bones)
    {
        var after = Bones(document, place, bones.IsEmpty ? [PmmModelPanel.NoBone] : bones, SelectMode.Only);
        return With(after, place, after.Models[place] with { Panel = after.Models[place].Panel with { SelectedBone = PmmModelPanel.NoBone } });
    }

    /// <summary>
    /// One part of the panel for the expressions shows this one. The file has one for each of the four parts, in their order: confirmed by what MMD writes for a model that was just added.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="morph">Position in <see cref="PmmModel.MorphNames"/>.</param>
    public static PmmDocument Morph(PmmDocument document, int place, int morph)
    {
        var model = document.Models[place];

        // 0 is for those that no part shows.
        return model.Data is { } data && ProjectMorphs(model)[morph] is >= 0 and var inFile && data.Morphs[inFile].Panel - 1 is var part
            && (uint)part < (uint)model.Panel.SelectedMorphs.Length && model.Panel.SelectedMorphs[part] != morph
            ? With(document, place, model with { Panel = model.Panel with { SelectedMorphs = model.Panel.SelectedMorphs.SetItem(part, morph) } }) : document;

        static int[] ProjectMorphs(PmmModel model) => Scene.ProjectBones.PlacesInFile(model)!.Value.Morphs;
    }

    private static PmmDocument With(PmmDocument document, int place, PmmModel model) => document with { Models = document.Models.SetItem(place, model) };

    private sealed class Selecting(HashSet<TrackRef> meant, int from, int to, SelectMode mode) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            var isMeant = meant.Contains(track);

            // Only what lies between can change, unless all others are to be let go.
            for (var i = mode == SelectMode.Only ? 0 : KeyEdits.FirstFrom(keys, from); i < keys.Length && (mode == SelectMode.Only || keys[i].Frame <= to); i++)
            {
                var key = keys[i];
                var isSelected = mode == SelectMode.Remove ? !isMeant && key.IsSelected : isMeant && key.Frame >= from && key.Frame <= to;
                if (key.IsSelected != isSelected)
                {
                    (after ??= keys.ToBuilder())[i] = (T)((PmmKey)key with { IsSelected = isSelected });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }
    }
}
