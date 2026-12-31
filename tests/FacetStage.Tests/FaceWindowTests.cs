using System.Diagnostics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Viewer;
using static FacetStage.Tests.PanelTests;
using SongNote = FacetStage.Motions.VsqNote;

namespace FacetStage.Tests;

/// <summary>Lips that follow a song, their shift, and blinking: by the commands of the window, with what it asks and says.</summary>
[Collection(GpuCollection.Name)]
public sealed class FaceWindowTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public FaceWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        Directory.CreateDirectory(In(@"MMD\UserFile\Vsq"));
        RestParts.Write(In("部品"));
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    /// <param name="model">Of the parts of the recordings.</param>
    private PlayerWindow Opened(string model = RestParts.Lips, bool worksOnModel = true, params (string Morph, int Frame, float Weight)[] keys)
    {
        var file = In(@"部品\" + model);
        var project = new Motions.Project { Models = { new ProjectModel(ModelInfo.Load(file), file) } };
        foreach (var morph in keys.GroupBy(key => key.Morph))
        {
            project.Models[0].Morph(morph.Key, [new MorphKey(0, 0), .. morph.Select(key => new MorphKey(key.Frame, key.Weight))]);
        }

        var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Open(_folder.Write("a.pmm", Motions.PmmWriter.Write(project)));
        window.Do(form => form.Editor.WorkOn(worksOnModel ? 0 : null));
        return window;
    }

    private static void Sing(PlayerWindow window, string? file)
    {
        window.Dialogs.File = file;
        Assert.True(CanRun(window, Command.LipSync));
        window.Run(Command.LipSync);
        window.WaitUntil(form => !form.Editor.IsReading && !form.Notice.Message.Contains("読み込んでいます"));
    }

    private static bool CanRun(PlayerWindow window, Command command) => window.Get(form => form.Commands.CanRun(command));

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    private static string? Undo(PlayerWindow window) => window.Get(form => form.Editor.Edit!.UndoName);

    private static int[] KeysOf(PmmDocument document, string morph) => [.. document.Models[0].Morphs[document.Models[0].MorphNames.Index().Single(m => m.Item.Text == morph).Index].Select(k => k.Frame)];

    /// <summary>Two voices: MMD takes the first one without asking.</summary>
    [Fact]
    public void Song_MovesTheLips()
    {
        using var window = Opened();
        var before = Document(window);
        window.Do(form => form.Editor.GoTo(20));

        // One voice is no question. The song begins at the first frame, wherever the user stands.
        Sing(window, In(@"部品\lip_vowels.vsq"));
        Assert.Equal(("vsqデータ読込", In(@"MMD\UserFile\Vsq")), (window.Dialogs.FileQuestions[^1].Title, window.Dialogs.FileQuestions[^1].Folder));
        Assert.Empty(window.Dialogs.Said);
        Assert.Equal(("リップシンク", ""), (Undo(window), Notice(window)));
        Assert.Equal(17, KeysOf(Document(window), "あ").Length);
        Assert.Equal(390, window.Get(form => (int)form.Session.Playback!.Frame));

        // Twice the same is nothing to undo.
        Sing(window, In(@"部品\lip_vowels.vsq"));
        Assert.Equal(Texts.SameSong, Notice(window));
        window.Run(Command.Undo);
        Assert.All(RestParts.LipMorphs, morph => Assert.Equal(KeysOf(before, morph), KeysOf(Document(window), morph)));
        Assert.Null(Undo(window));

        // Nobody has chosen, and then the second voice.
        Sing(window, In(@"部品\lip_tracks.vsq"));
        Assert.Equal(["リップシンク"], window.Dialogs.Said);
        Assert.Null(Undo(window));
        window.Dialogs.Numbers = question =>
        {
            Assert.Equal(("歌の道", 2, 0), (question.Choice!.Name, question.Choice.Items.Length, question.Rows.Length));
            Assert.All(question.Choice.Items.Index(), item => Assert.StartsWith($"{item.Index + 1}番目 ", item.Item));
            return new NumbersAnswer([], []) { Choice = 1 };
        };
        Sing(window, In(@"部品\lip_tracks.vsq"));
        using var song = File.OpenRead(In(@"部品\lip_tracks.vsq"));
        var second = LipSync.Apply(before, 0, VsqReader.Read(song)[1], 0).Document;
        Assert.All(RestParts.LipMorphs, morph => Assert.Equal(KeysOf(second, morph), KeysOf(Document(window), morph)));
        Assert.Contains(RestParts.LipMorphs, morph => KeysOf(second, morph).Length > 1);
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void Song_ThatCannotBeUsed_IsSaid()
    {
        using var window = Opened();
        foreach (var name in new[] { "新.vsqx", "新.VPR" })
        {
            _folder.Write(name, [1]);
            Sing(window, In(name));
            Assert.Contains(name, Notice(window));
            Assert.All(["VOCALOID3", ".vsqx", ".vpr", "「.vsq」"], part => Assert.Contains(part, Notice(window)));
        }

        Sing(window, _folder.Write("壊れた.vsq", [1, 2, 3]));
        Assert.Contains("壊れた.vsq", Notice(window));
        Sing(window, @"\\other\songs\a.vsq");
        Assert.Contains("other", Notice(window));
        Sing(window, _folder.Write("ん.vsq", new VsqSong([(0, 120)], [[new SongNote(0, 480, "ん", "n")]]).Write()));
        Assert.Equal(Texts.NoMouthInSong, Notice(window));
        Sing(window, null);
        Assert.Null(Undo(window));
        Assert.Empty(window.Dialogs.Said);
    }

    [Fact]
    public void Model_WithoutAMouth_IsSaid()
    {
        using (var window = Opened(RestParts.LipsTwo))
        {
            Sing(window, In(@"部品\lip_vowels.vsq"));
            Assert.Contains("「う」「お」", Notice(window));
            Assert.Equal((17, "リップシンク"), (KeysOf(Document(window), "あ").Length, Undo(window)));

            // Twice the same: it is there, and what is missing is still said.
            Sing(window, In(@"部品\lip_vowels.vsq"));
            Assert.Contains("もうこの歌のとおり", Notice(window));
            Assert.Contains("「う」「お」", Notice(window));
            Assert.DoesNotContain("できません", Notice(window));
            window.Run(Command.Undo);
            Assert.Null(Undo(window));

            // Of this song there is nothing that it could do.
            Sing(window, _folder.Write("う.vsq", new VsqSong([(0, 120)], [[new SongNote(480, 480, "う", "M")]]).Write()));
            Assert.Equal(Texts.NoMouth(["う"]), Notice(window));
            Assert.Null(Undo(window));

            window.Run(Command.Blink);
            Assert.Equal(Texts.CannotBlink, Notice(window));
        }

        // Before any window comes.
        using (var window = Opened(RestParts.Box))
        {
            window.Dialogs.File = In(@"部品\lip_vowels.vsq");
            window.Run(Command.LipSync);
            Assert.Contains("「あ」「い」「う」「お」", Notice(window));
            window.Run(Command.ShiftLipKeys);
            Assert.Equal(Texts.NothingToShift, Notice(window));
            window.Run(Command.Blink);
            Assert.Equal(Texts.CannotBlink, Notice(window));
            Assert.Null(Undo(window));
            Assert.Empty(window.Dialogs.FileQuestions);
            Assert.Empty(window.Dialogs.Said);
        }
    }

    [Fact]
    public void Lips_AreShifted()
    {
        using var window = Opened(RestParts.Lips, true, ("あ", 30, 1), ("にやり", 5, 1), ("まばたき", 40, 1));
        window.Dialogs.Numbers = question =>
        {
            Assert.Equal(("シフトするﾌﾚｰﾑ数", 0m, true), (question.Title, question.Rows[0].Fields[0].Start, question.Rows[0].Fields[0].IsWhole));
            return new NumbersAnswer([-10], []);
        };
        window.Run(Command.ShiftLipKeys);
        Assert.Equal("0,20|0|0,40", string.Join('|', new[] { "あ", "にやり", "まばたき" }.Select(morph => string.Join(',', KeysOf(Document(window), morph)))));
        Assert.Equal("リップフレームの時間シフト", Undo(window));

        window.Dialogs.Numbers = _ => new NumbersAnswer([600_000], []);
        window.Run(Command.ShiftLipKeys);
        Assert.Contains("600,000", Notice(window));
        window.Run(Command.Undo);
        Assert.Equal([0, 30], KeysOf(Document(window), "あ"));
        Assert.Null(Undo(window));
        window.Dialogs.Numbers = _ => null;
        window.Run(Command.ShiftLipKeys);
        Assert.Null(Undo(window));
    }

    [Fact]
    public void Eyes_Blink()
    {
        using var window = Opened();
        window.Dialogs.Numbers = question =>
        {
            Assert.Equal("まばたき登録", question.Title);
            Assert.Equal(["開始ﾌﾚｰﾑ", "終了ﾌﾚｰﾑ"], question.Rows.Select(row => row.Name));
            Assert.All(question.Rows, row => Assert.True(row.Fields.Single() is { IsBlank: true, IsWhole: true }));
            return new NumbersAnswer([100, 6000], []);
        };
        window.Run(Command.Blink);
        var first = KeysOf(Document(window), "まばたき");
        Assert.Equal(("まばたきの登録", $"{(first.Length - 1) / 4:N0}回のまばたきを追加しました。"), (Undo(window), Notice(window)));

        // Again it is by chance another one; what was undone comes back as it was.
        window.Run(Command.Undo);
        window.Run(Command.Redo);
        Assert.Equal(first, KeysOf(Document(window), "まばたき"));
        window.Run(Command.Undo);
        window.Run(Command.Blink);
        Assert.NotEqual(first, KeysOf(Document(window), "まばたき"));
        window.Run(Command.Undo);

        window.Dialogs.Numbers = _ => new NumbersAnswer([600_000, 600_000], []);
        window.Run(Command.Blink);
        Assert.Equal((Texts.NoRoomToBlink, null), (Notice(window), Undo(window)));
        window.Dialogs.Numbers = _ => null;
        window.Run(Command.Blink);
        Assert.Null(Undo(window));
    }

    [Fact]
    public void Commands_AreGrey_WhenNothingCanCome()
    {
        Command[] all = [Command.LipSync, Command.ShiftLipKeys, Command.Blink];
        using (var empty = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD")))
        {
            Assert.All(all, command => Assert.False(CanRun(empty, command)));
            empty.Do(form => all.ToList().ForEach(form.Commands.Run));
            Assert.Empty(empty.Dialogs.FileQuestions);
        }

        using var window = Opened(RestParts.Lips, true, ("あ", 9000, 1));
        Assert.All(all, command => Assert.True(CanRun(window, command)));
        window.Do(form => form.Editor.WorkOn(null));
        Assert.All(all, command => Assert.False(CanRun(window, command)));
        window.Do(form => form.Editor.WorkOn(0));
        window.Run(Command.Play);
        window.WaitUntil(form => form.Session.Playback!.IsPlaying);
        Assert.All(all, command => Assert.False(CanRun(window, command)));
        window.Run(Command.Play);
        window.WaitUntil(form => !form.Session.Playback!.IsPlaying);
        Assert.All(all, command => Assert.True(CanRun(window, command)));
    }

    /// <summary>What it asks comes in the usual window, also from the whole screen.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_AsksInTheMainWindow(bool isApart)
    {
        using var window = Opened(RestParts.Lips, true, ("あ", 30, 1));
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        window.Dialogs.File = In(@"部品\lip_vowels.vsq");
        window.Dialogs.Numbers = _ => null;
        foreach (var command in new[] { Command.LipSync, Command.ShiftLipKeys, Command.Blink })
        {
            var asked = 0;
            window.Do(form => window.Dialogs.WhileAskedElse = () =>
            {
                asked++;
                Assert.False(form.Home.Full.IsOn);
            });
            window.Run(Command.FullScreen);
            window.Do(form => Assert.True(form.Home.Full.IsOn));
            window.Run(command);
            window.WaitUntil(form => !form.Editor.IsReading);
            Assert.Equal(1, asked);
        }
    }

    /// <summary>As many notes as a file can have. That the window waits for what it does with them is all right only when it is short.</summary>
    [Fact]
    public void Song_OfTheMostNotes_DoesNotHoldTheWindow()
    {
        var file = _folder.Write("最長.vsq", VsqTests.Long(99_000));
        using var window = Opened();
        var (longest, isDone) = (TimeSpan.Zero, false);
        var watching = new Thread(() =>
        {
            while (!Volatile.Read(ref isDone))
            {
                var asked = Stopwatch.GetTimestamp();
                window.Do(_ => { });
                longest = Stopwatch.GetElapsedTime(asked) is var took && took > longest ? took : longest;
                Thread.Sleep(5);
            }
        });
        watching.Start();
        var watch = Stopwatch.StartNew();
        Sing(window, file);
        window.WaitForPictures(3);
        var all = watch.Elapsed;
        Volatile.Write(ref isDone, true);
        Assert.True(watching.Join(PlayerWindow.Patience));
        TestContext.Current.TestOutputHelper!.WriteLine($"All {all.TotalMilliseconds:F0} ms, the window did not answer for {longest.TotalMilliseconds:F0} ms, {Notice(window)}");
        Assert.True(KeysOf(Document(window), "あ").Length > 70_000);
        Assert.True(longest < TimeSpan.FromSeconds(1), $"{longest}");
    }

    /// <summary>The window goes on while a long song is read, and one step takes all of it back.</summary>
    [Fact]
    public void Song_OfThousandsOfNotes_IsOneStep()
    {
        string[] sounds = ["a", "i", "M", "e", "o"];
        var file = _folder.Write("長い.vsq", new VsqSong([(0, 120)], [[.. Enumerable.Range(0, 5000).Select(i => new SongNote(480 + (i * 240), 200, "ら", sounds[i % 5]))]]).Write());
        using var window = Opened();
        var before = Document(window);
        var watch = Stopwatch.StartNew();
        Sing(window, file);
        TestContext.Current.TestOutputHelper!.WriteLine($"{watch.ElapsedMilliseconds} ms");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"{watch.Elapsed}");
        Assert.Equal(1 + (2 * 4 * 1000), KeysOf(Document(window), "あ").Length);
        window.Run(Command.Undo);
        Assert.Null(Undo(window));
        Assert.All(RestParts.LipMorphs, morph => Assert.Equal(KeysOf(before, morph), KeysOf(Document(window), morph)));
    }
}
