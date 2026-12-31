using System.Text.RegularExpressions;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Finds the real data named by testdata.json; tests that need it are skipped when it is not there.</summary>
internal static class TestPaths
{
    private static readonly TestData Data = TestData.Find(AppContext.BaseDirectory);

    /// <summary>The scenes folder of the repository.</summary>
    public static string Scenes
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder.FullName, "FacetStage.slnx")))
            {
                folder = folder.Parent!;
            }

            return Path.Combine(folder.FullName, "scenes");
        }
    }

    /// <summary>Where the recordings of motions are, or null when testdata.json does not say.</summary>
    public static string? Motion => Data.Resolve("motion:");

    /// <summary>Where the recordings of MMD's editing are, or null when testdata.json does not say.</summary>
    public static string? Edit => Data.Resolve("edit:");

    /// <summary>Where the recordings of films, pictures, backgrounds and effects are, or null when testdata.json does not say.</summary>
    public static string? Output => Data.Resolve("output:");

    /// <summary>Where the recordings of the rest of MMD are, or null when testdata.json does not say.</summary>
    public static string? Rest => Data.Resolve("rest:");

    /// <summary>Skips the test when a folder that a scene of the repository names, or the recordings, are not available.</summary>
    public static void RequireFor(string scene)
    {
        Require("reference:");
        foreach (Match prefix in Regex.Matches(File.ReadAllText(Path.Combine(Scenes, scene + ".json")), "\"([a-z]+:)"))
        {
            Require(prefix.Groups[1].Value);
        }
    }

    /// <summary>Full path of "mmd:...", "ray:..." or "user:...". Skips the test when that folder is not available.</summary>
    public static string Require(string path)
    {
        var prefix = path[..(path.IndexOf(':') + 1)];
        var root = Data.Resolve(prefix);
        Assert.SkipWhen(
            root is null || !Directory.Exists(root),
            $"テストデータ「{prefix}」がありません（testdata.json で指定してください）。");
        return Data.Resolve(path)!;
    }
}
