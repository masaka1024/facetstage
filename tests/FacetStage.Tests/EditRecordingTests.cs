using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using Xunit.Sdk;
using PmmWriter = FacetStage.Formats.PmmWriter;

namespace FacetStage.Tests;

/// <summary>What the recordings of MMD's editing start from, and how tests find them. What MMD made of them is compared where the editing itself is tested.</summary>
public sealed class EditRecordingTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    public static TheoryData<string> Names => [.. EditRecipes.All.Select(r => r.Name)];

    private static readonly Lazy<(string Folder, List<EditScene> Scenes)?> Written = new(() =>
    {
        if (TestPaths.Edit is null || !Directory.Exists(Path.Combine(TestPaths.Edit, "..", "MMD_記録用")))
        {
            return null;
        }

        var output = TempFolder.UntilTheEnd("edit");
        var folders = Folders.ForEditing(output);
        EditFiles.Write(folders);
        return (output, EditScenes.Create(folders, Path.Combine(output, EditFiles.Parts, NamesModel.File)));
    });

    private static (string Folder, List<EditScene> Scenes) All()
    {
        Assert.SkipUnless(Written.Value is not null, "記録用のMMDの写し（testdata.json の edit の隣の MMD_記録用）がありません。");
        return Written.Value!.Value;
    }

    private static PmmDocument Scene(string name) => All().Scenes.Single(s => s.Name == name).Document;

    [Fact]
    public void Missing_IsASkipWithTheName()
    {
        byte[] project = Encoding.ASCII.GetBytes("no project");
        Assert.Contains("「delete」", Skipped(() => EditRecordings.Get(null, "delete")));
        Assert.Contains("「delete」", Skipped(() => EditRecordings.StartOf(_folder.Path, "delete")));
        _folder.Write(@"delete\before.pmm", project);
        var reason = Skipped(() => EditRecordings.Get(_folder.Path, "delete"));
        Assert.Contains("「delete」", reason);
        Assert.Contains("after.pmm", reason);

        // "delete" has one save and one behind Ctrl+Z; what is not there is named, whichever it is.
        _folder.Write(@"delete\after.pmm", project);
        Assert.Contains("after_undo.pmm", Skipped(() => EditRecordings.Get(_folder.Path, "delete")));
        _folder.Write(@"delete\after_undo.pmm", project);
        var recording = EditRecordings.Get(_folder.Path, "delete");
        Assert.Contains("after_2.pmm", Skipped(() => recording.Project("after_2")));
        Assert.Contains("a.vmd", Skipped(() => recording.Motion("a.vmd")));
        Assert.Contains("a.vpd", Skipped(() => recording.Pose("a.vpd")));

        // The files of other programs' formats are expected too.
        foreach (var file in new[] { "before", "after" })
        {
            _folder.Write($@"vmd_save_part\{file}.pmm", project);
        }

        Assert.Contains("保存した物.vmd", Skipped(() => EditRecordings.Get(_folder.Path, "vmd_save_part")));
    }

    /// <summary>Not Record.Exception, which lets a skip through, so that the test itself would be skipped.</summary>
    private static string Skipped(Func<object> get)
    {
        try
        {
            _ = get();
        }
        catch (SkipException skip)
        {
            return skip.Message;
        }

        throw new InvalidOperationException("Not skipped.");
    }

    /// <summary>A recording that is there and damaged must not look like one that is missing.</summary>
    [Fact]
    public void Damaged_Fails()
    {
        foreach (var file in new[] { "before.pmm", "after.pmm", "a.vmd" })
        {
            _folder.Write(@"column_select\" + file, [1, 2, 3]);
        }

        var recording = EditRecordings.Get(_folder.Path, "column_select");
        Assert.Throws<FormatException>(() => recording.Before);
        Assert.Throws<FormatException>(() => recording.After);
        Assert.Throws<FormatException>(() => recording.Motion("a.vmd"));
    }

    [Fact]
    public void Files_AreGiven()
    {
        var folder = All().Folder;
        var before = File.ReadAllBytes(Path.Combine(folder, "delete", "before.pmm"));
        foreach (var file in new[] { "before", "after", "after_2" })
        {
            _folder.Write($@"curve_drag\{file}.pmm", file == "after_2" ? File.ReadAllBytes(Path.Combine(folder, "vpd", "before.pmm")) : before);
        }

        _folder.Write(@"curve_drag\a.vmd", File.ReadAllBytes(Path.Combine(folder, "vmd_load", EditScenes.OtherMotion)));
        _folder.Write(@"curve_drag\a.vpd", File.ReadAllBytes(Path.Combine(folder, "vpd", EditScenes.OwnPose)));
        var recording = EditRecordings.Get(_folder.Path, "curve_drag");

        Assert.Empty(PmmCompare.Differences(recording.Before, recording.After));
        Assert.Equal(["after", "after_2"], recording.Series().Select(p => p.File));
        Assert.Equal([2, 1], recording.Series().Select(p => p.Project.Models.Length));
        Assert.Equal(5, recording.Motion("a.vmd").Bones.Length);
        Assert.Equal(2, recording.Pose("a.vpd").Morphs.Length);
    }

    /// <summary>A gap in a series, or its end, must not make a test pass on a part.</summary>
    [Fact]
    public void Series_IsWholeOrSkips()
    {
        var project = File.ReadAllBytes(Path.Combine(All().Folder, "delete", "before.pmm"));
        foreach (var file in new[] { "before", "after", "after_2", "after_4", "after_5" })
        {
            _folder.Write($@"view_buttons\{file}.pmm", project);
        }

        Assert.Contains("after_3.pmm", Reason());

        // Left out on purpose is stated in the folder, with the reason.
        _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_3.pmm: ボタンがない\r\n"));
        var recording = EditRecordings.Get(_folder.Path, "view_buttons");
        Assert.Equal(["after", "after_2", "after_4", "after_5"], recording.Series().Select(p => p.File));
        Assert.Contains("ボタンがない", Reason(() => recording.Project("after_3")));

        // More than was expected: those must be without a gap as well.
        _folder.Write(@"view_buttons\after_7.pmm", project);
        Assert.Contains("after_6.pmm", Reason());

        // All from a number on.
        File.Delete(Path.Combine(_folder.Path, "view_buttons", "after_7.pmm"));
        File.Delete(Path.Combine(_folder.Path, "view_buttons", "after_5.pmm"));
        _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_3.pmm: ボタンがない\r\nafter_5.pmm から先: 押していない"));
        Assert.Equal(["after", "after_2", "after_4"], EditRecordings.Get(_folder.Path, "view_buttons").Series().Select(p => p.File));
        _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_3.pmm から先: 4はある"));
        Assert.Throws<FormatException>(() => EditRecordings.Get(_folder.Path, "view_buttons"));

        // One that is written a little differently does not go unnoticed.
        foreach (var line in new[] { "after_5.pmmから先: 理由", "after_x.pmm から先: 理由", "after_100.pmm から先: 理由", "after_5.pmm　から先: 理由" })
        {
            _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_3.pmm: ボタンがない\r\n" + line));
            Assert.Throws<FormatException>(() => EditRecordings.Get(_folder.Path, "view_buttons"));
        }

        _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_3.pmm:"));
        Assert.Throws<FormatException>(() => EditRecordings.Get(_folder.Path, "view_buttons"));
        _folder.Write(@"view_buttons\省いた物.txt", Encoding.UTF8.GetBytes("after_2.pmm: ある物"));
        Assert.Throws<FormatException>(() => EditRecordings.Get(_folder.Path, "view_buttons"));

        // A name that no recording has is a mistake in the test.
        Assert.Throws<ArgumentException>(() => EditRecordings.Get(_folder.Path, "view_button"));

        string Reason(Func<object>? get = null) => Skipped(get ?? (() => EditRecordings.Get(_folder.Path, "view_buttons")));
    }

    /// <summary>The files on this PC, from which the recordings are or will be made.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Before_IsAProjectToStartFrom(string name)
    {
        var start = EditRecordings.StartOf(name);
        var document = start.Before;

        Assert.Empty(document.Warnings);
        Assert.Empty(PmmCheck.Problems(document));
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);

        // These two are of an earlier FacetStage, which had other names than MMD: see ProjectNameTests. Without the model they stay.
        if (name is "control_names" or "vmd_names")
        {
            Assert.NotEqual(File.ReadAllBytes(start.PathOf("before.pmm")), stream.ToArray());
            stream = new MemoryStream();
            PmmWriter.Write(stream, document with { Models = [.. document.Models.Select(m => m with { Data = null })] });
        }

        Assert.Equal(File.ReadAllBytes(start.PathOf("before.pmm")), stream.ToArray());
        Assert.Empty(PmmCompare.Differences(document, PmmFiles.Read(stream.ToArray())));

        // As it is written, not only by its name somewhere else.
        Assert.All(document.Models, m => Assert.True(m.Data is not null && File.Exists(m.File), m.File));
        Assert.All(document.Accessories, a => Assert.True(File.Exists(a.File), a.File));
        var project = ProjectFiles.Open(start.PathOf("before.pmm"));
        Assert.Equal(document.Models.Length, project.Models.Length);
        Assert.Empty(project.Warnings);

        var recipe = EditRecipes.All.Single(r => r.Name == name);
        Assert.All(recipe.Inputs.Append("手順.md"), f => start.PathOf(f));
    }

    [Fact]
    public void WrittenTwice_IsTheSame()
    {
        var folder = All().Folder;
        var first = Read();
        EditFiles.Write(Folders.ForEditing(folder));

        Assert.Equal(first, Read());

        Dictionary<string, string> Read() => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(File.ReadAllBytes(f)));
    }

    /// <summary>A recording belongs to the bytes and to the steps it was made from.</summary>
    [Theory]
    [InlineData("after.pmm")]
    [InlineData("after_undo.pmm")]
    [InlineData("保存した物.vmd")]
    [InlineData("観察.md")]
    [InlineData("省いた物.txt")]
    public void Recorded_IsNotTouched(string file)
    {
        _ = All();
        var folders = Folders.ForEditing(_folder.Path);
        EditFiles.Write(folders);
        var paste = Path.Combine(_folder.Path, "paste");
        var steps = Path.Combine(paste, "手順.md");
        var before = Path.Combine(paste, "before.pmm");
        File.WriteAllBytes(Path.Combine(paste, file), [1]);
        File.WriteAllText(steps, "old");
        File.WriteAllText(Path.Combine(_folder.Path, "delete", "手順.md"), "old");
        File.SetLastWriteTimeUtc(before, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        var done = EditFiles.Write(folders);

        Assert.Equal(["paste"], done.Where(d => !d.IsWritten).Select(d => d.Recipe.Name));
        Assert.Equal("old", File.ReadAllText(steps));
        Assert.Equal(2020, File.GetLastWriteTimeUtc(before).Year);
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(paste, file)));
        Assert.NotEqual("old", File.ReadAllText(Path.Combine(_folder.Path, "delete", "手順.md")));
    }

    /// <summary>For the case that MMD saved over it. Only with the very bytes that the recording started from, which its instructions name.</summary>
    [Fact]
    public void Before_IsRestoredOnDemand()
    {
        _ = All();
        EditFiles.Write(Folders.ForEditing(_folder.Path));
        var (before, steps) = (Path.Combine(_folder.Path, "paste", "before.pmm"), Path.Combine(_folder.Path, "paste", "手順.md"));
        var (project, text) = (File.ReadAllBytes(before), File.ReadAllText(steps));
        File.WriteAllBytes(Path.Combine(_folder.Path, "paste", "after.pmm"), [1]);
        File.WriteAllBytes(before, [2]);
        string[] restore = ["edit", "--before", "paste", _folder.Path];

        Assert.Equal(0, Motions.Program.Main(restore));
        Assert.Equal(project, File.ReadAllBytes(before));
        Assert.Equal(text, File.ReadAllText(steps));

        // Made from a project that is no longer written.
        File.WriteAllBytes(before, [2]);
        File.WriteAllText(steps, text.Replace(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(project)), new string('0', 64)));
        Assert.NotEqual(0, Motions.Program.Main(restore));
        Assert.Equal([2], File.ReadAllBytes(before));
        Assert.NotEqual(0, Motions.Program.Main(["edit", "--before", "no such", _folder.Path]));
    }

    [Fact]
    public void NamesModel_IsNotChangedUnderARecording()
    {
        _ = All();
        var folders = Folders.ForEditing(_folder.Path);
        EditFiles.Write(folders);
        var model = Path.Combine(_folder.Path, EditFiles.Parts, NamesModel.File);
        File.WriteAllBytes(model, [3]);
        EditFiles.Write(folders);
        File.WriteAllBytes(Path.Combine(_folder.Path, "vmd_names", "after.pmm"), [1]);
        File.WriteAllBytes(model, [3]);
        Assert.Contains("vmd_names", Assert.Throws<IOException>(() => EditFiles.Write(folders)).Message);
    }

    [Fact]
    public void Recipes_AreComplete()
    {
        var scenes = All().Scenes; // Here, as within Assert.All a test that is skipped counts as failed.
        var all = EditRecipes.All;
        Assert.Equal(all.Length, all.Select(r => r.Name).Distinct().Count());
        // Each project has the recording that shows what saving alone changes, and it comes first.
        Assert.All(all.GroupBy(r => r.Scene), g => Assert.Equal("control_" + g.Key, g.First(r => r.Name != "new_project").Name));
        // Behind the trial MMD starts anew: what "new" does not reset would look like the content of a new project.
        Assert.Equal("new_project", all.First(r => !r.IsTrial).Name);
        Assert.Equal(["control_bones", "register_auto_on", "paste", "pose_numbers"], all.Where(r => r.IsTrial).Select(r => r.Name));
        Assert.All(all, r =>
        {
            Assert.Equal("after", r.Saves.First());
            Assert.Equal(r.Saves.Distinct(), r.Saves);
            var text = r.Write(scenes.Single(s => s.Name == r.Scene), "");
            Assert.DoesNotContain("[", text);
            Assert.All(r.Inputs, i => Assert.Contains(i, text));
        });
    }

    /// <summary>With a selected key at 0, "from the first key" and "as they are" look the same.</summary>
    [Theory]
    [InlineData("paste", "コピー")]
    [InlineData("scene_paste", "コピー")]
    [InlineData("vmd_save_part", "保存した物.vmd")]
    [InlineData("camera_vmd", "保存した物.vmd")]
    public void FirstKey_IsNotAtZero(string name, string copies)
    {
        var steps = EditRecipes.All.Single(r => r.Name == name).Steps;
        var off = Array.FindIndex(steps, s => s.Contains("フレーム0の赤い印") && s.Contains("Shift"));
        Assert.InRange(off, 0, Array.FindIndex(steps, s => s.Contains(copies)) - 1);
    }

    /// <summary>A click on the name of a chosen bone takes it out.</summary>
    [Fact]
    public void ChosenBones_AreNotPressedToChooseThem()
    {
        string Steps(string name) => string.Join("\n", EditRecipes.All.Single(r => r.Name == name).Steps);
        Assert.Contains("押さない", Steps("parent_keep"));
        Assert.All(new[] { "首", "頭", "左髪１", "左腕", "左ひじ", "左足ＩＫ" }, b => Assert.Contains($"「{b}」", Steps("pose_numbers")));
        Assert.All(new[] { "センター", "頭", "左髪１", "左腕", "左ひじ", "左足ＩＫ" }, b => Assert.Contains($"「{b}」", Steps("undo_steps")));
    }

    /// <summary>Two keys with the same value or curve could not be told apart afterwards. Those that are the same on purpose are in the notes of the scene "batch".</summary>
    [Theory]
    [InlineData(EditScenes.Bones)]
    [InlineData(EditScenes.Models)]
    [InlineData(EditScenes.Stage)]
    [InlineData(EditScenes.Names)]
    public void Keys_AreToldApart(string scene)
    {
        var document = Scene(scene);
        foreach (var model in document.Models)
        {
            var keys = model.Bones.Where(t => t.Length > 1).SelectMany(t => t).Where(k => k.Move != default || !k.Turn.IsIdentity).ToList();
            Assert.Equal(keys.Count, keys.Select(k => (k.Move, k.Turn)).Distinct().Count());
            Assert.All(keys, k => Assert.DoesNotContain(k.Interpolation.Chunk(4), c => c is [20, 20, 107, 107]));
            Assert.Equal(keys.Count, keys.Select(k => Convert.ToHexString([.. k.Interpolation])).Distinct().Count());
        }

        Assert.Equal(document.Camera.Length, document.Camera.Select(k => (k.Distance, k.Position)).Distinct().Count());
    }

    /// <summary>In the scene "bones" each bone to be registered is in the situation that the notes name.</summary>
    [Fact]
    public void Bones_AreInEverySituation()
    {
        var model = Scene(EditScenes.Bones).Models[0];
        var frame = Scene(EditScenes.Bones).Settings.CurrentFrame;
        int[] Frames(string bone) => [.. model.Bones[model.BoneNames.IndexOf(bone)].Select(k => k.Frame)];
        PmmBoneNow Now(string bone) => model.Now.Bones[model.BoneNames.IndexOf(bone)];

        Assert.Equal(40, frame);
        Assert.True(Frames("センター")[^1] < frame);
        Assert.Contains(frame, Frames("左腕"));
        Assert.Contains(frame + 1, Frames("左ひじ"));
        Assert.All(new[] { "頭", "首", "左足ＩＫ" }, b => Assert.True(!Frames(b).Contains(frame) && Frames(b)[^1] > frame));
        Assert.Equal((false, true, false), (Now("首").IsEdited, Now("頭").IsEdited, Now("左髪１").IsEdited));
        Assert.All(new[] { "センター", "首", "頭", "左腕", "左ひじ", "左足ＩＫ", "左髪１" }, b => Assert.True(Now(b).IsSelected));
        Assert.All(new[] { "右腕", "右ひじ" }, b => Assert.True(Now(b).IsEdited && !Now(b).IsSelected));
        Assert.Contains(model.Data!.RigidBodies, b => b.Mode != 0 && model.Data.Bones[b.Bone].Name == "左髪１");

        // Pasting without the key at 0 meets keys that are there already, and one lies between two that are pasted.
        var pasted = model.Bones.Select(t => t.Where(k => k.IsSelected && k.Frame > 0).Select(k => k.Frame + frame - 10).ToArray()).ToArray();
        Assert.Equal(frame, pasted.SelectMany(p => p).Min());
        int[] Pasted(string bone) => pasted[model.BoneNames.IndexOf(bone)];
        Assert.Contains(Pasted("左腕")[0], Frames("左腕"));
        Assert.Equal([40, 47], Pasted("左肩"));
        Assert.Contains(43, Frames("左肩"));
        // The same for moving by 7: 10 and 17 go to 17 and 24.
        Assert.Contains(20, Frames("下半身"));

        // Two of one frame for the paste onto another bone, with values of their own.
        PmmBoneKey Key(string bone) => model.Bones[model.BoneNames.IndexOf(bone)].Single(k => k.Frame == 10);
        Assert.NotEqual(Key("左足ＩＫ").Turn, Key("右髪ＩＫ").Turn);
        Assert.Contains("「右髪ＩＫ」", string.Join("", EditRecipes.All.Single(r => r.Name == "paste_other_frame").Steps));

        // What comes to 0 when the column 0 goes.
        Assert.Contains(1, Frames("左足"));
        Assert.Contains(model.Morphs, t => t.Any(k => k.Frame == 0) && t.Any(k => k.Frame == 1));
        Assert.Contains(model.Display, k => k.Frame == 1);
    }

    /// <summary>A scaled key lands on one that is not selected: 30 on 25 and on 37.</summary>
    [Fact]
    public void Batch_MeetsUnselectedKeys()
    {
        var model = Scene(EditScenes.Batch).Models[0];
        var keys = model.Bones[model.BoneNames.IndexOf("首")];
        Assert.True(keys.Single(k => k.Frame == 30).IsSelected);
        Assert.All(new[] { 25, 37 }, f => Assert.False(keys.Single(k => k.Frame == f).IsSelected));
    }

    /// <summary>Tab follows the numbers or the drawing order; with three models those are two different circles.</summary>
    [Fact]
    public void Models_AreDrawnInAnotherOrder() =>
        Assert.Equal([0, 2, 1], Scene(EditScenes.Models).Models.OrderBy(m => m.DrawOrder).Select(m => (int)m.Number));

    /// <summary>A pose that is saved tells apart what is chosen, what is changed, and what is both.</summary>
    [Fact]
    public void Twist_ChosenAndChangedDiffer()
    {
        var model = Scene(EditScenes.Twist).Models[0];
        string[] Names(Func<PmmBoneNow, bool> which) => [.. model.Now.Bones.Index().Where(b => which(b.Item)).Select(b => model.BoneNames[b.Index].Text)];
        Assert.Equal(["頭", "左腕"], Names(b => b.IsSelected).Order(StringComparer.Ordinal).Reverse());
        Assert.Equal(["頭", "左腕捩"], Names(b => b.IsEdited).Order(StringComparer.Ordinal).Reverse());
    }

    /// <summary>The first selected key of the model with the names is not at 0 either.</summary>
    [Fact]
    public void Names_AreSelectedBehindZero()
    {
        var model = Scene(EditScenes.Names).Models[0];
        Assert.All(model.Bones, t => Assert.Equal([10, 20], t.Where(k => k.IsSelected).Select(k => k.Frame)));
        Assert.All(model.Morphs, t => Assert.Equal([10], t.Where(k => k.IsSelected).Select(k => k.Frame)));
    }

    /// <summary>The key of the middle is as far off the line as the notes say, seen by our own interpolation.</summary>
    [Fact]
    public void Batch_IsGradedAroundTheLine()
    {
        var model = Scene(EditScenes.Batch).Models[0];
        double Off(string bone)
        {
            var keys = model.Bones[model.BoneNames.IndexOf(bone)].Where(k => k.Frame >= 100).ToList();
            return (keys[1].Move - ((keys[0].Move + keys[2].Move) / 2)).Length();
        }

        Assert.Equal([0, 0.001, 0.01, 0.1], new[] { "左足ＩＫ", "右足ＩＫ", "左つま先ＩＫ", "右つま先ＩＫ" }.Select(b => Math.Round(Off(b), 5)));
        var selected = model.Bones.SelectMany(t => t).Where(k => k.IsSelected).Select(k => k.Frame).Distinct().Order();
        Assert.Equal([.. Enumerable.Range(10, 11), 30], selected);
    }

    [Fact]
    public void Mouse_IsRecordedAtTwoDistancesAndInLocal()
    {
        var all = EditRecipes.All.ToDictionary(r => r.Name);
        Assert.Contains("90", string.Join("", all["mouse_far"].Steps));
        Assert.Equal(EditScenes.Twist, all["mouse_local"].Scene);
        Assert.Contains("「左腕捩」", string.Join("", all["mouse_local"].Steps));
        Assert.DoesNotContain("undo_count", all.Keys);
    }

    /// <summary>The questions about names need these lengths and doubles.</summary>
    [Fact]
    public void NamesModel_HasTheHardNames()
    {
        var path = _folder.Write("a.pmx", NamesModel.Write());
        var model = ModelLoader.Load(path);
        Assert.Empty(model.Warnings);
        Assert.Equal(NamesModel.BoneNames.Select(b => b.Name), model.Bones.Select(b => b.Name));

        var written = model.Bones.Select(b => b.NameInFile.ForProject().Text).ToList();
        Assert.Equal("???", written[1]);
        Assert.Equal(written[1], written[2]);
        byte[] Bytes(int bone) => Motions.PmmWriter.Bytes(written[bone]);
        Assert.Equal([15, 16, 16, 17, 19, 19], Enumerable.Range(6, 6).Select(i => Bytes(i).Length));
        Assert.Equal(Bytes(7)[..15], Bytes(8)[..15]);
        Assert.Equal(Bytes(10)[..15], Bytes(11)[..15]);
        // Cut at the byte the name ends within a character, in the field of the bones and in that of the IK.
        Assert.NotEqual(VmdName.KeyOf(written[7], 15), VmdName.ToWrite(written[7], 15).Key);
        Assert.NotEqual(VmdName.KeyOf(NamesModel.LongIk, 20), VmdName.ToWrite(NamesModel.LongIk, 20).Key);
    }

    [Fact]
    public void DisplayFirst_IsReadLikeTheMotionsAtHand()
    {
        var motion = VmdReader.Read(new MemoryStream(File.ReadAllBytes(Path.Combine(All().Folder, "vmd_load", EditScenes.DisplayFirst))));
        Assert.Equal([false, false], Assert.Single(motion.Display).Ik.Select(i => i.IsOn));
        Assert.Contains(motion.Warnings, w => Regex.IsMatch(w, "IK|ＩＫ"));
    }
}
