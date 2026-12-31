using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>The projects whose motion is tested, by the names of their recordings.</summary>
internal static class ProjectFiles
{
    public static string PathOf(string name) => name switch
    {
        "sample1" => PmmFiles.UserFile("サンプル（きしめん).pmm"),
        "sample2" => PmmFiles.UserFile("サンプル（カメラ追従).pmm"),
        "sample3" => PmmFiles.UserFile("サンプル（きしめんAllStar).pmm"),
        _ => Written(name),
    };

    /// <summary>Loaded anew, as a test changes the models of its project.</summary>
    public static Project Load(string name) => Open(PathOf(name));

    public static Project Open(string path) => Project.Load(path, new AssetLocator(PmmFiles.Recording, path));

    private static string Written(string name)
    {
        var path = Path.Combine(TestPaths.Require("check:動き"), name + ".pmm");
        Assert.SkipUnless(File.Exists(path), $"{name}.pmm がありません（dotnet run --project tools\\motions -- write）。");
        return path;
    }
}
