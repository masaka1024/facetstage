namespace FacetStage.Formats;

/// <summary>The pictures that belong to a model, for one that is saved into another folder.</summary>
public static class ModelPictures
{
    /// <summary>Those that a material uses and that are there, each once: how the model names it, and its full path.</summary>
    public static IEnumerable<(string Name, string File)> Of(ModelData model)
    {
        var used = model.Materials.SelectMany(m => new[] { m.TextureIndex, m.SphereIndex, m.SharedToon ? -1 : m.ToonIndex }).Where(i => i >= 0 && i < model.TexturePaths.Length).Distinct().Order();
        return used.Where(i => model.TexturePaths[i] is not null).Select(i => (model.Textures[i], model.TexturePaths[i]!)).DistinctBy(p => p.Item1.ToUpperInvariant());
    }

    /// <summary>Full path of what a model in this folder means by a name; null when there is nothing.</summary>
    public static string? Find(string folder, string name) => TexturePath.Find(folder, name);

    /// <summary>The names of the shared toons in place of which a PMD in this folder would show a file that lies there.</summary>
    public static IEnumerable<string> SharedToonsReplacedIn(ModelData model, string folder) => model.Format != ModelFormat.Pmd ? []
        : model.Materials.Where(m => m.SharedToon && m.ToonIndex >= 0).Select(m => ModelToons.NameOf(m.ToonIndex)).Distinct().Where(name => TexturePath.Find(folder, name) is not null);

    /// <summary>Where a picture has to be for a model in this folder. Null for a name that leads out of it: nothing is written there.</summary>
    public static string? PlaceIn(string folder, string name)
    {
        if (name.Length == 0 || ForeignPath.Refusal(name) is not null || Path.IsPathRooted(name))
        {
            return null;
        }

        var (place, root) = (Path.GetFullPath(Path.Combine(folder, name.Replace('/', '\\'))), Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + '\\');
        return place.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? place : null;
    }
}
