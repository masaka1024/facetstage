using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// The work that ends stage 2, and the small projects for what was left open, against recordings that tools\record.ps1 makes in the real MMD. A recording that is not there yet is
/// skipped by its name. The projects are written by "tools\motions work".
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class WorkRecordingTests(GpuFixture gpu)
{
    /// <summary>Every whole frame of the dance.</summary>
    [Fact]
    public void Work_Motion_MatchesMmd()
    {
        var checks = new MotionChecks(Load("alicia"), MotionLog.Read(Recorded("alicia", "motion.bin")), false);
        Assert.Multiple(checks.Bones, checks.Morphs, checks.Camera, checks.Light, checks.Accessories);
    }

    /// <summary>MMD does not swing twice in the same way, so each of its two runs has to agree.</summary>
    [Theory]
    [InlineData("run")]
    [InlineData("run_2")]
    public void Work_SwaysAsInMmd(string run)
    {
        var recording = MotionLog.Read(Recorded("alicia_physics", "motion.bin", run));
        var project = Load("alicia");
        var ours = new ProjectMotionLog(project, new ProjectPhysics(project)).Like(WholeRun(recording, "alicia_physics"));
        var result = SwayCompare.Compare(recording, ours, [.. project.Models.Select(m => m.Model.Data)]);
        var text = string.Join('\n', result.Models.Select(m => $"{m.Model}: {m.Median:F3} of {m.Bones.Count} bones, worst "
            + string.Join(", ", m.Worst.Select(b => $"{b.Bone} {b.Ratio:F2} ({b.Reference:F2})"))));
        TestContext.Current.TestOutputHelper!.WriteLine(text);
        Assert.Empty(result.Problems);
        Assert.NotEmpty(result.Models);
        Assert.True(result.Passed, text);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(800)]
    [InlineData(1700)]
    [InlineData(2430)]
    [InlineData(3200)]
    [InlineData(990)]
    public void Work_Picture_WithinLimits(int frame) => Check("alicia", "alicia_pictures", frame, 2);

    /// <summary>With the limits for ray-mmd.</summary>
    [Theory]
    [InlineData(300)]
    [InlineData(800)]
    [InlineData(1700)]
    [InlineData(2430)]
    [InlineData(3200)]
    public void Work_RayPicture_WithinLimits(int frame) => Check("alicia_ray", "alicia_ray", frame, 3, withEffects: true);

    /// <summary>
    /// Without perspective ray-mmd has no depth, see <see cref="WorkScenes.FlatImage"/>, and all pictures before stay in this one. So those of the same film are drawn here too, as MMD's
    /// recording tells them: one right after the jump, with the camera of 980 already and the bones of frame 0 still, where MMD stood before, and then 980 to 989.
    /// <para>
    /// The films before leave nothing: with frame 0 as MMD's window had it, a second small figure appears that MMD does not have (worst block 131 instead of 7). So MMD begins a film
    /// with new targets. That is concluded from this one picture.
    /// </para>
    /// </summary>
    [Fact]
    public void Work_RayPictureWithoutPerspective_WithinLimits()
    {
        var log = MotionLog.Read(Recorded("alicia_ray", "motion.bin")).Frames;
        var end = Enumerable.Range(0, log.Count).Last(i => log[i].Number == WorkScenes.FlatImage);
        var start = Enumerable.Range(0, end).Last(i => log[i].Number == 0);
        var afterJump = log[start + 1];
        Assert.Equal((WorkScenes.FlatImage - 10, WorkScenes.FlatImage - 10), (afterJump.Number, log[start + 2].Number));
        Assert.Equal(log[start].Models[0].Bones, afterJump.Models[0].Bones);

        var scene = new ProjectScene(Load("alicia_ray"), withEffects: true);
        var picture = Recorded("alicia_ray", $"image_{WorkScenes.FlatImage:D6}.png");
        Check($"alicia_ray {WorkScenes.FlatImage}", picture, scene, WorkScenes.FlatImage, 3, WarmUp);

        IEnumerable<FrameState> WarmUp(int width, int height)
        {
            var camera = scene.At(afterJump.Number, width, height).Camera;
            var bones = scene.At(0, width, height);
            yield return bones.With(camera, width, height, bones.Time, bones.Elapsed);
            foreach (var frame in log.Skip(start + 2).Take(end - start - 2))
            {
                yield return scene.At(frame.Number, width, height);
            }
        }
    }

    [Theory]
    [InlineData("look_shadow", 0)]
    [InlineData("look_shadow", 30)]
    [InlineData("look_ground_half", 0)]
    [InlineData("look_ground_half", 30)]
    [InlineData("look_ground_solid", 0)]
    [InlineData("look_ground_solid", 30)]
    [InlineData("look_noself", 0)]
    [InlineData("look_noself", 30)]
    [InlineData("look_edge", 0)]
    [InlineData("look_edge", 30)]
    [InlineData("look_additive", 0)]
    [InlineData("look_additive", 30)]
    [InlineData("look_materials", 0)]
    [InlineData("look_materials", 30)]
    public void Look_WithinLimits(string name, int frame) => Check(name, name, frame, 2);

    [Theory]
    [InlineData("sample1_noaa", 20, false, ScreenCapture.Off)]
    [InlineData("sample1_noaa", 100, false, ScreenCapture.Off)]
    [InlineData("sample1_tall", 100, true, ScreenCapture.Middle)]
    public void Sample1_WithOtherSettings_WithinLimits(string name, int frame, bool antialias, ScreenCapture capture)
    {
        var picture = Recorded(name, $"image_{frame:D6}.png");
        Check($"{name} {frame}", picture, new ProjectScene(ProjectFiles.Load("sample1"), withEffects: false), frame, 2, 5, state => new FrameState
        {
            Camera = state.Camera, Light = state.Light, Objects = state.Objects, Time = state.Time, Elapsed = state.Elapsed, Width = state.Width, Height = state.Height,
            Antialias = antialias, ShadowMode = state.ShadowMode, ShadowDistance = state.ShadowDistance, GroundShadow = state.GroundShadow, Background = state.Background,
            ScreenCapture = capture == ScreenCapture.Off ? state.ScreenCapture : capture, Film = state.Film,
        });
    }

    /// <summary>
    /// Without screen capture, what the stage shows on its screen hangs on its own shadow: dance and additive_shadow_off have it off, shadow_on is dance with it on. These stand in the folder
    /// screen beside the recordings of the edits.
    /// </summary>
    [Theory]
    [InlineData("dance", 0)]
    [InlineData("dance", 60)]
    [InlineData("dance", 100)]
    [InlineData("dance", 120)]
    [InlineData("dance", 150)]
    [InlineData("shadow_on", 0)]
    [InlineData("additive_shadow_off", 0)]
    public void Screen_WithoutCapture_WithinLimits(string name, int frame)
    {
        var picture = EditRecordings.MoreFile($"screen/{name}_{frame}.png");
        Check($"{name} {frame}", picture, new ProjectScene(ProjectFiles.Open(EditRecordings.MoreFile($"screen/{name}.pmm")), withEffects: false), frame, 2, 0, state => state);
    }

    [Fact]
    public void Dance_Motion_MatchesMmd()
    {
        var checks = new MotionChecks(ProjectFiles.Open(EditRecordings.MoreFile("screen/dance.pmm")), MotionLog.Read(EditRecordings.MoreFile("screen/dance_motion.bin")), false);
        Assert.Multiple(checks.Bones, checks.Morphs, checks.Camera, checks.Light, checks.Accessories);
    }

    /// <summary>The same picture is the same to the last byte, also after others with effects and in another renderer.</summary>
    [Fact]
    public void Picture_DoesNotHangOnEarlierOnes()
    {
        var scene = new ProjectScene(Load("look_materials"), withEffects: false);
        var first = Draw(scene, 30);
        _ = Draw(new ProjectScene(Load("alicia_ray"), withEffects: true), 300);
        _ = Draw(new ProjectScene(Load("look_additive"), withEffects: false), 0);
        Assert.Equal(first, Draw(scene, 30));

        byte[] Draw(ProjectScene what, int frame)
        {
            using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
            return gpu.Gpu.ReadImage(renderer.Render(what.At(frame, 640, 360))).Rgba;
        }
    }

    /// <summary>
    /// Bones that hang on a link of an IK in a PMD, visible and hidden, before and after the IK in the file. The leg on the left has no physics above it, so it must be the same in every
    /// frame. On the right the whole leg hangs on a swinging bone. Physics is not the same twice, so that bone gets the place that MMD's physics gave it, and the rest is the program's own rule
    /// (<see cref="SwingTests.FedWithMmdsSwing"/>); the first picture has none before it.
    /// <para>
    /// An exception to <see cref="MotionResult.BoneLimit"/>, the only one: the leg on the right itself. It is where its IK leaves it, which ends when it is near enough: there the last digit of
    /// what goes in decides when. So most frames are exact, which the median guards, and 20 of 91 are over that limit, by up to 0.006, all along the leg. A swinging bone that is 0.000001
    /// elsewhere, about the last digit of its place, makes more of a difference than that, as is shown here too. So 0.02 is allowed.
    /// </para>
    /// </summary>
    [Fact]
    public void Pmd_BonesOnALinkOfAnIk_MatchMmd()
    {
        var run = WholeRun(MotionLog.Read(Recorded("ik_bones", "motion.bin")), "ik_bones");
        var project = Load("ik_bones");
        var ours = new ProjectMotionLog(project).Like(run).Frames;
        var names = project.Models[0].Model.Data.Bones.Select(b => b.Name).ToList();
        List<string> bad = [];
        foreach (var name in SmallPmd.OnTheLink.Append(SmallPmd.Shin))
        {
            var bone = names.IndexOf(name);
            Report(name, run.Select((frame, i) => (BoneModels.Distance(ours[i].Models[0].Bones[bone], frame.Models[0].Bones[bone]), frame.Number)));
        }

        var fed = SwingTests.FedWithMmdsSwing(Load("ik_bones"), run).ToLookup(d => names[d.Bone], d => (d.Distance, d.Frame));
        Assert.All(SmallPmd.OnTheSwingingLink, name => Report(name, fed[name]));
        var shin = fed[SmallPmd.SwingingShin].Select(d => d.Distance).Order().ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine($"{SmallPmd.SwingingShin}: {shin.Count(d => d <= 0.00001f)} of {shin.Length} exact, worst {shin[^1]}");
        Assert.True(shin[shin.Length / 2] <= 0.00001f && shin[^1] <= 0.02f, $"{SmallPmd.SwingingShin}: {shin[shin.Length / 2]}, {shin[^1]}");
        var over = shin.Count(d => d > MotionResult.BoneLimit);
        Assert.InRange(over, 0, 20);
        foreach (var nudge in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var nudged = SwingTests.FedWithMmdsSwing(Load("ik_bones"), run, nudge * 0.000001f).Where(d => names[d.Bone] == SmallPmd.SwingingShin).Select(d => d.Distance).ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"nudged by {nudge}: {nudged.Count(d => d <= 0.00001f)} exact, {nudged.Count(d => d > MotionResult.BoneLimit)} over the limit, worst {nudged.Max()}");
            Assert.InRange(nudged.Max(), 0, 0.02f);
        }

        Assert.True(bad.Count == 0, string.Join('\n', bad));

        void Report(string name, IEnumerable<(float Distance, int Frame)> distances)
        {
            var (worst, at) = distances.Max();
            var line = $"{name}: {worst} at frame {at}";
            TestContext.Current.TestOutputHelper!.WriteLine(line);
            if (!(worst <= MotionResult.BoneLimit))
            {
                bad.Add(line);
            }
        }
    }

    /// <summary>
    /// What IK does to hair of which seven links swing and one does not: see <see cref="MmdAssumptions.IkOnSwinging"/>. The report names how far each of the ways is from MMD, and the test fails
    /// when the program has another one than MMD. <see cref="SwingTests.V4x_TheRecordingWillTellTheWaysApart"/> shows that no two of them fit the same recording. The two pictures are for the eyes:
    /// hair does not swing twice in the same way.
    /// </summary>
    [Fact]
    public void Hair_IkDoesWhatMmdDoes()
    {
        var run = WholeRun(MotionLog.Read(Recorded(WorkScenes.Hair, "motion.bin")), WorkScenes.Hair);
        var project = Load(WorkScenes.Hair);
        var said = $"first links in MMD: {SwingTests.FirstLinks(project, run)}\n"
            + string.Join('\n', Enum.GetValues<SwingingChain>().Select(way => $"{way}: worst bone {SwingTests.Worst(project, run, way)}"));
        TestContext.Current.TestOutputHelper!.WriteLine(said);
        Assert.True(SwingTests.Worst(project, run, MmdAssumptions.IkOnSwinging).Distance <= MotionResult.BoneLimit, said);
    }

    /// <summary>With physics of its own the hair and the skirt swing as far as in MMD. In five seconds that is a coarser measure than in the whole dance.</summary>
    [Fact]
    public void Hair_SwaysAsInMmd()
    {
        var recording = MotionLog.Read(Recorded(WorkScenes.Hair, "motion.bin"));
        var project = Load(WorkScenes.Hair);
        var ours = new ProjectMotionLog(project, new ProjectPhysics(project)).Like(WholeRun(recording, WorkScenes.Hair));
        var result = SwayCompare.Compare(recording, ours, [.. project.Models.Select(m => m.Model.Data)]);
        var text = string.Join('\n', result.Models.Select(m => $"{m.Median:F3} of {m.Bones.Count} bones, worst " + string.Join(", ", m.Worst.Select(b => $"{b.Bone} {b.Ratio:F2} ({b.Reference:F2})"))));
        TestContext.Current.TestOutputHelper!.WriteLine(text);
        Assert.Empty(result.Problems);
        Assert.True(result.Models.Count > 0 && result.Passed, text);
    }

    /// <summary>
    /// MMD's own film with its sound: the tone of each second begins with the picture of its frame. That is what <see cref="Viewer.Playback"/> takes for granted, that the beginning of the
    /// sound belongs to frame 0.
    /// </summary>
    [Fact]
    public void Work_SoundOfMmd_BeginsWithFrameZero()
    {
        var (sound, pictures) = AviSound.Read(Recorded("alicia_sound", "sound.avi"));
        Assert.Equal(Listed("alicia_sound").Ranges[0][1] + 1, pictures);
        var tones = AviSound.TickTimes(sound).ToList();
        TestContext.Current.TestOutputHelper!.WriteLine($"{sound.SampleRate} Hz, {sound.Seconds} s, tones at {string.Join(", ", tones.Select(t => t.ToString("F4")))}");
        Assert.Equal([0, 1, 2, 3, 4, 5], tones.Select(t => (int)Math.Round(t)));
        Assert.All(tones, t => Assert.InRange(t - Math.Round(t), -0.05, 0.05));
    }

    private static FacetStage.Scene.Project Load(string name)
    {
        var path = Path.Combine(TestPaths.Require("check:" + Folders.WorkName), name + ".pmm");
        Assert.SkipUnless(File.Exists(path), $"{name}.pmm がありません（dotnet run --project tools\\motions -- work）。");
        return ProjectFiles.Open(path);
    }

    private static WorkRecording Listed(string name)
    {
        var path = Path.Combine(TestPaths.Require("check:" + Folders.WorkName), "記録.json");
        Assert.SkipUnless(File.Exists(path), "記録.json がありません（dotnet run --project tools\\motions -- work）。");
        return Assert.Single(WorkRecording.Read(File.ReadAllText(path)), r => r.Name == name);
    }

    /// <summary>From the first to the last frame of the list; what is compared must not be a part of it.</summary>
    private static IReadOnlyList<MotionFrame> WholeRun(MotionLog recording, string name)
    {
        var range = Assert.Single(Listed(name).Ranges);
        var run = recording.LongestRun();
        Assert.Equal(Enumerable.Range(range[0], range[1] - range[0] + 1), run.Select(f => f.Number));
        return run;
    }

    /// <summary>Skips the test as long as MMD has not been recorded, and fails when the recording is not what the list asks for.</summary>
    private static string Recorded(string name, string file, string run = "run")
    {
        var folder = Path.Combine(TestPaths.Require("motion:"), name, run);
        Assert.SkipUnless(File.Exists(Path.Combine(folder, "done.txt")), $"MMDの記録 {name}\\{run} がまだありません（tools\\record.ps1）。比べていません。");
        var problem = RecordingCheck.Problem(Listed(name), folder);
        Assert.True(problem is null, $"{name}\\{run}: {problem}");
        return Path.Combine(folder, file);
    }

    private void Check(string project, string recording, int frame, double mean, bool withEffects = false)
    {
        var picture = Recorded(recording, $"image_{frame:D6}.png");
        Check($"{recording} {frame}", picture, new ProjectScene(Load(project), withEffects), frame, mean, withEffects ? RaySceneChecks.Frames - 1 : 0, state => state);
    }

    /// <param name="before">Frames drawn before the one that is compared, for what keeps something from picture to picture.</param>
    private void Check(string what, string picture, ProjectScene scene, int frame, double mean, int before, Func<FrameState, FrameState> change) =>
        Check(what, picture, scene, frame, mean, (width, height) => Enumerable.Range(frame - before, before).Select(i => change(scene.At(i, width, height))), change);

    private void Check(
        string what, string picture, ProjectScene scene, int frame, double mean, Func<int, int, IEnumerable<FrameState>> before, Func<FrameState, FrameState>? change = null)
    {
        var expected = ImageLoader.Load(picture);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        foreach (var state in before(expected.Width, expected.Height))
        {
            renderer.Render(state);
        }

        var compared = scene.At(frame, expected.Width, expected.Height);
        var actual = gpu.Gpu.ReadImage(renderer.Render(change is null ? compared : change(compared)));
        var background = new Image(expected.Width, expected.Height, [.. Enumerable.Range(0, expected.Rgba.Length).Select(i => expected.Rgba[i % 4])]);
        var mask = mean > 2
            ? [.. ImageCompare.MaskFromPair(expected, background).Zip(ImageCompare.MaskFromPair(actual, background), (first, second) => first || second)]
            : ProjectPictureTests.Mask(expected, actual);
        var result = ImageCompare.Compare(expected, actual, mask);
        TestContext.Current.TestOutputHelper!.WriteLine($"{what}: {result}");
        gpu.CheckDebugLayer();
        Assert.True(result.MaskedMean <= mean && result.WorstBlock <= 12 && result.MaskPixels > 0, $"{what}: {result}");
    }
}
