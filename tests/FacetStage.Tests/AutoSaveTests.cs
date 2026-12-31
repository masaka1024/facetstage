using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What is left of a project that was never saved. All in folders of their own, never in that of the user.</summary>
public sealed class AutoSaveTests
{
    private const string Project = @"D:\作品\a.pmm";
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5), Patience = TimeSpan.FromSeconds(30);
    private static readonly PmmDocument Start = EditProjects.Small();
    private static readonly EmmData Effects = EmmReader.Read(new MemoryStream(Encoding.ASCII.GetBytes("[Object]\nAcs1 = C:\\a\\hat.x\nPmd2 = C:\\0.pmx\n[Effect]\nPmd2 = a.fx")));

    /// <summary>A clock whose timers go only when the test says so. The time of day is another thing, which can jump.</summary>
    internal sealed class Clock : TimeProvider
    {
        private readonly List<Timer> _timers = [];
        private TimeSpan _passed;

        public DateTimeOffset Now { get; set; } = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(Timeout.InfiniteTimeSpan, period);
            var timer = new Timer(this, () => callback(state));
            timer.Change(dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan time)
        {
            _passed += time;
            Now += time;
            foreach (var timer in _timers.ToArray())
            {
                timer.Ring();
            }
        }

        private sealed class Timer(Clock clock, Action ring) : ITimer
        {
            private TimeSpan? _due;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._passed + dueTime;
                return true;
            }

            public void Ring()
            {
                if (_due <= clock._passed)
                {
                    _due = null;
                    ring();
                }
            }

            public void Dispose() => _due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return default;
            }
        }
    }

    private static PmmDocument At(int frame) => Start with { Settings = Start.Settings with { CurrentFrame = frame } };

    private static PmmDocument Read(LostWork work) => PmmFiles.Read(File.ReadAllBytes(work.SavedAs), _ => null);

    private static int FrameOf(LostWork work) => Read(work).Settings.CurrentFrame;

    private static int FilesIn(TempFolder folder) => Directory.GetFiles(folder.Path, "*.pmm", SearchOption.AllDirectories).Length;

    /// <summary>As the next start of the program sees it.</summary>
    private static LostWork[] FoundLater(TempFolder folder)
    {
        using var next = new AutoSave(folder.Path, Every, new Clock());
        return [.. next.Find()];
    }

    [Fact]
    public void AutoSave_OnlyWhenChanged()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            clock.Advance(Every);
            Assert.Empty(FolderState.Names(folder.Path));

            // Not at once, but five minutes after the first change, however many come meanwhile.
            auto.Offer(Project, At(1), Effects);
            clock.Advance(Every / 2);
            auto.Offer(Project, At(2), Effects);
            Assert.Empty(disk.Done);
            clock.Advance(Every / 2);
            Assert.Equal(1, FilesIn(folder));

            // The same again is no change.
            var steps = disk.Done.Count;
            var last = At(3);
            auto.Offer(Project, last, Effects);
            clock.Advance(Every);
            Assert.True(disk.Done.Count > steps);
            steps = disk.Done.Count;
            auto.Offer(Project, last, Effects);
            clock.Advance(Every);
            clock.Advance(Every);
            Assert.Equal(steps, disk.Done.Count);
            Assert.Null(auto.Problem);

            // One for each project, and its own work is not lost.
            Assert.Equal(1, FilesIn(folder));
            Assert.Empty(auto.Find());
        }

        var work = Assert.Single(FoundLater(folder));
        Assert.Equal((Project, 3), (work.File, FrameOf(work)));
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 12, 15, 0, TimeSpan.Zero).LocalDateTime, work.Time);
        Assert.Empty(PmmCompare.Differences(At(3), Read(work)));

        // Its effects stand beside it, where they are looked for when it is opened.
        using var emm = File.OpenRead(Path.ChangeExtension(work.SavedAs, ".emm"));
        Assert.Equal("a.fx", EmmReader.Read(emm).Tabs[0].Find("Pmd2")!.File);
    }

    /// <summary>Windows is about to end the program: what was not written yet is written before the call returns, and what was is not written twice.</summary>
    [Fact]
    public void AutoSave_WriteNow_DoesNotWaitForTheTime()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            auto.WriteNow();
            Assert.Empty(disk.Done);
            auto.Offer(Project, At(7), Effects, folder.Path);
            auto.WriteNow();
            var steps = disk.Done.Count;
            Assert.Equal((1, null), (FilesIn(folder), auto.Problem));
            auto.WriteNow();
            clock.Advance(Every);
            Assert.Equal(steps, disk.Done.Count);
        }

        Assert.Equal(7, FrameOf(Assert.Single(FoundLater(folder))));
    }

    [Fact]
    public void AutoSave_Forget_LeavesNothing()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        using (var auto = new AutoSave(folder.Path, Every, clock))
        {
            auto.Offer(Project, At(1), Effects);
            auto.Offer(null, At(2), null);
            clock.Advance(Every);
            Assert.Equal(2, FilesIn(folder));

            // Saved, under the name in another spelling. The one that never had a name stays.
            auto.Forget(Project.ToUpperInvariant());
            clock.Advance(TimeSpan.Zero);
            Assert.Equal(1, FilesIn(folder));
            auto.Forget(@"D:\nobody.pmm");

            // What was offered and not written yet goes too.
            auto.Offer(Project, At(3), null);
            auto.Forget(Project);
            clock.Advance(Every);
            Assert.Equal(1, FilesIn(folder));
        }

        var work = Assert.Single(FoundLater(folder));
        Assert.Equal((null, 2), (work.File, FrameOf(work)));
        using var last = new AutoSave(folder.Path, Every, clock);
        last.Discard(work);
        last.Discard(work);
        clock.Advance(TimeSpan.Zero);
        Assert.Empty(FolderState.Names(folder.Path));

        // One who changes something and saves leaves nothing at all.
        using (var auto = new AutoSave(folder.Path, Every, clock))
        {
            auto.Offer(Project, At(1), Effects);
            clock.Advance(Every);
            auto.Forget(Project);
        }

        Assert.Empty(FolderState.Names(folder.Path));
    }

    /// <summary>A model has come in front of two equal ones since the list was read: when it is brought back, each has its own effect.</summary>
    [Fact]
    public void AutoSave_NumbersTheEffects()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        var (twin, other) = (Start.Models[0], Start.Models[1]);
        var effects = EmmReader.Read(new MemoryStream(Encoding.ASCII.GetBytes("[Object]\nPmd1 = 0.pmx\nPmd2 = 0.pmx\n[Effect]\nPmd1 = 1.fx\nPmd2 = 2.fx")));
        var document = Start with { Accessories = [], Models = [other, twin, twin], Settings = Start.Settings with { Ranges = [.. new[] { other, twin, twin }.Select(m => (m.Number, 3))] } };
        using (var auto = new AutoSave(folder.Path, Every, clock))
        {
            auto.Offer(Project, document, effects);
            clock.Advance(Every);
            Assert.Null(auto.Problem);
        }

        var work = Assert.Single(FoundLater(folder));
        using var file = File.OpenRead(Path.ChangeExtension(work.SavedAs, ".emm"));
        var emm = EmmReader.Read(file);
        List<string> warnings = [];
        var found = EmmObjects.Match(emm, Read(work), warnings);
        Assert.Empty(warnings);
        Assert.Equal([null, "1.fx", "2.fx"], Enumerable.Range(0, 3).Select(i => emm.Tabs[0].Find(found.Single(f => f.Value == new ProjectObject(false, i)).Key)?.File));
    }

    /// <summary>The numbers in the copy are the new ones already, so saving it cannot find out what was changed. The user hears it all the same, once.</summary>
    [Fact]
    public void AutoSave_WhatChangedInTheEffects_IsSaidWhenItIsSaved()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        byte[] list = [.. "[Object]\nPmd1 = 0.pmx\nPmd2 = 5.pmx\n[Effect]\nPmd1 = 1.fx\nPmd2[x] = odd.fx\n"u8, .. Encoding.UTF8.GetBytes("Pmd1[顔の] = a.fx\n")];
        var models = Start.Models.Insert(0, Start.Models[0] with { File = @"C:\mmd\UserFile\new.pmx" });
        var document = Start with { Accessories = [], Models = models, Settings = Start.Settings with { Ranges = [.. models.Select(m => (m.Number, 3))] } };
        using (var auto = new AutoSave(folder.Path, Every, clock, @"C:\mmd"))
        {
            auto.Offer(Project, document, EmmReader.Read(new MemoryStream(list)));
            auto.Offer(null, document, null);
            clock.Advance(Every);
            Assert.Null(auto.Problem);
        }

        var works = FoundLater(folder);
        Assert.Empty(works.Single(w => w.File is null).Notes);
        var work = works.Single(w => w.File is not null);
        using var file = File.OpenRead(Path.ChangeExtension(work.SavedAs, ".emm"));
        var emm = EmmReader.Read(file);
        Assert.Equal([@"UserFile\new.pmx", "0.pmx", "5.pmx"], emm.Objects.Select(o => o.File));
        Assert.Equal(2, work.Notes.Length);
        Assert.Contains(work.Notes, n => n.Contains("Pmd1[") && n.Contains("「;」"));
        Assert.Contains(work.Notes, n => n.Contains("Pmd2[x] = odd.fx"));

        // Not lost by a save that fails, also one of the effects alone, nor said twice.
        var disk = new FaultySteps { Room = 0 };
        var saver = new ProjectSaver(@"C:\mmd") { Files = disk };
        saver.Restored(work);
        saver.Restored(work with { File = null });
        var (path, nothing) = (Path.Combine(folder.Path, "saved.pmm"), new FoundFiles(new Dictionary<string, string>()));
        Assert.False(saver.Save(path, Read(work), emm, nothing).Done);
        disk.Room = new FileInfo(work.SavedAs).Length + 5;
        var half = saver.Save(path, Read(work), emm, nothing);
        Assert.True(half.Done);
        Assert.NotNull(half.Error);
        disk.Room = long.MaxValue;
        var result = saver.Save(path, Read(work), emm, nothing);
        Assert.Null(result.Error);
        Assert.Equal(work.Notes, result.Notes);
        Assert.Empty(saver.Save(path, Read(work), emm, nothing).Notes);
    }

    /// <summary>The project itself was changed by another program since the work was lost: it is asked for as after opening it.</summary>
    [Fact]
    public void Restored_KnowsTheProject()
    {
        using var folder = new TempFolder();
        var path = folder.Write("a.pmm", [1, 2, 3]);
        var saver = new ProjectSaver();
        saver.Restored(new LostWork(path, "", default));
        File.WriteAllBytes(path, [1, 2, 4]);
        Assert.True(saver.Save(path, At(1), null, new FoundFiles(new Dictionary<string, string>())).IsChangedOutside);
    }

    /// <summary>A virus scanner holds the copy open just then. The thread of the window does not wait for it, and later the copy goes all the same.</summary>
    [Theory]
    [InlineData("next copy")]
    [InlineData("later")]
    [InlineData("end")]
    public void AutoSave_ForgetWhileInUse_LeavesNothing(string when)
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            auto.Offer(Project, At(1), Effects);
            clock.Advance(Every);
            using (File.Open(Directory.GetFiles(folder.Path, "*.pmm", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var steps = disk.Done.Count;
                auto.Forget(Project);
                Assert.Equal(steps, disk.Done.Count);
                clock.Advance(TimeSpan.Zero);
                Assert.True(disk.Done.Count > steps);
                Assert.Equal(1, FilesIn(folder));
            }

            if (when == "next copy")
            {
                auto.Offer(null, At(2), null);
                clock.Advance(Every);
                Assert.Equal(1, FilesIn(folder));
                auto.Forget(null);
                clock.Advance(TimeSpan.Zero);
            }
            else if (when == "later")
            {
                clock.Advance(Every);
            }

            Assert.Equal(when == "end" ? 1 : 0, FilesIn(folder));
        }

        Assert.Empty(FoundLater(folder));
        Assert.Empty(FolderState.Names(folder.Path));
    }

    /// <summary>Clearing away goes wrong in a way that nobody expects. In the thread that writes this would end the program; so it is tried again too, and the others go meanwhile.</summary>
    [Fact]
    public void AutoSave_ClearingAwayFails_IsNoCrash()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using var auto = new AutoSave(folder.Path, Every, clock) { Files = disk };
        auto.Offer(Project, At(1), Effects);
        auto.Offer(null, At(2), null);
        clock.Advance(Every);
        Assert.Equal(2, FilesIn(folder));
        var isFirst = true;
        disk.Before = (_, step) =>
        {
            if (step == "delete" && isFirst)
            {
                isFirst = false;
                throw new InvalidOperationException();
            }
        };
        auto.Forget(Project);
        auto.Forget(null);
        clock.Advance(TimeSpan.Zero);
        Assert.False(isFirst);
        Assert.Equal(1, FilesIn(folder));
        clock.Advance(Every);
        Assert.Equal(0, FilesIn(folder));
    }

    /// <summary>The copy before is held open when the new one comes. It goes when it can, though nothing is changed any more: a project has one copy.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutoSave_OlderCopyInUse_GoesLater(bool atTheEnd)
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            auto.Offer(Project, At(1), Effects);
            clock.Advance(Every);
            using (File.Open(Directory.GetFiles(folder.Path, "*.pmm", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                auto.Offer(Project, At(2), Effects);
                clock.Advance(Every);
                Assert.Null(auto.Problem);
                Assert.Equal(2, FilesIn(folder));
            }

            if (!atTheEnd)
            {
                clock.Advance(Every);
                Assert.Equal(1, FilesIn(folder));
            }
        }

        Assert.Equal(1, FilesIn(folder));
        var work = Assert.Single(FoundLater(folder));
        Assert.Equal((Project, 2), (work.File, FrameOf(work)));
    }

    /// <summary>A copy fails, and even what there is of it cannot be deleted then. The next one that comes takes it away.</summary>
    [Fact]
    public void AutoSave_BeginningOfACopyInUse_GoesLater()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using var auto = new AutoSave(folder.Path, Every, clock) { Files = disk };
        disk.Before = (_, step) => { if (step is "move" or "delete") { throw FaultySteps.Error(32); } };
        auto.Offer(Project, At(1), Effects);
        clock.Advance(Every);
        Assert.NotNull(auto.Problem);
        Assert.Single(Directory.GetFiles(folder.Path, "*.tmp", SearchOption.AllDirectories));
        disk.Before = null;
        clock.Advance(Every);
        Assert.Null(auto.Problem);
        Assert.Equal(1, FilesIn(folder));
        Assert.Empty(Directory.GetFiles(folder.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void AutoSave_Discard_DoesNotWait()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var before = new AutoSave(folder.Path, Every, clock))
        {
            before.Offer(Project, At(1), Effects);
            clock.Advance(Every);
        }

        using var auto = new AutoSave(folder.Path, Every, clock) { Files = disk };
        var work = Assert.Single(auto.Find());
        using (File.Open(work.SavedAs, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var steps = disk.Done.Count;
            auto.Discard(work);
            Assert.Equal(steps, disk.Done.Count);

            // It is not offered again, though it is still there.
            Assert.Empty(auto.Find());
            Assert.True(File.Exists(work.SavedAs));
        }

        clock.Advance(Every);
        Assert.Empty(FolderState.Names(folder.Path));
    }

    /// <summary>The PC stops when the new copy is whole and the note still names the one before.</summary>
    [Fact]
    public void AutoSave_StoppedBeforeTheNote_FindsTheNewCopy()
    {
        using var folder = new TempFolder();
        var other = Effects with { Tabs = [Effects.Tabs[0] with { Entries = [Effects.Tabs[0].Entries[0] with { File = "b.fx" }] }] };
        var (clock, disk) = (new Clock(), new FaultySteps());
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            auto.Offer(Project, At(1), Effects);
            clock.Advance(Every);

            // The list, the project, the note.
            var files = 0;
            disk.Before = (_, step) => { if (files == 3 || (step == "create" && ++files == 3)) { throw new StoppedException(); } };
            auto.Offer(Project, At(2), other);
            clock.Advance(Every);
        }

        Assert.Equal(2, FilesIn(folder));
        using var next = new AutoSave(folder.Path, Every, clock);
        var work = Assert.Single(next.Find());
        Assert.Equal((Project, 2), (work.File, FrameOf(work)));
        using (var emm = File.OpenRead(Path.ChangeExtension(work.SavedAs, ".emm")))
        {
            Assert.Equal("b.fx", EmmReader.Read(emm).Tabs[0].Find("Pmd2")!.File);
        }

        // It cannot be read for a moment. Whoever takes the older one does not throw away what he was not shown.
        LostWork older;
        using (File.Open(work.SavedAs, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            older = Assert.Single(next.Find());
            Assert.Equal((Project, 1), (older.File, FrameOf(older)));
        }

        next.Discard(older);
        var left = Assert.Single(next.Find());
        Assert.Equal((Project, 2), (left.File, FrameOf(left)));
        Assert.False(File.Exists(older.SavedAs));
        next.Discard(left);
        Assert.Empty(next.Find());
        Assert.Empty(FolderState.Names(folder.Path));
    }

    /// <summary>Both have the same project open. Neither sees or removes what the other has, as long as that runs; afterwards both are there.</summary>
    [Fact]
    public void AutoSave_TwoPrograms()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        var (first, second) = (new AutoSave(folder.Path, Every, clock), new AutoSave(folder.Path, Every, clock));
        first.Offer(Project, At(1), null);
        second.Offer(Project, At(2), null);
        clock.Advance(Every);
        Assert.Empty(first.Find());
        Assert.Empty(second.Find());
        second.Forget(Project);
        clock.Advance(TimeSpan.Zero);
        Assert.Equal(1, FilesIn(folder));
        second.Offer(Project, At(3), null);
        clock.Advance(Every);

        // The first is ended without a word.
        first.Dispose();
        var work = Assert.Single(second.Find());
        Assert.Equal((Project, 1), (work.File, FrameOf(work)));

        // Not that of a program that runs, whoever asks for it.
        using (var third = new AutoSave(folder.Path, Every, clock))
        {
            var others = Directory.GetFiles(folder.Path, "*.pmm", SearchOption.AllDirectories).Single(f => f != work.SavedAs);
            third.Discard(work with { SavedAs = others });
            clock.Advance(TimeSpan.Zero);
            Assert.True(File.Exists(others));
        }

        second.Discard(work);
        Assert.Empty(second.Find());
        second.Dispose();
        Assert.Equal(3, FrameOf(Assert.Single(FoundLater(folder))));
    }

    /// <summary>Anything at all can stand in the folder. What can still be read is found.</summary>
    [Fact]
    public void AutoSave_BrokenFile_IsNoCrash()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        foreach (var frame in Enumerable.Range(1, 6))
        {
            using var auto = new AutoSave(folder.Path, Every, clock);
            auto.Offer(Project, At(frame), Effects);
            clock.Advance(Every);
        }

        var works = FoundLater(folder);
        Assert.Equal([6, 5, 4, 3, 2, 1], works.Select(FrameOf));
        string Note(int frame) => Directory.GetFiles(Path.GetDirectoryName(works[6 - frame].SavedAs)!, "*.json").Single();

        // Half a project, an empty one, half a note, one that leads elsewhere, one about something else.
        var bytes = File.ReadAllBytes(works[5].SavedAs);
        File.WriteAllBytes(works[5].SavedAs, bytes[..(bytes.Length / 2)]);
        File.WriteAllBytes(works[4].SavedAs, []);
        File.WriteAllText(Note(3), File.ReadAllText(Note(3))[..9]);
        var outside = folder.Write("mine.pmm", bytes);
        File.WriteAllText(Note(4), $$"""{"file":"x","pmm":"..\\mine.pmm","time":"2026-12-27T12:00:00Z"}""");
        File.WriteAllText(Note(5), "[1, 2]");
        folder.Write(@"other\readme.txt", [1]);
        folder.Write(@"other\1.json", [0, 0, 0]);
        folder.Write("file", []);
        using var next = new AutoSave(folder.Path, Every, clock);
        var found = next.Find();
        Assert.Equal([3, 4, 5, 6], found.Select(FrameOf).Order());
        Assert.Equal([Project, null, null, null], found.OrderByDescending(FrameOf).Select(w => w.File));

        // Nothing else than these can be removed.
        next.Discard(new LostWork(null, outside, default));
        next.Discard(new LostWork(null, @"C:\none\1-1.pmm", default));
        next.Discard(new LostWork(null, "", default));
        clock.Advance(TimeSpan.Zero);
        Assert.True(File.Exists(outside));
        foreach (var work in found)
        {
            next.Discard(work);
        }

        Assert.Empty(next.Find());
        Assert.Equal(["1.json", "readme.txt"], FolderState.Names(Path.Combine(folder.Path, "other")));

        // No folder at all.
        using var none = new AutoSave(Path.Combine(folder.Path, "none"), Every, clock);
        Assert.Empty(none.Find());
        Assert.False(Directory.Exists(Path.Combine(folder.Path, "none")));
    }

    /// <summary>The PC stops at any moment of the second writing: the first or the second is found, whole and with its own effects.</summary>
    [Fact]
    public void AutoSave_StoppedAtAnyMoment_LosesNothing()
    {
        var other = Effects with { Tabs = [Effects.Tabs[0] with { Entries = [Effects.Tabs[0].Entries[0] with { File = "b.fx" }] }] };
        var isStopped = true;
        List<string> steps = [];
        for (var stop = 1; isStopped; stop++)
        {
            using var folder = new TempFolder();
            var (clock, disk) = (new Clock(), new FaultySteps());
            using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
            {
                auto.Offer(Project, At(1), Effects);
                clock.Advance(Every);
                var first = disk.Done.Count;
                disk.Before = (step, _) => { if (step >= first + stop) { throw new StoppedException(); } };
                auto.Offer(Project, At(2), other);
                clock.Advance(Every);
                isStopped = disk.Done.Count >= first + stop;
                steps.Add(disk.Done[^1]);
            }

            var work = Assert.Single(FoundLater(folder));
            Assert.Equal(Project, work.File);
            using var emm = File.OpenRead(Path.ChangeExtension(work.SavedAs, ".emm"));
            Assert.Equal(FrameOf(work) == 1 ? "a.fx" : "b.fx", EmmReader.Read(emm).Tabs[0].Find("Pmd2")!.File);
        }

        Assert.True(steps.Count > 12, string.Join(", ", steps));
    }

    /// <summary>Nothing of it reaches the user as a crash; the window can say it, and it is tried again.</summary>
    [Fact]
    public void AutoSave_Fails_SaysSo_AndTriesAgain()
    {
        using var folder = new TempFolder();
        var (clock, disk) = (new Clock(), new FaultySteps { Room = 100 });
        using (var auto = new AutoSave(folder.Path, Every, clock) { Files = disk })
        {
            auto.Offer(Project, At(1), null);
            clock.Advance(Every);
            Assert.Contains("空き", auto.Problem!);
            Assert.Equal(0, FilesIn(folder));
            disk.Room = long.MaxValue;
            clock.Advance(Every);
            Assert.Null(auto.Problem);
            Assert.Equal(1, FilesIn(folder));

            // A name that the format cannot hold; what is there from before stays.
            auto.Offer(Project, At(2) with { Models = Start.Models.SetItem(0, Start.Models[0] with { File = "♥.pmx" }) }, null);
            clock.Advance(Every);
            Assert.Contains("♥", auto.Problem!);
            Assert.Equal(1, FilesIn(folder));
            auto.Forget(Project);
            Assert.Null(auto.Problem);
        }

        // Where a folder should be there is a file.
        using var none = new AutoSave(folder.Write("file", []), Every, clock);
        none.Offer(Project, At(1), null);
        clock.Advance(Every);
        Assert.NotNull(none.Problem);
        Assert.Empty(none.Find());
    }

    /// <summary>A program that ended within its first copy leaves a folder in which there is no work. It goes, but not at once: a program that is just beginning looks the same.</summary>
    [Fact]
    public void AutoSave_FoldersWithoutWork_Go()
    {
        using var folder = new TempFolder();
        var clock = new Clock { Now = DateTimeOffset.UtcNow };
        folder.Write(@"half\facetstage-1.tmp", [1, 2]);
        folder.Write(@"half\running.lock", []);
        folder.Write(@"foreign\readme.txt", [1]);
        folder.Write(@"broken\1-1.pmm", [1]);
        using var auto = new AutoSave(folder.Path, Every, clock);
        Assert.Empty(auto.Find());
        Assert.Equal(["broken", "foreign", "half"], FolderState.Names(folder.Path));
        clock.Now += TimeSpan.FromDays(2);
        Assert.Empty(auto.Find());
        Assert.Equal(["broken", "foreign"], FolderState.Names(folder.Path));
    }

    /// <summary>The PC's time goes back a year, and on again: it is still written every five minutes, and each is found.</summary>
    [Fact]
    public void AutoSave_ClockJumps_GoesOn()
    {
        using var folder = new TempFolder();
        var clock = new Clock();
        using (var auto = new AutoSave(folder.Path, Every, clock))
        {
            auto.Offer(Project, At(1), null);
            clock.Now -= TimeSpan.FromDays(365);
            clock.Advance(Every);
            auto.Offer(Project, At(2), null);
            clock.Now += TimeSpan.FromDays(3000);
            clock.Advance(Every);
        }

        Assert.Equal(2, FrameOf(Assert.Single(FoundLater(folder))));
    }

    /// <summary>With the real clock: the thread of the window never waits for the disk, and what is saved meanwhile leaves nothing behind.</summary>
    [Fact]
    public void AutoSave_RunsBeside()
    {
        using var folder = new TempFolder();
        using ManualResetEventSlim writing = new(), goOn = new();
        var thread = 0;
        var disk = new FaultySteps
        {
            Before = (_, step) =>
            {
                if (step == "flush" && !writing.IsSet)
                {
                    thread = Environment.CurrentManagedThreadId;
                    writing.Set();
                    Assert.True(goOn.Wait(Patience, CancellationToken.None));
                }
            },
        };
        var auto = new AutoSave(folder.Path, TimeSpan.FromMilliseconds(20), TimeProvider.System) { Files = disk };
        using (auto)
        {
            auto.Offer(Project, At(1), Effects);
            Assert.True(writing.Wait(Patience, TestContext.Current.CancellationToken), $"Nothing is being written; {auto.Problem}; {string.Join(", ", disk.Done)}");
            Assert.NotEqual(Environment.CurrentManagedThreadId, thread);

            // All this while the disk stands still. The user saves too, somewhere else on it.
            auto.Offer(Project, At(2), Effects);
            Assert.Null(auto.Problem);
            var path = Path.Combine(folder.Path, "saved.pmm");
            Assert.True(new ProjectSaver().Save(path, At(2), null, new FoundFiles(new Dictionary<string, string>())).Done);
            auto.Forget(Project);
            auto.Offer(null, At(3), null);
            goOn.Set();

            // The copy that is wanted and the note about it, and nothing else, not even the beginning of one. A copy can need more than one try.
            string[] Files() => [.. Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
            var isDone = SpinWait.SpinUntil(() => Files() is [var copy, "2.json", "running.lock", "saved.pmm"] && copy.StartsWith("2-", StringComparison.Ordinal) && copy.EndsWith(".pmm", StringComparison.Ordinal), Patience);
            Assert.True(isDone, $"{string.Join(", ", Files())}; {auto.Problem}");

            // Disposing waits for the one that is being written.
            goOn.Reset();
            writing.Reset();
            auto.Offer(null, At(4), null);
            Assert.True(writing.Wait(Patience, TestContext.Current.CancellationToken));
            new Thread(() =>
            {
                Thread.Sleep(50);
                goOn.Set();
            }).Start();
        }

        // Nothing is tried again after that; then it is the one before.
        var last = auto.Problem is null ? 4 : 3;

        var work = Assert.Single(FoundLater(folder));
        Assert.Equal((null, last), (work.File, FrameOf(work)));
        Assert.True(auto.Problem is not null || Directory.GetFiles(folder.Path, "*.tmp", SearchOption.AllDirectories).Length == 0);
    }
}
