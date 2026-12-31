using System.Text.RegularExpressions;

namespace FacetStage.Tests;

/// <summary>All that the window says stands in one table, so that it can be read, corrected and one day translated in one place.</summary>
public sealed partial class TextsTests
{
    /// <summary>The command line, the window that shows one scene, and what they print. They keep their texts, as do the errors about its arguments.</summary>
    private static readonly string[] Others =
    [
        "Program.cs", "PlayCommand.cs", "RenderCommand.cs", "MotionCommand.cs", "ExportCommand.cs", "BakeCommand.cs", "ShowCommand.cs", "OutputFiles.cs", "PlayReport.cs", "PlayResult.cs", "PlayMeasure.cs", "FrameMeasure.cs",
        "ViewerForm.cs", "ViewerSession.cs",
    ];

    [Fact]
    public void Window_HasItsTextsInTheTable()
    {
        var source = Path.Combine(Path.GetDirectoryName(TestPaths.Scenes)!, "src", "FacetStage.Viewer");
        var files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !Path.GetFileName(file).StartsWith("Texts") && !Others.Contains(Path.GetFileName(file)))
            .ToArray();
        Assert.True(files.Length > 30);
        Assert.Empty(files.SelectMany(file => File.ReadLines(file).Select((line, i) => (Line: line, Place: $"{Path.GetFileName(file)}:{i + 1}")))
            .Where(item => !item.Line.TrimStart().StartsWith("//") && !item.Line.Contains("new UsageException(") && Japanese().IsMatch(item.Line)).Select(item => $"{item.Place} {item.Line.Trim()}"));
    }

    /// <summary>「消す」 takes the whole automatic copy, not only the changes of the models.</summary>
    [Fact]
    public void Discarding_SaysThatTheProjectGoesToo()
    {
        string[] said = [Edit.DraftTexts.CopyNotRead, Edit.DraftTexts.NotFitting("a")];
        Assert.All(said, text => Assert.Contains("自動保存した作品も消えます", text));
    }

    [GeneratedRegex(@"[\u3000-\u30ff\u4e00-\u9fff\uff00-\uffef]")]
    private static partial Regex Japanese();
}
