using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.BoneModels;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.SwingBakeTests;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>The swing of a project written into files, without a window.</summary>
public sealed class BakerTests
{
    private const int Last = 30;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>"作品.pmm" with a pendulum or several, of one file, which go to and fro; the last key is at 60. Beside it the list of effects.</summary>
    internal static Project Work(TempFolder folder, int models = 2, bool hasEffects = true, PhysicsNumber mode = PhysicsNumber.One)
    {
        var file = folder.Write("p.pmd", SmallPmd.WritePendulum());
        var written = new Motions.Project { Physics = mode };
        for (var i = 0; i < models; i++)
        {
            var model = new ProjectModel(ModelInfo.Load(file), file);
            model.Bone(SmallPmd.Support, [.. new[] { (0, 0f), (5, 0f), (10, 3f), (20, -2f), (60, 0f) }.Select(k => new BoneKey(k.Item1, new Vector3(k.Item2 + (30 * i), 0, 0), Quaternion.Identity))]);
            written.Models.Add(model);
        }

        if (hasEffects)
        {
            folder.Write("a.fx", "// nothing"u8.ToArray());
            folder.Write("作品.emm", EmmOf(file, Path.Combine(folder.Path, "a.fx")));
        }

        return ProjectFiles.Open(folder.Write("作品.pmm", PmmWriter.Write(written)));
    }

    private static byte[] EmmOf(string model, string effect) => Cp932.Encoding.GetBytes($"[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = {model}\r\n\r\n[Effect]\r\nPmd1 = {effect}\r\n");

    private static EmmData ReadEmm(string path) => EmmReader.Read(new MemoryStream(File.ReadAllBytes(path)));

    private static BakePlan Plan(Project project, TempFolder folder, int last = Last, bool hasMotions = true) =>
        BakePlan.Of(project) with { Last = last, Pmm = Path.Combine(folder.Path, "作品_ベイク.pmm"), MotionFolder = hasMotions ? folder.Path : null };

    private static BakeResult Run(Project project, BakePlan plan, Action<FilmProgress>? progress = null, bool replaces = false, CancellationTokenSource? cancel = null, PlayOptions? options = null) =>
        new Baker().Run(project, plan, options ?? PlayOptions.Usual, progress ?? (_ => { }), cancel?.Token ?? Token, replaces ? null : []);

    private static BakeCheck Check(Project project, BakePlan plan, PlayOptions? options = null) => new Baker().Check(project, plan, options ?? PlayOptions.Usual);

    private static string[] In(TempFolder folder, params string[] names) => [.. names.Select(name => Path.Combine(folder.Path, name))];

    private static VmdData ReadVmd(string path)
    {
        using var file = File.OpenRead(path);
        var motion = VmdReader.Read(file);
        Assert.Empty(motion.Warnings);
        return motion;
    }

    private static void IsDone(BakeResult result) => Assert.Equal((BakeEnd.Done, null), (result.End, result.Error));

    // ---- What comes of it ----

    [Fact]
    public void Plan_BeginsWithAll()
    {
        using var folder = new TempFolder();
        var plan = BakePlan.Of(Work(folder));
        Assert.Equal([0, 1], plan.Models);
        Assert.Equal((60, Path.Combine(folder.Path, "作品_ベイク.pmm"), null, BakedPart.SwingOnly), (plan.Last, plan.Pmm, plan.MotionFolder, plan.Part));
        Assert.Equal("作品_ベイク.pmm", BakePlan.PmmNameOf("作品.PMM"));
        Assert.Equal("曲1.5_ベイク.pmm", BakePlan.PmmNameOf("曲1.5"));

        // No name is longer than Windows takes.
        var name = BakePlan.PmmNameOf(new string('長', 251) + ".pmm");
        Assert.Equal(255, name.Length);
        Assert.EndsWith("長_ベイク.pmm", name);
        Assert.Equal("a_baked.pmm", Speech.In(Language.English, () => BakePlan.PmmNameOf("a.pmm")));
    }

    [Fact]
    public void Bake_WritesProjectListAndMotions()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var progress = new List<FilmProgress>();
        var result = Run(project, Plan(project, folder), progress.Add);
        IsDone(result);
        Assert.Empty(result.Warnings);
        var files = In(folder, "作品_ベイク.pmm", "作品_ベイク.emm", "作品_振り子_ベイク.vmd", "作品_振り子(2)_ベイク.vmd");
        Assert.Equal(files, result.Files);
        Assert.Equal([.. files.Concat(In(folder, "p.pmd", "a.fx", "作品.pmm", "作品.emm")).Order(StringComparer.Ordinal)], Directory.GetFileSystemEntries(folder.Path).Order(StringComparer.Ordinal));

        // It counts the bake and the look at what came of it.
        Assert.Equal(Enumerable.Range(1, 2 * (Last + 1)), progress.Select(p => p.Done));
        Assert.All(progress, p => Assert.Equal((2 * (Last + 1), null), (p.Count, p.Prepared)));

        var baked = ProjectFiles.Open(files[0]);
        Assert.Empty(baked.Warnings);
        Assert.Equal((0, 2), (baked.Document.Settings.PhysicsMode, baked.Models.Length));
        Assert.All(baked.Document.Models, m => Assert.True(BakeEdits.IsBaked(m)));
        Assert.Equal(["Pmd1", "Pmd2"], baked.Effects!.Objects.Select(o => o.Id));
        Assert.Equal(project.EffectFiles.Values, baked.EffectFiles.Values);
        foreach (var file in files[2..])
        {
            var bone = Assert.Single(ReadVmd(file).Bones);
            Assert.Equal((SmallPmd.Pendulum, Last + 1), (bone.Name.Text, bone.Keys.Length));
        }

        // The body with them.
        File.Delete(files[2]);
        File.Delete(files[3]);
        IsDone(Run(project, Plan(project, folder) with { Pmm = null, Part = BakedPart.Everything, Models = [1] }));
        Assert.Contains(ReadVmd(files[2]).Bones, b => b.Name.Text == SmallPmd.Support && b.Keys[1].Move.X == 30);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bake_OneKind_WritesOnlyThat(bool isProject)
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1, hasEffects: false);
        var result = Run(project, Plan(project, folder, hasMotions: !isProject) with { Pmm = isProject ? Path.Combine(folder.Path, "b.pmm") : null });
        IsDone(result);
        var expected = isProject ? "b.pmm" : "作品_振り子_ベイク.vmd";
        Assert.Equal(In(folder, expected), result.Files);
        Assert.Equal(new[] { "p.pmd", "作品.pmm", expected }.Order(StringComparer.Ordinal), FolderState.Names(folder.Path));
    }

    /// <summary>Somebody plays the open project on another thread all the while. He sees what he sees without a bake, and the bake is as without him.</summary>
    [Fact]
    public async Task Bake_OpenProject_IsUntouched()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        IsDone(Run(project, Plan(project, folder)));
        var alone = Written.Select(name => File.ReadAllBytes(Path.Combine(folder.Path, name))).ToArray();
        var expected = Frames(ProjectFiles.Open(project.File), () => { });
        foreach (var name in Written)
        {
            File.Delete(Path.Combine(folder.Path, name));
        }

        var (files, document) = (FolderState.Of(folder.Path), project.Document);
        var (played, isBaked, seen) = (0, false, new List<Matrix4x4[][]>());
        var other = Task.Run(() =>
        {
            do
            {
                seen.Add(Frames(project, () => Interlocked.Increment(ref played)));
            }
            while (!Volatile.Read(ref isBaked));
        }, Token);

        // Neither runs away from the other: each picture of the bake waits for one of the other.
        var result = Run(project, Plan(project, folder), _ =>
        {
            var before = Volatile.Read(ref played);
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref played) > before, TimeSpan.FromSeconds(10)));
        });
        Volatile.Write(ref isBaked, true);
        await other;
        IsDone(result);
        Assert.InRange(played, 2 * (Last + 1), int.MaxValue);
        Assert.All(seen, frames => Assert.Equal(expected, frames));
        Assert.Equal(alone, Written.Select(name => File.ReadAllBytes(Path.Combine(folder.Path, name))));
        Assert.Same(document, project.Document);
        Assert.Equal(files, FolderState.Of(folder.Path).Where(f => !f.Contains("_ベイク.")));

        // Of each frame, one model after the other.
        static Matrix4x4[][] Frames(Project project, Action played)
        {
            var player = Player(project);
            return [.. Enumerable.Range(0, Last + 1).Select(frame =>
            {
                player.Evaluate(frame, playing: true);
                played();
                return project.Models.SelectMany(m => m.Model.Worlds.ToArray()).ToArray();
            })];
        }
    }

    [Fact]
    public void Bake_FilmOfIt_MovesAsTheFirst()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        IsDone(Run(project, Plan(project, folder, last: 60)));
        var (first, second) = (ProjectFiles.Open(project.File), ProjectFiles.Open(Path.Combine(folder.Path, "作品_ベイク.pmm")));
        var (one, other) = (Player(first), Player(second));
        var names = first.Models[0].Model.Data.Bones.Select(b => b.Name).ToArray();
        var (support, pendulum, tip) = (Array.IndexOf(names, SmallPmd.Support), Array.IndexOf(names, SmallPmd.Pendulum), Array.IndexOf(names, "振り子先"));
        var (turned, late, moved) = (new float[names.Length], 0f, 0f);
        var swing = first.Models.Select(_ => (Matrix4x4?)null).ToArray();
        for (var frame = 0; frame <= 60; frame++)
        {
            one.Evaluate(frame, playing: true);
            other.Evaluate(frame, playing: true);
            foreach (var (i, (m, n)) in first.Models.Zip(second.Models).Index())
            {
                for (var bone = 0; bone < names.Length; bone++)
                {
                    var (a, b) = (m.Model.Worlds[bone], n.Model.Worlds[bone]);
                    turned[bone] = Math.Max(turned[bone], Distance(a, b));
                    moved = Math.Max(moved, Vector3.Distance(Direction(a, Vector3.UnitY), Vector3.UnitY));
                }

                // The tip hangs on what swings. In the film, as in MMD, it comes one picture late: with the swing of the last picture at the place where the parent is now. With keys it does not.
                var (worlds, bones) = (m.Model.Worlds.ToArray(), m.Model.Data.Bones);
                if (swing[i] is { } last)
                {
                    late = Math.Max(late, Distance(Matrix4x4.CreateTranslation(bones[tip].Position - bones[pendulum].Position) * last * worlds[support], worlds[tip]));
                }

                Assert.True(Matrix4x4.Invert(worlds[support], out var back));
                swing[i] = worlds[pendulum] * back;
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{string.Join(", ", names.Index().Select(b => $"{b.Item} {turned[b.Index]}"))}; one picture late {late}; turned by {moved}");
        Assert.True(moved > 0.1f);
        Assert.InRange(late, 0, 0.001f);
        Assert.All(names.Index().Where(b => b.Index != tip), b => Assert.InRange(turned[b.Index], 0, 0.001f));
        Assert.True(turned[tip] > 0.1f);
    }

    /// <summary>One is baked; the other goes on swinging.</summary>
    [Fact]
    public void Bake_SomeModels_OthersSwingOn()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        IsDone(Run(project, Plan(project, folder, hasMotions: false) with { Models = [1] }));
        var baked = ProjectFiles.Open(Path.Combine(folder.Path, "作品_ベイク.pmm")).Document;
        Assert.Equal((2, false, true), (baked.Settings.PhysicsMode, BakeEdits.IsBaked(baked.Models[0]), BakeEdits.IsBaked(baked.Models[1])));
    }

    [Fact]
    public void Bake_WhatKeysCannotHold_IsTold()
    {
        using var folder = new TempFolder();
        var data = LaterParent();
        foreach (var bone in data.Bones)
        {
            // Of hidden ones a motion loses the moves in MMD, which is told as well.
            bone.Flags |= BoneFlags.Visible;
        }

        var project = Made(PhysicsNumber.One, (data, Shake));
        var result = Run(project, Plan(project, folder, last: 60));
        IsDone(result);
        var warning = Assert.Single(result.Warnings);
        Assert.Contains("「m0」", warning);
        Assert.Contains("「髪２」", warning);
        Assert.Matches(@"ずれは [0-9.]+（[0-9]+ フレーム）", warning);
        Assert.Equal(2, result.Files.Length);
        Assert.All(result.Files, file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void Bake_KeepsThePcAwake()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1);
        var awake = new Awake();
        IsDone(new Baker { KeepsAwake = () => awake.Begin() }.Run(project, Plan(project, folder), PlayOptions.Usual, _ => Assert.True(awake.Is), Token, []));
        Assert.False(awake.Is);
        Assert.Equal(Environment.CurrentManagedThreadId, awake.EndedOn);
    }

    private sealed class Awake : IDisposable
    {
        public bool Is { get; private set; }
        public int EndedOn { get; private set; }

        public IDisposable Begin()
        {
            Is = true;
            return this;
        }

        public void Dispose() => (Is, EndedOn) = (false, Environment.CurrentManagedThreadId);
    }

    // ---- What stays when it does not come to its end ----

    /// <summary>The names that a bake of <see cref="Work"/> writes.</summary>
    private static readonly string[] Written = ["作品_ベイク.pmm", "作品_ベイク.emm", "作品_振り子_ベイク.vmd", "作品_振り子(2)_ベイク.vmd"];

    /// <param name="at">The frame after which the user stops it: while it is calculated, checked, or when only the writing is left.</param>
    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(Last + 10, true)]
    [InlineData(2 * (Last + 1), false)]
    [InlineData(2 * (Last + 1), true)]
    public void Bake_Cancelled_LeavesNothing(int at, bool isThere)
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var project = Work(folder);
        foreach (var name in isThere ? Written : [])
        {
            folder.Write(name, [1, 2, 3]);
        }

        var before = FolderState.Of(folder.Path);
        var result = Run(project, Plan(project, folder), p => CancelAt(p.Done), replaces: isThere, cancel);
        Assert.Equal((BakeEnd.Cancelled, null), (result.End, result.Error));
        Assert.Empty(result.Files);
        Assert.Equal(before, FolderState.Of(folder.Path));
        Assert.Equal(before.Length, FolderState.Names(folder.Path).Length);

        void CancelAt(int done)
        {
            if (done == at)
            {
                cancel.Cancel();
            }
        }
    }

    /// <summary>What there is to say of the baked motion counts only for somebody who gets a file with it.</summary>
    /// <param name="how">What happens when all is calculated and checked, but nothing has its name yet; or when only the project has.</param>
    [Theory]
    [InlineData("cancelled", 0)]
    [InlineData("taken", 0)]
    [InlineData("taken later", 1)]
    public void Bake_NotAllWritten_TellsOnlyOfWhatIsThere(string how, int files)
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var project = Made(PhysicsNumber.One, (LaterParent(), Shake));
        var plan = Plan(project, folder, last: 60);
        var motion = Path.Combine(folder.Path, Baker.MotionNamesOf(project.File, project.Document, [0])[0]);
        var baker = new Baker { MotionWritten = _ => Do("cancelled", "taken"), BeforeName = place => Do(place == motion ? "taken later" : "") };
        var result = baker.Run(project, plan, PlayOptions.Usual, _ => { }, cancel.Token, null);
        Assert.Equal((how == "cancelled" ? BakeEnd.Cancelled : BakeEnd.Failed, files), (result.End, result.Files.Length));
        if (files == 0)
        {
            Assert.Empty(result.Warnings);
        }
        else
        {
            Assert.Contains("の場所がずれます", Assert.Single(result.Warnings));
        }

        void Do(params string[] now)
        {
            if (!now.Contains(how))
            {
                return;
            }

            if (how == "cancelled")
            {
                cancel.Cancel();
            }
            else
            {
                File.WriteAllBytes(motion, [1]);
            }
        }
    }

    /// <summary>The folder that could not be deleted is still there, whatever became of the bake.</summary>
    [Fact]
    public void Bake_CancelledAndFolderStays_IsTold()
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var project = Made(PhysicsNumber.One, (LaterParent(), Shake));
        FileStream? held = null;
        var result = new Baker { MotionWritten = Hold }.Run(project, Plan(project, folder) with { Pmm = null }, PlayOptions.Usual, _ => { }, cancel.Token, null);
        held!.Dispose();
        Assert.Equal(BakeEnd.Cancelled, result.End);
        Assert.Equal([Texts.BakeFolderStays(Assert.Single(Directory.GetDirectories(folder.Path)))], result.Warnings);

        void Hold(string place)
        {
            held = new FileStream(Path.Combine(Assert.Single(Directory.GetDirectories(folder.Path, "facetstage-*")), "x"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            cancel.Cancel();
        }
    }

    /// <summary>Another program opens one of the files meanwhile, so that it cannot be replaced.</summary>
    /// <param name="held">Which of <see cref="Written"/>. Those in front of it are new, and it and the others as before.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Bake_HeldMeanwhile_SaysWhatIsThere(int held)
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        foreach (var name in Written)
        {
            folder.Write(name, [1, 2, 3]);
        }

        FileStream? file = null;
        var result = Run(project, Plan(project, folder), _ => file ??= new FileStream(Path.Combine(folder.Path, Written[held]), FileMode.Open, FileAccess.Read, FileShare.Read), replaces: true);
        file!.Dispose();
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Equal(In(folder, Written[..held]), result.Files);
        Assert.Contains($"「{Path.Combine(folder.Path, Written[held])}」", result.Error);
        Assert.EndsWith("別のプログラムが使用中です。", result.Error);
        Assert.DoesNotContain("facetstage-", result.Error!.Replace(folder.Path, ""));
        Assert.All(Written.Index(), f => Assert.Equal(f.Index >= held, File.ReadAllBytes(Path.Combine(folder.Path, f.Item)) is [1, 2, 3]));
        Assert.Equal([.. Written.Concat(["p.pmd", "a.fx", "作品.pmm", "作品.emm"]).Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));
    }

    /// <summary>The motion has no place: somebody has made a folder there. That is seen before the project has its name.</summary>
    [Fact]
    public void Bake_NoPlaceForTheSecond_WritesNothing()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1, hasEffects: false);
        var motion = Path.Combine(folder.Path, "作品_振り子_ベイク.vmd");
        var result = Run(project, Plan(project, folder), _ => Directory.CreateDirectory(motion));
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Empty(result.Files);
        Assert.Contains(motion, result.Error);
        Assert.Equal([.. new[] { "p.pmd", "作品.pmm", "作品_振り子_ベイク.vmd" }.Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));
    }

    /// <summary>Nothing has its name before all is written, so a folder that goes takes nothing half with it.</summary>
    [Fact]
    public void Bake_FolderOfMotionsGone_WritesNoProject()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1);
        var motions = Directory.CreateDirectory(Path.Combine(folder.Path, "動き")).FullName;
        var before = FolderState.Of(folder.Path);
        var result = Run(project, Plan(project, folder) with { MotionFolder = motions }, p => DeleteAt(p.Done));
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Empty(result.Files);
        Assert.Contains(motions, result.Error);
        Assert.DoesNotContain("facetstage-", result.Error!.Replace(folder.Path, ""));
        Assert.Equal(before, FolderState.Of(folder.Path));

        void DeleteAt(int done)
        {
            if (done == Last)
            {
                Directory.Delete(motions, recursive: true);
            }
        }
    }

    /// <summary>The user has no rights in the folder: he hears of it before anything is calculated.</summary>
    [Fact]
    public void Bake_FolderWithoutRights_FailsAtOnce()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1);
        var motions = Directory.CreateDirectory(Path.Combine(folder.Path, "動き"));
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.CreateDirectories | System.Security.AccessControl.FileSystemRights.CreateFiles, System.Security.AccessControl.AccessControlType.Deny);
        var rights = motions.GetAccessControl();
        rights.AddAccessRule(rule);
        motions.SetAccessControl(rights);
        try
        {
            var result = Run(project, Plan(project, folder) with { MotionFolder = motions.FullName }, _ => Assert.Fail("It has begun."));
            Assert.Equal(BakeEnd.Failed, result.End);
            Assert.Contains($"「{motions.FullName}」", result.Error);
            Assert.Empty(result.Files);
        }
        finally
        {
            rights.RemoveAccessRule(rule);
            motions.SetAccessControl(rights);
        }

        Assert.Equal(["a.fx", "p.pmd", "作品.emm", "作品.pmm", "動き"], FolderState.Names(folder.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Bake_ThereAlready_IsNotReplaced()
    {
        foreach (var name in Written)
        {
            using var folder = new TempFolder();
            var project = Work(folder);
            folder.Write(name, [1, 2, 3]);
            var before = FolderState.Of(folder.Path);
            var plan = Plan(project, folder);
            Assert.Equal(In(folder, name), Check(project, plan).Replaced);
            var result = Run(project, plan, _ => Assert.Fail("It has begun."));
            Assert.Equal(BakeEnd.Failed, result.End);
            Assert.Contains(name, result.Error);
            Assert.Empty(result.Files);
            Assert.Equal(before, FolderState.Of(folder.Path));

            IsDone(Run(project, plan, replaces: true));
            Assert.Equal([.. Written.Concat(["p.pmd", "a.fx", "作品.pmm", "作品.emm"]).Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));
            Assert.NotEqual([1, 2, 3], File.ReadAllBytes(Path.Combine(folder.Path, name)));
        }
    }

    /// <summary>A file that comes while it is calculated belongs to somebody else, also when the user has let others go.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bake_CameMeanwhile_IsNotReplaced(bool replaces)
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var motion = Path.Combine(folder.Path, Written[2]);
        var result = Run(project, Plan(project, folder), p => WriteOnce(p.Done), replaces);
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Contains(motion, result.Error);
        Assert.Empty(result.Files);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(motion));
        Assert.Equal([.. new[] { "p.pmd", "a.fx", "作品.pmm", "作品.emm", Written[2] }.Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));

        void WriteOnce(int done)
        {
            if (done == 1)
            {
                File.WriteAllBytes(motion, [1, 2, 3]);
            }
        }
    }

    /// <summary>It came after the user was asked, so nobody has asked about it.</summary>
    [Fact]
    public void Bake_CameAfterTheQuestion_IsNotReplaced()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var plan = Plan(project, folder);
        folder.Write(Written[0], [1, 2, 3]);
        var replaced = Check(project, plan).Replaced;
        Assert.Equal(In(folder, Written[0]), replaced);
        folder.Write(Written[1], [4, 5, 6]);
        var before = FolderState.Of(folder.Path);
        var result = new Baker().Run(project, plan, PlayOptions.Usual, _ => Assert.Fail("It has begun."), Token, replaced);
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Contains(Written[1], result.Error);
        Assert.DoesNotContain(Written[0], result.Error);
        Assert.Empty(result.Files);
        Assert.Equal(before, FolderState.Of(folder.Path));

        // However the names are written.
        IsDone(new Baker().Run(project, plan, PlayOptions.Usual, _ => { }, Token, [.. Check(project, plan).Replaced.Select(file => Path.Combine(folder.Path, "x", "..", Path.GetFileName(file).ToUpperInvariant()))]));
    }

    /// <summary>The user has let it go as it was, and not what somebody writes into it meanwhile. So also with --overwrite. Then none of the files is replaced, whichever it is.</summary>
    /// <param name="changed">Which of <see cref="Written"/>.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Bake_ChangedMeanwhile_IsNotReplaced(int changed, bool isAll)
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        foreach (var name in Written)
        {
            folder.Write(name, [1, 2, 3]);
        }

        // As long as before, and with the same time.
        var file = Path.Combine(folder.Path, Written[changed]);
        var time = File.GetLastWriteTimeUtc(file);
        var plan = Plan(project, folder);
        var result = new Baker().Run(project, plan, PlayOptions.Usual, p => ChangeAt(p.Done), Token, isAll ? null : Check(project, plan).Replaced);
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Equal(Texts.BakeChangedMeanwhile(file), result.Error);
        Assert.Empty(result.Files);
        Assert.Equal([4, 5, 6], File.ReadAllBytes(file));
        Assert.All(Written.Where(name => name != Written[changed]), name => Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(folder.Path, name))));
        Assert.Equal([.. Written.Concat(["p.pmd", "a.fx", "作品.pmm", "作品.emm"]).Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));

        void ChangeAt(int done)
        {
            if (done == Last)
            {
                File.WriteAllBytes(file, [4, 5, 6]);
                File.SetLastWriteTimeUtc(file, time);
            }
        }
    }

    /// <summary>At the last moment, when the first ones have their names already: each is looked at once more just before it is replaced.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bake_ChangedWhileNaming_IsNotReplaced(bool isThere)
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var file = Path.Combine(folder.Path, Written[2]);
        foreach (var name in isThere ? Written : [])
        {
            folder.Write(name, [1, 2, 3]);
        }

        var result = new Baker { BeforeName = Change }.Run(project, Plan(project, folder), PlayOptions.Usual, _ => { }, Token, null);
        Assert.Equal((BakeEnd.Failed, isThere ? Texts.BakeChangedMeanwhile(file) : Texts.BakeNameIsTaken(file)), (result.End, result.Error));
        Assert.Equal(In(folder, Written[..2]), result.Files);
        Assert.Equal([4, 5, 6], File.ReadAllBytes(file));

        void Change(string place)
        {
            if (place == file)
            {
                File.WriteAllBytes(file, [4, 5, 6]);
            }
        }
    }

    /// <summary>What has gone meanwhile cannot be lost.</summary>
    [Fact]
    public void Bake_GoneMeanwhile_IsWritten()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var file = folder.Write(Written[0], [1, 2, 3]);
        IsDone(Run(project, Plan(project, folder), _ => File.Delete(file), replaces: true));
        Assert.True(BakeEdits.IsBaked(ProjectFiles.Open(file).Document.Models[0]));
    }

    /// <summary>The baked project needs none, but beside it this one would be taken for its own.</summary>
    [Fact]
    public void Bake_ListCameMeanwhile_WritesNoProject()
    {
        using var folder = new TempFolder();
        var project = Work(folder, hasEffects: false);
        var result = Run(project, Plan(project, folder), _ => folder.Write(Written[1], [1, 2, 3]), replaces: true);
        Assert.Equal((BakeEnd.Failed, Texts.BakeNameIsTaken(Path.Combine(folder.Path, Written[1]))), (result.End, result.Error));
        Assert.Empty(result.Files);
        Assert.Equal([.. new[] { "p.pmd", "作品.pmm", Written[1] }.Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));
    }

    private static Baker Faulty(FaultySteps steps) => new() { Saver = mmd => new ProjectSaver(mmd) { Files = steps } };

    [Fact]
    public void Bake_ListCannotBeWritten_SaysThatNothingIsThere()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var before = FolderState.Of(folder.Path);
        var created = 0;
        var baker = Faulty(new FaultySteps
        {
            Before = (_, step) =>
            {
                if (step == "create" && ++created == 2)
                {
                    throw FaultySteps.Error(112);
                }
            },
        });
        var result = baker.Run(project, Plan(project, folder), PlayOptions.Usual, _ => { }, Token, []);
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Empty(result.Files);
        Assert.Contains($"エフェクトの割り当て「{Path.Combine(folder.Path, Written[1])}」を書けなかった", result.Error);
        Assert.Contains("何も書いていません", result.Error);
        Assert.Contains("ディスクの空き", result.Error);
        Assert.DoesNotContain("保存しましたが", result.Error);
        Assert.Equal(before, FolderState.Of(folder.Path));
    }

    /// <summary>Another program holds something in the folder beside the files.</summary>
    [Fact]
    public void Bake_FolderStays_IsTold()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1);
        FileStream? held = null;
        var result = Faulty(new FaultySteps { Before = (_, _) => held ??= Hold() }).Run(project, Plan(project, folder), PlayOptions.Usual, _ => { }, Token, []);
        held!.Dispose();
        IsDone(result);
        var stays = Assert.Single(Directory.GetDirectories(folder.Path));
        Assert.Equal([Texts.BakeFolderStays(stays)], result.Warnings);

        FileStream Hold() => new(Path.Combine(Assert.Single(Directory.GetDirectories(folder.Path, "facetstage-*")), "x"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    /// <summary>A fault when the first files have their names already: the user must hear of them.</summary>
    [Fact]
    public void Bake_FaultWhileNaming_SaysWhatIsThere()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var log = new ErrorLog(Path.Combine(folder.Path, "記録", "error.log"));
        foreach (var error in new Exception[] { new InvalidOperationException("In English."), new IOException("In English."), new OutOfMemoryException() })
        {
            var baker = new Baker { BeforeName = place => _ = Path.GetFileName(place) == Written[2] ? throw error : 0, Log = log };
            BakeResult result;
            using var said = new StringWriter();
            var before = Console.Error;
            Console.SetError(TextWriter.Synchronized(said));
            try
            {
                result = baker.Run(project, Plan(project, folder), PlayOptions.Usual, _ => { }, Token, null);
            }
            finally
            {
                Console.SetError(before);
            }

            // What the user cannot understand is for whoever looks for the cause.
            var isUnexpected = error is InvalidOperationException;
            Assert.Equal(isUnexpected, said.ToString().Contains($"{typeof(InvalidOperationException).FullName}: In English."));
            Assert.Equal(isUnexpected, result.Error!.Contains(log.File));
            Assert.Contains($"{typeof(InvalidOperationException).FullName}: In English.", File.ReadAllText(log.File));
            Assert.Equal(BakeEnd.Failed, result.End);
            Assert.Equal(In(folder, Written[..2]), result.Files);
            Assert.False(string.IsNullOrEmpty(result.Error));
            Assert.Equal([.. Written[..2].Concat(["p.pmd", "a.fx", "作品.pmm", "作品.emm", "記録"]).Order(StringComparer.Ordinal)], FolderState.Names(folder.Path));
        }

        // With none of them it is as before the work.
        foreach (var name in Written[..2])
        {
            File.Delete(Path.Combine(folder.Path, name));
        }

        Assert.Throws<InvalidOperationException>(() => new Baker { BeforeName = _ => throw new InvalidOperationException() }.Run(project, Plan(project, folder), PlayOptions.Usual, _ => { }, Token, []));
        Assert.Equal(["a.fx", "p.pmd", "作品.emm", "作品.pmm", "記録"], FolderState.Names(folder.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Texts_ManyNames_SayHowMany()
    {
        string[] names = [.. Enumerable.Range(1, 40).Select(i => $"n{i}")];
        foreach (var text in new Func<string>[] { () => Texts.BakeMotionTooLarge(names, 1, 1), () => Texts.BakeParentsStay(names), () => Texts.BakeIsThere(names), () => Texts.BakeBonesNotInProject("m", names) })
        {
            Assert.Contains("など、全部で40個", text());
            Assert.Contains("and others, 40 in all", Speech.In(Language.English, text));
        }

        Assert.DoesNotContain("全部で", Texts.BakeParentsStay(names[..3]));

        // What the name in the middle of the others is.
        Assert.Contains("大きすぎるモデル: 「初音ミク」。モーションの代わりに", Texts.BakeMotionTooLarge(["初音ミク"], 1, 1));
        Assert.Contains("Too large: \"Miku\". Please", Speech.In(Language.English, () => Texts.BakeMotionTooLarge(["Miku"], 1, 1)));
    }

    /// <summary>The list of effects of the project that is replaced must not come to the baked one, which has none.</summary>
    [Fact]
    public void Bake_ListOfAnotherProject_IsEmptied()
    {
        using var folder = new TempFolder();
        var project = Work(folder, hasEffects: false);
        folder.Write(Written[1], EmmOf(@"C:\other.pmx", @"C:\other.fx"));
        var plan = Plan(project, folder, hasMotions: false);
        Assert.Equal(In(folder, Written[1]), Check(project, plan).Replaced);
        var result = Run(project, plan, replaces: true);
        IsDone(result);
        Assert.Equal(In(folder, Written[..2]), result.Files);
        var list = ReadEmm(result.Files[1]);
        Assert.Empty(list.Objects);
        Assert.Empty(Assert.Single(list.Tabs).Entries);
        Assert.DoesNotContain(FolderState.Names(folder.Path), name => name.EndsWith(".bak", StringComparison.Ordinal));
    }

    /// <summary>What nobody expects comes out, and leaves nothing either.</summary>
    [Fact]
    public void Bake_FaultOfTheProgram_LeavesNothing()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var before = FolderState.Names(folder.Path);
        Assert.Throws<InvalidOperationException>(() => Run(project, Plan(project, folder), _ => throw new InvalidOperationException()));
        Assert.Equal(before, FolderState.Names(folder.Path));
        var result = Run(project, Plan(project, folder), _ => throw new OutOfMemoryException());
        Assert.Equal((BakeEnd.Failed, Texts.BakeWithoutMemory), (result.End, result.Error));
        Assert.Equal(before, FolderState.Names(folder.Path));
    }

    // ---- What is looked at before ----

    private static void IsRefused(Project project, BakePlan plan, string because, PlayOptions? options = null)
    {
        var check = Check(project, plan, options);
        Assert.NotNull(check.Refusal);
        Assert.Contains(because, check.Refusal);
        Assert.True(check is { Replaced.IsEmpty: true, Notes.IsEmpty: true });

        // Whoever has not asked before hears the same.
        var result = Run(project, plan, _ => Assert.Fail("It has begun."), replaces: true, options: options);
        Assert.Equal((BakeEnd.Failed, check.Refusal), (result.End, result.Error));
        Assert.Empty(result.Files);

        // Unless the name of a file is the reason, which is another one in English.
        Assert.False(Speech.In(Language.English, () => Check(project, plan, options).Refusal) is { } english && Speech.HasJapanese(english));
    }

    [Fact]
    public void Check_Off_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Work(folder, mode: PhysicsNumber.Off);
        IsRefused(project, Plan(project, folder), "「常に演算」か「オン/オフモード」を選んで");
    }

    /// <summary>Another mode would not help there: the swing is in the keys, and the original has to be baked anew.</summary>
    [Fact]
    public void Check_AlreadyBaked_SaysSo()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        IsDone(Run(project, Plan(project, folder, hasMotions: false)));
        var baked = ProjectFiles.Open(Path.Combine(folder.Path, "作品_ベイク.pmm"));
        Assert.Equal(0, baked.Document.Settings.PhysicsMode);
        var plan = Plan(baked, folder) with { Pmm = Path.Combine(folder.Path, "また.pmm") };
        IsRefused(baked, plan, "ベイク済みの作品です。");
        Assert.DoesNotContain("オン/オフモード", Check(baked, plan).Refusal);
    }

    [Fact]
    public void Check_OffButOnWhilePlaying_IsNot()
    {
        using var folder = new TempFolder();
        var project = Work(folder, models: 1, mode: PhysicsNumber.Off);
        var options = PlayOptions.Usual with { OnOffWhilePlaying = true };
        Assert.Null(Check(project, Plan(project, folder), options).Refusal);
        var result = Run(project, Plan(project, folder), options: options);
        IsDone(result);
        Assert.Empty(result.Warnings);
        var turns = ReadVmd(result.Files[^1]).Bones[0].Keys.Select(k => k.Turn).ToArray();
        Assert.Contains(turns, turn => MathF.Abs(turn.Z) > 0.05f);
    }

    [Fact]
    public void Check_WhatCannotBe_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var plan = Plan(project, folder);
        Assert.Null(Check(project, plan).Refusal);
        IsRefused(project, plan with { Last = -1 }, "0から600000まで");
        IsRefused(project, plan with { Last = KeyEdits.LastFrame + 1 }, "0から600000まで");
        IsRefused(project, plan with { Models = [] }, "ベイクするモデル");
        IsRefused(project, plan with { Pmm = null, MotionFolder = null }, "出す物");
        IsRefused(project, plan with { Pmm = Path.Combine(folder.Path, Written[2]) }, ".pmm");
        IsRefused(project, plan with { Pmm = Path.Combine(folder.Path, "a.emm") }, ".pmm");
        IsRefused(project, plan with { MotionFolder = Path.Combine(folder.Path, "ない") }, "ない」がありません");
        IsRefused(project, plan with { Pmm = Path.Combine(folder.Path, "ない", "a.pmm") }, "フォルダーがありません");
        var body = Made(PhysicsNumber.One, (Hair(), Shake));
        IsRefused(body, plan with { Models = [] }, "ベイクできるモデルがありません");
        IsRefused(Made(PhysicsNumber.One, (Hair(), Shake), (Hair(1), Shake)), plan with { Models = [0, 1] }, "「m0」はベイクできません");
    }

    /// <summary>Whatever way is written there, and also when it is only the list of effects.</summary>
    [Fact]
    public void Check_OverTheProject_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var plan = Plan(project, folder);
        IsRefused(project, plan with { Pmm = project.File }, "開いている作品");
        IsRefused(project, plan with { Pmm = Path.Combine(folder.Path, "x", "..", "作品.PMM") }, "開いている作品");

        // The .emm of another name is the one of the project.
        var link = Path.Combine(folder.Path, "別.emm");
        Assert.True(CreateHardLinkW(link, Path.Combine(folder.Path, "作品.emm"), 0));
        IsRefused(project, plan with { Pmm = Path.ChangeExtension(link, ".pmm") }, "別.emm");
        Assert.True(File.Exists(project.File));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string name, string file, nint security);

    [Fact]
    public void Check_ReadOnly_IsRefusedBeforeTheWork()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        File.SetAttributes(folder.Write(Written[3], [1]), FileAttributes.ReadOnly);
        IsRefused(project, Plan(project, folder), Written[3]);
    }

    private static Project Long(int models, params int[] swinging) => Made(PhysicsNumber.One, [.. Enumerable.Range(0, models).Select(_ => (Hair(swinging), (Action<ProjectModel>)Shake))]);

    [Fact]
    public void Check_TooLongForMotion_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Long(1, 1, 2, 3);
        var plan = Plan(project, folder, last: 500_000);
        IsRefused(project, plan, "ベイクした作品（PMM）で渡して");
        Assert.Contains("「m0」", Check(project, plan).Refusal);
        Assert.Null(Check(project, plan with { MotionFolder = null }).Refusal);
        Assert.Null(Check(project, plan with { Last = 390_000 }).Refusal);
    }

    /// <summary>Such a one could be written, but not opened again.</summary>
    [Fact]
    public void Check_TooLongForProject_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Long(6, 1, 2, 3);
        IsRefused(project, Plan(project, folder, last: KeyEdits.LastFrame, hasMotions: false), "作品（PMM）が大きくなりすぎます");
        Assert.Null(Check(project, Plan(project, folder, last: 500_000, hasMotions: false)).Refusal);
    }

    [Fact]
    public void Check_TooLongForMemory_IsRefused()
    {
        using var folder = new TempFolder();
        var project = Long(23, 1, 2);
        var plan = Plan(project, folder, last: KeyEdits.LastFrame) with { Pmm = null };
        IsRefused(project, plan, "メモリー");
        Assert.Null(Check(project, plan with { Models = [.. plan.Models.Take(22)] }).Refusal);
    }

    [Fact]
    public void Check_Notes()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        var (whole, plan) = (Plan(project, folder, last: 60, hasMotions: false), Plan(project, folder, last: 60));

        // Only how large it gets.
        Assert.Contains("作品（PMM）は約1MB増えます。", Assert.Single(Check(project, whole).Notes));
        Assert.DoesNotContain("VMD", Check(project, whole).Notes[0]);
        Assert.Contains("モーション（VMD）は、合わせて約1MBです。", Assert.Single(Check(project, plan).Notes));
        Assert.DoesNotContain("増えます", Check(project, plan with { Pmm = null }).Notes[0]);

        Assert.Contains(Check(project, whole with { Last = 59 }).Notes, note => note.Contains("フレーム 60 まで続きます") && note.Contains("フレーム 59 より後"));
        Assert.Contains(Texts.BakeOthersChange, Check(project, whole with { Models = [1] }).Notes);

        // A range that ends one frame behind the last key is usual, as in the sample of MMD: that is no news.
        Assert.DoesNotContain(Check(PlayedTo(61), whole).Notes, note => note.Contains("まで続きます"));
        Assert.Contains(Check(PlayedTo(62), whole).Notes, note => note.Contains("フレーム 62 まで続きます") && note.Contains("フレーム 60 より後"));
        Assert.Contains(Check(PlayedTo(61), whole with { Last = 59 }).Notes, note => note.Contains("フレーム 60 まで続きます"));
        var sample = SwingTests.Load("sample2");
        Assert.Equal(sample.LastFrame + 1, PlayRange.Of(sample).Last);
        Assert.Single(Check(sample, BakePlan.Of(sample) with { Pmm = whole.Pmm }).Notes);

        Project PlayedTo(int end) => project.With(project.Document with { Settings = project.Document.Settings with { PlayTo = end } });

        // One that cannot be chosen is none that was left out.
        var some = Made(PhysicsNumber.One, (Hair(), Shake), (Hair(1), Shake));
        Assert.Single(Check(some, whole with { Models = [1] }).Notes);
    }

    /// <summary>In both languages, and with the names.</summary>
    [Fact]
    public void Check_NotesOfModels()
    {
        using var folder = new TempFolder();
        var alike = Hair(1, 2);
        (alike.Bones[1].Name, alike.Bones[2].Name) = ("左スカート前の先一", "左スカート前の先二");
        var project = Made(PhysicsNumber.One, (Hair(1), Shake), (alike, model =>
        {
            Shake(model);
            model.Display(0, parents: (null, new Parent(0, 1)));
        }));
        var plan = Plan(project, folder, last: 60);
        var notes = Check(project, plan).Notes;
        Assert.Equal(3, notes.Length);
        Assert.Contains(notes, note => note.StartsWith("モデル「m1」のモーション: ") && note.Contains("左スカート前の先二") && note.Contains("作品（PMM）で渡すと"));
        Assert.Contains(notes, note => note.Contains("外部親は、モーション（VMD）に入りません") && note.Contains("「m1」") && !note.Contains("「m0」"));
        Assert.All(Speech.In(Language.English, () => Check(project, plan).Notes), note => Assert.False(Speech.HasJapanese(note.Replace("左スカート前の先", "")), note));

        // Nobody hears of that who writes no motion.
        Assert.Single(Check(project, plan with { MotionFolder = null }).Notes);

        // Of a bone that the project does not have, or no more, nobody can have a key.
        var other = Hair(1, 2);
        other.Bones[2].Name = "新しい髪";
        var document = WithModel(project.Document, 0, m => m with { Data = other });
        project = Project.Create(project.File, document, new AssetLocator(folder.Path, project.File));
        Assert.Contains(Check(project, plan).Notes, note => note.Contains("モデル「m0」") && note.Contains("1本") && note.Contains("「新しい髪」"));
    }

    [Fact]
    public void Choices_WithoutFile_SaysWhy()
    {
        var other = Hair(1);
        other.Bones[1].Name = "新しい髪";
        var document = Made(PhysicsNumber.One, (Hair(1, 2), Shake), (Hair(1), Shake), (Hair(), Shake), (Hair(1), Shake)).Document;
        document = WithModel(WithModel(document, 1, m => m with { Data = null }), 3, m => m with { Data = other });
        var choices = Baker.ChoicesOf(document);
        Assert.Equal([(0, "m0", 2, null), (1, "m1", 0, Texts.BakeWithoutFile), (2, "m2", 0, Texts.BakeWithoutSwing), (3, "m3", 0, Texts.BakeWithoutPlace)], choices.Select(c => (c.Model, c.Name, c.Bones, c.WhyNot)));
    }

    [Fact]
    public void Names_TwoAlike_AndForbiddenLetters()
    {
        var document = Long(6, 1).Document;
        foreach (var (i, name) in new[] { "a:b", "A:b", "a:b(2)", "c", new string('長', 10) + "?", "a_b" }.Index())
        {
            document = WithModel(document, i, m => m with { Name = name });
        }

        Assert.Equal(["作品_a_b_ベイク.vmd", "作品_A_b(2)_ベイク.vmd"], Baker.MotionNamesOf(@"C:\x\作品.pmm", document, [0, 1]));
        Assert.Equal(["作品_a_b_ベイク.vmd", "作品_A_b(2)_ベイク.vmd", "作品_a_b(2)(2)_ベイク.vmd", "作品_c_ベイク.vmd", $"作品_{new string('長', 10)}__ベイク.vmd", "作品_a_b(3)_ベイク.vmd"],
            Baker.MotionNamesOf("作品.pmm", document, [0, 1, 2, 3, 4, 5]));

        // Long names are cut, and two that are then alike are not one.
        var names = Baker.MotionNamesOf(new string('長', 250), document, [0, 3]);
        Assert.All(names, name => Assert.InRange(name.Length, 1, 255));
        Assert.Equal(2, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(names, name => Assert.EndsWith("_ベイク.vmd", name));
    }

    /// <summary>The names of models can have what no file has.</summary>
    [Fact]
    public void Bake_ForbiddenLetters_AreWritten()
    {
        using var folder = new TempFolder();
        var project = Work(folder);
        project = project.With(WithModel(WithModel(project.Document, 0, m => m with { Name = "a:b" }), 1, m => m with { Name = "a:b" }));
        var result = Run(project, Plan(project, folder) with { Pmm = null });
        IsDone(result);
        Assert.Equal(In(folder, "作品_a_b_ベイク.vmd", "作品_a_b(2)_ベイク.vmd"), result.Files);
        Assert.All(result.Files, file => Assert.Equal("a:b", ReadVmd(file).ModelName));
    }
}
