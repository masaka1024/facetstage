using System.Diagnostics;
using System.Text;

namespace FacetStage.Tests;

/// <summary>The command "FacetStage.Viewer show" as a program of its own. The window itself is tested in <see cref="ViewerTests"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed class ShowCommandTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly string _scene;

    public ShowCommandTests()
    {
        _folder.Write("板.x", Encoding.ASCII.GetBytes("xof 0303txt 0032\nMesh { 3; -1;-1;0;, 0;2;0;, 1;-1;0;; 1; 3;0,1,2;; }"));
        _scene = _folder.Write("場面.json", Encoding.UTF8.GetBytes("""
            {
              "width": 24, "height": 16,
              "camera": { "target": [0, 0, 0], "distance": 45, "rotation": [0, 0, 0], "fov": 30 },
              "light": { "direction": [-0.5, -1, 0.5], "color": [0.602, 0.602, 0.602] },
              "objects": [ { "file": "板.x" } ]
            }
            """));
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>Minimised from the start, which also is a window that has nothing to draw.</summary>
    [Fact]
    public void Show_OpensAWindow_ThatCanBeClosed()
    {
        using var process = ViewerProgram.StartMinimised("show", _scene);
        try
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                process.Refresh();
                return process.HasExited || process.MainWindowTitle.Contains("場面");
            }, TimeSpan.FromSeconds(60)));
            Assert.False(process.HasExited);
            Assert.True(process.CloseMainWindow());
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(30)));
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            process.Kill();
        }
    }

    [Theory]
    [InlineData("無い場面.json", "無い場面.json")]
    [InlineData("壊れた場面.json", "壊れた場面.json")]
    [InlineData("無いモデル.json", "無いモデル.pmx")]
    public void UnusableScene_IsSaidWithoutAWindow(string name, string expected)
    {
        _folder.Write("壊れた場面.json", "{"u8.ToArray());
        _folder.Write("無いモデル.json", Encoding.UTF8.GetBytes(File.ReadAllText(_scene).Replace("板.x", "無いモデル.pmx")));
        var (code, text) = ViewerProgram.Run("show", Path.Combine(_folder.Path, name));
        Assert.Equal(1, code);
        Assert.Contains(expected, text);
        Assert.DoesNotContain("   at ", text);
    }

    [Theory]
    [InlineData("--measure")]
    [InlineData("--measure", "0")]
    [InlineData("--measure", "3601")]
    [InlineData("--measure", "x")]
    [InlineData("--log", "a.json")]
    [InlineData("--out", "a.png")]
    public void WrongArguments_ShowUsage(params string[] options)
    {
        var (code, text) = ViewerProgram.Run(["show", _scene, .. options]);
        Assert.Equal(2, code);
        Assert.Contains("使い方", text);
    }

    [Fact]
    public void ShortMeasurement_DoesNotJudgeTheMemory()
    {
        var log = Path.Combine(_folder.Path, "log.json");
        var (code, text) = ViewerProgram.Run("show", _scene, "--measure", "1", "--log", log);
        Assert.True(code == 0, text);
        Assert.Contains("短すぎて", text);
        Assert.DoesNotContain("増え続けていません", text);
        Assert.Contains("\"growing\": null", File.ReadAllText(log));
    }

    [Fact]
    public void MeasurementOfAMinimisedWindow_IsRefused()
    {
        var log = Path.Combine(_folder.Path, "log.json");
        var (code, text) = ViewerProgram.RunMinimised("show", _scene, "--measure", "1", "--log", log);
        Assert.Equal(1, code);
        Assert.Contains("最小化", text);
        Assert.False(File.Exists(log));
    }

    [Theory]
    [InlineData("場面.json")]
    [InlineData("板.x")]
    public void LogThatTheSceneUses_IsRefused(string name)
    {
        var file = Path.Combine(_folder.Path, name);
        var before = File.ReadAllBytes(file);
        var (code, text) = ViewerProgram.Run("show", _scene, "--measure", "1", "--log", file);
        Assert.True(code == 2, text);
        Assert.Contains("--log", text);
        Assert.Equal(before, File.ReadAllBytes(file));
    }
}
