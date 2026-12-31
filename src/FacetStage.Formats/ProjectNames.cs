using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace FacetStage.Formats;

/// <summary>
/// The names of a model, its bones and its expressions as a project is written. MMD compares them with those of the model file and, when they differ from what it would have written itself, asks
/// what to do and drops the keys of those that do not fit (recordings control_names and na_long, na_lack, na_similar, na_morph).
/// </summary>
public static class ProjectNames
{
    /// <summary>
    /// What was read stays to the last bit, but for the names that FacetStage wrote until stage 5: "???", and long ones that were not cut, or with 20 bytes, or without the half of a letter that MMD leaves. Those become what MMD writes, as long as
    /// the model is still the same. When it is missing or has changed, what is left of the names is the best there is for finding the bones again, and MMD asks in any case.
    /// </summary>
    public static (Cp932Text Name, ImmutableArray<Cp932Text> Bones, ImmutableArray<Cp932Text> Morphs) ToWrite(PmmModel model)
    {
        if (model.Data is not { } data || model.BoneNames.IsDefault || model.MorphNames.IsDefault)
        {
            return (model.Name, model.BoneNames, model.MorphNames);
        }

        return (model.Name == ((Cp932Text)data.Name).ForProject() ? OfModel(data.Name) : model.Name, Now(model.BoneNames, [.. data.Bones.Select(b => b.NameInFile)]),
            Now(model.MorphNames, [.. data.Morphs.Select(m => m.NameInFile)]));
    }

    /// <summary>
    /// That of a model. ASSUMED: it is not cut; no recording has a long one that MMD wrote, but the question of control_names shows one of 25 bytes whole, and MMD does not compare it (na_model).
    /// </summary>
    public static Cp932Text OfModel(string name) => ((Cp932Text)name).AsInMmd(byte.MaxValue, isWhole: true);

    /// <summary>Those of all bones and of all expressions, for a model that comes into a project.</summary>
    public static (ImmutableArray<Cp932Text> Bones, ImmutableArray<Cp932Text> Morphs) Of(ModelData data) =>
        ([.. data.Bones.Select(b => b.NameInFile.AsInMmd())], [.. data.Morphs.Select(m => m.NameInFile.AsInMmd())]);

    private static ImmutableArray<Cp932Text> Now(ImmutableArray<Cp932Text> names, Cp932Text[] inFile)
    {
        // Most models have no such name.
        if (names.Length != inFile.Length || !names.Zip(inFile).Any(n => IsBefore(n.First, n.Second)) || !NameMap.IsUnchanged([.. names.Select(n => n.Text)], [.. inFile.Select(n => n.Text)]))
        {
            return names;
        }

        return [.. names.Zip(inFile, (name, own) => IsBefore(name, own) ? own.AsInMmd() : name)];
    }

    /// <summary>Whether it is what this program made of the name before.</summary>
    private static bool IsBefore(Cp932Text name, Cp932Text inFile) => (name == inFile.ForProject() || name == inFile.AsInMmd(Cp932Text.MostBefore, isWhole: true) || name == inFile.AsInMmd(isWhole: true)) && name != inFile.AsInMmd();
}

/// <summary>The names of bones and expressions for the user: those of the model file, as the project can have cut or emptied them. An empty one stays empty. For the model see <see cref="PmmModel.ShownName"/>.</summary>
public static class ShownNames
{
    /// <summary>No edit changes the list of the names, so that it stands for all that was found with it.</summary>
    private static readonly ConditionalWeakTable<Cp932Text[], Known> Found = [];

    private sealed record Known(ModelData? Data, ImmutableArray<string> Names);

    /// <summary>For each entry of <see cref="PmmModel.BoneNames"/>.</summary>
    public static ImmutableArray<string> Bones(PmmModel model) => Of(model.BoneNames, model.Data, data => data.Bones.Select(b => b.Name));

    /// <summary>For each entry of <see cref="PmmModel.MorphNames"/>.</summary>
    public static ImmutableArray<string> Morphs(PmmModel model) => Of(model.MorphNames, model.Data, data => data.Morphs.Select(m => m.Name));

    private static ImmutableArray<string> Of(ImmutableArray<Cp932Text> names, ModelData? data, Func<ModelData, IEnumerable<string>> inFile)
    {
        if (names.IsEmpty)
        {
            return [];
        }

        var key = ImmutableCollectionsMarshal.AsArray(names)!;
        if (!Found.TryGetValue(key, out var known) || known.Data != data)
        {
            string[] own = data is null ? [] : [.. inFile(data)];
            var places = data is null ? null : NameMap.Find(names.Select(n => n.Text), own);
            Found.AddOrUpdate(key, known = new Known(data, [.. names.Select((name, i) => places is not null && places[i] >= 0 ? own[places[i]] : name.ToShow())]));
        }

        return known.Names;
    }
}
