using FacetStage.Scene;

namespace FacetStage.Motions;

/// <summary>Where the models are and where the projects go. The projects hold full paths, as those that MMD saves.</summary>
public sealed record Folders(string Mmd, string Ia, string Out)
{
    public const string OutName = "動き", WorkName = "作品";

    /// <param name="output">Null for a folder with <paramref name="name"/> among the user's files for checking.</param>
    public static Folders Find(string? output, string name = OutName)
    {
        var data = TestData.Find(AppContext.BaseDirectory);
        var check = data.Check ?? throw new FileNotFoundException("testdata.json に check（確認用フォルダー）がありません。");
        var ia = data.Ia ?? throw new FileNotFoundException("testdata.json に ia（IAのフォルダー）がありません。");
        return new Folders(
            Path.GetFullPath(Path.Combine(check, "..", "MMD_記録用")), Path.GetFullPath(ia),
            Path.GetFullPath(output ?? Path.Combine(check, name)))
        {
            Recordings = Path.GetFullPath(data.Motion ?? throw new FileNotFoundException("testdata.json に motion（動きの記録のフォルダー）がありません。")),
            Alicia = data.Alicia is { } alicia ? Path.GetFullPath(alicia) : null,
            V4x = data.V4x is { } v4x ? Path.GetFullPath(v4x) : null,
        };
    }

    /// <summary>For the recordings of MMD's editing, which use nothing but the models that come with MMD, and our own.</summary>
    public static Folders ForEditing(string? output)
    {
        var data = TestData.Find(AppContext.BaseDirectory);
        var check = data.Check ?? throw new FileNotFoundException("testdata.json に check（確認用フォルダー）がありません。");
        return new Folders(
            Path.GetFullPath(Path.Combine(check, "..", "MMD_記録用")), "",
            Path.GetFullPath(output ?? data.Edit ?? throw new FileNotFoundException("testdata.json に edit（編集の記録のフォルダー）がありません。"))) { Recordings = "" };
    }

    /// <summary>For the recordings of films, pictures, backgrounds and effects; ray-mmd too is that beside the copy of MMD.</summary>
    public static Folders ForOutput(string? output)
    {
        var data = TestData.Find(AppContext.BaseDirectory);
        var check = data.Check ?? throw new FileNotFoundException("testdata.json に check（確認用フォルダー）がありません。");
        return new Folders(
            Path.GetFullPath(Path.Combine(check, "..", "MMD_記録用")), "",
            Path.GetFullPath(output ?? data.Output ?? throw new FileNotFoundException("testdata.json に output（動画とエフェクトの記録のフォルダー）がありません。"))) { Recordings = "" };
    }

    /// <summary>For the recordings of the rest: looks, windows, lips, bodies, noise, models and English. They use the models that come with MMD, and our own.</summary>
    public static Folders ForRest(string? output)
    {
        var data = TestData.Find(AppContext.BaseDirectory);
        var check = data.Check ?? throw new FileNotFoundException("testdata.json に check（確認用フォルダー）がありません。");
        return new Folders(
            Path.GetFullPath(Path.Combine(check, "..", "MMD_記録用")), "",
            Path.GetFullPath(output ?? data.Rest ?? throw new FileNotFoundException("testdata.json に rest（残りの働きの記録のフォルダー）がありません。"))) { Recordings = "" };
    }

    /// <summary>For the recordings of baked projects. They stand among the recordings of motions, as nothing is added to the older works.</summary>
    public static Folders ForBaking(string? output)
    {
        var folders = Find(output, WorkName);
        return output is null ? folders with { Out = Path.Combine(folders.Recordings, BakeScenes.FolderName) } : folders;
    }

    /// <summary>Where the recordings of the real MMD are kept.</summary>
    public required string Recordings { get; init; }

    /// <summary>The folder of ニコニ立体ちゃん, or null when testdata.json does not name it. Only its place is used; nothing of it is copied.</summary>
    public string? Alicia { get; init; }

    public string AliciaModel => Path.Combine(OfAlicia, @"MMD\Alicia_solid.pmx");
    public string AliciaMotion => Path.Combine(OfAlicia, @"MMD Motion\2分ループステップ1.vmd");
    private string OfAlicia => Alicia ?? throw new FileNotFoundException("testdata.json に alicia（ニコニ立体ちゃんのフォルダー）がありません。");

    /// <summary>The folder of Tda式初音ミクV4X, or null when testdata.json does not name it; then its project is left out. Only its place is used.</summary>
    public string? V4x { get; init; }

    /// <summary>The projects of "work", which stand beside the copy of MMD.</summary>
    public string Work(string name) => Path.GetFullPath(Path.Combine(Mmd, "..", "確認用", WorkName, name + ".pmm"));

    public string V4xModel => Path.Combine(V4x!, "Tda式初音ミクV4X_Ver1.00.pmx");

    public string Miku => Model("初音ミク.pmd");
    public string Luka => Model("巡音ルカ.pmd");
    public string IaModel => Path.Combine(Ia, "IA.pmx");
    public string Stage => Path.Combine(Mmd, @"UserFile\Accessory\stage01.x");
    public string Negi => Path.Combine(Mmd, @"UserFile\Accessory\negi.x");

    public string Ray(string path) => Path.Combine(Mmd, "ray-mmd", path);

    public static ProjectModel Load(string path) => new(ModelInfo.Load(path), path);

    private string Model(string name) => Path.Combine(Mmd, @"UserFile\Model", name);
}
