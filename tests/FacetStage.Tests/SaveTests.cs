using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using PmmWriter = FacetStage.Formats.PmmWriter;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

/// <summary>Whatever happens while a project is saved: the file from before, or its .bak, is whole. All in folders of their own.</summary>
public sealed class SaveTests
{
    private static readonly FoundFiles NothingFound = new(new Dictionary<string, string>());
    private static readonly Encoding Japanese = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    /// <summary>For the accessory and the two models of <see cref="EditProjects.Small"/>.</summary>
    private const string Effects = """
        [Info]
        Version = 3

        [Object]
        Acs1 = C:\a\hat.x
        Pmd2 = C:\0.pmx
        Pmd3 = C:\5.pmx

        [Effect]
        Default = none
        Pmd2 = fx\two.fx
        Pmd3 = fx\three.fx
        Pmd3.show = false
        Pmd3[4] = fx\four.fx

        [Effect@Map]
        Owner = Pmd3
        Acs1 = none
        Pmd3 = fx\map.fx
        """;

    private static readonly PmmDocument Old = EditProjects.Small(), New = At(Old, 7), Newest = At(Old, 9);

    private static PmmDocument At(PmmDocument document, int frame) => document with { Settings = document.Settings with { CurrentFrame = frame } };

    private static byte[] Bytes(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return stream.ToArray();
    }

    private static PmmDocument Read(string path) => PmmFiles.Read(File.ReadAllBytes(path), _ => null);

    private static EmmData Emm(string text) => EmmReader.Read(new MemoryStream(Japanese.GetBytes(text)));

    private static EmmData ReadEmm(string path) => EmmReader.Read(new MemoryStream(File.ReadAllBytes(path)));

    private static string[] Lines(string path) => [.. File.ReadAllText(path, Japanese).ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0)];

    /// <summary>A project on the disk that was opened, with its effects.</summary>
    private static (string Path, ProjectSaver Saver) Opened(TempFolder folder, FileSteps? files = null, string? effects = null, string name = "a.pmm")
    {
        var path = folder.Write(name, Bytes(Old));
        if (effects is not null)
        {
            File.WriteAllBytes(System.IO.Path.ChangeExtension(path, ".emm"), Japanese.GetBytes(effects));
        }

        var saver = new ProjectSaver(@"C:\mmd") { Files = files ?? new FileSteps() };
        saver.Opened(path);
        return (path, saver);
    }

    private static void IsSaved(SaveResult result)
    {
        Assert.Null(result.Error);
        Assert.True(result.Done);
        Assert.False(result.IsChangedOutside);
    }

    /// <summary>Its text is for the user, and says which file it is about.</summary>
    private static void IsRefused(SaveResult result, string contains)
    {
        Assert.False(result.Done);
        Assert.NotNull(result.Error);
        Assert.Contains(contains, result.Error);
        Assert.DoesNotContain("In English", result.Error);
    }

    /// <summary>One of these projects, whole.</summary>
    private static void IsOneOf(string path, params PmmDocument[] documents)
    {
        var bytes = File.ReadAllBytes(path);
        Assert.Contains(documents, d => Bytes(d).AsSpan().SequenceEqual(bytes));
    }

    // ---- What goes wrong ----

    /// <summary>Each step fails as Windows fails it: the user is told, the old file is as it was, and nothing is left behind.</summary>
    [Theory]
    [InlineData("create", 5, "権限")]
    [InlineData("create", 53, "ネットワーク")]
    [InlineData("write", 112, "空き")]
    [InlineData("write", 1117, "ディスク")]
    [InlineData("flush", 39, "空き")]
    [InlineData("open", 32, "別のプログラム")]
    [InlineData("open", 23, "ディスク")]
    [InlineData("replace", 32, "別のプログラム")]
    [InlineData("replace", 1175, "a.pmm.bak")]
    [InlineData("replace", 1176, "")]
    [InlineData("replace", 31, "31")]
    public void Save_FailsAtEachStep_OldFileIsReadable(string step, int code, string reason)
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, FaultySteps.FailAt(step, FaultySteps.Error(code)), Effects);
        File.WriteAllBytes(path + ".bak", Bytes(Newest));
        var before = FolderState.Of(folder.Path);
        var result = saver.Save(path, New, Emm(Effects), NothingFound);
        IsRefused(result, reason);
        Assert.Contains(path, result.Error);
        Assert.Contains("そのまま", result.Error);
        Assert.Equal(before, FolderState.Of(folder.Path));

        // And when it is over, the same saver saves.
        ((FaultySteps)saver.Files).Before = null;
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsOneOf(path, New);
        IsOneOf(path + ".bak", Old);
    }

    /// <summary>Windows has given the old file the name of the backup, and then cannot go on: the new file is whole and on the disk, so it takes the place.</summary>
    [Fact]
    public void Save_ReplacementStopsHalfway_IsFinished()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, FaultySteps.FailAt("replaced", FaultySteps.Error(1177)));
        IsSaved(saver.Save(path, New, null, NothingFound));
        IsOneOf(path, New);
        IsOneOf(path + ".bak", Old);
        Assert.Equal(["a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));
    }

    /// <summary>It cannot take the place either: the old one comes back; and when not even that is possible, the user is told where it is.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void Save_ReplacementStopsHalfway_OldFileIsFound(int failures)
    {
        using var folder = new TempFolder();
        var (moves, disk) = (0, new FaultySteps());
        disk.Before = (_, step) =>
        {
            if (step == "replaced" || (step == "move" && moves++ < failures))
            {
                throw FaultySteps.Error(1177);
            }
        };
        var (path, saver) = Opened(folder, disk);
        var result = saver.Save(path, New, null, NothingFound);
        IsRefused(result, path);
        var isBack = failures == 1;
        IsOneOf(isBack ? path : path + ".bak", Old);
        Assert.Equal(isBack, result.Error!.Contains("そのまま"));
        Assert.Equal(!isBack, result.Error.Contains(path + ".bak"));
        Assert.Equal([isBack ? "a.pmm" : "a.pmm.bak"], FolderState.Names(folder.Path));
    }

    /// <summary>
    /// The program or the PC stops before each step in turn, also between the two halves of a replacement and in the .emm. Then the project or its .bak is one that was whole. No step
    /// may come that this does not see.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_StoppedAtAnyMoment_LosesNothing(bool hasBackup)
    {
        var changed = Effects.Replace("four", "five");
        List<string> steps = [];
        for (var stop = 1; ; stop++)
        {
            using var folder = new TempFolder();
            var disk = FaultySteps.StopAt(stop);
            var (path, saver) = Opened(folder, disk, Effects);
            var emm = Path.ChangeExtension(path, ".emm");
            var (oldEmm, newEmm) = (Emm(Effects), Emm(changed));
            if (hasBackup)
            {
                File.WriteAllBytes(path + ".bak", Bytes(Newest));
            }

            var isStopped = false;
            try
            {
                IsSaved(saver.Save(path, New, newEmm, NothingFound));
            }
            catch (StoppedException)
            {
                isStopped = true;
            }

            steps.Add(disk.Done[Math.Min(stop, disk.Done.Count) - 1]);
            if (File.Exists(path))
            {
                IsOneOf(path, Old, New);
            }
            else
            {
                IsOneOf(path + ".bak", Old);
            }

            if (File.ReadAllBytes(path + (File.Exists(path) ? "" : ".bak")).AsSpan().SequenceEqual(Bytes(New)))
            {
                IsOneOf(path + ".bak", Old);
            }

            var there = ReadEmm(File.Exists(emm) ? emm : emm + ".bak").Tabs[0].Find("Pmd3", 4)!.File;
            Assert.Contains(there, new[] { oldEmm, newEmm }.Select(e => e.Tabs[0].Find("Pmd3", 4)!.File));
            if (!isStopped)
            {
                break;
            }

            // Whoever opens it again can save it.
            var next = new ProjectSaver();
            next.Opened(path);
            IsSaved(next.Save(path, Newest, null, NothingFound));
            IsOneOf(path, Newest);
        }

        Assert.True(steps.Count > 12, string.Join(", ", steps));
        Assert.Equal(2, steps.Count(s => s == "replaced"));
    }

    [Fact]
    public void Save_DiskFull()
    {
        var size = Bytes(New).Length;
        foreach (var room in new[] { 0, 1, size / 2, size - 1 })
        {
            using var folder = new TempFolder();
            var (path, saver) = Opened(folder, new FaultySteps { Room = room }, Effects);
            var before = FolderState.Of(folder.Path);
            IsRefused(saver.Save(path, New, Emm(Effects), NothingFound), "空き");
            Assert.Equal(before, FolderState.Of(folder.Path));

            // To another name nothing at all is left.
            ((FaultySteps)saver.Files).Room = room;
            IsRefused(saver.Save(Path.Combine(folder.Path, "b.pmm"), New, Emm(Effects), NothingFound), "空き");
            Assert.Equal(before, FolderState.Of(folder.Path));
        }
    }

    /// <summary>The project itself is on the disk then, and the user hears that the effects are not.</summary>
    [Fact]
    public void Save_OnlyTheEffectsFail_IsSaid()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, new FaultySteps { Room = Bytes(New).Length + 5 }, Effects);
        var emm = Path.ChangeExtension(path, ".emm");
        var changed = Emm(Effects.Replace("four", "five"));
        var result = saver.Save(path, New, changed, NothingFound);
        Assert.True(result.Done);
        Assert.Contains(emm, result.Error);
        Assert.Contains("空き", result.Error);
        IsOneOf(path, New);
        Assert.Equal(Effects, File.ReadAllText(emm, Japanese));
        Assert.Equal(["a.emm", "a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));

        // Once more, now that there is room.
        ((FaultySteps)saver.Files).Room = long.MaxValue;
        IsSaved(saver.Save(path, New, changed, NothingFound));
        Assert.Equal(@"fx\five.fx", ReadEmm(emm).Tabs[0].Find("Pmd3", 4)!.File);

        // The project was there already: what was before it is still kept.
        IsOneOf(path, New);
        IsOneOf(path + ".bak", Old);
        Assert.Equal(Effects, File.ReadAllText(emm + ".bak", Japanese));
    }

    /// <summary>Saving what is on the disk already gives up nothing, also not the version from before it.</summary>
    [Fact]
    public void Save_TheSameAgain_KeepsTheBackup()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var emm = Path.ChangeExtension(path, ".emm");
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsOneOf(path + ".bak", Old);

        // Another program has written the very same: nobody has to be asked.
        File.WriteAllBytes(path, Bytes(Newest));
        IsSaved(saver.Save(path, Newest, Emm(Effects), NothingFound));
        IsOneOf(path, Newest);
        IsOneOf(path + ".bak", Old);

        // The list of effects is looked after all the same.
        File.AppendAllText(emm, "; by hand\r\n");
        var before = FolderState.Of(folder.Path);
        var result = saver.Save(path, Newest, Emm(Effects.Replace("four", "five")), NothingFound);
        IsRefused(result, emm);
        Assert.True(result.IsChangedOutside);
        Assert.Equal(before, FolderState.Of(folder.Path));
        saver.Opened(path);
        IsSaved(saver.Save(path, Newest, Emm(Effects.Replace("four", "five")), NothingFound));
        Assert.Contains("five", File.ReadAllText(emm, Japanese));
        IsOneOf(path + ".bak", Old);
        Assert.Equal(["a.emm", "a.emm.bak", "a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));
    }

    /// <summary>What stands in the way, and what to do about it.</summary>
    [Fact]
    public void Save_BackupInTheWay_SaysWhatToDo()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, FaultySteps.FailAt("replace", FaultySteps.Error(1175)));
        var error = saver.Save(path, New, null, NothingFound).Error;
        Assert.Contains($"「{path}.bak」", error);
        Assert.Contains("外", error);
        Assert.Contains("閉じて", error);
        Assert.Contains("もう一度保存してください", error);
    }

    /// <summary>Only the effects cannot be read or written now: that keeps nobody from saving the project, and is said, and no other program is blamed for a change afterwards.</summary>
    [Fact]
    public void Save_ListInUse_SavesTheProject()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var emm = Path.ChangeExtension(path, ".emm");
        using (File.Open(emm, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = saver.Save(path, New, Emm(Effects.Replace("four", "five")), NothingFound);
            Assert.True(result.Done);
            Assert.Contains(emm, result.Error);
            Assert.Contains("使用中", result.Error);
            IsSaved(saver.Save(path, Newest, null, NothingFound));
        }

        Assert.Equal(["a.emm", "a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));
        IsOneOf(path, Newest);
        IsSaved(saver.Save(path, New, Emm(Effects.Replace("four", "five")), NothingFound));
        Assert.Equal(Effects, File.ReadAllText(emm + ".bak", Japanese));
    }

    /// <summary>The .bak is worth something only as long as it is the version from before. But what another program has written meanwhile is still found out.</summary>
    [Fact]
    public void SaveList_SameTwice_KeepsTheOldCopy()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var (list, five) = (Path.ChangeExtension(path, ".emm"), Emm(Effects.Replace("four", "five")));
        saver.SaveList(path, list, five);
        Assert.Equal(Effects, File.ReadAllText(list + ".bak", Japanese));

        // Just after it, after a usual save that has written the same, and as a hand has written it.
        var written = File.ReadAllBytes(list);
        saver.SaveList(path, list, five);
        IsSaved(saver.Save(path, New, five, NothingFound));
        saver.SaveList(path, list, five);
        Assert.Equal(written, File.ReadAllBytes(list));
        Assert.Equal(Effects, File.ReadAllText(list + ".bak", Japanese));
        File.AppendAllText(list, "\r\n");
        Assert.NotNull(saver.ListChangedOutside(path));
        saver.SaveList(path, list, five);
        Assert.Null(saver.ListChangedOutside(path));
        Assert.Equal(Effects, File.ReadAllText(list + ".bak", Japanese));

        // Another program after that.
        File.WriteAllText(list, Effects.Replace("four", "six"), Japanese);
        Assert.NotNull(saver.ListChangedOutside(path));
        Assert.True(saver.Save(path, Newest, five, NothingFound).IsChangedOutside);
        saver.SaveList(path, list, five);
        Assert.Contains("six", File.ReadAllText(list + ".bak", Japanese));
        Assert.Null(saver.ListChangedOutside(path));
        IsSaved(saver.Save(path, Newest, five, NothingFound));
    }

    [Fact]
    public void Save_ReadOnly()
    {
        using var folder = new TempFolder();
        foreach (var file in new[] { "a.pmm", "a.pmm.bak" })
        {
            var (path, saver) = Opened(folder);
            File.WriteAllBytes(path + ".bak", Bytes(Newest));
            var before = FolderState.Of(folder.Path);
            var info = new FileInfo(Path.Combine(folder.Path, file)) { IsReadOnly = true };
            IsRefused(saver.Save(path, New, null, NothingFound), "読み取り専用");
            Assert.True(info.IsReadOnly);
            Assert.Equal(before, FolderState.Of(folder.Path));
            info.IsReadOnly = false;
            IsSaved(saver.Save(path, New, null, NothingFound));
        }
    }

    [Theory]
    [InlineData("a.pmm", FileShare.None)]
    [InlineData("a.pmm", FileShare.Read)]
    [InlineData("a.pmm", FileShare.ReadWrite)]
    [InlineData("a.pmm.bak", FileShare.None)]
    [InlineData("a.pmm.bak", FileShare.ReadWrite)]
    public void Save_InUse(string file, FileShare share)
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        File.WriteAllBytes(path + ".bak", Bytes(Newest));
        var before = FolderState.Of(folder.Path);
        using (File.Open(Path.Combine(folder.Path, file), FileMode.Open, FileAccess.Read, share))
        {
            var result = saver.Save(path, New, null, NothingFound);
            IsRefused(result, "使用中");
            Assert.Contains(file, result.Error);
            Assert.False(result.IsChangedOutside);
        }

        Assert.Equal(before, FolderState.Of(folder.Path));
        IsSaved(saver.Save(path, New, null, NothingFound));
    }

    /// <summary>A virus scanner has it open for a moment.</summary>
    [Fact]
    public void Save_InUseForAMoment_Waits()
    {
        using var folder = new TempFolder();
        var tries = 0;
        var disk = new FaultySteps { Before = (_, step) => { if (step == "replace" && tries++ < 2) { throw FaultySteps.Error(32); } } };
        var (path, saver) = Opened(folder, disk);
        IsSaved(saver.Save(path, New, null, NothingFound));
        Assert.True(tries >= 3, $"{tries}");
    }

    [Fact]
    public void Save_KeepsOneBackup()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        IsSaved(saver.Save(path, New, null, NothingFound));
        IsOneOf(path, New);
        IsOneOf(path + ".bak", Old);
        IsSaved(saver.Save(path, Newest, null, NothingFound));
        IsOneOf(path, Newest);
        IsOneOf(path + ".bak", New);
        Assert.Equal(["a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));

        // A new file has none from before.
        IsSaved(saver.Save(Path.Combine(folder.Path, "b.pmm"), Newest, null, NothingFound));
        Assert.Equal(["a.pmm", "a.pmm.bak", "b.pmm"], FolderState.Names(folder.Path));
    }

    /// <summary>The disk gives back something else than was written, somewhere in the file.</summary>
    [Fact]
    public void Save_ReadBackDiffers_IsRefused()
    {
        var size = Bytes(New).Length;
        foreach (var at in new[] { 3, 34, size / 2, size - 1 })
        {
            using var folder = new TempFolder();
            var (path, saver) = Opened(folder, new FaultySteps { Damaged = at });
            var before = FolderState.Of(folder.Path);
            IsRefused(saver.Save(path, New, null, NothingFound), "読み直す");
            Assert.Equal(before, FolderState.Of(folder.Path));
        }
    }

    /// <summary>A name that MMD's file cannot hold: said as the writer says it, and nothing on the disk has changed.</summary>
    [Fact]
    public void Save_NameThatCannotBeWritten_ChangesNothing()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var before = FolderState.Of(folder.Path);
        var letter = New with { Models = New.Models.SetItem(0, New.Models[0] with { File = @"C:\ハート♥.pmx" }) };
        var error = Assert.Throws<WriteException>(() => Bytes(letter));
        var result = saver.Save(path, letter, Emm(Effects), NothingFound);
        Assert.Equal((false, error.Message), (result.Done, result.Error));

        // Also in the list of effects alone.
        IsRefused(saver.Save(path, New, Emm(Effects) with { Tabs = [Emm(Effects).Tabs[0] with { Default = new EmmEntry("Default", null, EmmEffect.File, "♥.fx", null) }] }, NothingFound), "♥");
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    [Fact]
    public void Save_PlaceThatIsNone_IsRefused()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        Directory.CreateDirectory(Path.Combine(folder.Path, "ordner.pmm"));
        var before = FolderState.Of(folder.Path);
        IsRefused(saver.Save(Path.Combine(folder.Path, "gone", "a.pmm"), New, null, NothingFound), "フォルダー");
        IsRefused(saver.Save(Path.Combine(folder.Path, "ordner.pmm"), New, null, NothingFound), "ordner.pmm");
        IsRefused(saver.Save("", New, null, NothingFound), "");
        IsRefused(saver.Save(Path.Combine(folder.Path, "a\0b.pmm"), New, null, NothingFound), "");
        IsRefused(saver.Save(Path.Combine(folder.Path, new string('n', 300) + ".pmm"), New, null, NothingFound), "長すぎ");
        // The effects would have the same name.
        IsRefused(saver.Save(Path.Combine(folder.Path, "a.emm"), New, null, NothingFound), "a.emm");
        Assert.Equal(before, FolderState.Of(folder.Path));

        // The folder vanishes while the project is open.
        Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));
        (path, saver) = Opened(folder, name: @"sub\a.pmm");
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        IsRefused(saver.Save(path, New, null, NothingFound), "フォルダー");
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    /// <summary>Longer than the 260 characters of old programs.</summary>
    [Fact]
    public void Save_LongPath()
    {
        using var folder = new TempFolder();
        var deep = Path.Combine([folder.Path, .. Enumerable.Repeat(new string('深', 60), 5)]);
        Directory.CreateDirectory(deep);
        var (path, saver) = Opened(folder, effects: Effects, name: Path.Combine(deep, "a.pmm"));
        Assert.True(path.Length > 300);
        IsSaved(saver.Save(path, New, Emm(Effects.Replace("four", "five")), NothingFound));
        IsSaved(saver.Save(path, Newest, Emm(Effects), NothingFound));
        IsOneOf(path, Newest);
        IsOneOf(path + ".bak", New);
        Assert.Equal(["a.emm", "a.emm.bak", "a.pmm", "a.pmm.bak"], FolderState.Names(deep));

        // The name itself as long as it can be: the first time there is no backup, whose name would be too long.
        var longest = Path.Combine(folder.Path, new string('n', 251) + ".pmm");
        IsSaved(saver.Save(longest, New, null, NothingFound));
        IsRefused(saver.Save(longest, Newest, null, NothingFound), "長すぎ");
        IsOneOf(longest, New);
    }

    /// <summary>Over the network part of Windows, though it leads back to this PC.</summary>
    [Fact]
    public void Save_OnAShare()
    {
        using var folder = new TempFolder();
        var share = $@"\\localhost\{folder.Path[0]}${folder.Path[2..]}";
        Assert.SkipUnless(Directory.Exists(share), "このPCでは、自分のドライブをネットワークとして開けません。");
        var (path, saver) = Opened(folder, effects: Effects);
        path = Path.Combine(share, "a.pmm");
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsSaved(saver.Save(path, Newest, Emm(Effects), NothingFound));
        IsOneOf(path + ".bak", New);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            IsRefused(saver.Save(path, New, null, NothingFound), "使用中");
        }

        new FileInfo(path) { IsReadOnly = true }.Refresh();
        IsRefused(saver.Save(path, New, null, NothingFound), "読み取り専用");
        new FileInfo(path) { IsReadOnly = false }.Refresh();
        IsOneOf(path, Newest);
        Assert.DoesNotContain(FolderState.Names(folder.Path), n => n.EndsWith(".tmp", StringComparison.Ordinal));
    }

    /// <summary>Two windows, or two programs, save the same file again and again: at every moment somebody reads a whole one, or one can be read again at once.</summary>
    [Fact]
    public async Task Save_TwoAtOnce()
    {
        using var folder = new TempFolder();
        var (path, _) = Opened(folder);
        var end = false;
        var (saved, seen) = (0, 0);
        var writers = new[] { New, Newest }.Select(document => Task.Run(() =>
        {
            for (var i = 0; i < 40; i++)
            {
                // Without Opened, as nobody asks then.
                var result = new ProjectSaver().Save(path, document, Emm(Effects), NothingFound);
                Assert.True(result.Done || result.Error is not null);
                Interlocked.Add(ref saved, result.Done ? 1 : 0);
            }
        }, TestContext.Current.CancellationToken)).ToArray();
        var reader = Task.Run(() =>
        {
            while (!Volatile.Read(ref end))
            {
                foreach (var file in new[] { path, path + ".bak" })
                {
                    try
                    {
                        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var bytes = new byte[stream.Length];
                        stream.ReadExactly(bytes);
                        Assert.Contains(new[] { Old, New, Newest }, d => Bytes(d).AsSpan().SequenceEqual(bytes));
                        seen++;
                    }
                    catch (Exception error) when (error is FileNotFoundException or UnauthorizedAccessException or IOException)
                    {
                        // Between the two halves of a replacement.
                    }
                }
            }
        }, TestContext.Current.CancellationToken);
        await Task.WhenAll(writers);
        Volatile.Write(ref end, true);
        await reader;
        Assert.True(saved > 10 && seen > 10, $"{saved}, {seen}");
        IsOneOf(path, New, Newest);
        IsOneOf(path + ".bak", Old, New, Newest);
        Assert.DoesNotContain(FolderState.Names(folder.Path), n => n.EndsWith(".tmp", StringComparison.Ordinal));

        // The window and something else in it with one saver.
        var one = new ProjectSaver();
        one.Opened(path);
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => one.Save(path, i % 2 == 0 ? New : Newest, null, NothingFound)))), IsSaved);
    }

    // ---- Somebody else ----

    [Fact]
    public void Save_ChangedOutside_SaysSo()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var emm = Path.ChangeExtension(path, ".emm");

        // Written again with the same content is no change, whatever its time says.
        File.WriteAllBytes(path, Bytes(Old));
        File.SetLastWriteTimeUtc(path, new DateTime(1999, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));

        // Neither is what was saved here. Another content is one, though size and time are the same.
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, Bytes(Newest));
        File.SetLastWriteTimeUtc(path, time);
        IsAsked(path);

        // The user says yes: what is there now is what is given up. It is still in the .bak.
        saver.Opened(path);
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsOneOf(path + ".bak", Newest);

        // The list of effects, which some write by hand, before the project is touched.
        File.AppendAllText(emm, "\r\n; by hand\r\n");
        IsAsked(emm);
        saver.Opened(path);
        IsSaved(saver.Save(path, New, Emm(Effects.Replace("four", "five")), NothingFound));
        Assert.Contains("; by hand", File.ReadAllText(emm + ".bak", Japanese));

        // What is gone cannot be lost.
        File.Delete(path);
        File.Delete(emm);
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        Assert.True(File.Exists(emm));

        void IsAsked(string file)
        {
            var before = FolderState.Of(folder.Path);
            var result = saver.Save(path, New, Emm(Effects.Replace("four", "six")), NothingFound);
            IsRefused(result, file);
            Assert.True(result.IsChangedOutside);
            Assert.Equal(before, FolderState.Of(folder.Path));
        }
    }

    /// <summary>What becomes final only by writing over the file it was read from.</summary>
    [Fact]
    public void LostByOverwriting_IsToldBefore()
    {
        using var folder = new TempFolder();
        var project = new Motions.Project();
        var model = PmmFiles.DollAt(@"C:\doll.pmx");
        project.Models.Add(model);
        model.Bone("子", new BoneKey(111111, new Vector3(float.NaN, 0, 2), Quaternion.Identity), new BoneKey(222222, default, Quaternion.Identity));
        var broken = Tool.Write(project);
        PmmFiles.Put(broken, PmmFiles.KeyAt(broken, 111111) + 8, 999);
        var path = folder.Write("broken.pmm", broken);
        var saver = new ProjectSaver();
        saver.Opened(path);

        // The missing model is a warning, but it is not lost.
        var document = Read(path);
        Assert.Equal(3, document.Warnings.Length);
        var lost = saver.LostByOverwriting(path, document);
        Assert.Equal(2, lost.Length);
        Assert.Contains(lost, l => l.Contains("111111"));
        Assert.Contains(lost, l => l.Contains("1 個"));

        // An edit does not change that, and nothing is lost elsewhere.
        document = document with { Settings = document.Settings with { CurrentFrame = 3 } };
        Assert.Equal(lost, saver.LostByOverwriting(path.ToUpperInvariant(), document));
        Assert.Empty(saver.LostByOverwriting(Path.Combine(folder.Path, "b.pmm"), document));
        IsSaved(saver.Save(Path.Combine(folder.Path, "b.pmm"), document, null, NothingFound));
        Assert.Equal(lost, saver.LostByOverwriting(path, document));

        // Asked once: afterwards it is gone. The .bak still has it.
        IsSaved(saver.Save(path, document, null, NothingFound));
        Assert.Empty(saver.LostByOverwriting(path, document));
        Assert.Equal(broken, File.ReadAllBytes(path + ".bak"));

        // What was brought back from an auto-save knows nothing of the file; the file does.
        File.Copy(path + ".bak", path, overwrite: true);
        saver = new ProjectSaver();
        saver.Opened(path);
        Assert.Equal(lost, saver.LostByOverwriting(path, document with { Losses = [] }));

        // And a sound one.
        (path, saver) = Opened(folder);
        Assert.Empty(saver.LostByOverwriting(path, New));
        File.Delete(path);
        Assert.Empty(saver.LostByOverwriting(path, New));
    }

    [Fact]
    public void LostByOverwriting_OldFormat_IsToldOnce()
    {
        using var folder = new TempFolder();
        var original = File.ReadAllBytes(PmmFiles.UserFile("サンプル（きしめん).pmm"));
        var path = folder.Write("old.pmm", original);
        var saver = new ProjectSaver();
        saver.Opened(path);
        var document = PmmFiles.Read(original);
        Assert.Contains("古い", Assert.Single(saver.LostByOverwriting(path, document)));
        Assert.Contains("古い", Assert.Single(saver.LostByOverwriting(path, document with { Version = 2 })));
        IsSaved(saver.Save(path, document, null, NothingFound));
        Assert.Empty(saver.LostByOverwriting(path, document));
        Assert.Equal(original, File.ReadAllBytes(path + ".bak"));
        Assert.Empty(PmmCompare.Differences(document, PmmFiles.Read(File.ReadAllBytes(path))));
    }

    // ---- Places ----

    [Fact]
    public void Save_FoundPlaces_AreWritten()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var document = New with
        {
            Settings = New.Settings with { SoundFile = @"E:\old\曲.wav", Picture = new PmmBackground(@"E:\old\絵.bmp", 1, 2, 3, true), Film = new PmmBackground(@"E:\old\動画.avi", 1, 2, 3, false) },
        };
        var found = new FoundFiles(new Dictionary<string, string>
        {
            [@"C:\0.pmx"] = @"C:\mmd\UserFile\Model\0.pmx", [@"C:\a\hat.x"] = @"D:\new\hat.x", [@"E:\old\曲.wav"] = @"D:\曲.wav", [@"E:\old\絵.bmp"] = @"D:\絵.bmp", [@"E:\old\動画.avi"] = @"D:\動画.avi",
            [@"fx\two.fx"] = @"C:\mmd\fx\two.fx", [@"fx\three.fx"] = @"D:\beside\three.fx",
        });
        IsSaved(saver.Save(path, document, Emm(Effects), found));
        var saved = Read(path);
        Assert.Equal([@"C:\mmd\UserFile\Model\0.pmx", @"C:\5.pmx"], saved.Models.Select(m => m.File.Text));
        Assert.Equal(@"D:\new\hat.x", saved.Accessories[0].File.Text);
        Assert.Equal((@"D:\曲.wav", @"D:\絵.bmp", @"D:\動画.avi"), (saved.Settings.SoundFile.Text, saved.Settings.Picture.File.Text, saved.Settings.Film.File.Text));

        // The effects name the same files, below MMD's folder as MME does it, and still belong to them.
        var emm = ReadEmm(Path.ChangeExtension(path, ".emm"));
        Assert.Equal([@"D:\new\hat.x", @"UserFile\Model\0.pmx", @"C:\5.pmx"], emm.Objects.Select(o => o.File));
        Assert.Equal((@"fx\two.fx", @"D:\beside\three.fx"), (emm.Tabs[0].Find("Pmd2")!.File, emm.Tabs[0].Find("Pmd3")!.File));
        List<string> warnings = [];
        Assert.Equal(3, EmmObjects.Match(emm, saved, warnings).Count);
        Assert.Empty(warnings);

        // The project that is open is as it was.
        Assert.Equal(@"C:\0.pmx", document.Models[0].File.Text);
    }

    [Fact]
    public void Save_MissingFile_KeepsItsPlace()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        IsSaved(saver.Save(path, New, Emm(Effects), new FoundFiles(new Dictionary<string, string> { [@"C:\5.pmx"] = @"D:\5.pmx" })));
        var saved = Read(path);
        Assert.Equal([@"C:\0.pmx", @"D:\5.pmx"], saved.Models.Select(m => m.File.Text));
        Assert.Equal(@"C:\a\hat.x", saved.Accessories[0].File.Text);
        Assert.Equal(New.Models[0].Bones.Select(b => b.Length), saved.Models[0].Bones.Select(b => b.Length));
    }

    /// <summary>The program found the file in a folder that MMD's files cannot name. That is no fault of the project: it is saved with the place that it has, byte by byte, and the user is told.</summary>
    [Theory]
    [InlineData(@"D:\模型\한국\")]
    [InlineData(null)]
    public void Save_FoundWhereNothingCanBeWritten_KeepsThePlaceOfTheProject(string? folderOfAll)
    {
        folderOfAll ??= @"D:\" + new string('長', 130) + @"\";
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);

        // The name of this one is damaged, and stays so.
        var odd = Cp932Text.Of([.. @"E:\old\"u8, 0x87, 0x90, .. ".bmp"u8]);
        Assert.True(odd.HasOddBytes);
        var document = New with { Settings = New.Settings with { SoundFile = @"E:\old\曲.wav", Picture = new PmmBackground(odd, 1, 2, 3, true), Film = new PmmBackground(@"E:\old\動画.avi", 1, 2, 3, false) } };
        var found = new FoundFiles(new Dictionary<string, string>
        {
            [@"C:\0.pmx"] = folderOfAll + "0.pmx", [@"C:\5.pmx"] = @"D:\5.pmx", [@"C:\a\hat.x"] = folderOfAll + "hat.x", [@"E:\old\曲.wav"] = folderOfAll + "曲.wav", [odd] = folderOfAll + "絵.bmp",
            [@"E:\old\動画.avi"] = folderOfAll + "動画.avi", [@"fx\two.fx"] = folderOfAll + "two.fx", [@"fx\three.fx"] = @"D:\three.fx",
        });
        var session = new EditSession(document, Emm(Effects));
        session.Do("e", d => At(d, 8));
        var result = saver.Save(path, session.Document, session.Effects, found);
        IsSaved(result);
        var note = Assert.Single(result.Notes, n => n.Contains(folderOfAll + "0.pmx"));
        Assert.Contains("5 個", note);
        Assert.Contains("元からあった場所", note);
        Assert.DoesNotContain(result.Notes, n => n.Contains(@"D:\5.pmx"));

        var saved = Read(path);
        Assert.Equal([@"C:\0.pmx", @"D:\5.pmx"], saved.Models.Select(m => m.File.Text));
        Assert.Equal(document.Accessories[0].File, saved.Accessories[0].File);
        Assert.Equal((document.Settings.SoundFile, odd, document.Settings.Film.File), (saved.Settings.SoundFile, saved.Settings.Picture.File, saved.Settings.Film.File));

        // The list of effects still belongs to the same objects. It has no limit for the length of a place, only for its letters.
        var emm = ReadEmm(Path.ChangeExtension(path, ".emm"));
        List<string> warnings = [];
        Assert.Equal(3, EmmObjects.Match(emm, saved, warnings).Count);
        Assert.Empty(warnings);
        var isLetter = folderOfAll.Contains('한');
        Assert.Equal((isLetter ? @"fx\two.fx" : folderOfAll + "two.fx", @"D:\three.fx"), (emm.Tabs[0].Find("Pmd2")!.File, emm.Tabs[0].Find("Pmd3")!.File));
        Assert.Equal(isLetter, result.Notes.Any(n => n.Contains(folderOfAll + "two.fx")));

        // What is open is as it was: undo leads back, and what was opened anew can be saved again.
        session.MarkSaved();
        Assert.True(session.Undo());
        Assert.Same(document, session.Document);
        IsSaved(saver.Save(path, session.Document, session.Effects, found));
        var next = new ProjectSaver(@"C:\mmd");
        next.Opened(path);
        IsSaved(next.Save(path, At(Read(path), 9), ReadEmm(Path.ChangeExtension(path, ".emm")), found));
        Assert.Equal(@"C:\0.pmx", Read(path).Models[0].File.Text);
    }

    // ---- Effects ----

    [Fact]
    public void SaveAs_TakesTheEffects()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var before = FolderState.Of(folder.Path);
        var other = folder.Write(@"other\x", []);
        other = Path.Combine(Path.GetDirectoryName(other)!, "b.pmm");
        IsSaved(saver.Save(other, New, Emm(Effects), NothingFound));
        Assert.Equal(Effects.ReplaceLineEndings("\r\n").Split("\r\n").Where(l => l.Length > 0), Lines(Path.ChangeExtension(other, ".emm")));
        Assert.Equal(before, FolderState.Of(folder.Path).Where(f => !f.StartsWith("other", StringComparison.Ordinal)));
        Assert.Equal(["b.emm", "b.pmm", "x"], FolderState.Names(Path.GetDirectoryName(other)!));
    }

    /// <summary>MMD writes a .emm for each project; one that says nothing is only written where there is one.</summary>
    [Fact]
    public void Save_WithoutEffects_MakesNoList()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        IsSaved(saver.Save(path, New, null, NothingFound));
        IsSaved(saver.Save(path, New, Emm("[Info]\nVersion = 3\n[Object]\nAcs1 = C:\\a\\hat.x"), NothingFound));
        Assert.Equal(["a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));

        // The same as is there is not written again, so its .bak stays the one from before.
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        IsSaved(saver.Save(path, New, Emm(Effects), NothingFound));
        Assert.Equal(["a.emm", "a.pmm", "a.pmm.bak"], FolderState.Names(folder.Path));
    }

    /// <summary>One that could not be read when the project was opened stays; one of another project, over which this one is saved, must not count for this one.</summary>
    [Fact]
    public void Save_ListThatIsNotOfThisProject()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var emm = Path.ChangeExtension(path, ".emm");
        var result = saver.Save(path, New, null, NothingFound);
        IsSaved(result);
        Assert.Contains(emm, Assert.Single(result.Notes));
        Assert.Equal(Effects, File.ReadAllText(emm, Japanese));

        var other = folder.Write("b.pmm", Bytes(Old));
        File.WriteAllText(Path.ChangeExtension(other, ".emm"), Effects, Japanese);
        result = saver.Save(other, New, null, NothingFound);
        IsSaved(result);
        Assert.Contains("b.emm.bak", Assert.Single(result.Notes));
        Assert.Equal(Effects, File.ReadAllText(Path.ChangeExtension(other, ".emm.bak"), Japanese));
        var now = ReadEmm(Path.ChangeExtension(other, ".emm"));
        Assert.True(now.Tabs is [{ Default: null, Entries: [] }]);
    }

    /// <summary>The effects of the project that is saved over are in use: they are still not those of this one when it is saved once more, as the user is told to.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Save_ListOfAnotherInUse_IsDoneNextTime(int failures)
    {
        using var folder = new TempFolder();
        var (_, saver) = Opened(folder);
        var other = folder.Write("b.pmm", Bytes(Old));
        var emm = Path.ChangeExtension(other, ".emm");
        File.WriteAllText(emm, Effects, Japanese);
        using (File.Open(emm, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            for (var i = 0; i < failures; i++)
            {
                var failed = saver.Save(other, New, null, NothingFound);
                Assert.True(failed.Done);
                Assert.Contains(emm, failed.Error);

                // There is no such file.
                Assert.DoesNotContain(failed.Notes, n => n.Contains(".emm.bak"));
                Assert.False(File.Exists(emm + ".bak"));
            }
        }

        // Another program changes the project meanwhile, and the user wants to save over that.
        if (failures > 1)
        {
            File.WriteAllBytes(other, Bytes(Newest));
            Assert.True(saver.Save(other, New, null, NothingFound).IsChangedOutside);
            saver.Opened(other);
        }

        var result = saver.Save(other, New, null, NothingFound);
        IsSaved(result);
        Assert.Contains("b.emm.bak", Assert.Single(result.Notes));
        Assert.Equal(Effects, File.ReadAllText(emm + ".bak", Japanese));
        Assert.True(ReadEmm(emm).Tabs is [{ Default: null, Entries: [] }]);

        // From now on it is its own.
        var before = FolderState.Of(folder.Path);
        result = saver.Save(other, New, null, NothingFound);
        IsSaved(result);
        Assert.DoesNotContain(result.Notes, n => n.Contains(".emm.bak"));
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    /// <summary>As Notepad writes them today. In Shift_JIS some of these bytes are no characters, others the second way to write one.</summary>
    private static byte[] Mixed(string shiftJis, params string[] utf8)
    {
        var parts = shiftJis.ReplaceLineEndings("\r\n").Split('§');
        return [.. parts.SelectMany((p, i) => Japanese.GetBytes(p).Concat(i < utf8.Length ? Encoding.UTF8.GetBytes(utf8[i]) : []))];
    }

    private static bool Has(byte[] file, byte[] line) => file.AsSpan().IndexOf([.. "\r\n"u8, .. line, .. "\r\n"u8]) >= 0;

    [Fact]
    public void Save_BytesOutsideShiftJis_Stay()
    {
        const string comment = "; 顔のエフェクト、あとで直す", mine = "色、=顔のエフェクト、", place = "顔のエフェクト、.fx";
        var list = Mixed(Effects.Replace("[Effect]", "[Effect]\n  §  ").Replace(@"fx\three.fx", "§") + "\n\n[Mine]\n§\n", comment, place, mine);
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        var emm = Path.ChangeExtension(path, ".emm");
        File.WriteAllBytes(emm, list);
        saver.Opened(path);

        // Nothing is changed, so nothing is written.
        var effects = ReadEmm(emm);
        var result = saver.Save(path, New, effects, NothingFound);
        IsSaved(result);
        Assert.Empty(result.Notes);
        Assert.Equal(list, File.ReadAllBytes(emm));
        Assert.False(File.Exists(emm + ".bak"));

        // Another effect is chosen, and then a model goes: all other lines keep each byte.
        var tab = effects.Tabs[0];
        effects = effects with { Tabs = effects.Tabs.SetItem(0, tab with { Entries = [.. tab.Entries.Select(e => e.File == @"fx\two.fx" ? e with { File = "new.fx" } : e)] }) };
        foreach (var (document, id) in new[] { (New, "Pmd3"), (Without(New, 0), "Pmd2") })
        {
            result = saver.Save(path, document, effects, NothingFound);
            IsSaved(result);
            var file = File.ReadAllBytes(emm);
            Assert.True(Has(file, Mixed("  §  ", comment)));
            Assert.True(Has(file, Mixed("§", mine)));
            Assert.True(Has(file, Mixed($"{id} = §", place)));
            Assert.Equal(id == "Pmd3", Has(file, Encoding.ASCII.GetBytes("Pmd2 = new.fx")));
        }

        // Also elsewhere.
        var other = Path.Combine(folder.Path, "b.pmm");
        IsSaved(saver.Save(other, New, ReadEmm(emm + ".bak"), NothingFound));
        Assert.True(Has(File.ReadAllBytes(Path.ChangeExtension(other, ".emm")), Mixed("  §  ", comment)));
    }

    /// <summary>A hand writes a list in its own way. As long as it says what the project says it stays, and later the lines that need no change.</summary>
    [Fact]
    public void Save_ListWrittenByHand_KeepsItsLines()
    {
        var text = "[info]\nVersion=3\n\n\n[object]\nAcs1=C:\\a\\hat.x\nPmd02 =  C:\\0.pmx\nPmd3 = C:\\5.pmx\n; note\n[EFFECT]\n\tpmd2=fx\\two.fx\nPmd3.SHOW = False\nPmd3 = fx\\three.fx";
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: text);
        var emm = Path.ChangeExtension(path, ".emm");
        IsSaved(saver.Save(path, New, Emm(text), NothingFound));
        Assert.Equal(text, File.ReadAllText(emm, Japanese));
        Assert.False(File.Exists(emm + ".bak"));

        var effects = Emm(text);
        effects = effects with { Tabs = [effects.Tabs[0] with { Entries = [.. effects.Tabs[0].Entries.Select(e => e.Id == "Pmd3" ? e with { File = "new.fx" } : e)] }] };
        IsSaved(saver.Save(path, New, effects, NothingFound));
        Assert.Equal([.. text.Split('\n').Select(l => l == @"Pmd3 = fx\three.fx" ? "Pmd3 = new.fx" : l).Where(l => l.Length > 0).Order(StringComparer.Ordinal)],
            Lines(emm).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A line whose number would have to change, and of which nobody can say what it means: it is switched off and keeps its bytes, and all others follow their objects. So the user can
    /// put it right and open the project again without losing anything.
    /// </summary>
    [Theory]
    [InlineData("§Pmd3[顔の] = a.fx", "Pmd3[")]
    [InlineData("[Effect@顔の]\r\n§Pmd3 = a.fx", "Pmd3 = a.fx")]
    public void Save_DamagedLineAboutAnObject_IsSwitchedOff(string bad, string named)
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        var emm = Path.ChangeExtension(path, ".emm");
        byte[] List(string mark) => [.. Japanese.GetBytes(Effects.ReplaceLineEndings("\r\n") + "\r\n"), .. Encoding.UTF8.GetBytes(bad.Replace("§", mark)), .. "\r\n"u8];
        var line = Encoding.UTF8.GetBytes("; " + bad[(bad.IndexOf('§') + 1)..]);
        var list = List("");
        File.WriteAllBytes(emm, list);
        saver.Opened(path);

        // As long as no number changes nobody needs to know what it means.
        var effects = ReadEmm(emm);
        var result = saver.Save(path, New, effects, NothingFound);
        IsSaved(result);
        Assert.Empty(result.Notes);
        Assert.Equal(list, File.ReadAllBytes(emm));

        // A model comes in front, and another one was found elsewhere.
        var document = Project(New.Accessories, [New.Models[0] with { File = @"C:\c.pmx" }, .. New.Models]);
        var found = new FoundFiles(new Dictionary<string, string> { [@"C:\5.pmx"] = @"D:\new\5.pmx" });
        IsNoted(saver.Save(path, document, effects, found));
        Assert.True(Has(File.ReadAllBytes(emm), line));
        HasItsEffects(emm);

        // The same again is no change; neither is it one for who opens it now.
        var before = FolderState.Of(folder.Path);
        IsNoted(saver.Save(path, document, effects, found));
        Assert.Equal(before, FolderState.Of(folder.Path));
        var next = new ProjectSaver();
        next.Opened(path);
        result = next.Save(path, Read(path), ReadEmm(emm), NothingFound);
        IsSaved(result);
        Assert.Empty(result.Notes);
        Assert.Equal(before, FolderState.Of(folder.Path));

        // Under a new name, and over another project, whose effects say nothing about this one.
        foreach (var name in new[] { "b.pmm", "other.pmm" })
        {
            var other = Path.Combine(folder.Path, name);
            var its = Path.ChangeExtension(other, ".emm");
            if (name == "other.pmm")
            {
                folder.Write(name, Bytes(Old));
                File.WriteAllText(its, Effects.Replace("three", "OTHER"), Japanese);
            }

            IsNoted(saver.Save(other, document, effects, found));
            Assert.True(Has(File.ReadAllBytes(its), line));
            HasItsEffects(its);
        }

        // He takes the line out, opens the project again, and saves it once more.
        var bytes = File.ReadAllBytes(emm);
        var at = bytes.AsSpan().IndexOf(line);
        File.WriteAllBytes(emm, [.. bytes[..at], .. bytes[(at + line.Length)..]]);
        next = new ProjectSaver();
        next.Opened(path);
        result = next.Save(path, At(Read(path), 9), ReadEmm(emm), NothingFound);
        IsSaved(result);
        Assert.Empty(result.Notes);
        HasItsEffects(emm);

        void IsNoted(SaveResult result)
        {
            IsSaved(result);
            var note = Assert.Single(result.Notes);
            Assert.Contains(named, note);
            Assert.Contains("「;」", note);
            Assert.Contains("メモ帳", note);
        }

        void HasItsEffects(string file)
        {
            var (now, project) = (ReadEmm(file), Read(Path.ChangeExtension(file, ".pmm")));
            Assert.DoesNotContain("OTHER", File.ReadAllText(file, Japanese));
            List<string> warnings = [];
            var objects = EmmObjects.Match(now, project, warnings);
            Assert.Empty(warnings);
            Assert.Equal(@"D:\new\5.pmx", project.Models[2].File.Text);
            Assert.Equal([null, @"fx\two.fx", @"fx\three.fx"], Enumerable.Range(0, 3).Select(i => now.Tabs[0].Find(objects.Single(o => o.Value == new ProjectObject(false, i)).Key)?.File));
        }
    }

    [Fact]
    public void Save_AfterModelRemoved_RenumbersEffects()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: Effects);
        var document = Without(New, 0);

        // Whether the edit has taken its effects out of the list or not.
        foreach (var effects in new[] { Emm(Effects), WithoutObject(Emm(Effects), "Pmd2") })
        {
            var result = saver.Save(path, document, effects, NothingFound);
            IsSaved(result);
            Assert.Equal(effects.Objects.Length == 3, result.Notes.Any(n => n.Contains("Pmd2") && n.Contains("0.pmx")));
            Assert.Equal(
            [
                "[Info]", "Version = 3", "[Object]", @"Acs1 = C:\a\hat.x", @"Pmd2 = C:\5.pmx", "[Effect]", "Default = none", @"Pmd2 = fx\three.fx", "Pmd2.show = false", @"Pmd2[4] = fx\four.fx",
                "[Effect@Map]", "Owner = Pmd2", "Acs1 = none", @"Pmd2 = fx\map.fx",
            ], Lines(Path.ChangeExtension(path, ".emm")));
        }

        // The accessory goes: all numbers fall. With the model that has a target the target goes.
        IsSaved(saver.Save(path, New with { Accessories = [] }, Emm(Effects), NothingFound));
        var emm = ReadEmm(Path.ChangeExtension(path, ".emm"));
        Assert.Equal(["Pmd1", "Pmd2"], emm.Objects.Select(o => o.Id));
        Assert.Equal((@"fx\two.fx", @"fx\three.fx", "Pmd2"), (emm.Tabs[0].Find("Pmd1")!.File, emm.Tabs[0].Find("Pmd2")!.File, emm.Tabs[1].Owner));
        IsSaved(saver.Save(path, Without(New, 1), Emm(Effects), NothingFound));
        Assert.Equal(["main"], ReadEmm(Path.ChangeExtension(path, ".emm")).Tabs.Select(t => t.Name));

        // The main screen never goes, whoever a hand has made its owner.
        IsSaved(saver.Save(path, document, Emm(Effects.Replace("Default = none", "Owner = Pmd2")), NothingFound));
        emm = ReadEmm(Path.ChangeExtension(path, ".emm"));
        Assert.Equal(("", @"fx\three.fx"), (emm.Tabs[0].Owner, emm.Tabs[0].Find("Pmd2")!.File));
    }

    /// <summary>Another order, more objects, and the same file several times: each keeps its own effect.</summary>
    [Fact]
    public void Save_AfterOrderChanged_RenumbersEffects()
    {
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder);
        var (hat, a, b) = (New.Accessories[0], New.Models[0], New.Models[1]);

        // Swapped.
        Assert.Equal([null, @"fx\three.fx", @"fx\two.fx"], EffectsOf(Project([hat], [b, a]), Emm(Effects)));

        // Two accessories more in front of the models, one of them twice, and a model at the end.
        var more = Project([hat, hat, hat with { File = @"C:\b.x" }], [a, b, a with { File = @"C:\c.pmx" }]);
        Assert.Equal([null, null, null, @"fx\two.fx", @"fx\three.fx", null], EffectsOf(more, Emm(Effects)));

        // Three times the same model, the first of them removed together with its effects.
        var three = Emm("""
            [Object]
            Pmd1 = 0.pmx
            Pmd2 = 0.pmx
            Pmd3 = 0.pmx
            [Effect]
            Pmd1 = 1.fx
            Pmd2 = 2.fx
            Pmd3 = 3.fx
            """);
        Assert.Equal(["1.fx", "2.fx", "3.fx"], EffectsOf(Project([], [a, a, a]), three));
        Assert.Equal(["2.fx", "3.fx"], EffectsOf(Project([], [a, a]), WithoutObject(three, "Pmd1")));
        Assert.Equal([null, null, "1.fx", "2.fx", "3.fx"], EffectsOf(Project([hat, hat], [a, a, a]), three));
        Assert.Equal(["1.fx", "2.fx", "3.fx", null], EffectsOf(Project([], [a, a, a, a]), three));

        string?[] EffectsOf(PmmDocument document, EmmData effects)
        {
            IsSaved(saver.Save(path, document, effects, NothingFound));
            var emm = ReadEmm(Path.ChangeExtension(path, ".emm"));
            Assert.Equal(document.Accessories.Length + document.Models.Length, emm.Objects.Length);
            List<string> warnings = [];
            var found = EmmObjects.Match(emm, document, warnings);
            Assert.Empty(warnings);
            return [.. emm.Objects.Select((o, i) =>
            {
                Assert.Equal((i + 1, i < document.Accessories.Length), (o.Number, o.IsAccessory));
                Assert.Equal(new ProjectObject(o.IsAccessory, o.IsAccessory ? i : i - document.Accessories.Length), found[o.Id]);
                return emm.Tabs[0].Find(o.Id)?.File;
            })];
        }
    }

    [Fact]
    public void Save_UnknownEmmLines_Stay()
    {
        const string text = """
            ; made by hand
            [Info]
            Version = 3
            Author = me

            [Object]
            Acs1 = C:\a\hat.x
            Pmd2 = C:\0.pmx
            Pmd3 = C:\5.pmx
            Pmd3 = C:\again.pmx

            [Effect]
            Pmd3 = three.fx
            Pmd4 = later.fx
            Pmd2[x] = odd.fx
            no equals sign

            [Mine]
            Pmd3 = mine
            """;
        string[] unknown = ["; made by hand", "Author = me", "Pmd2[x] = odd.fx", "no equals sign", "[Mine]", "Pmd3 = mine"];
        using var folder = new TempFolder();
        var (path, saver) = Opened(folder, effects: text);
        var emm = Path.ChangeExtension(path, ".emm");

        // Nothing moves: no word about numbers.
        var result = saver.Save(path, New, Emm(text), NothingFound);
        IsSaved(result);
        Assert.Empty(result.Notes);
        Assert.Subset(Lines(emm).ToHashSet(), new HashSet<string>([.. unknown, @"Pmd3 = C:\again.pmx", "Pmd4 = later.fx"]));

        // With other numbers they may mean another object; a second line for a number counts for nothing, as before.
        result = saver.Save(path, Without(New, 0), Emm(text), NothingFound);
        IsSaved(result);
        Assert.Contains(result.Notes, n => n.Contains("番号") && n.Contains("Pmd2[x] = odd.fx"));
        Assert.Subset(Lines(emm).ToHashSet(), new HashSet<string>([.. unknown, "Pmd4 = later.fx"]));
        Assert.Contains(Lines(emm), l => l.Contains(@"Pmd3 = C:\again.pmx"));
        var saved = ReadEmm(emm);
        Assert.Equal(["Acs1", "Pmd2"], saved.Objects.Select(o => o.Id));
        Assert.Equal("three.fx", saved.Tabs[0].Find("Pmd2")!.File);

        // A fourth object comes. The line about a fourth one must not begin to count for it, but it stays to be read.
        result = saver.Save(path, Project(New.Accessories, [.. New.Models, New.Models[0] with { File = @"C:\c.pmx" }]), Emm(text), NothingFound);
        IsSaved(result);
        Assert.Null(ReadEmm(emm).Tabs[0].Find("Pmd4"));
        Assert.Contains("; Pmd4 = later.fx", Lines(emm));
        Assert.Contains(result.Notes, n => n.Contains("Pmd4 = later.fx"));
    }

    /// <summary>Whatever a list consists of, it is written so that it reads back as what was meant.</summary>
    [Fact]
    public void Save_AnyList_CanBeWritten()
    {
        string[] lines =
        [
            "[Info]", "[Object]", "[Object]", "[Effect]", "[Effect]", "[effect]", "[Effect@Main]", "[Effect@Map]", "[Effect@map]", "[Other]", "Version = 3", "Version = x",
            @"Pmd1 = C:\0.pmx", @"Pmd2 = 0.pmx", @"Pmd02 = C:\5.pmx", "pmd3 = 5.pmx", "Acs1 = hat.x", "Acs4 = e", "Pmd1[2] = f", "Pmd2[2].show = true", "Pmd3.show = false", "Pmd2 = none", "Pmd2 =",
            "Default = none", "Default = g", "Default.show = false", "Default[1] = h", "Owner = Pmd1", "Owner = pmd03", "Owner = nobody", "Pmd4 = i", "Acs2.show = false", "; note", "plain", "[broken",
        ];
        var random = new Random(5);
        PmmDocument[] documents = [New, Without(New, 0), Project([], New.Models), Project([.. New.Accessories, .. New.Accessories], [.. New.Models, .. New.Models])];
        for (var i = 0; i < 1500; i++)
        {
            var emm = Emm(string.Join('\n', Enumerable.Range(0, 24).Select(_ => lines[random.Next(lines.Length)])));
            foreach (var document in documents)
            {
                var (written, stream) = (EffectNumbers.For(emm, document, NothingFound, null, []), new MemoryStream());
                EmmWriter.Write(stream, written);
                stream.Position = 0;
                Assert.True(EffectNumbers.AreSame(written, EmmReader.Read(stream)), Encoding.ASCII.GetString(stream.ToArray()));
                Assert.Equal(document.Accessories.Length + document.Models.Length, written.Objects.Length);

                // No line that nobody knew is gone. An owner that was no object can have become one of them.
                var kept = written.Unknown.Select(u => u.Line.StartsWith("; ", StringComparison.Ordinal) ? u.Line[2..] : u.Line).ToHashSet();
                Assert.All(emm.Unknown.Select(u => u.Line.StartsWith("; ", StringComparison.Ordinal) ? u.Line[2..] : u.Line), l => Assert.Contains(l, kept));
            }
        }
    }

    /// <summary>Copies of the projects that MMD saved, without a change: their lists of effects are the same to the byte, and nothing is said.</summary>
    [Fact]
    public void Save_ProjectsOfMmd_KeepTheirEffects()
    {
        using var folder = new TempFolder();
        var count = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(PmmFiles.Recording, "UserFile"), "*.emm").Concat(Directory.GetFiles(TestPaths.Require("check:作品"), "*.emm")))
        {
            var (pmm, emm) = (File.ReadAllBytes(Path.ChangeExtension(file, ".pmm")), File.ReadAllBytes(file));
            var path = folder.Write($"{count++}.pmm", pmm);
            var list = Path.ChangeExtension(path, ".emm");
            File.WriteAllBytes(list, emm);
            var saver = new ProjectSaver();
            saver.Opened(path);
            Assert.Empty(saver.LostByOverwriting(path, Read(path)));
            var result = saver.Save(path, Read(path), ReadEmm(list), NothingFound);
            IsSaved(result);
            Assert.Empty(result.Notes);
            if (Path.GetFileName(file) == "alicia_ray.emm")
            {
                // Not of MME but of tools\motions, which numbers all accessories before the models: ray.x is drawn after them. Each object keeps what it has, under the number that MME would give it.
                var (project, old, saved) = (Read(path), EmmReader.Read(new MemoryStream(emm)), ReadEmm(list));
                Assert.Equal(["floor.x", "Alicia_solid.pmx", "Sky with box.pmx", "ray_controller.pmx", "ray.x"], saved.Objects.Select(o => Path.GetFileName(o.File)));
                var (before, after) = (EmmObjects.Match(old, project, []), EmmObjects.Match(saved, project, []));
                Assert.Equal(5, after.Count);
                Assert.Equal(old.Tabs.Length, saved.Tabs.Length);
                foreach (var (id, item) in before)
                {
                    var now = after.Single(a => a.Value == item).Key;
                    Assert.All(old.Tabs.Zip(saved.Tabs), t => Assert.Equal(t.First.Entries.Where(e => e.Id == id).Select(e => e with { Id = now }), t.Second.Entries.Where(e => e.Id == now)));
                    Assert.All(old.Tabs.Zip(saved.Tabs), t => Assert.Equal(t.First.Owner == id, t.Second.Owner == now));
                }

                continue;
            }

            Assert.True(emm.AsSpan().SequenceEqual(File.ReadAllBytes(list)), file);
            Assert.False(File.Exists(list + ".bak"));

            // Also elsewhere, where it is really written.
            var other = Path.Combine(folder.Path, $"other{count}.pmm");
            IsSaved(saver.Save(other, Read(path), ReadEmm(list), NothingFound));
            Assert.True(!File.Exists(Path.ChangeExtension(other, ".emm")) || emm.AsSpan().SequenceEqual(File.ReadAllBytes(Path.ChangeExtension(other, ".emm"))), file);
        }

        Assert.True(count > 15, $"{count}");
    }

    /// <summary>They are drawn as they stand here, all accessories before the models.</summary>
    private static PmmDocument Project(ImmutableArray<PmmAccessory> accessories, ImmutableArray<PmmModel> models) => New with
    {
        Accessories = [.. accessories.Select((a, i) => a with { DrawOrder = i })], Models = [.. models.Select((m, i) => m with { DrawOrder = i + 1 })],
        Settings = New.Settings with { FirstAccessoryAfterModels = accessories.Length, Ranges = [.. models.Select(m => (m.Number, 3))] },
    };

    private static PmmDocument Without(PmmDocument document, int model) => Project(document.Accessories, document.Models.RemoveAt(model));

    private static EmmData WithoutObject(EmmData effects, string id) => effects with
    {
        Objects = effects.Objects.RemoveAll(o => o.Id == id),
        Tabs = [.. effects.Tabs.Where(t => t.Owner != id).Select(t => t with { Entries = t.Entries.RemoveAll(e => e.Id == id) })],
    };
}
