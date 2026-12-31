using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace FacetStage.Tests;

/// <summary>FacetStage.exe, the program for people, in its own output folder: there it has to find everything itself. The window is that of "play", see <see cref="PlayerFormTests"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed class AppTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly TempFolder _folder = new();
    private readonly string _settings;
    private readonly string _mmd;

    public AppTests()
    {
        _settings = Path.Combine(_folder.Path, "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    /// <summary>Of the same configuration as the tests.</summary>
    private static string File
    {
        get
        {
            var own = new DirectoryInfo(AppContext.BaseDirectory);
            return Path.Combine(TestPaths.Scenes, "..", "src", "FacetStage.App", "bin", own.Parent!.Name, own.Name, "FacetStage.exe");
        }
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Program_HasNoConsole_AndItsHelpersBesideIt()
    {
        using var stream = System.IO.File.OpenRead(File);
        using var program = new PEReader(stream);
        Assert.Equal(Subsystem.WindowsGui, program.PEHeaders.PEHeader!.Subsystem);
        foreach (var name in new[] { "FacetStage.FxHost.exe", "FacetStage.FxHost.dll", "FacetStage.Compare.dll", @"Assets\standard.fx", @"Assets\deform.hlsl", @"Assets\toon01.png" })
        {
            Assert.True(System.IO.File.Exists(Path.Combine(Path.GetDirectoryName(File)!, name)), name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Window_Opens_AndCanBeClosed(bool hasProject)
    {
        using var process = Start([.. hasProject ? [ProjectPlayTests.Write(_folder, "a")] : Array.Empty<string>(), "--settings", _settings, "--mmd", _mmd]);
        try
        {
            WaitForTitle(process, hasProject ? "a.pmm - FacetStage" : "FacetStage");
            Close(process);
        }
        finally
        {
            process.Kill();
        }
    }

    /// <summary>The program that converts effects is that of its own folder, and goes with it.</summary>
    [Fact]
    public void Effects_AreConverted_WithoutLeavingAProgram()
    {
        var effect = ShaderHostTests.Endless.Replace("technique T", "technique T < string MMDPass = \"object_ss\"; >");
        using var process = Start(ProjectPlayTests.Write(_folder, "a", effect), "--settings", _settings, "--mmd", _mmd);
        int[] hosts = [];
        try
        {
            Assert.True(SpinWait.SpinUntil(() => (hosts = ChildProcesses.Of("FacetStage.FxHost.exe", process.Id)).Length > 0 || process.HasExited, Patience));
            Assert.False(process.HasExited);
            using var host = Process.GetProcessById(hosts[0]);
            Assert.Equal(Path.GetDirectoryName(Path.GetFullPath(File)), Path.GetDirectoryName(FileOf(host)), ignoreCase: true);
            WaitForTitle(process, "FacetStage");
            Close(process);
        }
        finally
        {
            process.Kill();
        }

        Assert.True(SpinWait.SpinUntil(() => ChildProcesses.Of("FacetStage.FxHost.exe", process.Id).Length == 0, TimeSpan.FromSeconds(5)), "A program that converts effects is left.");
    }

    /// <summary>What keeps the tests below from showing a box to whoever sits at the PC. This one would have no icon, and so no sound.</summary>
    [Fact]
    public void Boxes_AreRefused()
    {
        var answer = System.Windows.Forms.DialogResult.OK;
        var thread = new Thread(() =>
        {
            System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.ThrowException, threadScope: true);
            using var noFocus = new NoFocus(refusesBoxes: true);
            answer = System.Windows.Forms.MessageBox.Show("Test");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(SpinWait.SpinUntil(() => !thread.IsAlive || WindowReport.CloseBoxes(Environment.ProcessId), Patience));
        thread.Join();
        Assert.Equal(System.Windows.Forms.DialogResult.None, answer);
    }

    /// <summary>A thread throws and nobody catches it: the program is gone at once, so the next start says it, and the one after that does not.</summary>
    [Fact]
    public void UncaughtError_IsSaidAtTheNextStart()
    {
        using (var process = Start(new Dictionary<string, string> { [StartupHook.ThrowVariable] = "1" }, "--settings", _settings))
        {
            try
            {
                Assert.True(process.WaitForExit(Patience));
                Assert.NotEqual(0, process.ExitCode);
            }
            finally
            {
                process.Kill();
            }
        }

        Assert.Contains(StartupHook.Thrown, System.IO.File.ReadAllText(Path.Combine(_folder.Path, "error.log")));
        Assert.Contains(Texts("FacetStage", text => text.Contains("前回は")), text => text.StartsWith("前回は、思わぬ問題が起きて終了しました。"));

        // It would come at the latest with a project, just after the title: before the window answers again.
        const string title = "a.pmm - FacetStage";
        Assert.DoesNotContain(Texts(title, text => text == title, ProjectPlayTests.Write(_folder, "a"), "--mmd", _mmd), text => text.Contains("前回は"));

        // Not after a fixed time: with a PC that is busy the notice comes seconds after the window.
        string[] Texts(string title, Predicate<string> awaited, params string[] args)
        {
            using var process = Start([.. args, "--settings", _settings]);
            try
            {
                WaitForTitle(process, title);
                var texts = Array.Empty<string>();
                Assert.True(SpinWait.SpinUntil(() => process.HasExited || Array.Exists(texts = WindowReport.Texts(process.Id), awaited), Patience), string.Join(Environment.NewLine, texts));
                Assert.False(process.HasExited);
                Close(process);
                return texts;
            }
            finally
            {
                process.Kill();
            }
        }
    }

    /// <summary>Nobody would see a console: the window opens and says it.</summary>
    [Theory]
    [InlineData("PMMを指定してください: a.txt", "a.txt")]
    [InlineData("値が足りません: --mmd", "--mmd")]
    [InlineData("このフォルダーはありません", "--mmd", @"C:\facetstage-nothing")]
    [InlineData("指定が不明か、値が足りません: b.pmm", "a.pmm", "b.pmm")]
    public void WrongArguments_AreSaidInTheWindow(string expected, params string[] args)
    {
        // Never the settings of the user, nor what the last crash has left there for him: the window has to say that of this folder.
        string[] settings = ["--settings", _settings];
        FacetStage.Viewer.ErrorLog.Beside(_settings).WriteLast(new InvalidOperationException("x"));
        using var process = Start(args[0].StartsWith("--", StringComparison.Ordinal) ? [.. settings, .. args] : [.. args, .. settings]);
        try
        {
            var texts = Array.Empty<string>();
            Assert.True(
                SpinWait.SpinUntil(() => process.HasExited || (texts = WindowReport.Texts(process.Id)).Any(text => text.Contains(expected) && text.Contains("前回は")), Patience), string.Join(Environment.NewLine, texts));
            Assert.False(process.HasExited);
            Assert.DoesNotContain(texts, text => text.Contains("play "));
            Close(process);
        }
        finally
        {
            process.Kill();
        }
    }

    private static Process Start(params string[] args) => ViewerProgram.StartMinimised(File, args);

    private static Process Start(Dictionary<string, string> variables, params string[] args) => ViewerProgram.StartMinimised(File, args, variables);

    private string ErrorLogText() => System.IO.File.Exists(Path.Combine(_folder.Path, "error.log")) ? System.IO.File.ReadAllText(Path.Combine(_folder.Path, "error.log")) : "";

    /// <summary>Asks Windows itself: the modules, which .NET looks at, are not all there just after the start.</summary>
    private static string FileOf(Process process)
    {
        var name = new char[1000];
        var length = name.Length;
        Assert.True(QueryFullProcessImageNameW(process.Handle, 0, name, ref length));
        return new string(name, 0, length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(nint process, int flags, [Out] char[] name, ref int size);

    private static void WaitForTitle(Process process, string title)
    {
        Assert.True(SpinWait.SpinUntil(() =>
        {
            process.Refresh();
            return process.HasExited || process.MainWindowTitle == title;
        }, Patience), WindowReport.Of(process.Id));
        Assert.False(process.HasExited);
    }

    private void Close(Process process)
    {
        process.Refresh();
        Assert.True(process.CloseMainWindow());
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)));
        Assert.True(process.ExitCode == 0, $"{process.ExitCode} " + ErrorLogText());
    }
}
