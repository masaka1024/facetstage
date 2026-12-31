using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>A .emm calls the objects of its project by their numbers, in the order in which they are drawn. After an edit these are others.</summary>
internal static partial class EffectNumbers
{
    /// <summary>
    /// The list for a project as it is now: all its objects with the numbers they have now, as MME lists them, and what the list says about each. What it says about objects that are gone
    /// is left out. Lines that FacetStage does not know keep their bytes; those that must not count for another object than before become comments.
    /// </summary>
    /// <param name="document">With the places that the list knows too, so before <paramref name="files"/>.</param>
    /// <param name="files">The new places, also of effects.</param>
    /// <param name="notes">Gets what the user should know.</param>
    /// <param name="isOfProject">The list belongs to the project already, so that nothing that counts in the picture may be lost. Else a tab whose owner is not there is left out.</param>
    public static EmmData For(EmmData effects, PmmDocument document, FoundFiles files, string? mmdFolder, ICollection<string> notes, bool isOfProject = true) =>
        For(effects, ObjectsOf(effects, document), document, files, mmdFolder, notes, tellsOfGone: true, isOfProject ? OwnersInPlace(effects, ObjectsOf(effects, document), document, item => item) : []);

    /// <summary>The list after an edit by which objects came or went, or are drawn in another order. Which is which is known by their numbers, so that nobody has to guess it by the files afterwards.</summary>
    public static EmmData After(EmmData effects, PmmDocument before, PmmDocument after, string? mmdFolder, ICollection<string> notes)
    {
        var old = ObjectsOf(effects, before);
        var kept = new Dictionary<ProjectObject, EmmObject>();
        foreach (var (item, its) in old)
        {
            if (Moved(item) is { } now)
            {
                kept.TryAdd(now, its);
            }
        }

        return For(effects, kept, after, new FoundFiles(new Dictionary<string, string>()), mmdFolder, notes, tellsOfGone: false, OwnersInPlace(effects, old, before, Moved));

        ProjectObject? Moved(ProjectObject item) =>
            (item.IsAccessory ? after.Accessories.Select(a => a.Number).ToList().IndexOf(before.Accessories[item.Index].Number)
                : after.Models.Select(m => m.Number).ToList().IndexOf(before.Models[item.Index].Number)) is >= 0 and var place ? item with { Index = place } : null;
    }

    /// <summary>
    /// For the tabs whose owner nobody can find, while another object has its number: that object. So the picture has it (<see cref="ProjectEffects.WithoutLostOwners"/>), and the tab goes on with that
    /// one. When it goes itself the tab has no owner; for a shared target, as those of ray-mmd, that is the same.
    /// </summary>
    /// <param name="old">What was found for the objects of the list in <paramref name="document"/>.</param>
    /// <param name="moved">Where an object of <paramref name="document"/> stands now; null when it has gone.</param>
    /// <returns>By the owner in the list. Null when it has gone.</returns>
    private static Dictionary<string, ProjectObject?> OwnersInPlace(EmmData effects, Dictionary<ProjectObject, EmmObject> old, PmmDocument document, Func<ProjectObject, ProjectObject?> moved)
    {
        var found = old.Values.Select(o => o.Id).ToHashSet();
        var lost = effects.Tabs.Skip(1).Where(t => ProjectEffects.IsLost(effects, t, found.Contains)).Select(t => t.Owner).ToHashSet();
        return lost.Count == 0 ? [] : ProjectEffects.IdsOf(document).Where(o => lost.Contains(o.Value)).ToDictionary(o => o.Value, o => moved(o.Key));
    }

    /// <summary>The list as it is drawn, with the numbers that the objects have. What nobody can say to which object it belongs does not count in the picture, and is left out;
    /// a tab that counts without its owner has none any more, see <see cref="ProjectEffects.WithoutLostOwners"/>.</summary>
    /// <param name="lost">Gets the names of the tabs that another object has now in place of an owner that nobody can find.</param>
    public static EmmData AsDrawn(EmmData effects, PmmDocument document, string? mmdFolder, ICollection<string> lost)
    {
        var old = EmmObjects.Match(effects, document, []).ToDictionary(p => p.Value, p => effects.Objects.First(o => o.Id == p.Key));
        var owners = OwnersInPlace(effects, old, document, item => item);
        foreach (var tab in effects.Tabs.Skip(1).Where(t => owners.ContainsKey(t.Owner)))
        {
            lost.Add(tab.Name);
        }

        return For(effects, old, document, new FoundFiles(new Dictionary<string, string>()), mmdFolder, [], tellsOfGone: false, owners);
    }

    private static Dictionary<ProjectObject, EmmObject> ObjectsOf(EmmData effects, PmmDocument document) =>
        EmmObjects.Follow(effects, document).ToDictionary(p => p.Value, p => effects.Objects.First(o => o.Id == p.Key));

    /// <param name="old">What the list has for the objects of the project.</param>
    /// <param name="tellsOfGone">Whether it is news that the list has objects that the project has not.</param>
    /// <param name="inPlace">See <see cref="OwnersInPlace"/>.</param>
    private static EmmData For(
        EmmData effects, Dictionary<ProjectObject, EmmObject> old, PmmDocument document, FoundFiles files, string? mmdFolder, ICollection<string> notes, bool tellsOfGone,
        Dictionary<string, ProjectObject?> inPlace)
    {
        var numbers = ProjectEffects.IdsOf(document);
        var ids = new Dictionary<string, string>();
        var objects = ImmutableArray.CreateBuilder<EmmObject>();
        foreach (var item in EmmObjects.InDrawingOrder(document))
        {
            Add(item, item.IsAccessory ? document.Accessories[item.Index].File : document.Models[item.Index].File);
        }

        void Add(ProjectObject item, Cp932Text written)
        {
            var (number, place) = (objects.Count + 1, files.Of(written).Text.Trim());
            var id = (item.IsAccessory ? "Acs" : "Pmd") + number;
            var before = old.GetValueOrDefault(item);
            if (before is not null)
            {
                ids.Add(before.Id, id);
            }

            objects.Add(before is not null && EmmObjects.IsSameFile(before.File, place) ? before with { Id = id, Number = number } : new EmmObject(id, item.IsAccessory, number, Short(place)));
        }

        var known = effects.Objects.Select(o => o.Id).ToHashSet();
        var now = objects.Select(o => o.Id).ToHashSet();
        var unknown = effects.Unknown;
        List<string> silenced = [], left = [];
        var gone = new HashSet<string>();
        var tabs = ImmutableArray.CreateBuilder<EmmTab>(effects.Tabs.Length);
        var goneTabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (effects.Tabs.Skip(1).Any(t => IsGone(t) && goneTabs.Add(t.Name)))
        {
            // One that runs within another goes with it.
        }

        foreach (var (i, tab) in effects.Tabs.Index())
        {
            var section = i == 0 ? "Effect" : "Effect@" + tab.Name;
            var (ownerBefore, within) = Parts(tab.Owner);
            var owner = ids.TryGetValue(ownerBefore, out var newOwner) ? newOwner + within
                : inPlace.TryGetValue(tab.Owner, out var another) ? another is { } its ? numbers[its] : ""
                : known.Contains(ownerBefore) ? "" : tab.Owner;
            if (i > 0 && goneTabs.Contains(tab.Name))
            {
                // Its effect is gone, and with it the target. Only lines that nobody knows keep its heading.
                gone.Add(ownerBefore);
                if (effects.Unknown.Any(u => u.Section.Equals(section, StringComparison.OrdinalIgnoreCase)))
                {
                    tabs.Add(new EmmTab(tab.Name, "", null, []));
                }

                continue;
            }

            if (!known.Contains(ownerBefore) && now.Contains(IdOf(ownerBefore)))
            {
                // There was no such object, and now another one has its number. See WithoutNewMeaning.
                silenced.Add($"Owner = {owner}");
                unknown = unknown.Add(new EmmUnknown(section, "; " + silenced[^1]));
                owner = "";
            }

            var entries = ImmutableArray.CreateBuilder<EmmEntry>(tab.Entries.Length);
            foreach (var entry in tab.Entries)
            {
                if (ids.TryGetValue(entry.Id, out var id))
                {
                    entries.Add(Placed(entry with { Id = id })!);
                }
                else
                {
                    gone.Add(entry.Id);
                }
            }

            tabs.Add(new EmmTab(tab.Name, owner, Placed(tab.Default), entries.ToImmutable()));
        }

        if (tellsOfGone && gone.Count > 0)
        {
            notes.Add(SaveTexts.EffectsOfNothing([.. effects.Objects.Where(o => gone.Contains(o.Id))]));
        }

        if (left.Count > 0)
        {
            notes.Add(SaveTexts.PlacesKept(Speech.Say("エフェクトの割り当て", "the effect assignment"), [.. left.Distinct()]));
        }

        bool IsGone(EmmTab tab)
        {
            var (id, within) = Parts(tab.Owner);
            return (known.Contains(id) && !ids.ContainsKey(id) && !inPlace.ContainsKey(tab.Owner)) || (within.Length > 0 && goneTabs.Contains(within[1..]));
        }

        // Lines about an object of another number. Nobody can say what a damaged one means, or which part of it is the number: it is switched off, and all others go on.
        bool IsStale(EmmUnknown u) => !IsComment(u) && Name().IsMatch(u.Line);
        bool IsDamaged(EmmUnknown u) => u.LineInFile.HasOddBytes || u.SectionInFile.HasOddBytes;
        if (effects.Objects.Any(o => ids.GetValueOrDefault(o.Id) != o.Id))
        {
            var stale = effects.Unknown.Where(IsStale).ToLookup(IsDamaged, u => u.Line.Trim());
            if (stale[true].Any())
            {
                notes.Add(SaveTexts.Damaged([.. stale[true]]));
                unknown = [.. unknown.Select(u => IsStale(u) && IsDamaged(u) ? u with { LineInFile = u.LineInFile.Within("; ") } : u)];
            }

            if (stale[false].Any())
            {
                notes.Add(SaveTexts.OldNumbers([.. stale[false]]));
            }
        }

        var result = effects with { Objects = objects.ToImmutable(), Tabs = tabs.ToImmutable(), Unknown = unknown };
        return WithoutNewMeaning(result, silenced, notes);

        EmmEntry? Placed(EmmEntry? entry)
        {
            if (entry?.File is not { } file || files.Find(file) is not { } found || IsWhereMmeLooks(file, found))
            {
                return entry;
            }

            // As in the project: what the program has found itself must not keep it from being saved.
            if (!FoundFiles.CanBeWritten(Short(found), int.MaxValue))
            {
                left.Add(found);
                return entry;
            }

            return entry with { File = Short(found) };
        }

        bool IsWhereMmeLooks(string file, string found) =>
            mmdFolder is not null && ForeignPath.Full(file, Path.GetFullPath(mmdFolder)) is { } full && full.Equals(found, StringComparison.OrdinalIgnoreCase);

        string Short(string place) => EffectNumbers.Short(place, mmdFolder);
    }

    /// <summary>A full path as MME writes it: from MMD's folder on when it is in there. ASSUMED: that it takes the whole path too, which is all that is known without that folder.</summary>
    public static string Short(string place, string? mmdFolder)
    {
        var folder = mmdFolder is null ? null : WithSeparator(mmdFolder);
        return folder is not null && place.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? place[folder.Length..] : place;
    }

    /// <summary>The full path of a folder with one "\" at the end, as "C:\" has already.</summary>
    public static string WithSeparator(string folder) => Path.GetFullPath(folder).TrimEnd('\\') + '\\';

    /// <summary>
    /// A line that meant nothing, such as one about a ninth object where there are eight, would begin to count when the project gets one. It becomes a comment: so it stays to be read,
    /// and no object gets an effect that nobody chose for it.
    /// </summary>
    /// <param name="changed">Lines that are comments already.</param>
    private static EmmData WithoutNewMeaning(EmmData list, List<string> changed, ICollection<string> notes)
    {
        while (true)
        {
            var left = EmmReader.Read(new MemoryStream(ProjectFormat.Bytes(list))).Unknown.Select(Key).ToList();
            var lines = list.Unknown.Where(u => u.Line.Length > 0 && !left.Remove(Key(u))).ToHashSet();
            if (lines.Count == 0)
            {
                if (changed.Count > 0)
                {
                    notes.Add(SaveTexts.SwitchedOff(changed));
                }

                return list;
            }

            changed.AddRange(lines.Select(u => u.Line.Trim()));
            list = list with { Unknown = [.. list.Unknown.Select(u => lines.Contains(u) ? u with { LineInFile = u.LineInFile.Within("; ") } : u)] };
        }
    }

    /// <summary>Whether both say the same. The order of the sections says nothing, nor do headings that nobody knows.</summary>
    public static bool AreSame(EmmData expected, EmmData actual) =>
        expected.Version == actual.Version && expected.Objects.SequenceEqual(actual.Objects) && Lines(expected).SetEquals(Lines(actual))
        && expected.Tabs.Length == actual.Tabs.Length
        && expected.Tabs.Zip(actual.Tabs).All(p => (p.First with { Entries = [] }) == (p.Second with { Entries = [] }) && p.First.Entries.SequenceEqual(p.Second.Entries));

    /// <summary>Each with how often it is there.</summary>
    private static HashSet<KeyValuePair<(Cp932Text, Cp932Text), int>> Lines(EmmData list) => [.. list.Unknown.Where(u => u.Line.Length > 0).Select(Key).CountBy(k => k)];

    private static (Cp932Text Section, Cp932Text Line) Key(EmmUnknown line) => (line.SectionInFile.HasOddBytes ? line.SectionInFile : line.Section.ToUpperInvariant(), line.LineInFile);

    private static bool IsComment(EmmUnknown line) => line.Line.AsSpan().TrimStart().StartsWith(";");

    /// <summary>"Acs5@MapM" is the effect of Acs5 that runs within the tab MapM (assign).</summary>
    private static (string Id, string Within) Parts(string owner) => owner.IndexOf('@') is >= 0 and var at ? (owner[..at], owner[at..]) : (owner, "");

    /// <summary>"pmd03" is "Pmd3" for the reader; anything else stays as it is.</summary>
    private static string IdOf(string text) =>
        text.Length > 3 && text[..3].ToUpperInvariant() is "PMD" or "ACS" && int.TryParse(text.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? (text[0] is 'p' or 'P' ? "Pmd" : "Acs") + number : text;

    [GeneratedRegex(@"\b(Pmd|Acs)\d", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();
}
