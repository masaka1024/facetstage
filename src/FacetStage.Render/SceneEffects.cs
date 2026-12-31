using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Render;

/// <summary>An offscreen target of an effect in use, for the window: each is a tab there.</summary>
/// <param name="Name">The tab as the .emm calls it, with its number when there are several of one name: "MapA(1)".</param>
/// <param name="Description">What the effect says about it; empty when it says nothing.</param>
/// <param name="Owner">Which object has the effect: "Acs1", "Pmd2", by the numbers that MME saves.</param>
public sealed record OffscreenTab(string Name, string Description, string Owner)
{
    /// <summary>What the effect gives to the objects: "self=hide; *=main_default; ", with the files in full.</summary>
    public string DefaultEffect { get; init; } = "";
}

/// <summary>What <see cref="EffectWorld"/> knows about the effects of a scene and the .emm does not say. It never changes.</summary>
/// <param name="Targets">By the objects that have them as they are drawn, and then as they stand in the effect.</param>
/// <param name="Tabs">See <see cref="Scene.AutomaticEffects.Tabs"/>.</param>
/// <param name="Problems">Why an object cannot have an effect, by its number and the full path in capitals.</param>
internal sealed record SceneEffects(ImmutableArray<OffscreenTab> Targets, ImmutableArray<EmmTab> Tabs, ImmutableDictionary<(string Id, string File), string> Problems)
{
    /// <summary>The same for an object that still has the effect as it was before its file was changed: why the file as it is now cannot be used.</summary>
    public ImmutableDictionary<(string Id, string File), string> Older { get; init; } = ImmutableDictionary<(string Id, string File), string>.Empty;

    private static bool AreSame(ImmutableDictionary<(string, string), string> a, ImmutableDictionary<(string, string), string> b) =>
        a.Count == b.Count && a.All(p => b.GetValueOrDefault(p.Key) == p.Value);

    public bool IsSame(SceneEffects other) =>
        Targets.SequenceEqual(other.Targets) && Tabs.Length == other.Tabs.Length && AreSame(Problems, other.Problems) && AreSame(Older, other.Older)
        && Tabs.Zip(other.Tabs).All(t => (t.First.Name, t.First.Owner) == (t.Second.Name, t.Second.Owner) && t.First.Entries.SequenceEqual(t.Second.Entries));
}
