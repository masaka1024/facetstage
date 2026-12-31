using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>One row of the timeline.</summary>
/// <param name="Name">As the model file has it, also with letters that a PMM cannot have; in the English window the English one, when there is one.</param>
/// <param name="Tracks">What it stands for: one track, or all of a group.</param>
/// <param name="IsSelected">MMD shows it red: what is selected is in it. An open group is not, as its rows show it themselves.</param>
public sealed record TimelineRow(string Name, ImmutableArray<TrackRef> Tracks, bool IsGroup, bool IsOpen, bool IsSelected)
{
    /// <summary>For a group: which one it is, for <see cref="TimelineRows.SetOpen"/>.</summary>
    public int Group { get; init; } = -1;

    /// <summary>It belongs to the open group above it.</summary>
    public bool IsMember { get; init; }

    /// <summary>For each entry of <see cref="Tracks"/>, whether physics moves it.</summary>
    internal ImmutableArray<bool> MovedByPhysics { get; init; } = [];

    /// <summary>Those whose keys stand in this row: none in that of an open group, as each has its own.</summary>
    public ImmutableArray<TrackRef> KeyTracks => IsGroup && IsOpen ? [] : Tracks;
}

/// <summary>What a PMM has no place for.</summary>
/// <param name="Open">Open groups that have no mark in the file: the number of the model, and the group.</param>
/// <param name="Open">Groups for which the file has no mark.</param>
/// <param name="Chosen">The row of the camera, the light and so on that the user has clicked last.</param>
public sealed record TimelineMarks(ImmutableHashSet<(ModelKey Model, int Group)> Open, TrackRef? Chosen)
{
    public static readonly TimelineMarks None = new([], null);

    /// <summary>Further rows that are chosen beside <see cref="Chosen"/>, which is the one that was clicked last.</summary>
    public ImmutableHashSet<TrackRef> Others { get; init; } = [];

    /// <summary>For another state of the project: the rows of an accessory go with it wherever it stands now, and those of one that is no more are not chosen.</summary>
    public TimelineMarks For(PmmDocument before, PmmDocument after)
    {
        if (before.Accessories == after.Accessories || before.Accessories.Select(a => a.Number).SequenceEqual(after.Accessories.Select(a => a.Number)))
        {
            return this;
        }

        TrackRef[] all = [.. Others.Select(Moved).OfType<TrackRef>()];

        // As after a click with Ctrl on the one that has gone.
        var chosen = Chosen is { } row ? Moved(row) ?? all.Cast<TrackRef?>().FirstOrDefault() : null;
        return this with { Chosen = chosen, Others = [.. all.Where(other => other != chosen)] };

        TrackRef? Moved(TrackRef row) => row.Kind != TrackKind.Accessory ? row
            : SceneEdits.PlaceIn(after, before, row.Owner) is { } place ? row with { Owner = place } : null;
    }

    public bool Has(TrackRef row) => Chosen == row || Others.Contains(row);

    /// <summary>
    /// A row of the camera mode was clicked. ASSUMED: with Shift or Ctrl it comes to the others, or goes when it is chosen already, as with keys. The plan wants several to be registered at once,
    /// and in the recording scene_enter only one could be chosen.
    /// </summary>
    /// <param name="adds">Whether one of these keys is held.</param>
    public TimelineMarks Choose(TrackRef row, bool adds)
    {
        if (!adds)
        {
            return Chosen == row && Others.IsEmpty ? this : this with { Chosen = row, Others = [] };
        }

        if (Has(row))
        {
            var left = Others.Remove(row);
            return Chosen != row ? this with { Others = left } : left.IsEmpty ? this with { Chosen = null } : left.First() is var next ? this with { Chosen = next, Others = left.Remove(next) } : this;
        }

        return this with { Chosen = row, Others = Chosen is { } before ? Others.Add(before) : Others };
    }
}

/// <summary>
/// Which rows MMD's timeline has. In camera mode they are the camera and all that belongs to no model. For a model they are its first group without a title, the display, and its other groups,
/// which can be opened: confirmed by MMD's own picture (testdata\reference_window) of a project whose file says which groups are open.
/// </summary>
/// <remarks>
/// The marks in the file are, in this order, that of the first group, which MMD never shows, one that belongs to the row of the display, and those of the other groups. When no expression is in their group there is no mark for it (<see cref="ModelInProject"/>), and so no row here.
/// MMD does not show bones that are in no group. Here they stand in one more group at the end, so that their keys can be reached: deleting takes them too.
/// </remarks>
public static class TimelineRows
{
    /// <summary>The mark of the expressions in the file, of a model that has any.</summary>
    private const int Morphs = 2;

    /// <summary>The group for all that is in none. It has no mark in the file, and no other group can have this number.</summary>
    private const int Rest = int.MaxValue;

    /// <summary>
    /// For each model the groups of its file, kept as long as the names of its bones are, which no edit changes: to look them up takes longer than all else here, and the rows are asked for
    /// with every step.
    /// </summary>
    private static readonly ConditionalWeakTable<Cp932Text[], Structure> Known = [];

    public static ImmutableArray<TimelineRow> Of(PmmDocument document) => Of(document, TimelineMarks.None);

    public static ImmutableArray<TimelineRow> Of(PmmDocument document, TimelineMarks marks)
    {
        var place = document.View.SelectedModel;
        if (document.View.IsEditingCamera || (uint)place >= (uint)document.Models.Length)
        {
            return OfCamera(document, marks);
        }

        var model = document.Models[place];
        var rows = ImmutableArray.CreateBuilder<TimelineRow>();
        foreach (var group in StructureOf(model, place).Groups)
        {
            if (!group.HasTitle)
            {
                AddEach(group, isMember: false);
                continue;
            }

            var isOpen = group.Number < model.Panel.OpenFrames.Length ? model.Panel.OpenFrames[group.Number] : marks.Open.Contains((new ModelKey(model), group.Number));

            // Expressions do not count: one of each kind is always chosen, and MMD's picture has the closed group black.
            var isSelected = !isOpen && group.Tracks.Any(t => t.Kind == TrackKind.Bone && model.Now.Bones[t.Item].IsSelected);
            rows.Add(new TimelineRow(group.Name, group.Tracks, true, isOpen, isSelected) { Group = group.Number, MovedByPhysics = group.MovedByPhysics });
            if (isOpen)
            {
                AddEach(group, isMember: true);
            }
        }

        return rows.DrainToImmutable();

        void AddEach(Group group, bool isMember)
        {
            for (var i = 0; i < group.Tracks.Length; i++)
            {
                var track = group.Tracks[i];
                var isSelected = track.Kind switch
                {
                    TrackKind.Bone => model.Now.Bones[track.Item].IsSelected,
                    TrackKind.Morph => model.Panel.SelectedMorphs.Contains(track.Item),
                    _ => false,
                };
                rows.Add(new TimelineRow(group.Names[i], [track], false, false, isSelected) { IsMember = isMember, MovedByPhysics = [group.MovedByPhysics[i]] });
            }
        }
    }

    /// <summary>All that a model has, in the order of its rows, whether they are open or not: each once, though a track can stand in several groups.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <returns>For each its name, whether it stands above all groups, and whether it is in none and so has no row in MMD.</returns>
    internal static IEnumerable<(TrackRef Track, string Name, bool IsAlone, bool IsHidden)> Each(PmmDocument document, int place) =>
        StructureOf(document.Models[place], place).Groups
            .SelectMany(g => g.Tracks.Zip(g.Names, (track, name) => (track, name, !g.HasTitle && track.Kind != TrackKind.Display, g.IsLeftOver)))
            .DistinctBy(t => t.track);

    /// <summary>Opens or closes a group: in the project when its file has a mark for it, else in the marks beside it.</summary>
    /// <param name="group">See <see cref="TimelineRow.Group"/>.</param>
    public static (PmmDocument Document, TimelineMarks Marks) SetOpen(PmmDocument document, TimelineMarks marks, int group, bool isOpen)
    {
        var place = document.View.SelectedModel;
        var model = document.Models[place];
        if (group >= model.Panel.OpenFrames.Length)
        {
            var key = (new ModelKey(model), group);
            return (document, marks with { Open = isOpen ? marks.Open.Add(key) : marks.Open.Remove(key) });
        }

        return model.Panel.OpenFrames[group] == isOpen ? (document, marks)
            : (document with { Models = document.Models.SetItem(place, model with { Panel = model.Panel with { OpenFrames = model.Panel.OpenFrames.SetItem(group, isOpen) } }) }, marks);
    }

    private static ImmutableArray<TimelineRow> OfCamera(PmmDocument document, TimelineMarks marks)
    {
        return
        [
            Row(TimelineTexts.Camera, TrackKind.Camera), Row(TimelineTexts.Light, TrackKind.Light), Row(TimelineTexts.SelfShadow, TrackKind.SelfShadow), Row(TimelineTexts.Gravity, TrackKind.Gravity),
            .. document.Accessories.Select((accessory, i) => Row(accessory.Name, TrackKind.Accessory, i)),
        ];

        TimelineRow Row(string name, TrackKind kind, int owner = 0) =>
            new(Shown(name), [new TrackRef(kind, owner, 0)], false, false, marks.Has(new TrackRef(kind, owner, 0))) { MovedByPhysics = [false] };
    }

    /// <summary>A name that is empty, or that MMD has left empty, is still to be seen.</summary>
    internal static string Shown(string name) => string.IsNullOrWhiteSpace(name) ? TimelineTexts.NoName : name;

    private static Structure StructureOf(PmmModel model, int place)
    {
        var key = ImmutableCollectionsMarshal.AsArray(model.BoneNames)!;
        if (!Known.TryGetValue(key, out var known) || known.Data != model.Data || known.Morphs != model.MorphNames || known.Place != place || known.Marks != model.Panel.OpenFrames.Length || known.Language != Speech.Current)
        {
            Known.AddOrUpdate(key, known = new Structure(model.Data, model.MorphNames, place, model.Panel.OpenFrames.Length, Speech.Current, GroupsOf(model, place)));
        }

        return known;
    }

    private static ImmutableArray<Group> GroupsOf(PmmModel model, int place)
    {
        var moved = ProjectBones.MovedByPhysics(model);
        var display = new Group(TimelineTexts.Display, 0, false, [new TrackRef(TrackKind.Display, place, 0)], [TimelineTexts.Display], [false]);
        var allMorphs = Enumerable.Range(0, model.MorphNames.Length).Select(i => new TrackRef(TrackKind.Morph, place, i));
        var allBones = Enumerable.Range(0, model.BoneNames.Length).Select(i => new TrackRef(TrackKind.Bone, place, i));
        var places = ProjectBones.PlacesInFile(model);
        var (boneInFile, morphInFile) = (places?.Bones, places?.Morphs);
        if (model.Data is not { } data || boneInFile is null || morphInFile is null)
        {
            // Nobody knows the groups; the marks in the file belong to them and stay as they are, but that of the expressions.
            return model.MorphNames.IsEmpty ? [display, Titled(TimelineTexts.Bones, Rest, allBones)] : [display, Titled(TimelineTexts.Morphs, Morphs, allMorphs), Titled(TimelineTexts.Bones, Rest, allBones)];
        }

        var (bones, morphs) = (Turned(boneInFile, data.Bones.Length), Turned(morphInFile, data.Morphs.Length));
        var groups = ImmutableArray.CreateBuilder<Group>();
        var left = allBones.Concat(allMorphs).ToHashSet();
        var none = ModelInProject.FrameWithoutMark(data);
        foreach (var (i, frame) in data.DisplayFrames.Index())
        {
            if (i == none)
            {
                continue;
            }

            // The project may have been made with another version of the model, which had others.
            TrackRef[] tracks =
            [
                .. frame.Elements.Select(e => (e.IsMorph, Item: (e.IsMorph ? morphs : bones) is var items && (uint)e.Index < (uint)items.Length ? items[e.Index] : -1))
                    .Where(e => e.Item >= 0).Select(e => new TrackRef(e.IsMorph ? TrackKind.Morph : TrackKind.Bone, place, e.Item)).Distinct(),
            ];
            left.ExceptWith(tracks);
            var isFirst = i == 0 && frame.Special;
            var group = Titled(frame.Special && !isFirst && Speech.IsEnglish ? TimelineTexts.Morphs : SpokenNames.Of(frame.NameEnglish, frame.Name), ModelInProject.MarkOf(data, i, model.Panel.OpenFrames.Length), tracks);

            // ASSUMED: all bones of the first group stand alone. MMD was only seen with one there.
            groups.Add(isFirst ? group with { HasTitle = false } : group);
        }

        groups.Insert(groups.Count > 0 && !groups[0].HasTitle ? 1 : 0, display);
        if (left.Count > 0)
        {
            groups.Add(Titled(TimelineTexts.InNoGroup, Rest, left.Order(Comparer<TrackRef>.Create((a, b) => (a.Kind, a.Item).CompareTo((b.Kind, b.Item))))) with { IsLeftOver = true });
        }

        return groups.DrainToImmutable();

        Group Titled(string name, int number, IEnumerable<TrackRef> tracks)
        {
            ImmutableArray<TrackRef> its = [.. tracks];
            return new Group(Shown(name), number, true, its, [.. its.Select(t => Shown(NameOf(t)))], [.. its.Select(t => t.Kind == TrackKind.Bone && moved?[t.Item] == true)]);
        }

        // That of the model file, as the project may have "?" where the name has other letters.
        string NameOf(TrackRef track) => track.Kind == TrackKind.Bone
            ? boneInFile is not null && boneInFile[track.Item] >= 0 ? OfBone(model.Data!.Bones[boneInFile[track.Item]]) : model.BoneNames[track.Item].ToShow()
            : morphInFile is not null && morphInFile[track.Item] >= 0 ? OfMorph(model.Data!.Morphs[morphInFile[track.Item]]) : model.MorphNames[track.Item].ToShow();

        static string OfBone(Bone bone) => SpokenNames.Of(bone.NameEnglish, bone.Name);

        static string OfMorph(Morph morph) => SpokenNames.Of(morph.NameEnglish, morph.Name);

        static int[] Turned(int[] places, int length)
        {
            var turned = new int[length];
            Array.Fill(turned, -1);
            foreach (var (item, at) in places.Index())
            {
                if (at >= 0)
                {
                    turned[at] = item;
                }
            }

            return turned;
        }
    }

    /// <param name="Number">Of its mark in the file; larger than all there when it has none.</param>
    /// <param name="Names">For each track.</param>
    private sealed record Group(string Name, int Number, bool HasTitle, ImmutableArray<TrackRef> Tracks, ImmutableArray<string> Names, ImmutableArray<bool> MovedByPhysics)
    {
        /// <summary>What is in no group of the model.</summary>
        public bool IsLeftOver { get; init; }
    }

    /// <summary>What it was made from, and the groups.</summary>
    private sealed record Structure(ModelData? Data, ImmutableArray<Cp932Text> Morphs, int Place, int Marks, Language Language, ImmutableArray<Group> Groups);
}
