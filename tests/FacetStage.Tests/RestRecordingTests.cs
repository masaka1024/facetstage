using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using Xunit.Sdk;

namespace FacetStage.Tests;

/// <summary>What the recordings of the rest of MMD start from, and whether those that are there are whole.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed partial class RestRecordingTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    public static TheoryData<string> Names => [.. RestRecipes.All.Select(r => r.Name)];

    private static readonly Lazy<string?> Written = new(() =>
    {
        if (TestPaths.Rest is null || !Directory.Exists(Path.Combine(TestPaths.Rest, "..", "MMD_記録用")))
        {
            return null;
        }

        var output = TempFolder.UntilTheEnd("rest");
        RestFolders.Write(Folders.ForRest(output));
        return output;
    });

    private static string All()
    {
        Assert.SkipUnless(Written.Value is not null, "記録用のMMDの写し（testdata.json の rest の隣の MMD_記録用）がありません。");
        return Written.Value!;
    }

    private static OutputRecipe Recipe(string name) => RestRecipes.All.Single(r => r.Name == name);

    /// <summary>The recordings on this PC. One that MMD has not made yet is skipped with its name; one that is made in part fails.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Recordings_AreComplete(string name) => Assert.Empty(RestRecordings.Get(name).Problems());

    [Fact]
    public void Missing_IsASkipAndAPartFails()
    {
        Assert.Contains("「blink」", Skipped(() => RestRecordings.Get(null, "blink")));
        Assert.Contains("「blink」", Skipped(() => RestRecordings.Get(_folder.Path, "blink")));
        Copy("blink");
        Assert.Contains("まだ記録していません", Skipped(() => RestRecordings.Get(_folder.Path, "blink")));
        Assert.Throws<ArgumentException>(() => RestRecordings.Get(_folder.Path, "blinks"));

        // As MMD may make them: everything there is right.
        foreach (var file in Recipe("blink").Expected)
        {
            Make("blink", file);
        }

        Assert.Empty(Problems("blink"));

        File.Delete(Path.Combine(_folder.Path, "blink", "blink_twice.vmd"));
        Assert.Equal(["blink_twice.vmd がありません"], Problems("blink"));
        _folder.Write(@"blink\blink_twice.vmd", Motion(File.ReadAllBytes(Path.Combine(_folder.Path, "blink", "blink_twice.pmm")), leaveOut: 1));
        Assert.StartsWith("blink_twice.vmd: ", Assert.Single(Problems("blink")));
        Save("blink", "blink_twice", "before", ("まばたき", [(5, 1), (9, 0)]));
        Assert.Contains(Problems("blink"), p => p.StartsWith("blink_twice.pmm: ", StringComparison.Ordinal) && p.Contains(" 2 個", StringComparison.Ordinal));
        _folder.Write(@"blink\blink_twice.vmd", [1, 2]);
        Assert.Contains(Problems("blink"), p => p.StartsWith("blink_twice.vmd: 読めません", StringComparison.Ordinal));
        _folder.Write(@"blink\窓_まばたき.png", GridPicture.Bmp(White()));
        Assert.Contains(Problems("blink"), p => p.StartsWith("窓_まばたき.png: 1色だけ", StringComparison.Ordinal));
    }

    [Fact]
    public void WrongSongs_AreNoticed()
    {
        Copy("lips");
        (string, (int, float)[])[] vowels = [("あ", Song(12, 320))];
        Save("lips", "vowels", "before", vowels);
        Assert.Empty(Of("vowels"));
        Save("lips", "vowels_again", "before", vowels);
        Assert.Empty(Of("vowels_again"));

        // The song before it, a song that ends elsewhere, and one with too few keys. Those on the frame 0 do not count: every row has one.
        Save("lips", "sounds", "before", vowels);
        Assert.Contains(Of("sounds"), p => p.Contains("vowels.pmm と同じ", StringComparison.Ordinal));
        Save("lips", "sounds", "before", ("あ", Song(120, 700)));
        Assert.Contains(Of("sounds"), p => p.Contains("フレーム700", StringComparison.Ordinal));
        Save("lips", "vowels", "before", ("あ", Song(11, 320)));
        Assert.Contains(Of("vowels"), p => p.Contains(" 11 個", StringComparison.Ordinal));

        // Nothing was registered.
        Save("lips", "gaps", "before");
        Assert.Contains(Of("gaps"), p => p.Contains("before.pmm と同じ", StringComparison.Ordinal));

        // The motion counts from its first selected key; but it must be that of the same state.
        Save("lips", "pre2", "before", ("あ", Song(13, 380)), ("い", [(70, 1)]));
        Assert.Empty(Of("pre2"));
        _folder.Write(@"lips\pre2.vmd", File.ReadAllBytes(Path.Combine(_folder.Path, "lips", "vowels.vmd")));
        Assert.Contains(Of("pre2"), p => p.Contains("pre2.pmm とキーが違います", StringComparison.Ordinal));

        List<string> Of(string file) => [.. Problems("lips").Where(p => p.StartsWith(file + ".", StringComparison.Ordinal) && !p.EndsWith(" がありません", StringComparison.Ordinal))];
        static (int, float)[] Song(int keys, int last) => [.. Enumerable.Range(0, keys).Select(i => (last - (keys - 1 - i), (i % 2) + 0.5f))];
    }

    [Fact]
    public void ShiftsAndDeletionsWithoutEffect_AreNoticed()
    {
        Copy("lips");
        var keys = RestScenes.ShiftKeys;
        foreach (var name in new[] { "shift_plus", "lips_deleted" })
        {
            // Only the numbers MMD changes by itself would tell it from the project it began with.
            Save("lips", name, "before_7");
            Assert.Contains(Problems("lips"), p => p.StartsWith(name + ".pmm: ", StringComparison.Ordinal) && p.Contains("変わるはずの所が同じです", StringComparison.Ordinal));
        }

        Save("lips", "shift_plus", "before_7", [.. keys.GroupBy(k => k.Morph).Where(g => g.Key is "あ" or "い" or "ん").Select(g => (g.Key, g.Select(k => (k.Frame + 10, k.Weight)).ToArray()))]);
        Assert.DoesNotContain(Problems("lips"), p => p.StartsWith("shift_plus.", StringComparison.Ordinal));
        Save("lips", "shift_minus", "before_7", [.. keys.GroupBy(k => k.Morph).Where(g => g.Key is "あ" or "い" or "ん").Select(g => (g.Key, g.Select(k => (k.Frame + 10, k.Weight)).ToArray()))]);
        Assert.Contains(Problems("lips"), p => p.StartsWith("shift_minus.pmm: ", StringComparison.Ordinal) && p.Contains("shift_plus.pmm と同じ", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingRuns_AreNoticed()
    {
        Copy("noise");
        var names = RestParts.NoiseLevels.Select(l => RestParts.Noise(l.Name)).ToList();
        var films = names.SelectMany(n => Enumerable.Repeat(Run(n, RestScenes.NoiseLast, 1), 2)).ToList();
        Assert.Empty(Of("noise", films));

        // One film missing, two in the wrong order, one that began late, one with a gap.
        Assert.Contains(Of("noise", [.. films.Take(3), .. films.Skip(4)]), p => p.Contains(names[1], StringComparison.Ordinal));
        Assert.NotEmpty(Of("noise", [.. films.Skip(2), .. films.Take(2)]));
        Assert.NotEmpty(Of("noise", [.. films.Take(11), films[11].Skip(1)]));
        Assert.NotEmpty(Of("noise", [.. films.Take(11), films[11].Where(f => f.Number != 300)]));

        Copy("rate60");
        IEnumerable<MotionFrame> slow = Run(RestParts.Pendulum, 300, 1), fast = Run(RestParts.Pendulum, 300, 0.5f);
        Assert.Empty(Of("rate60", [slow, fast, fast, fast]));
        Assert.Contains(Of("rate60", [slow, fast, fast]), p => p.Contains(RestParts.Pendulum, StringComparison.Ordinal));
        Assert.NotEmpty(Of("rate60", [slow, slow, fast, fast]));
        Assert.NotEmpty(Of("rate60", [slow, fast, fast, fast.Take(300)]));
        Assert.NotEmpty(Of("rate60", [slow, fast, fast, fast.Take(500)]));
        Assert.NotEmpty(Of("rate60", [slow, fast, fast, fast.Skip(100)]));

        List<string> Of(string name, IEnumerable<IEnumerable<MotionFrame>> runs)
        {
            using var file = new MemoryStream();
            var writer = new MotionLogWriter(file);
            foreach (var frame in runs.SelectMany(r => r))
            {
                writer.Write(frame);
            }

            _folder.Write($@"{name}\run\motion.bin", file.ToArray());
            return [.. Problems(name).Where(p => p.StartsWith(@"run\motion.bin: ", StringComparison.Ordinal))];
        }

        static IEnumerable<MotionFrame> Run(string model, int last, float step)
        {
            var state = new MotionModelState(new MotionModel(@"C:\x\" + model, [], []), 0, 0, true, [], []);
            return Enumerable.Range(0, (int)(last / step) + 1).Select(i => new MotionFrame(i * step / 30, i * step / 30, null, null, [state], []));
        }
    }

    /// <summary>With a model selected, MMD's pictures have no edges at all; and what is switched off for one picture is on again for the next.</summary>
    [Fact]
    public void Wires_AreComparedInTheSameState()
    {
        var steps = Recipe("look").Steps;
        var edge = steps.Single(s => s.Files.Any(f => f.Name == "wire_no_edge.png")).Text;
        Assert.True(edge.IndexOf("エッジ太さ", StringComparison.Ordinal) < edge.IndexOf("ｶﾒﾗ･照明･ｱｸｾｻﾘ」に戻す", StringComparison.Ordinal));
        Assert.Contains("「ｶﾒﾗ･照明･ｱｸｾｻﾘ」に戻す", steps.Single(s => s.Files.Any(f => f.Name == "wire_no_ground.png")).Text);
        Assert.DoesNotContain(steps, s => s.Text.Contains("221", StringComparison.Ordinal) && s.Text.Contains("279", StringComparison.Ordinal));
        Assert.Equal("wire_on.png", Recipe("look").Expected.Single(f => f.Name == "wire_again.png").Like);
    }

    /// <summary>A motion counts from its first selected key, so it does not tell the frames.</summary>
    [Fact]
    public void Motions_HaveTheirProject() => Assert.All(RestRecipes.All.SelectMany(r => r.Expected.Where(f => f.Kind == ".vmd").Select(f => (r, f))), x =>
    {
        Assert.Equal(Path.ChangeExtension(x.f.Name, ".pmm"), x.f.KeysOf);
        Assert.NotEmpty(x.r.Expected.Single(f => f.Name == x.f.KeysOf).Changes!);
    });

    [Fact]
    public void WrongMarksAndModels_AreNoticed()
    {
        Copy("look");
        _folder.Write(@"look\メニュー_初め.txt", "*298"u8.ToArray());
        _folder.Write(@"look\メニュー_終わり.txt", " 298"u8.ToArray());
        Assert.Contains(Problems("look"), p => p.StartsWith("メニュー_終わり.txt: ", StringComparison.Ordinal) && p.Contains("と違います", StringComparison.Ordinal));
        _folder.Write(@"look\メニュー_終わり.txt", "*298"u8.ToArray());
        Assert.DoesNotContain(Problems("look"), p => p.StartsWith("メニュー_終わり.txt: ", StringComparison.Ordinal));

        Copy("extend");
        _folder.Write(@"extend\モデル\pmd_same.pmd", SmallPmd.WriteEdited());
        _folder.Write(@"extend\モデル\pmd_name.pmd", SmallPmd.WriteEdited());
        _folder.Write(@"extend\モデル\pmx_same.pmx", [1, 2, 3]);
        var problems = Problems("extend");
        Assert.DoesNotContain(problems, p => p.Contains("pmd_same.pmd: ", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith(@"モデル\pmd_name.pmd: ", StringComparison.Ordinal) && p.Contains("と同じです", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith(@"モデル\pmx_same.pmx: 読めません", StringComparison.Ordinal));

        // The model that is edited must stay as it was.
        _folder.Write(@"extend\モデル\edited.pmd", [1]);
        Assert.Contains(Problems("extend"), p => p.StartsWith(@"モデル\edited.pmd: ", StringComparison.Ordinal) && p.Contains("上書き", StringComparison.Ordinal));

        // The recorder saw too few frames.
        Copy("noise");
        _folder.Write(@"noise\run\done.txt", "failures=0\r\nframes=100\r\n"u8.ToArray());
        Assert.Contains(Problems("noise"), p => p.StartsWith(@"run\done.txt: ", StringComparison.Ordinal) && p.Contains("100 枚", StringComparison.Ordinal));
    }

    /// <summary>MMD goes on with the model that it has written. The project saved after that must name the last one, and no other; all other projects must keep theirs.</summary>
    [Fact]
    public void ModelThatWasWritten_IsTheOneOfTheProject()
    {
        Copy("extend");
        const string last = @"モデル\pmd_body_added.pmd";
        Assert.Empty(After("extend", "after_edit", last));
        foreach (var other in new[] { RestScenes.EditedPmd, @"モデル\pmd_body_more.pmd", @"モデル\miku_same.pmd", "pmd_body_added.pmd", @"モデル\x_pmd_body_added.pmd" })
        {
            Assert.Contains("pmd_body_added.pmd ではありません", Assert.Single(After("extend", "after_edit", other)));
        }

        // Another model beside the right one.
        Assert.Contains("pmd_body_added.pmd ではありません", Assert.Single(After("extend", "after_edit", last, last)));

        Copy("blink");
        Assert.Contains("before.pmm と、モデルかアクセサリが違います", Assert.Single(After("blink", "blink", last)));
        Assert.Equal(["after_edit.pmm"], RestRecipes.All.SelectMany(r => r.Expected).Where(f => f.Switched is not null).Select(f => f.Name));

        List<string> After(string recording, string name, params string[] models)
        {
            var document = PmmFiles.Read(File.ReadAllBytes(Path.Combine(_folder.Path, recording, "before.pmm")));
            document = document with { Models = [.. models.Select((m, i) => document.Models[0] with { Number = i, File = Path.Combine(_folder.Path, recording, m) })], Settings = document.Settings with { Ranges = [.. models.Select((_, i) => (i, 3))] } };
            using var stream = new MemoryStream();
            Formats.PmmWriter.Write(stream, document);
            _folder.Write($@"{recording}\{name}.pmm", stream.ToArray());
            return [.. Problems(recording).Where(p => p.StartsWith(name + ".pmm", StringComparison.Ordinal) && !p.Contains("表情のキーが", StringComparison.Ordinal) && !p.Contains("と同じ", StringComparison.Ordinal))];
        }
    }

    [Fact]
    public void Questions_AreAllAsked()
    {
        var asked = RestRecipes.All.SelectMany(r => r.Steps).SelectMany(s => s.Answers).Select(a => a.Question).ToHashSet();
        Assert.Equal(RestRecipes.Questions.Keys.Order(), asked.Order());

        // The nine groups of the plan, each with a recording of its name.
        Assert.Empty(new[] { "look", "windows", "lips", "blink", "bodies", "noise", "rate60", "extend", "english" }.Except(RestRecipes.All.Select(r => r.Name)));
        Assert.Equal(["look", "lips"], RestRecipes.All.Where(r => r.IsTrial).Select(r => r.Name));
        Assert.Equal(["look", "lips"], RestRecipes.All.Take(2).Select(r => r.Name));
        Assert.All(RestRecipes.All, r => Assert.Equal(r.Expected.Count(), r.Expected.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()));
        Assert.All(RestRecipes.All, r => Assert.All(r.Expected, f => Assert.Empty(f.Unlike.Append(f.Like).Append(f.KeysOf).OfType<string>().Except(r.Expected.Select(e => e.Name)).Except(r.Steps.Where(s => s.Opens is not null).Select(s => s.Opens + ".pmm")))));
    }

    /// <summary>What a recording changes in MMD itself must not reach the next one.</summary>
    [Fact]
    public void Settings_DoNotReachAnotherRecording()
    {
        var all = RestRecipes.All;
        Assert.Equal("kept", all[^1].Name);
        Assert.All(all.Where(r => r.Disturbs.Length > 0 || r.IsArmed || r.Name is "english" or "extend"), r => Assert.NotNull(r.Start));
        var last = all.Index().Where(r => r.Item.IsArmed).Max(r => r.Index);
        Assert.NotNull(all[last + 1].Start);

        // Whatever shows itself outside of MMD's own window is marked where it is done.
        foreach (var step in all.SelectMany(r => r.Steps))
        {
            Assert.True(!Windows().IsMatch(step.Text) || step.Disturbs is not null, step.Text);
        }

        // The user's mouse is never taken.
        Assert.DoesNotContain(all, r => r.Name == "windows_mouse");
        Assert.Contains(RestRecipes.Whole, Recipe("windows_full").Disturbs);
        Assert.Contains(RestRecipes.Plays, Recipe("rate60").Disturbs);
    }

    [Fact]
    public void Texts_NameWhatIsThere()
    {
        var folder = All();
        var list = File.ReadAllText(Path.Combine(folder, "一覧.md"));
        Assert.All(RestRecipes.Questions, q => Assert.Contains($"| {q.Key} | {q.Value} | `", list));

        // What the user has to know before, and what is put back when it is stopped.
        Assert.All(new[] { "このPCを使えない", "知らせの音", "画面に出る物", "途中で止めたいとき", "`arm=0`", "`record.now`", "最前列（281）を切り", "`Stop-Mmd`", "`Restore-Settings`", "解像度" }, t => Assert.Contains(t, list));
        Assert.DoesNotContain("windows_mouse", list);
        Assert.Contains("縁を手で引いた", File.ReadAllText(Path.Combine(folder, "見る点.md")));
        Assert.Contains("元のMMDの答えにしない", File.ReadAllText(Path.Combine(folder, "windows_full", "手順.md")));

        foreach (var recipe in RestRecipes.All)
        {
            var steps = File.ReadAllText(Path.Combine(folder, recipe.Name, "手順.md"));
            Assert.Equal(recipe.Disturbs.Length > 0, steps.Contains("【使う人の画面に出る記録", StringComparison.Ordinal));
            Assert.Contains($"| `{recipe.Name}` |", list);
            foreach (Match song in Songs().Matches(steps))
            {
                Assert.True(File.Exists(Path.Combine(folder, OutputParts.Folder, song.Value)), song.Value);
            }

            Assert.DoesNotContain(folder, steps, StringComparison.OrdinalIgnoreCase);
        }

        Assert.All(LipSongs.All, s => Assert.Contains(s.File, File.ReadAllText(Path.Combine(folder, "lips", "手順.md"))));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Before_IsAProjectToStartFrom(string name)
    {
        var folder = All();
        var opened = Recipe(name).Steps.Select(s => s.Opens).OfType<string>().Distinct().Order().ToList();
        var files = Directory.GetFiles(Path.Combine(folder, name), "*.pmm");
        Assert.Equal(opened, files.Select(Path.GetFileNameWithoutExtension).Order());
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file);
            var document = PmmFiles.Read(bytes);
            using var again = new MemoryStream();
            Formats.PmmWriter.Write(again, document);
            Assert.Equal(bytes, again.ToArray());

            // The frames in a second are only there with it.
            Assert.Equal(name is "rate60" or "windows" or "windows_full" or "kept" || (name, Path.GetFileName(file)) == ("look", "before_3.pmm"), document.Settings.ShowsInformation);

            // No sound may come out of any of them.
            Assert.Equal("", document.Settings.SoundFile.Text);
            Assert.All(document.Models.Select(m => m.File).Concat(document.Accessories.Select(a => a.File)), f => Assert.True(File.Exists(f), f));
            Assert.Empty(ProjectFiles.Open(file).Warnings.Where(w => !w.Contains("背景", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public void WrittenTwice_IsTheSame()
    {
        var first = Read();
        RestFolders.Write(Folders.ForRest(All()));
        Assert.Equal(first, Read());

        static Dictionary<string, string> Read() =>
            Directory.EnumerateFiles(All(), "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));
    }

    [Fact]
    public void Recorded_IsNotTouchedAndBeforeIsRestored()
    {
        _ = All();
        Assert.NotEqual(0, Motions.Program.Main(["rest", "--before", "extend", _folder.Path]));
        Assert.Equal(0, Motions.Program.Main(["rest", _folder.Path]));
        var files = new[] { "before.pmm", RestScenes.EditedPmd, RestScenes.EditedPmx }.Select(f => Path.Combine(_folder.Path, "extend", f)).ToList();
        var bytes = files.Select(File.ReadAllBytes).ToList();
        _folder.Write(@"extend\モデル\pmd_same.pmd", [1]);
        files.ForEach(f => File.WriteAllBytes(f, [1]));

        Assert.Equal(["extend"], RestFolders.Write(Folders.ForRest(_folder.Path)).Where(d => !d.IsWritten).Select(d => d.Recipe.Name));
        Assert.All(files, f => Assert.Equal([1], File.ReadAllBytes(f)));
        Assert.Equal(0, Motions.Program.Main(["rest", "--before", "extend", _folder.Path]));
        Assert.Equal(bytes, files.Select(File.ReadAllBytes));
    }

    [Fact]
    public void Models_HaveWhatIsAsked()
    {
        RestParts.Write(_folder.Path);
        var lips = Load(RestParts.Lips);
        Assert.Equal([.. RestParts.LipMorphs, .. RestParts.OtherMorphs.Select(m => m.Name)], lips.Morphs.Select(m => m.Name));
        Assert.All(lips.Morphs, m => Assert.NotEqual("", m.NameEnglish));
        Assert.All(lips.Bones, b => Assert.NotEqual("", b.NameEnglish));

        var bodies = Load(RestParts.Bodies);
        Assert.Equal(from shape in Enumerable.Range(0, 3) from mode in Enumerable.Range(0, 3) select (shape, mode), bodies.RigidBodies.Skip(1).Take(9).Select(b => ((int)b.Shape, (int)b.Mode)));
        Assert.Equal(Enumerable.Range(0, 16), bodies.RigidBodies.Skip(10).Select(b => (int)b.Group));
        Assert.All(bodies.RigidBodies.Index().Where(b => b.Item.Mode > 0), b => Assert.Contains(bodies.Joints, j => j.RigidBodyB == b.Index));

        _folder.Write("edited.pmd", SmallPmd.WriteEdited());
        var edited = Load("edited.pmd");
        Assert.Empty(edited.Warnings);
        Assert.Equal((4, 3, 2, 1), (edited.Bones.Length, edited.Morphs.Count(m => m.Panel != 0), edited.RigidBodies.Length, edited.Joints.Length));
        Assert.All(edited.Morphs.Where(m => m.Panel != 0), m => Assert.NotEmpty(m.Vertices));
        Assert.Contains(edited.Morphs, m => m.Name == SmallPmd.EditedMorph);
        Assert.Contains(edited.Bones, b => b.Name == SmallPmd.EditedBone);
        Assert.Contains(edited.RigidBodies, b => b.Name == SmallPmd.EditedBody);

        // All levels have the same model, by names of their own.
        Assert.Single(RestParts.NoiseLevels.Select(l => Convert.ToHexString(File.ReadAllBytes(Path.Combine(_folder.Path, RestParts.Noise(l.Name))))).Distinct());

        ModelData Load(string file) => ModelLoader.Load(Path.Combine(_folder.Path, file));
    }

    /// <summary>Without noise nothing may swing, or it would be counted as noise: by our own physics the weights hang still from the start, and the spring has settled within the first half.</summary>
    [Fact]
    public void Noise_StartsFromRest()
    {
        var project = ProjectFiles.Open(Path.Combine(All(), "noise", "before.pmm"));
        var physics = new ProjectPhysics(project);
        physics.Jump(0);
        var scene = project.Models[0].Model;
        var places = new List<Vector3[]>();
        for (var frame = 1; frame <= RestScenes.NoiseLast; frame++)
        {
            physics.Play(frame);
            places.Add([.. RestParts.Swings.Select(s => s.Bone).Append(RestParts.Spring).Select(b => Vector3.Transform(new Vector3(0, -6, 0), scene.Worlds[scene.IndexOf(b)]))]);
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"first {string.Join(" ", places[0])}; last {string.Join(" ", places[^1])}; most {string.Join(" ", Enumerable.Range(0, 4).Select(i => places.Max(p => Vector3.Distance(p[i], places[0][i]))))}");
        for (var i = 0; i < 3; i++)
        {
            // Sideways not at all; up and down the joint gives by a hundredth, which is no swing.
            Assert.True(places.Max(p => MathF.Abs(p[i].X - places[0][i].X) + MathF.Abs(p[i].Z)) < 0.001f, RestParts.Swings[i].Bone);
            Assert.True(places.Max(p => Vector3.Distance(p[i], places[0][i])) < 0.02f, RestParts.Swings[i].Bone);
        }

        Assert.True(places.Skip(300).Max(p => Vector3.Distance(p[3], places[^1][3])) < 0.01f);
        Assert.InRange(places[^1][3].Y - (14 - 6), -8, -1);
    }

    /// <summary>The keys of the face of a project as MMD writes them: the first one is the frame 0.</summary>
    private static byte[] Motion(byte[] project, int leaveOut = 0)
    {
        var model = PmmFiles.Read(project).Models[0];
        var first = model.Morphs.SelectMany(m => m).Min(k => k.Frame);
        using var stream = new MemoryStream();
        Formats.VmdWriter.Write(stream, new VmdData
        {
            ModelName = "口と目", Bones = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [],
            Morphs = [.. model.Morphs.Select((keys, i) => new VmdTrack<VmdMorphKey>(VmdName.ToWrite(model.MorphNames[i], 15), [.. keys.SkipLast(leaveOut).Select(k => new VmdMorphKey(k.Frame - first, k.Weight))]))],
        });
        return stream.ToArray();
    }

    /// <summary>As MMD would save them: a project that got other keys in some rows of the face, which have none on the frame 0 but the ones given, and its motion.</summary>
    private void Save(string recording, string name, string start, params (string Morph, (int Frame, float Weight)[] Keys)[] rows)
    {
        var document = PmmFiles.Read(File.ReadAllBytes(Path.Combine(_folder.Path, recording, start + ".pmm")));
        var model = document.Models[0];
        var morphs = model.Morphs;
        foreach (var (morph, keys) in rows)
        {
            var at = model.MorphNames.IndexOf(morph);
            morphs = morphs.SetItem(at, [.. new[] { (Frame: 0, Weight: 0f) }.Where(k => keys.All(o => o.Frame != 0)).Concat(keys).OrderBy(k => k.Frame).Select(k => new PmmMorphKey(k.Frame, k.Weight, false))]);
        }

        // MMD writes other numbers too, so that the bytes never are the same.
        document = document with { Models = document.Models.SetItem(0, model with { Morphs = morphs }), View = document.View with { TimelineWidth = document.View.TimelineWidth + ++_made } };
        using var stream = new MemoryStream();
        Formats.PmmWriter.Write(stream, document);
        _folder.Write($@"{recording}\{name}.pmm", stream.ToArray());
        _folder.Write($@"{recording}\{name}.vmd", Motion(stream.ToArray()));
    }

    private void Make(string name, OutputFile file)
    {
        // Each other than the ones before it.
        _made++;
        if (file.Kind == ".pmm")
        {
            Save(name, Path.GetFileNameWithoutExtension(file.Name), file.Start!, ("まばたき", [.. Enumerable.Range(1, file.Least + _made).Select(i => (i, (i % 2) + 0.5f))]));
        }
        else if (file.Kind != ".vmd")
        {
            _folder.Write($@"{name}\{file.Name}", file.Kind == ".png" ? GridPicture.Bmp(GridPicture.Draw(320, 180, _made)) : Encoding.UTF8.GetBytes($"text {_made}"));
        }
    }

    private int _made;

    private static Image White() => new(32, 32, [.. Enumerable.Repeat((byte)255, 32 * 32 * 4)]);

    /// <summary>As it is before MMD, with the parts.</summary>
    private void Copy(string name)
    {
        foreach (var part in new[] { OutputParts.Folder, name })
        {
            foreach (var file in Directory.GetFiles(Path.Combine(All(), part), "*", SearchOption.AllDirectories))
            {
                _folder.Write(Path.GetRelativePath(All(), file), File.ReadAllBytes(file));
            }
        }
    }

    private List<string> Problems(string name) => RestRecordings.Get(_folder.Path, name).Problems();

    /// <summary>Not Assert.Throws, which lets a skip through.</summary>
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

        throw new XunitException("not skipped");
    }

    [GeneratedRegex("「(別窓|別窓最前列表示|フルスクリーン表示|再生)」（|全画面のまま")]
    private static partial Regex Windows();

    [GeneratedRegex(@"lip_\w+\.vsq")]
    private static partial Regex Songs();
}
