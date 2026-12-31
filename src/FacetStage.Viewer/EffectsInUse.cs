using System.Collections.Concurrent;
using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What an object, or one of its materials, is drawn with in one tab.</summary>
/// <param name="File">Full path, also of one that cannot be used; when it was not found the place as the .emm has it. Null for the standard drawing.</param>
/// <param name="IsAutomatic">It is what the object gets by itself, so a reset would change nothing in it.</param>
/// <param name="Error">For the user, why the standard drawing takes the place of the effect: with the name of the file and, when the fault is in its text, the line. Null when all is well.</param>
internal sealed record EffectInUse(EmmEffect Effect, string? File, bool IsShown, bool IsAutomatic, string? Error)
{
    /// <summary>The picture has the effect as it was before its file was changed; for the user, why the file as it is now cannot be used. Null when it has the file of now.</summary>
    public string? Older { get; init; }
}

/// <summary>The effects of a project as the last picture had them. It never changes, so any thread can ask it.</summary>
internal sealed class EffectsInUse
{
    private readonly Project _project;
    private readonly SceneEffects _scene;
    private readonly Dictionary<string, (ProjectObject Object, string? IdInEmm)> _objects;
    private readonly ConcurrentDictionary<(string Tab, string Id), (ImmutableArray<EmmEntry> Lines, ImmutableArray<EmmEntry> ByItself)> _lines = new();
    private readonly ConcurrentDictionary<string, (ILookup<string, EmmEntry>? InEmm, EmmEntry? Default, ILookup<string, EmmEntry> ByItself)?> _tabs = new(StringComparer.OrdinalIgnoreCase);

    public EffectsInUse(Project project, SceneEffects scene)
    {
        (_project, _scene) = (project, scene);
        var inEmm = project.EffectObjects.ToDictionary(o => o.Value, o => o.Key);
        _objects = ProjectEffects.IdsOf(project.Document).ToDictionary(o => o.Value, o => (o.Key, inEmm.GetValueOrDefault(o.Key)));
        Automatic = new AutomaticEffects(
            [.. _objects.Select((o, i) => (Id: o.Key, Item: o.Value.Object, Number: i + 1)).Where(o => project.EffectsBeside.ContainsKey(o.Item))
                .Select(o => new EmmObject(o.Id, o.Item.IsAccessory, o.Number, o.Item.IsAccessory ? project.Document.Accessories[o.Item.Index].File : project.Document.Models[o.Item.Index].File))],
            scene.Tabs, project.MmdFolder);
    }

    /// <summary>For tests: for how many objects in how many tabs the lines were gone through.</summary>
    internal int Layered => Volatile.Read(ref _layered);

    private int _layered;

    /// <summary>The project of that picture. What has nothing to do with the effects can be from before.</summary>
    public PmmDocument Document => _project.Document;

    public ImmutableArray<OffscreenTab> Targets => _scene.Targets;

    public AutomaticEffects Automatic { get; }

    /// <summary>Whether it is still right.</summary>
    public bool IsOf(Project project, SceneEffects scene) =>
        _scene == scene && _project.Effects == project.Effects && _project.EffectFiles == project.EffectFiles && HasSameObjects(_project.Document, project.Document);

    private static bool HasSameObjects(PmmDocument a, PmmDocument b)
    {
        if (a == b)
        {
            return true;
        }

        if (a.Models.Length != b.Models.Length || a.Accessories.Length != b.Accessories.Length || a.Settings.FirstAccessoryAfterModels != b.Settings.FirstAccessoryAfterModels)
        {
            return false;
        }

        for (var i = 0; i < a.Models.Length; i++)
        {
            if ((a.Models[i].Number, a.Models[i].DrawOrder, a.Models[i].File) != (b.Models[i].Number, b.Models[i].DrawOrder, b.Models[i].File) || a.Models[i].Data != b.Models[i].Data)
            {
                return false;
            }
        }

        for (var i = 0; i < a.Accessories.Length; i++)
        {
            if ((a.Accessories[i].Number, a.Accessories[i].DrawOrder, a.Accessories[i].File) != (b.Accessories[i].Number, b.Accessories[i].DrawOrder, b.Accessories[i].File) || a.Accessories[i].Data != b.Accessories[i].Data)
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc cref="PlayerSession.EffectOf"/>
    public EffectInUse? Of(string tab, string id, int? material)
    {
        if (_tabs.GetOrAdd(tab, Tab) is not var (inEmm, other, byItself))
        {
            return null;
        }

        var isMain = tab.Equals(EmmTab.MainName, StringComparison.OrdinalIgnoreCase);
        if (id == EmmTab.DefaultId)
        {
            return isMain && material is null ? new EffectInUse(other?.File is null ? EmmEffect.None : EmmEffect.File, FileOf(other?.File), true, false, ErrorOf(null, other?.File)) : null;
        }

        if (!_objects.TryGetValue(id, out var item) || material < 0 || material >= MaterialsOf(item.Object))
        {
            return null;
        }

        var (lines, own) = _lines.GetOrAdd((tab.ToUpperInvariant(), id), _ =>
        {
            Interlocked.Increment(ref _layered);
            var unsaid = EffectLayers.Unsaid(isMain, other, byItself[id], id);
            return (EffectLayers.Over(item.IdInEmm is null ? [] : inEmm?[item.IdInEmm] ?? [], unsaid, id), unsaid);
        });
        var (effect, file, isShown) = Resolve(lines, material);
        return new EffectInUse(effect, FileOf(file), isShown, (effect, FileOf(file), isShown) == (Resolve(own, material) is var o ? (o.Effect, FileOf(o.File), o.IsShown) : default), ErrorOf(id, file))
        {
            Older = file is null ? null : _scene.Older.GetValueOrDefault((id, FileOf(file)!.ToUpperInvariant())),
        };
    }

    private (ILookup<string, EmmEntry>? InEmm, EmmEntry? Default, ILookup<string, EmmEntry> ByItself)? Tab(string name)
    {
        var isMain = name.Equals(EmmTab.MainName, StringComparison.OrdinalIgnoreCase);
        if ((isMain ? _scene.Tabs[0] : _scene.Tabs.Skip(1).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) is not { } own)
        {
            return null;
        }

        var tabs = _project.Effects?.Tabs ?? [];
        var inEmm = isMain ? tabs.FirstOrDefault() : tabs.Skip(1).FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return (inEmm?.Entries.ToLookup(e => e.Id), inEmm?.Default, own.Entries.ToLookup(e => e.Id));
    }

    private int MaterialsOf(ProjectObject item) => (item.IsAccessory ? _project.Document.Accessories[item.Index].Data : _project.Document.Models[item.Index].Data)?.Materials.Length ?? int.MaxValue;

    private static (EmmEffect Effect, string? File, bool IsShown) Resolve(ImmutableArray<EmmEntry> lines, int? material)
    {
        var (effect, isShown) = EffectLayers.Answer(lines, material);
        return (effect?.File is null ? EmmEffect.None : EmmEffect.File, effect?.File, isShown ?? true);
    }

    private string? FileOf(string? written) => written is null ? null : _project.EffectFiles.GetValueOrDefault(written, written);

    private string? ErrorOf(string? id, string? written)
    {
        if (written is null)
        {
            return null;
        }

        var file = FileOf(written)!.ToUpperInvariant();
        return _project.MissingEffects.GetValueOrDefault(written) ?? (id is null ? null : _scene.Problems.GetValueOrDefault((id, file)));
    }
}
