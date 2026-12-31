using System.Collections.Immutable;
using System.Globalization;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>What the .emm of a project and the .emd files beside its models say about its objects, in the form the renderer takes it.</summary>
public static class ProjectEffects
{
    /// <summary>
    /// The effects of all objects, by what they are in the project. To be asked once when a project is opened or its effects are others, and the result to be kept in the <see cref="ObjectState"/>.
    /// </summary>
    /// <remarks>
    /// What an object gets by itself: what the .emd of its name beside it says, else the .fx of its name, else "Default" (emd_beside). The lines of the .emm lie over that, see
    /// <see cref="EffectLayers.Over"/>. An effect file that is missing leaves the standard drawing, as <see cref="Project.Warnings"/> says. Whether the .fx is there the renderer asks itself.
    /// <para>
    /// An effect given in the tab of an offscreen target does not show an object there that "DefaultEffect" hides; only "show = true" does, and MME writes that line exactly then
    /// (scene3.emm). Confirmed by alicia_ray, whose .emm lacks the line for the floor: it is missing in MaterialMap and in the shadow maps of ray-mmd, which hide "*.x".
    /// </para>
    /// </remarks>
    public static IReadOnlyDictionary<ProjectObject, ObjectEffects> Of(Project project)
    {
        var tabs = WithEntries(project.Effects?.Tabs ?? []);
        var alone = WithEntries([new EmmTab(EmmTab.MainName, "", null, [])]);
        var ids = project.EffectObjects.ToDictionary(item => item.Value, item => item.Key);
        var other = tabs is [{ Tab.Default: { Effect: EmmEffect.File, File: { } written } }, ..] ? project.EffectFiles.GetValueOrDefault(written) : null;
        return EmmObjects.InDrawingOrder(project.Document).ToDictionary(item => item, item =>
        {
            var beside = project.EffectsBeside.GetValueOrDefault(item);
            var id = ids.GetValueOrDefault(item);
            var own = beside?.Emd is null ? null : new OwnEffects(
                beside.Lines, Assignments(alone, EmdData.Id, beside.Lines, true, project.EffectFiles),
                id is null ? [] : Assignments(tabs, id, beside.Lines, true, project.EffectFiles));
            return new ObjectEffects(
                id is null ? own?.Alone ?? [] : Assignments(tabs, id, beside?.Lines ?? [], false, project.EffectFiles), own, other, beside?.Fx);
        });
    }

    /// <summary>The offscreen tabs of the .emm, with the objects by the numbers they have now.</summary>
    /// <param name="ids">See <see cref="IdsOf"/>.</param>
    public static ImmutableArray<EffectTab> TabsOf(Project project, IReadOnlyDictionary<ProjectObject, string> ids) =>
        project.Effects is not { } emm ? [] : [.. emm.Tabs.Skip(1).Where(tab => !IsLikeMain(tab)).Select(tab =>
        {
            var at = tab.Owner.IndexOf('@');
            var owner = at < 0 ? tab.Owner : tab.Owner[..at];
            return new EffectTab(tab.Name, project.EffectObjects.TryGetValue(owner, out var item) && ids.TryGetValue(item, out var id) ? id + (at < 0 ? "" : tab.Owner[at..]) : tab.Owner);
        })];

    /// <summary>
    /// A list that was read, where the tabs whose owner is not in the project have none. Such a tab is used for the first target of its name all the same (<see cref="EffectTab.Find"/>), so what it
    /// says of the others counts in the picture. With the lost owner in it, it would look like the tab of an object that somebody has removed, and go with the next edit or when it is saved.
    /// </summary>
    /// <remarks>
    /// When another object has the number of the owner now, the tab keeps it: it is used only for a shared target then, or one of that object, and only the renderer knows which are shared. An edit and
    /// saving treat it as the tab of that object, which gives the same picture, see <see cref="IsLost"/>.
    /// </remarks>
    /// <param name="objects">What was found for the objects of the list.</param>
    /// <param name="drawn">The objects whose files are there. A number of another one is nobody's in the picture.</param>
    internal static EmmData WithoutLostOwners(EmmData emm, IReadOnlyDictionary<string, ProjectObject> objects, PmmDocument document, IReadOnlySet<ProjectObject> drawn)
    {
        var now = IdsOf(document).Where(o => drawn.Contains(o.Key)).Select(o => o.Value).ToHashSet();
        return emm.Tabs.Skip(1).Any(IsNobodys) ? emm with { Tabs = [emm.Tabs[0], .. emm.Tabs.Skip(1).Select(tab => IsNobodys(tab) ? tab with { Owner = "" } : tab)] } : emm;

        bool IsNobodys(EmmTab tab) => !now.Contains(tab.Owner) && IsLost(emm, tab, objects.ContainsKey);
    }

    /// <summary>Whether nobody can find the owner of an offscreen tab, although it says something of others that are there.</summary>
    /// <param name="isFound">Whether an object of the list is in the project.</param>
    public static bool IsLost(EmmData emm, EmmTab tab, Func<string, bool> isFound) =>
        emm.Objects.Any(o => o.Id == tab.Owner) && !isFound(tab.Owner) && (tab.Default is not null || tab.Entries.Any(e => isFound(e.Id)));

    /// <summary>What MME calls the objects when it saves the project: they are counted in the order in which they are drawn.</summary>
    public static Dictionary<ProjectObject, string> IdsOf(PmmDocument document) =>
        EmmObjects.InDrawingOrder(document).Index().ToDictionary(o => o.Item, o => string.Create(CultureInfo.InvariantCulture, $"{(o.Item.IsAccessory ? "Acs" : "Pmd")}{o.Index + 1}"));

    /// <param name="files">Full path of each effect file that exists, by its name in the .emm.</param>
    internal static IReadOnlyDictionary<ProjectObject, EffectAssignment[]> Of(
        EmmData emm, IReadOnlyDictionary<string, ProjectObject> objects, IReadOnlyDictionary<string, string> files)
    {
        var tabs = WithEntries(emm.Tabs);
        return objects.ToDictionary(o => o.Value, o => Assignments(tabs, o.Key, [], false, files));
    }

    /// <summary>An offscreen target of this name could not be told from the main screen when drawing, so it gets nothing of its own.</summary>
    private static bool IsLikeMain(EmmTab tab) => tab.Name.Equals(EmmTab.MainName, StringComparison.OrdinalIgnoreCase);

    /// <summary>There can be many objects with many materials.</summary>
    private static (EmmTab Tab, ILookup<string, EmmEntry> Entries)[] WithEntries(ImmutableArray<EmmTab> tabs) => [.. tabs.Select(tab => (tab, tab.Entries.ToLookup(e => e.Id)))];

    /// <param name="own">Lines of the .emd. They lie under the main screen.</param>
    /// <param name="isOwnEverywhere">Also under all other tabs.</param>
    private static EffectAssignment[] Assignments((EmmTab Tab, ILookup<string, EmmEntry> Entries)[] tabs, string id, ImmutableArray<EmmEntry> own, bool isOwnEverywhere, IReadOnlyDictionary<string, string> files)
    {
        var assignments = new List<EffectAssignment>();
        foreach (var (i, (tab, entries)) in tabs.Index())
        {
            if (i > 0 && IsLikeMain(tab))
            {
                continue;
            }

            var isMain = i == 0;

            // On the main screen who gets no effect here may have one by itself, before "Default": that is for the renderer.
            var lines = EffectLayers.Over(entries[id], EffectLayers.Unsaid(isMain, isMain ? null : tab.Default, isMain || isOwnEverywhere ? own : [], id), id);
            Add(null);
            foreach (var entry in lines)
            {
                if (entry.Material is { } material)
                {
                    Add(material);
                }
            }

            void Add(int? material)
            {
                var (effect, isShown) = EffectLayers.Answer(lines, material);
                int[]? materials = material is { } number ? [number] : null;
                if (isShown == false)
                {
                    assignments.Add(new EffectAssignment(tab.Name, null, materials, IsHidden: true));
                }
                else if (effect is not null)
                {
                    assignments.Add(new EffectAssignment(tab.Name, effect.File is null ? null : files.GetValueOrDefault(effect.File), materials, IsHiddenByDefault: !isMain && isShown is null));
                }
                else if (isShown == true && (materials is not null || !isMain))
                {
                    assignments.Add(new EffectAssignment(tab.Name, null, materials, IsAutomatic: true));
                }
            }
        }

        return [.. assignments];
    }
}

/// <summary>For the <see cref="ObjectState"/> of an object, whose fields these are.</summary>
public sealed record ObjectEffects(EffectAssignment[] Effects, OwnEffects? OwnEffects, string? DefaultEffect, string? SameNameEffect);
