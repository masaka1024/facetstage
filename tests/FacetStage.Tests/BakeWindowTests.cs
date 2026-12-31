using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>ベイク out of the menu of the main window, with its real drawing. What it would ask in windows of its own is answered here; those are in <see cref="BakeFormTests"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed class BakeWindowTests : IDisposable
{
    private const int QueryEnd = 0x11, EndSession = 0x16;

    /// <summary>Longer than any test waits for its first frames.</summary>
    private const string Long = "20000";

    private const string Pmm = "作品_ベイク.pmm", Emm = "作品_ベイク.emm", First = "作品_振り子_ベイク.vmd", Second = "作品_振り子(2)_ベイク.vmd";

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public BakeWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    /// <summary>All files of the user, without those that the program has for itself.</summary>
    private string[] Files => [.. Directory.EnumerateFileSystemEntries(_folder.Path).Select(f => Path.GetFileName(f)).Where(name => name is not ("MMD" or "設定")).Order(StringComparer.Ordinal)];

    private string[] Contents => [.. FolderState.Of(_folder.Path).Where(line => !line.StartsWith("設定", StringComparison.Ordinal))];

    private static string[] Sorted(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    /// <summary>Two pendulums with an effect, the last key at 60.</summary>
    private PlayerWindow Swinging(int models = 2, bool hasEffects = true)
    {
        BakerTests.Work(_folder, models, hasEffects);
        var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Open(In("作品.pmm"));
        return window;
    }

    /// <summary>The user changes something in the window with the settings and starts.</summary>
    private void Bake(PlayerWindow window, Action<BakeForm>? change = null)
    {
        window.Dialogs.SaveFile ??= In(Pmm);
        window.Dialogs.Folder ??= _folder.Path;
        var asked = 0;
        window.Dialogs.Bake = question => asked++ == 0 ? Answered(question, change) : null;
        window.Run(Command.Bake);
    }

    private static BakeAnswer Answered(BakeQuestion question, Action<BakeForm>? change)
    {
        using var form = new BakeForm(question);
        change?.Invoke(form);
        BakeFormTests.Settle(form);
        Assert.True(form.CanAccept, form.Problem);
        return form.Answer;
    }

    private static void OnlyMotions(BakeForm form) => (form.WritesProject.Checked, form.WritesMotions.Checked) = (false, true);

    private static void MoveBone(PlayerWindow window, float x) =>
        window.Do(form => form.Editor.Do("ボーンの移動", document => KeyEdits.Register(PoseEdits.SetBone(document, 0, 1, new Vector3(x, 0, 0), Quaternion.Identity), [new TrackRef(TrackKind.Bone, 0, 1)], 30, new RegisterOptions(SetsCurves: true, WithPhysics: true))));

    private sealed record Standing(bool IsUnsaved, string? UndoName, string? RedoName, double Frame, PmmDocument? Document);

    [Fact]
    public void Menu_IsGreyWithoutProject()
    {
        using var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        Assert.False(window.Get(form => form.Commands.CanRun(Command.Bake)));
        BakerTests.Work(_folder);
        window.Open(In("作品.pmm"));
        Assert.True(window.Get(form => form.Commands.CanRun(Command.Bake)));
        window.Do(form =>
        {
            form.Menu.Show(form.Editor.Edit);
            Assert.True(form.Menu.ItemOf(Command.Bake).Enabled);
        });
    }

    [Fact]
    public void Menu_Bakes()
    {
        using var window = Swinging();
        MoveBone(window, 1);
        window.Do(form => form.Editor.GoTo(12));
        var before = Contents;
        var state = State();
        var question = (BakeQuestion?)null;
        Bake(window, form => form.WritesMotions.Checked = true);

        // The same document itself, not only one that says the same.
        Assert.Equal(state with { Document = null }, State() with { Document = null });
        Assert.Same(state.Document, State().Document);
        Assert.Equal(Sorted("a.fx", "p.pmd", "作品.emm", "作品.pmm", Pmm, Emm, First, Second), Files);

        // Not one byte of what was there is another one.
        Assert.Equal(before, Contents.Where(line => !line.Contains("ベイク")));
        var baked = ProjectFiles.Open(In(Pmm)).Document;
        Assert.All(baked.Models, model => Assert.True(BakeEdits.IsBaked(model)));
        var (text, place) = Assert.Single(window.Dialogs.Exported);
        Assert.Equal((In(Pmm), Texts.BakeIsDone([Pmm, Emm, First, Second], [])), (place, text));
        Assert.Empty(window.Dialogs.Said);
        Assert.Equal((1, 1), window.Awake);

        // It begins beside the project, with a name of its own.
        var file = Assert.Single(window.Dialogs.FileQuestions);
        Assert.Equal((_folder.Path, Pmm), (file.Folder, file.Name));
        window.Run(Command.Play);
        Assert.True(window.Playback.IsPlaying);
        window.Dialogs.Bake = asked =>
        {
            Assert.False(window.Playback.IsPlaying);
            question = asked;
            return null;
        };
        window.Run(Command.Bake);
        Assert.Equal((60, 60, 2, null), (question!.Last, question.LastKey, question.Choices.Length, question.Before));

        Standing State() => window.Get(form => new Standing(form.Editor.Project!.IsUnsaved, form.Editor.Edit!.UndoName, form.Editor.Edit.RedoName, form.Session.Playback!.Frame, form.Editor.Edit.Document));
    }

    /// <summary>As the window is: what was edited before the last picture is in it.</summary>
    [Fact]
    public void Menu_TakesUnseenEdits()
    {
        using var window = Swinging();
        var goesOn = window.Stop();
        MoveBone(window, 7);
        Assert.NotSame(window.Session.Project!.Document, window.Get(form => form.Editor.Edit!.Document));

        // One picture later than asked is enough, whoever waits for it.
        _ = Task.Run(() =>
        {
            Thread.Sleep(300);
            goesOn.Set();
        }, TestContext.Current.CancellationToken);
        Bake(window);
        Assert.Contains(ProjectFiles.Open(In(Pmm)).Document.Models[0].Bones[1], key => key is { Frame: 30, Move.X: 7 });
    }

    /// <summary>After 名前を付けて保存 it is the new name that is not to be lost, and that the others get theirs from.</summary>
    [Fact]
    public void Menu_AfterSaveAs_KnowsTheNewName()
    {
        using var window = Swinging();
        window.Dialogs.SaveAs = In("別名.pmm");
        window.Run(Command.SaveAs);
        window.WaitUntil(form => form.Editor.Project!.Name.StartsWith("別名", StringComparison.Ordinal) && !form.Notice.IsWaiting);
        var before = File.ReadAllBytes(In("別名.pmm"));
        window.Dialogs.SaveFile = In("別名.pmm");
        Bake(window);
        Assert.Equal([Texts.NotBaked + Texts.BakeOverProject(In("別名.pmm"))], window.Dialogs.Said);
        Assert.Equal(before, File.ReadAllBytes(In("別名.pmm")));
        Assert.Equal("別名_ベイク.pmm", window.Dialogs.FileQuestions[^1].Name);

        Bake(window, OnlyMotions);
        Assert.True(File.Exists(In("別名_振り子_ベイク.vmd")));
    }

    [Fact]
    public void Menu_Cancelled_SaysSo()
    {
        using var window = Swinging();
        var before = Contents;
        window.Dialogs.WhileExporting = (form, running) =>
        {
            Assert.True(form.Editor.IsExporting);
            Assert.False(form.Commands.CanRun(Command.Bake));
            if (running.Progress.Done > 3)
            {
                running.Cancel();
            }
        };
        Bake(window, form => form.Last.Text = Long);
        window.Dialogs.WhileExporting = null;
        Assert.Equal(Texts.BakeCancelled, window.Get(form => form.Notice.Message));
        Assert.Empty(window.Dialogs.Exported);
        Assert.Equal(before, Contents);
        Assert.False(window.Get(form => form.Editor.IsExporting));

        // All goes on as before.
        MoveBone(window, 2);
        Assert.True(window.Get(form => form.Editor.Project!.IsUnsaved));
        window.Run(Command.Play);
        window.WaitUntil(form => form.Session.Playback!.Frame > 2);
        window.Run(Command.Play);
        Bake(window);
        Assert.Single(window.Dialogs.Exported);
    }

    [Fact]
    public void Menu_AsksOnceBeforeReplacing()
    {
        using var window = Swinging();
        _folder.Write(First, [1]);
        _folder.Write(Second, [2]);
        var before = Contents;
        Bake(window, OnlyMotions);
        Assert.Equal([Texts.BakeFolderTitle, Texts.AskBakeOverwriting([First, Second])], window.Dialogs.Said);
        Assert.Contains(First, window.Dialogs.Said[1]);
        Assert.Contains(Second, window.Dialogs.Said[1]);
        Assert.Equal((_folder.Path, before.Length), (window.Dialogs.FolderBefore, Contents.Length));
        Assert.Equal(before, Contents);
        Assert.Empty(window.Dialogs.Exported);

        window.Dialogs.Said.Clear();
        window.Dialogs.Yes = true;
        Bake(window, OnlyMotions);
        Assert.Equal([Texts.BakeFolderTitle, Texts.AskBakeOverwriting([First, Second])], window.Dialogs.Said);
        Assert.Equal((Texts.BakeIsDone([First, Second], []), In(First)), Assert.Single(window.Dialogs.Exported));
        Assert.All(new[] { First, Second }, name => Assert.True(new FileInfo(In(name)).Length > 100));
        Assert.False(File.Exists(In(Pmm)));
    }

    /// <summary>The window for names has asked about the project itself, but knows nothing of its list of effects.</summary>
    [Fact]
    public void Menu_ReplacingTheProject_AsksOnlyForTheOthers()
    {
        using var window = Swinging();
        Bake(window);
        window.Dialogs.Said.Clear();
        window.Dialogs.Yes = true;
        Bake(window, form => form.WritesMotions.Checked = true);
        Assert.Equal([Texts.AskBakeOverwriting([Emm])], window.Dialogs.Said);
        Assert.Equal(2, window.Dialogs.Exported.Count);
    }

    /// <summary>What comes while the question is open was not seen by the user, and is not lost.</summary>
    [Fact]
    public void Menu_ChangedAfterTheQuestion_IsKept()
    {
        using var window = Swinging();
        _folder.Write(First, [1]);
        window.Dialogs.Yes = true;
        window.Dialogs.WhileAskedElse = () =>
        {
            if (window.Dialogs.Said.Contains(Texts.AskBakeOverwriting([First])))
            {
                _folder.Write(Second, [7, 7]);
            }
        };
        Bake(window, OnlyMotions);
        Assert.Equal([7, 7], File.ReadAllBytes(In(Second)));
        Assert.Equal([1], File.ReadAllBytes(In(First)));
        Assert.Empty(window.Dialogs.Exported);
        Assert.Contains(In(Second), window.Dialogs.Said[^1]);
        Assert.StartsWith(Texts.NotBaked, window.Dialogs.Said[^1]);
    }

    /// <summary>What the user has typed is still there when he comes back from the next window.</summary>
    [Fact]
    public void Menu_ChangedMindAboutThePlace_KeepsTheAnswer()
    {
        using var window = Swinging();
        var asked = new List<BakeQuestion>();
        window.Dialogs.Bake = question =>
        {
            asked.Add(question);
            return asked.Count == 1 ? new BakeAnswer([1], 33, true, true, BakedPart.Everything) : null;
        };
        window.Run(Command.Bake);
        Assert.Equal((2, 33), (asked.Count, asked[1].Last));
        Assert.Equal(BakedPart.Everything, asked[1].Before!.Part);
        Assert.Equal([1], asked[1].Before!.Models);
        Assert.False(window.Get(form => form.Editor.IsExporting));
    }

    /// <summary>In the real window that shows how far it is, Escape stops it, and it closes by itself.</summary>
    [Fact]
    public void Menu_RealProgress_StopsAndEnds()
    {
        using var window = Swinging();
        window.Dialogs.HasRealProgress = true;
        var said = new List<string>();
        window.Dialogs.WhileExporting = (_, running) =>
        {
            var progress = window.Dialogs.Progress!;
            said.Add(progress.Text);
            if (running.Progress.Done > 3 && !running.Cancelled.IsCancellationRequested)
            {
                var escape = Message.Create((progress.ActiveControl ?? progress).Handle, 0x100, (nint)Keys.Escape, 0);
                Assert.True((progress.ActiveControl ?? progress).PreProcessMessage(ref escape));
                Assert.True(running.Cancelled.IsCancellationRequested);
            }
        };
        Bake(window, form => form.Last.Text = Long);
        Assert.Contains(Texts.BakeRuns, said);
        Assert.Equal(Texts.BakeCancelled, window.Get(form => form.Notice.Message));
        window.Dialogs.WhileExporting = null;
        Bake(window);
        Assert.Single(window.Dialogs.Exported);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Menu_ClosedMeanwhile_LeavesNothing(bool hasRealProgress)
    {
        using var window = Swinging();
        var before = Contents;
        var hasEnded = false;
        window.Dialogs.HasRealProgress = hasRealProgress;
        window.Dialogs.WhileExporting = (_, running) =>
        {
            if (running.Progress.Done < 3 || hasEnded)
            {
                return;
            }

            hasEnded = true;
            Assert.Equal(1, window.Tell(QueryEnd, 0));
            Assert.False(running.Cancelled.IsCancellationRequested);
            window.Tell(EndSession, 1);
            Assert.True(running.Cancelled.IsCancellationRequested);

            // The program may be gone at any moment from now on: nothing is left already.
            Assert.True(running.Task.IsCompleted);
            Assert.Equal(before, Contents);
        };
        Bake(window, form => (form.Last.Text, form.WritesMotions.Checked) = (Long, true));
        window.WaitForEnd();
        Assert.True(hasEnded);
        Assert.Equal(before, Contents);
        Assert.Empty(window.Dialogs.Said);
        Assert.Empty(window.Dialogs.Exported);
    }

    /// <summary>Nobody can be told any more, but whoever looks for the cause finds it.</summary>
    [Fact]
    public void Menu_FaultWhileWindowsEnds_IsInTheLog()
    {
        using var window = Swinging();
        using var goesOn = new ManualResetEventSlim();
        window.Session.KeepsAwake = () =>
        {
            goesOn.Wait(PlayerWindow.Patience);
            throw new InvalidOperationException("In English.");
        };
        var hasEnded = false;
        window.Dialogs.WhileExporting = (_, _) =>
        {
            if (!hasEnded)
            {
                hasEnded = true;

                // While the window ends it waits for the work.
                _ = Task.Run(() =>
                {
                    Thread.Sleep(200);
                    goesOn.Set();
                });
                window.Tell(EndSession, 1);
            }
        };
        Bake(window);
        window.WaitForEnd();
        Assert.True(hasEnded);
        Assert.Contains($"{typeof(InvalidOperationException).FullName}: In English.", File.ReadAllText(In(@"設定\error.log")));
        Assert.Empty(window.Dialogs.Said);
        Assert.Empty(window.Dialogs.Exported);
    }
}
