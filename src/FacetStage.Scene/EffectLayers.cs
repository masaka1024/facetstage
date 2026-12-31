using System.Collections.Immutable;
using System.Globalization;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// The one place that says how what an object gets by itself and what the .emm says of it come together. Drawing, films, the window and what is saved all ask here.
/// </summary>
public static class EffectLayers
{
    /// <summary>
    /// The lines about one object with those of a second list below them. A line hides only the one about the same thing: the effect of the whole object does not take away that of a material
    /// (pic_named_emm.bmp of emd_beside).
    /// </summary>
    /// <remarks>ASSUMED for ".show" and for the same material in both: nobody recorded these, and they are taken in the same way, line by line.</remarks>
    /// <returns>By the id of the first list, sorted as MME writes them.</returns>
    public static ImmutableArray<EmmEntry> Over(IEnumerable<EmmEntry> upper, IEnumerable<EmmEntry> lower, string id)
    {
        var lines = new Dictionary<int, EmmEntry>();
        foreach (var entry in upper)
        {
            lines.TryAdd(entry.Material ?? -1, entry);
        }

        foreach (var below in lower)
        {
            var material = below.Material ?? -1;
            if (!lines.TryGetValue(material, out var above))
            {
                lines.Add(material, below with { Id = id });
                continue;
            }

            if (above.Effect == EmmEffect.NotMentioned)
            {
                above = above with { Effect = below.Effect, FileInFile = below.FileInFile };
            }

            lines[material] = above with { IsShown = above.IsShown ?? below.IsShown };
        }

        return [.. lines.OrderBy(l => l.Key).Select(l => l.Value)];
    }

    /// <summary>
    /// What an object has in a tab when the .emm says nothing of it: on the main screen what it gets by itself and then the "Default"; in an offscreen target the "Default", which only a hand
    /// writes there, and then what it gets by itself. ASSUMED, as no .emm that we have contains such a line: that it goes before an .emd and "main_default".
    /// </summary>
    /// <param name="other">The "Default" of the tab. ASSUMED: a ".show" of that on the main screen says nothing, as MME never writes one.</param>
    /// <param name="byItself">From the .emd or the .fx beside it, or from the effect with the target.</param>
    public static ImmutableArray<EmmEntry> Unsaid(bool isMain, EmmEntry? other, IEnumerable<EmmEntry> byItself, string id)
    {
        EmmEntry[] rest = other is null ? [] : [other with { Id = id, Material = null, IsShown = isMain ? null : other.IsShown }];
        return isMain ? Over(byItself, rest, id) : Over(rest, byItself, id);
    }

    /// <summary>
    /// What lines of one object, which lie over each other already, say of a material, or of the whole object: the effect and the visibility each from the first line that gives it, that of the
    /// material and then that of the object. ASSUMED for a material with an effect in a hidden object: no file we have contains one.
    /// </summary>
    /// <returns>The line that says the effect, if any does, and whether it is shown, if any says so.</returns>
    public static (EmmEntry? Effect, bool? IsShown) Answer(ImmutableArray<EmmEntry> lines, int? material)
    {
        var whole = lines.FirstOrDefault(l => l.Material is null);
        var its = material is null ? null : lines.FirstOrDefault(l => l.Material == material);
        return (its is { Effect: not EmmEffect.NotMentioned } ? its : whole is { Effect: not EmmEffect.NotMentioned } ? whole : null, its?.IsShown ?? whole?.IsShown);
    }
}

/// <summary>One of the offscreen targets as the .emm calls it.</summary>
/// <param name="Name">With its number, when there are several of one name: "MapA(1)".</param>
/// <param name="Owner">The <see cref="ObjectState.EffectId"/> of the object whose effect has it; "Acs5@MapM" for that of an effect which runs only within the tab MapM. Can be empty in a list that a hand has written.</param>
public readonly record struct EffectTab(string Name, string Owner)
{
    /// <summary>Whether the target belongs to an effect that draws into another one. The window has no tab for these.</summary>
    public bool IsNested => Owner.Contains('@');

    /// <summary>The tab that a target of the main screen has. The number behind a name says only which was written first, so the owner decides (assign: MapA is the nested one there, and MapA(1) that of the main screen).</summary>
    /// <param name="target">The name in the effect.</param>
    /// <param name="objects">Whether there is such an object. A tab of nobody belongs to whoever has the target, as does that of a shared one.</param>
    /// <returns>Null when no tab is for it.</returns>
    public static EffectTab? Find(IEnumerable<EffectTab> tabs, string target, string owner, bool isShared, Func<string, bool> objects)
    {
        var named = tabs.Where(tab => IsOf(tab.Name, target)).ToArray();
        foreach (var tab in named)
        {
            if (tab.Owner == owner)
            {
                return tab;
            }
        }

        foreach (var tab in named)
        {
            if (!tab.IsNested && tab.Name.Equals(target, StringComparison.OrdinalIgnoreCase) && (isShared || !objects(tab.Owner)))
            {
                return tab;
            }
        }

        return null;
    }

    /// <summary>The name that a target gets which no tab is for: whoever comes later has the number.</summary>
    /// <param name="isTaken">Whether another one has the name.</param>
    public static string NewName(string target, Func<string, bool> isTaken)
    {
        var name = target;
        for (var i = 1; isTaken(name); i++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{target}({i})");
        }

        return name;
    }

    private static bool IsOf(string tab, string target) =>
        tab.StartsWith(target, StringComparison.OrdinalIgnoreCase)
        && (tab.Length == target.Length || (tab[target.Length] == '(' && tab[^1] == ')' && int.TryParse(tab.AsSpan(target.Length + 1, tab.Length - target.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out _)));
}

/// <summary>
/// What each object of a project gets by itself, in each tab, as MME would write it if nobody had chosen anything: from the .emd or the .fx beside it, or what the effect with the offscreen target
/// says. It never changes; after an edit there is another one.
/// </summary>
/// <param name="Objects">
/// Those of the project whose files are there, with the numbers they have: from 1 in the order in which all are drawn, "Acs1", "Pmd2" and so on. What another one would get nobody knows, so
/// nothing must be written about it.
/// </param>
/// <param name="Tabs">
/// The main screen, then the offscreen targets of the effects in use, as the window shows them. The files in full. On the main screen an object with neither an .emd nor a .fx has no line for the
/// whole of it: then the "Default" of the .emm counts.
/// </param>
/// <param name="MmdFolder">Where relative places in the .emm begin; null when it is not known.</param>
public sealed record AutomaticEffects(ImmutableArray<EmmObject> Objects, ImmutableArray<EmmTab> Tabs, string? MmdFolder);
