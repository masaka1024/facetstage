using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>An object by the number that it keeps as long as it is in the project, whatever comes, goes and is ordered around it. When it has gone, another one can get the number.</summary>
/// <param name="File">So that this other one has nothing of it.</param>
internal readonly record struct ObjectKey(bool IsAccessory, int Number, string File);

/// <summary>A line of the <see cref="EffectForm"/>.</summary>
/// <param name="Object">Null for what gets no effect by itself.</param>
/// <param name="Id">What it is called as of that picture, see <see cref="Edit.EffectEdits"/>.</param>
/// <param name="Material">From 0; null for the whole object.</param>
/// <param name="Text">Its name, as it stands there.</param>
internal sealed record EffectRow(ObjectKey? Object, string Id, int? Material, string Text)
{
    /// <summary>Which line it is, in every tab.</summary>
    public (ObjectKey?, int?) Key => (Object, Material);

    public bool IsWholeObject => Object is not null && Material is null;

    /// <summary>How many materials the object has.</summary>
    public int Materials { get; init; }

    /// <summary>The name of the file of the object.</summary>
    public string Name { get; init; } = "";
}

/// <summary>Which lines a tab has, in the order of MME: what gets no effect by itself, then the objects as they are drawn, each with its materials when it is unfolded. All tabs have the same.</summary>
internal static class EffectRows
{
    public static ImmutableArray<EffectRow> Of(EffectsInUse effects, IReadOnlySet<ObjectKey> unfolded)
    {
        var document = effects.Document;
        var items = ProjectEffects.IdsOf(document).ToDictionary(o => o.Value, o => o.Key);
        var names = effects.Automatic.Objects.Select(o => NameOf(o.File)).ToArray();
        var several = names.CountBy(name => name, StringComparer.OrdinalIgnoreCase).Where(name => name.Value > 1).Select(name => name.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = ImmutableArray.CreateBuilder<EffectRow>();
        rows.Add(new EffectRow(null, EmmTab.DefaultId, null, Texts.DefaultRow));
        foreach (var (i, o) in effects.Automatic.Objects.Index())
        {
            var item = items[o.Id];
            var data = item.IsAccessory ? document.Accessories[item.Index].Data : document.Models[item.Index].Data;
            var materials = data?.Materials ?? [];
            var key = KeyOf(document, item);
            rows.Add(new EffectRow(key, o.Id, null, several.Contains(names[i]) ? Texts.RowOfSeveral(names[i], o.Number) : names[i]) { Materials = materials.Length, Name = names[i] });
            if (!unfolded.Contains(key))
            {
                continue;
            }

            foreach (var (number, material) in materials.Index())
            {
                // A .pmd has no names for them, and the ones that our reader gives count from 1. ASSUMED for names of a .pmx, as only a .pmd was recorded: that they are shown.
                var name = data!.Format != ModelFormat.Pmd && material.Name.Length > 0 ? material.Name : Texts.MaterialWithoutName(number);
                rows.Add(new EffectRow(key, o.Id, number, Texts.MaterialRow(number, name, number == materials.Length - 1)) { Materials = materials.Length, Name = names[i] });
            }
        }

        return rows.ToImmutable();
    }

    public static ObjectKey KeyOf(PmmDocument document, ProjectObject item) =>
        item.IsAccessory ? new(true, document.Accessories[item.Index].Number, document.Accessories[item.Index].File) : new(false, document.Models[item.Index].Number, document.Models[item.Index].File);

    /// <summary>All objects of the picture, and which of them have an .emd that speaks of single materials: MME unfolds these by itself (emd_beside).</summary>
    public static IEnumerable<(ObjectKey Key, bool HasMaterials)> Objects(EffectsInUse effects)
    {
        var spoken = effects.Automatic.Tabs[0].Entries.Where(e => e.Material is not null).Select(e => e.Id).ToHashSet();
        var items = ProjectEffects.IdsOf(effects.Document).ToDictionary(o => o.Value, o => o.Key);
        return effects.Automatic.Objects.Select(o => (KeyOf(effects.Document, items[o.Id]), spoken.Contains(o.Id)));
    }

    private static string NameOf(string file) => file[(file.LastIndexOfAny(['\\', '/']) + 1)..];
}
