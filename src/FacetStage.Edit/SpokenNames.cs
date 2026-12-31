using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The names of models, bones and expressions as they are shown: the English ones in the English window, and the Japanese one where a model has none. They are only for the eye. What finds a bone again, or
/// gets into a file, is always the Japanese name. That is the one of the model file: see <see cref="PmmModel.ShownName"/> and <see cref="ListedNames"/>.
/// </summary>
public static class SpokenNames
{
    public static string Of(PmmModel model) => Speech.IsEnglish ? model.ShownNameEnglish : model.ShownName;

    /// <summary>For each entry of <see cref="PmmModel.BoneNames"/>.</summary>
    public static ImmutableArray<string> OfBones(PmmModel model) => Of(ListedNames.Bones(model), Speech.IsEnglish ? ProjectBones.PlacesInFile(model)?.Bones : null, place => model.Data!.Bones[place].NameEnglish);

    /// <summary>For each entry of <see cref="PmmModel.MorphNames"/>.</summary>
    public static ImmutableArray<string> OfMorphs(PmmModel model) => Of(ListedNames.Morphs(model), Speech.IsEnglish ? ProjectBones.PlacesInFile(model)?.Morphs : null, place => model.Data!.Morphs[place].NameEnglish);

    public static string OfBone(PmmModel model, int bone) => OfBones(model)[bone];

    public static string OfMorph(PmmModel model, int morph) => OfMorphs(model)[morph];

    /// <param name="english">Of a file; empty when it has none.</param>
    internal static string Of(string english, string japanese) => Speech.IsEnglish && !string.IsNullOrWhiteSpace(english) ? english : japanese;

    private static ImmutableArray<string> Of(ImmutableArray<string> names, int[]? places, Func<int, string> english) =>
        places is null ? names : [.. names.Select((name, i) => places[i] >= 0 ? Of(english(places[i]), name) : name)];
}
