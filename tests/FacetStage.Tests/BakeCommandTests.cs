using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>"bake", as the program that the user starts. It shows no window.</summary>
public sealed class BakeCommandTests
{
    private static (int Code, string Text) Bake(TempFolder folder, params string[] more) => ViewerProgram.Run(["bake", Path.Combine(folder.Path, "作品.pmm"), .. more, "--mmd", folder.Path]);

    [Fact]
    public void Command_Bakes()
    {
        using var folder = new TempFolder();
        BakerTests.Work(folder);
        var (project, motions) = (Path.Combine(folder.Path, "b.pmm"), Directory.CreateDirectory(Path.Combine(folder.Path, "動き")).FullName);
        var (code, text) = Bake(folder, "--out", project);
        Assert.True(code == 0, text);
        Assert.Contains($"書き出しました: {project}", text);
        Assert.Contains($"書き出しました: {Path.ChangeExtension(project, ".emm")}", text);
        Assert.Contains("フレーム 0から60まで", text);
        Assert.Contains("知らせ: ", text);
        var document = ProjectFiles.Open(project).Document;
        Assert.All(document.Models, m => Assert.True(BakeEdits.IsBaked(m)));
        Assert.Empty(Directory.GetFiles(motions));

        (code, text) = Bake(folder, "--vmd", motions, "--all", "--last", "5", "--models", "2,2");
        Assert.True(code == 0, text);
        var file = Assert.Single(Directory.GetFiles(motions));
        Assert.Equal("作品_振り子_ベイク.vmd", Path.GetFileName(file));
        using var stream = File.OpenRead(file);
        var bones = VmdReader.Read(stream).Bones;
        Assert.Equal(6, bones.Single(b => b.Name.Text == SmallPmd.Pendulum).Keys.Length);
        Assert.Equal(5, bones.Single(b => b.Name.Text == SmallPmd.Support).Keys.Length);
        Assert.Contains("モデル 1個", text);
        Assert.Contains("フレーム 5 より後", text);
        Assert.Contains("ベイクしないモデル", text);
    }

    [Theory]
    [InlineData("--all は、--vmd と一緒", "--out", "a.pmm", "--all")]
    [InlineData("--out か --vmd")]
    [InlineData("--last", "--out", "a.pmm", "--last", "600001")]
    [InlineData("--last", "--out", "a.pmm", "--last", "-1")]
    [InlineData("--models", "--out", "a.pmm", "--models", "0")]
    [InlineData("--models", "--out", "a.pmm", "--models", "1,x")]
    [InlineData("--models", "--out", "a.pmm", "--models", "1,3")]
    [InlineData(".pmm", "--out", "a.vmd")]
    [InlineData("--fps", "--out", "a.pmm", "--fps", "30")]
    public void Command_WrongOptions_Tell(string says, params string[] options)
    {
        using var folder = new TempFolder();
        BakerTests.Work(folder);
        var before = FolderState.Of(folder.Path);
        var (code, text) = Bake(folder, [.. options.Select(o => o.StartsWith("a.", StringComparison.Ordinal) ? Path.Combine(folder.Path, o) : o)]);
        Assert.True(code == 2, text);
        Assert.Contains(says, text[..text.IndexOf("使い方", StringComparison.Ordinal)]);
        Assert.Contains("FacetStage.Viewer bake <PMM>", text);
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    [Fact]
    public void Command_CannotBake_SaysWhy()
    {
        using var folder = new TempFolder();
        BakerTests.Work(folder, mode: PhysicsNumber.Off);
        var before = FolderState.Of(folder.Path);
        var (code, text) = Bake(folder, "--out", Path.Combine(folder.Path, "b.pmm"));
        Assert.True(code == 1, text);
        Assert.Contains("書き出せませんでした: 物理演算が「演算しない」", text);
        (code, text) = ViewerProgram.Run("bake", Path.Combine(folder.Path, "ない.pmm"), "--out", Path.Combine(folder.Path, "b.pmm"), "--mmd", folder.Path);
        Assert.True(code == 1, text);
        Assert.StartsWith("書き出せませんでした", text);
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    /// <summary>Also when only the list of effects is there.</summary>
    [Theory]
    [InlineData("b.pmm")]
    [InlineData("b.emm")]
    public void Command_NoOverwrite_Refuses(string there)
    {
        using var folder = new TempFolder();
        BakerTests.Work(folder);
        folder.Write(there, [1, 2, 3]);
        var before = FolderState.Of(folder.Path);
        var project = Path.Combine(folder.Path, "b.pmm");
        var (code, text) = Bake(folder, "--out", project, "--last", "5");
        Assert.True(code == 1, text);
        Assert.Contains(there, text);
        Assert.Contains("--overwrite", text);
        Assert.Equal(before, FolderState.Of(folder.Path));

        (code, text) = Bake(folder, "--overwrite", "--out", project, "--last", "5");
        Assert.True(code == 0, text);
        Assert.True(BakeEdits.IsBaked(ProjectFiles.Open(project).Document.Models[0]));
    }
}
