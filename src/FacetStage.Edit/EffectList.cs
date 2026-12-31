using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>The list of effects while one of the <see cref="EffectEdits"/> is made: with the numbers that the objects have now, and with all that they get by themselves, when that is known.</summary>
internal sealed class EffectList
{
    private readonly ProjectContent _before;
    private readonly AutomaticEffects? _automatic;
    private readonly Dictionary<string, ProjectObject> _objects;

    /// <summary>The objects for which <see cref="_automatic"/> counts: it can be from before an edit by which some have come or gone.</summary>
    private readonly HashSet<string> _known;
    private readonly List<EmmTab> _tabs;

    /// <summary>The names of those that another object has in place of an owner that nobody can find.</summary>
    private readonly HashSet<string> _lost = new(StringComparer.OrdinalIgnoreCase);
    private readonly EmmData _list;

    /// <exception cref="EditException">The list cannot be written.</exception>
    public EffectList(ProjectContent content, AutomaticEffects? automatic)
    {
        (_before, _automatic) = (content, automatic);
        _objects = ProjectEffects.IdsOf(content.Document).ToDictionary(o => o.Value, o => o.Key);
        _list = content.Effects ?? new EmmData { Version = 3, Objects = [], Tabs = [new EmmTab(EmmTab.MainName, "", new EmmEntry(EmmTab.DefaultId, null, EmmEffect.None, null, null), [])], Warnings = [] };
        if (_list.Objects.Length != _objects.Count || !_list.Objects.All(o => _objects.TryGetValue(o.Id, out var item) && EmmObjects.IsSameFile(o.File, FileOf(item))))
        {
            _list = EffectEdits.Guarded(() => EffectNumbers.AsDrawn(_list, content.Document, automatic?.MmdFolder, _lost));
        }

        _tabs = [.. _list.Tabs];
        _known = automatic is null ? [] : [.. automatic.Objects.Where(o => _objects.TryGetValue(o.Id, out var item) && EmmObjects.IsSameFile(o.File, FileOf(item))).Select(o => o.Id)];
        AddWhatIsMissing();
    }

    /// <summary>The project with the list; the same one as before when nothing in it is another.</summary>
    public ProjectContent Content
    {
        get
        {
            var after = _list with { Tabs = [.. _tabs] };
            return _before.Effects is { } effects && EffectNumbers.AreSame(effects, after) ? _before : _before with { Effects = after };
        }
    }

    private string FileOf(ProjectObject item) => item.IsAccessory ? _before.Document.Accessories[item.Index].File : _before.Document.Models[item.Index].File;

    private ModelData? DataOf(string id) => _objects[id] is var item && item.IsAccessory ? _before.Document.Accessories[item.Index].Data : _before.Document.Models[item.Index].Data;

    /// <summary>Null when the model is not there.</summary>
    public int? MaterialsOf(string id) => DataOf(id)?.Materials.Length;

    /// <exception cref="EditException">There is no such tab.</exception>
    public int PlaceOf(string tab) =>
        tab.Equals(EmmTab.MainName, StringComparison.OrdinalIgnoreCase) ? 0 : _tabs.FindIndex(1, t => t.Name.Equals(tab, StringComparison.OrdinalIgnoreCase)) is > 0 and var place ? place : throw new EditException(EffectTexts.NoTab);

    /// <summary>The file of an object that has nothing that an effect could draw; null for all others.</summary>
    public string? FileWithoutVertices(string id) => _objects.TryGetValue(id, out var item) && DataOf(id) is { Vertices.Length: 0 } ? FileOf(item) : null;

    /// <exception cref="EditException">There is no such object or material, or nothing on it that an effect could draw.</exception>
    public void CheckObject(string id, int? material, bool needsVertices = true)
    {
        if (!_objects.TryGetValue(id, out var item))
        {
            throw new EditException(EffectTexts.NoObject);
        }

        if (needsVertices && DataOf(id) is { Vertices.Length: 0 })
        {
            throw new EditException(EffectTexts.NoVertices(FileOf(item)));
        }

        if (material is { } number && (number < 0 || number >= (MaterialsOf(id) ?? int.MaxValue)))
        {
            throw new EditException(EffectTexts.NoMaterial(number, MaterialsOf(id) ?? 0));
        }
    }

    /// <summary>An effect as the list names it.</summary>
    /// <exception cref="EditException">It is none, or cannot be named there.</exception>
    public string Written(string file)
    {
        EffectEdits.CheckKind(file);
        if (!ForeignPath.Is(file))
        {
            EffectEdits.CheckPlace(file);
        }

        // What is in MMD's folder is named from there, also when the user has that on a server.
        var written = Path.IsPathFullyQualified(file) ? EffectNumbers.Short(Path.GetFullPath(file), _automatic?.MmdFolder) : file;
        EffectEdits.CheckPlace(written);
        EffectEdits.CheckWritable(written);
        return written;
    }

    public IEnumerable<EmmEntry> LinesOf(int tab, string id) => _tabs[tab].Entries.Where(e => e.Id == id).OrderBy(e => e.Material ?? -1);

    public void SetDefault(EmmEntry entry) => _tabs[0] = _tabs[0] with { Default = _tabs[0].Default is { } old ? entry with { IsShown = old.IsShown } : entry };

    /// <summary>The list is gone through once, however many places there are: the window can have thousands of lines chosen.</summary>
    /// <param name="change">Gets the line about each, or an entry that says nothing.</param>
    public void Change(int tab, IReadOnlyCollection<EffectPlace> places, Func<EmmEntry, EmmEntry> change)
    {
        var wanted = places.ToHashSet();
        var entries = new List<EmmEntry>();
        foreach (var entry in _tabs[tab].Entries)
        {
            entries.Add(wanted.Remove(new(entry.Id, entry.Material)) ? change(entry) : entry);
        }

        // What is left has no line yet. As MME sorts them: before the first that comes after it.
        var added = wanted.OrderBy(place => Order(place.Id, place.Material)).ToArray();
        var (all, next) = (new List<EmmEntry>(entries.Count + added.Length), 0);
        foreach (var entry in entries)
        {
            while (next < added.Length && Order(entry.Id, entry.Material).CompareTo(Order(added[next].Id, added[next].Material)) > 0)
            {
                Add();
            }

            all.Add(entry);
        }

        while (next < added.Length)
        {
            Add();
        }

        _tabs[tab] = _tabs[tab] with { Entries = [.. all] };

        void Add() => all.Add(change(new EmmEntry(added[next].Id, added[next++].Material, EmmEffect.NotMentioned, null, null)));
    }

    /// <summary>Other lines for one object.</summary>
    /// <param name="stays">Which of the old ones stay.</param>
    public void Replace(int tab, string id, Func<EmmEntry, bool> stays, IEnumerable<EmmEntry> lines) =>
        _tabs[tab] = _tabs[tab] with { Entries = [.. _tabs[tab].Entries.Where(e => e.Id != id || stays(e)).Concat(lines).OrderBy(e => Order(e.Id, e.Material))] };

    /// <summary>What an object gets when the list says nothing of it; nothing when that is not known.</summary>
    public IReadOnlyList<EmmEntry> ByItself(int tab, string id) => TabOf(tab) is { } own && _known.Contains(id) ? WithDefault(tab, id, Placed(own.Entries.Where(e => e.Id == id))) : [];

    private EmmTab? TabOf(int tab) => tab == 0 ? _automatic?.Tabs[0] : _automatic?.Tabs.Skip(1).FirstOrDefault(t => t.Name.Equals(_tabs[tab].Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>With the files as the list names them. A place that the list cannot hold, or on a server, stays out of it: the object gets the effect even so, by itself.</summary>
    private List<EmmEntry> Placed(IEnumerable<EmmEntry> lines)
    {
        var placed = new List<EmmEntry>();
        foreach (var line in lines)
        {
            if (line.File is not { } file)
            {
                placed.Add(line);
            }
            else if (EffectNumbers.Short(file, _automatic!.MmdFolder) is var written && !ForeignPath.Is(written) && FoundFiles.CanBeWritten(written, int.MaxValue))
            {
                placed.Add(line with { File = written });
            }
            else if (line.IsShown is not null)
            {
                placed.Add(line with { Effect = EmmEffect.NotMentioned, File = null });
            }
        }

        return placed;
    }

    /// <summary>With the "Default" of the tab as it is now. On the main screen, who has neither an .emd nor a .fx has that, and keeps it.</summary>
    private List<EmmEntry> WithDefault(int tab, string id, List<EmmEntry> lines)
    {
        if (tab > 0)
        {
            return [.. EffectLayers.Unsaid(false, _tabs[tab].Default, lines, id)];
        }

        var hasOwn = _automatic!.Tabs[0].Entries.Any(e => e.Id == id && e.Material is null && e.Effect != EmmEffect.NotMentioned);
        return hasOwn ? lines : [.. EffectLayers.Unsaid(true, _tabs[0].Default is { File: not null } other ? other : new EmmEntry(id, null, EmmEffect.None, null, null), lines, id)];
    }

    private void AddWhatIsMissing()
    {
        if (_automatic is null)
        {
            return;
        }

        // Those of one effect in the order in which MME writes them: the last that it declares comes first (assign).
        foreach (var tab in _automatic.Tabs.Skip(1).GroupBy(t => t.Owner).SelectMany(g => g.Reverse()))
        {
            if (_known.Contains(tab.Owner) && !_tabs.Exists(t => t.Name.Equals(tab.Name, StringComparison.OrdinalIgnoreCase)))
            {
                _tabs.Add(new EmmTab(tab.Name, tab.Owner, null, []));
            }
        }

        // One whose owner nobody could find goes with the target for which it is used.
        for (var i = 1; i < _tabs.Count; i++)
        {
            if ((_tabs[i].Owner.Length == 0 || _lost.Contains(_tabs[i].Name)) && TabOf(i) is { } used && _known.Contains(used.Owner))
            {
                _tabs[i] = _tabs[i] with { Owner = used.Owner };
            }
        }

        for (var i = 0; i < _tabs.Count; i++)
        {
            // MME never writes a "Default" for an offscreen target. Where a hand has, it stays that which counts.
            if (TabOf(i) is not { } own || (i > 0 && _tabs[i].Default is not null))
            {
                continue;
            }

            var (above, below) = (_tabs[i].Entries.ToLookup(e => e.Id), own.Entries.ToLookup(e => e.Id));
            var lines = new List<EmmEntry>();
            foreach (var id in _objects.Keys)
            {
                lines.AddRange(_known.Contains(id) ? EffectLayers.Over(above[id], WithDefault(i, id, Placed(below[id])), id) : above[id]);
            }

            if (!lines.ToHashSet().SetEquals(_tabs[i].Entries))
            {
                _tabs[i] = _tabs[i] with { Entries = [.. lines.OrderBy(e => Order(e.Id, e.Material))] };
            }
        }
    }

    private static (int Number, int Material) Order(string id, int? material) => (int.TryParse(id.AsSpan(Math.Min(3, id.Length)), out var number) ? number : int.MaxValue, material ?? -1);
}
