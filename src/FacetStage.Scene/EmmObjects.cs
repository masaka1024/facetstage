using FacetStage.Formats;

namespace FacetStage.Scene;

/// <param name="Index">Position in <see cref="PmmDocument.Accessories"/> or <see cref="PmmDocument.Models"/>.</param>
public readonly record struct ProjectObject(bool IsAccessory, int Index);

/// <summary>Finds out which object of a project each number in its .emm means.</summary>
/// <remarks>
/// MME numbers them in the order in which they are drawn: accessories before the models, the models, accessories after them (all .emm files of the recording orders). FacetStage wrote all accessories
/// and then all models for a while, as they stand in the project; such a list is known by that all its objects are where that order has them, and not all where the drawing order has them.
/// </remarks>
public static class EmmObjects
{
    /// <summary>A PMM cannot hold more accessories and models.</summary>
    private const int MostObjects = 2 * 255;

    /// <summary>The objects in the order in which they are drawn, which is that of their numbers in a .emm: the first has 1.</summary>
    public static ProjectObject[] InDrawingOrder(PmmDocument project)
    {
        var accessories = project.Accessories.Index().OrderBy(a => a.Item.DrawOrder).ToLookup(a => a.Item.DrawOrder < project.Settings.FirstAccessoryAfterModels, a => new ProjectObject(true, a.Index));
        return [.. accessories[true], .. project.Models.Index().OrderBy(m => m.Item.DrawOrder).Select(m => new ProjectObject(false, m.Index)), .. accessories[false]];
    }

    /// <summary>The objects by their numbers in this list.</summary>
    private static (ProjectObject Object, string File)[] NumberedAsIn(EmmData emm, PmmDocument project)
    {
        var drawn = WithFiles(InDrawingOrder(project));
        if (HasAll(drawn))
        {
            return drawn;
        }

        var old = WithFiles([.. project.Accessories.Select((_, i) => new ProjectObject(true, i)), .. project.Models.Select((_, i) => new ProjectObject(false, i))]);
        return HasAll(old) ? old : drawn;

        (ProjectObject Object, string File)[] WithFiles(ProjectObject[] objects) =>
            [.. objects.Select(o => (o, Normal(o.IsAccessory ? project.Accessories[o.Index].File : project.Models[o.Index].File)))];

        bool HasAll((ProjectObject Object, string File)[] objects) => emm.Objects.Take(MostObjects).All(o =>
            o.Number >= 1 && o.Number <= objects.Length && objects[o.Number - 1] is var its && its.Object.IsAccessory == o.IsAccessory && IsSame(Normal(o.File), its.File));
    }

    /// <summary>
    /// The object with the number, if it has the same file; else the only one that has it. An object that does not fit gets no
    /// effects at all, with a warning, rather than those of another one. Missing models count like all others.
    /// </summary>
    /// <returns>By <see cref="EmmObject.Id"/>.</returns>
    public static IReadOnlyDictionary<string, ProjectObject> Match(EmmData emm, PmmDocument project, ICollection<string> warnings)
    {
        var all = NumberedAsIn(emm, project);
        var wanted = emm.Objects.Take(MostObjects).Select(o => (Item: o, File: Normal(o.File))).ToArray();
        var found = new Dictionary<string, ProjectObject>();
        var taken = new bool[all.Length];
        bool Fits((EmmObject Item, string File) want, int index) =>
            !taken[index] && all[index].Object.IsAccessory == want.Item.IsAccessory && IsSame(want.File, all[index].File);

        void Take(EmmObject item, int index)
        {
            taken[index] = true;
            found.Add(item.Id, all[index].Object);
        }

        foreach (var want in wanted.Where(w => w.Item.Number <= all.Length && Fits(w, w.Item.Number - 1)))
        {
            Take(want.Item, want.Item.Number - 1);
        }

        foreach (var want in wanted.Where(w => !found.ContainsKey(w.Item.Id)))
        {
            var fitting = Enumerable.Range(0, all.Length).Where(i => Fits(want, i)).Take(2).ToArray();
            if (fitting.Length == 1)
            {
                Take(want.Item, fitting[0]);
            }
            else
            {
                warnings.Add($"EMMの {want.Item.Id}「{want.Item.File}」が、PMMのどれに当たるか分かりません。このエフェクトの割り当ては使いません。");
            }
        }

        if (emm.Objects.Length > MostObjects)
        {
            warnings.Add($"EMMに物が {emm.Objects.Length} 個あります。{MostObjects} 個より後は使いません。");
        }

        return found;
    }

    /// <summary>
    /// The same for a project that was edited since its .emm was read, so that objects may have other numbers: of several with the same file the first in the list is the first
    /// that is drawn, and so on. New ones are not among them. When the list has more with one file than the project, those whose number fits come first, and nobody can say whether that is
    /// right: whoever removes one of them has to take it out of the list too.
    /// </summary>
    /// <returns>By <see cref="EmmObject.Id"/>.</returns>
    public static IReadOnlyDictionary<string, ProjectObject> Follow(EmmData emm, PmmDocument project)
    {
        var all = NumberedAsIn(emm, project);
        var found = new Dictionary<string, ProjectObject>();
        var taken = new bool[all.Length];

        // A whole path before one that is only its end.
        foreach (var group in emm.Objects.Take(MostObjects).GroupBy(o => (o.IsAccessory, File: Normal(o.File))).OrderByDescending(g => g.Key.File.Length))
        {
            var items = group.OrderBy(o => o.Number).ToList();
            var places = Enumerable.Range(0, all.Length).Where(i => !taken[i] && all[i].Object.IsAccessory == group.Key.IsAccessory && IsSame(group.Key.File, all[i].File)).ToList();
            if (items.Count > places.Count || items.All(o => places.Contains(o.Number - 1)))
            {
                foreach (var item in items.Where(o => places.Remove(o.Number - 1)).ToArray())
                {
                    Take(item, item.Number - 1);
                    items.Remove(item);
                }
            }

            foreach (var (item, place) in items.Zip(places))
            {
                Take(item, place);
            }
        }

        return found;

        void Take(EmmObject item, int place)
        {
            taken[place] = true;
            found.Add(item.Id, all[place].Object);
        }
    }

    private static string Normal(string path) => path.Replace('/', '\\').ToUpperInvariant();

    /// <summary>MME writes files below MMD's folder from there, the PMM always the whole path.</summary>
    public static bool IsSameFile(string emm, string pmm) => IsSame(Normal(emm), Normal(pmm));

    private static bool IsSame(string emm, string pmm)
    {
        // Which of the two MME writes for an accessory from a .vac is not known.
        if (pmm.EndsWith(".VAC", StringComparison.Ordinal) && emm.EndsWith(".X", StringComparison.Ordinal))
        {
            (emm, pmm) = (Folder(emm), Folder(pmm));
        }

        return emm == pmm || (emm.Length > 0 && pmm.EndsWith('\\' + emm, StringComparison.Ordinal));
    }

    private static string Folder(string path) => path[..Math.Max(0, path.LastIndexOf('\\'))];
}
