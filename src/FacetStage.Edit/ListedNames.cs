using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary><see cref="ShownNames"/> for lists and messages, where one without a name is to be seen as well.</summary>
public static class ListedNames
{
    public static ImmutableArray<string> Bones(PmmModel model) => Listed(ShownNames.Bones(model));

    public static ImmutableArray<string> Morphs(PmmModel model) => Listed(ShownNames.Morphs(model));

    /// <summary>The same list when all have a name: that is asked for with each picture.</summary>
    private static ImmutableArray<string> Listed(ImmutableArray<string> names) => names.Any(string.IsNullOrWhiteSpace) ? [.. names.Select(TimelineRows.Shown)] : names;
}
