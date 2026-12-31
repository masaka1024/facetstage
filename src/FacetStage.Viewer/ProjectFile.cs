using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>A PMM as the commands take it.</summary>
internal static class ProjectFile
{
    /// <summary>More than MMD can have.</summary>
    public const int LargestFrame = 10_000_000;

    public static bool Is(string path) => Path.GetExtension(path).Equals(".pmm", StringComparison.OrdinalIgnoreCase);

    /// <param name="mmd">The folder of MikuMikuDance.exe.</param>
    /// <exception cref="FormatException">It is not a PMM, or a damaged one.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    public static Project Open(string path, string mmd) =>
        File.Exists(path) ? Project.Load(path, new AssetLocator(mmd, path)) : throw new FileNotFoundException(Texts.IsMissing(Texts.Quoted(path)));

    /// <param name="mmd">The folder of MMD; null for the one in the testdata.json that belongs to the project or to the folder one is in.</param>
    public static Project Load(string path, string? mmd)
    {
        path = Path.GetFullPath(path);
        mmd ??= TestData.Find(Path.GetDirectoryName(path)!).Mmd ?? TestData.Find(Environment.CurrentDirectory).Mmd
            ?? throw new UsageException("MMDのフォルダーが分かりません。--mmd で、MikuMikuDance.exe のあるフォルダーを指定してください。");
        return Directory.Exists(mmd) ? Open(path, mmd) : throw new UsageException($"MMDのフォルダーがありません: {mmd}");
    }

    /// <summary>Full paths of the files that it was loaded from, with the pictures of its models. What its effects use is not among them.</summary>
    public static IEnumerable<string> FilesOf(Project project) =>
    [
        project.File, Path.ChangeExtension(project.File, ".emm"), .. project.Models.Select(model => model.File),
        .. project.Accessories.SelectMany(accessory => new[] { accessory.File, accessory.NamedFile }), .. project.EffectFiles.Values,
        .. project.EffectsBeside.Values.Select(beside => beside.Emd).OfType<string>(),
        .. new[] { project.SoundFile, project.Picture, project.Film }.OfType<string>(),
        .. project.Models.Select(model => model.Model.Data).Concat(project.Accessories.Select(accessory => accessory.Data)).SelectMany(data => data.TexturePaths).OfType<string>(),
    ];
}
