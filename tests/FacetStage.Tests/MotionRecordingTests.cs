using System.Numerics;
using System.Reflection;
using FacetStage.Compare;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// Compares the values of projects with recordings of the real MMD: (name)\run in the folder "motion" of testdata.json. The project file of
/// the tests leaves out each of these comparisons as long as none of its recordings exists: so it is neither skipped nor
/// passed. <see cref="MissingRecordings_AreNamed"/> says what is not compared, and tools\test.ps1 repeats that at its end.
/// </summary>
public sealed class MotionRecordingTests
{
    private static readonly string[] Morphs = ["move_basic", "move_basic_60", "effects_ray", "sample1", "sample2", "sample3"];
    private static readonly string[] Cameras = ["camera", "camera_60", "sample1", "sample2", "sample3"];
    private static readonly string[] Lights = Cameras;
    private static readonly string[] Accessories = ["move_parent", "move_parent_swapped", "effects_misc", "effects_ray", "sample1", "sample2", "sample3"];

    private static readonly string[] Bones = ["move_basic", "move_basic_60", "move_pmx", "move_rig", "move_parent", "move_parent_swapped", "effects_ray", "sample1", "sample2", "sample3", "physics_0"];

    /// <summary>The bones of move_rig that MMD puts on what another bone did in the frame before, and that other bone.</summary>
    private static readonly (string Bone, string On, bool IsChild)[] OnTheFrameBefore =
        [("先の子", "後の親", true), ("物理後の子", "物理後付与", true), ("先の階層", "後の階層", false), ("物理後への付与", "物理後付与", false)];

    private static readonly (string Test, string[] Names)[] Comparisons =
        [("Morphs_MatchMmd", Morphs), ("Camera_MatchesMmd", Cameras), ("Light_MatchesMmd", Lights), ("Accessory_MatchesMmd", Accessories), ("Bones_MatchMmd", Bones)];

    /// <summary>The ones of the folder that testdata.json calls "motion"; null when it names none.</summary>
    private static string? Folder(string name) => TestPaths.Motion is { } folder ? Path.Combine(folder, name, "run") : null;

    /// <summary>done.txt is what the recorder writes last.</summary>
    private static bool Exists(string name) => Folder(name) is { } folder && File.Exists(Path.Combine(folder, "done.txt"));

    /// <summary>Recorded with 60 pictures per second, to see what is between the keys of neighbouring frames.</summary>
    private static bool HasHalfFrames(string name) => name.EndsWith("_60", StringComparison.Ordinal);

    [Fact]
    public void MissingRecordings_AreNamed()
    {
        if (TestPaths.Motion is null)
        {
            TestContext.Current.TestOutputHelper?.WriteLine("testdata.json names no folder \"motion\"");
        }

        foreach (var (test, names) in Comparisons)
        {
            var isIncluded = typeof(MotionRecordingTests).GetMethod(test, BindingFlags.Public | BindingFlags.Instance) is not null;
            Assert.True(names.Any(Exists) == isIncluded, $"{test}: the recordings and the constants in FacetStage.Tests.csproj do not fit; build again.");
            if (names.Where(n => !Exists(n)).ToList() is { Count: > 0 } missing)
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{test}: {string.Join(", ", missing)}");
            }
        }
    }

#if RECORDED_MORPHS || RECORDED_CAMERA || RECORDED_ACCESSORIES || RECORDED_BONES
    private static TheoryData<string> Existing(string[] names) => [.. names.Where(Exists)];

    private static MotionChecks Open(string name)
    {
        var project = ProjectFiles.Load(name.Replace("_60", ""));
        return new MotionChecks(project, MotionLog.Read(Path.Combine(Folder(name)!, "motion.bin")), HasHalfFrames(name));
    }
#endif

#if RECORDED_MORPHS
    public static TheoryData<string> MorphRecordings => Existing(Morphs);

    [Theory]
    [MemberData(nameof(MorphRecordings))]
    public void Morphs_MatchMmd(string name) => Open(name).Morphs();
#endif

#if RECORDED_CAMERA
    public static TheoryData<string> CameraRecordings => Existing(Cameras);

    [Theory]
    [MemberData(nameof(CameraRecordings))]
    public void Camera_MatchesMmd(string name) => Open(name).Camera();

    [Theory]
    [MemberData(nameof(CameraRecordings))]
    public void Light_MatchesMmd(string name) => Open(name).Light();
#endif

#if RECORDED_ACCESSORIES
    public static TheoryData<string> AccessoryRecordings => Existing(Accessories);

    [Theory]
    [MemberData(nameof(AccessoryRecordings))]
    public void Accessory_MatchesMmd(string name) => Open(name).Accessories();
#endif

#if RECORDED_BONES
    public static TheoryData<string> BoneRecordings => Existing(Bones);

    [Theory]
    [MemberData(nameof(BoneRecordings))]
    public void Bones_MatchMmd(string name) => Open(name).Bones();

    /// <summary>
    /// The proof, in MMD's own numbers alone: these bones have no keys, and each stands exactly on what its parent or source did one frame earlier. In MMD
    /// a picture so depends on the one before it. Ours solves the frame before anew (<see cref="LaterBonesTests"/>).
    /// </summary>
    [Fact]
    public void Bones_OnLaterOnes_StandOnTheFrameBefore()
    {
        Assert.SkipUnless(Exists("move_rig"), "move_rig の記録がありません。");
        var run = MotionLog.Read(Path.Combine(Folder("move_rig")!, "motion.bin")).LongestRun();
        var data = ProjectFiles.Load("move_rig").Models[0].Model.Data.Bones;
        int IndexOf(string name) => Array.FindIndex(data, b => b.Name == name);
        foreach (var (bone, on, isChild) in OnTheFrameBefore)
        {
            var (at, other) = (IndexOf(bone), IndexOf(on));
            float Worst(int framesLate) => Enumerable.Range(2, run.Count - 2).Max(i =>
            {
                var (now, source) = (run[i].Models[0].Bones[at], run[i - framesLate].Models[0].Bones[other]);
                return isChild
                    ? BoneModels.Distance(now, Matrix4x4.CreateTranslation(data[at].Position - data[other].Position) * source)
                    : BoneModels.Distance(now with { M41 = 0, M42 = 0, M43 = 0 }, source with { M41 = 0, M42 = 0, M43 = 0 });
            });
            Assert.True(Worst(1) < 0.00001f, $"{bone}: {Worst(1)}");
            Assert.True(Worst(0) > 0.04f && Worst(2) > 0.04f, $"{bone}: {Worst(0)}, {Worst(2)}");
        }
    }
#endif

    private static void Fails(Action check) => Assert.ThrowsAny<Xunit.Sdk.XunitException>(check);

    /// <summary>The comparisons themselves, on a recording that we wrote: they accept it, and nothing that differs a little.</summary>
    [Fact]
    public void Checks_AcceptTheSame_AndFindDifferences()
    {
        var file = new MemoryStream();
        var written = new MotionLogWriter(file);
        foreach (var frame in new ProjectMotionLog(ProjectFiles.Load("camera")).All().Frames)
        {
            written.Write(frame);
        }

        file.Position = 0;
        var run = MotionLog.Read(file).LongestRun();
        Assert.Equal(351, run.Count);
        MotionChecks Of(params IEnumerable<MotionFrame> frames) => new(ProjectFiles.Load("camera"), new MotionLog { Frames = [.. frames] }, false);
        MotionChecks With(int number, Func<MotionFrame, MotionFrame> change) => Of(run.Select(f => f.Number == number ? change(f) : f));

        var same = With(0, f => f);
        same.Morphs();
        same.Camera();
        same.Light();
        same.Bones();

        // MMD may divide the camera otherwise between world and view.
        With(40, f => f with { Camera = f.Camera! with { World = f.Camera.World * f.Camera.View, View = Matrix4x4.Identity } }).Camera();

        MotionFrame Turned(MotionFrame f, Matrix4x4 change) => f with { Camera = f.Camera! with { World = f.Camera.World * change } };
        Fails(() => With(215, f => Turned(f, Matrix4x4.CreateRotationZ(0.0002f))).Camera());
        Fails(() => With(300, f => Turned(f, Matrix4x4.CreateTranslation(0.002f, 0, 0))).Camera());
        Fails(() => With(80, f => f with { Camera = f.Camera! with { Projection = Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(52.51f * MathF.PI / 180, 1, 1, 100000) } }).Camera());
        Fails(() => With(125, f => f with { Camera = f.Camera! with { Projection = Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(0.5f, 1, 1, 100000) } }).Camera());
        Fails(() => With(12, f => f with { Light = f.Light! with { Direction = f.Light.Direction + new Vector3(0, 0.002f, 0) } }).Light());
        Fails(() => With(12, f => f with { Light = f.Light! with { Specular = Vector4.One } }).Light());
        Fails(() => With(12, f => f with { Models = [f.Models[0] with { Morphs = [.. f.Models[0].Morphs.Select(m => m + 0.0002f)] }] }).Morphs());
        MotionChecks WithBone(int number, Matrix4x4 change) => With(number, f => f with { Models = [f.Models[0] with { Bones = [.. f.Models[0].Bones[..^1], change * f.Models[0].Bones[^1]] }] });
        WithBone(33, Matrix4x4.CreateTranslation(0, 0.0005f, 0)).Bones();
        Fails(() => WithBone(33, Matrix4x4.CreateTranslation(0, 0.002f, 0)).Bones());
        Fails(() => WithBone(33, Matrix4x4.CreateRotationX(0.002f)).Bones());
        Fails(() => WithBone(33, Matrix4x4.CreateTranslation(float.NaN, 0, 0)).Bones());
        Fails(() => Of(run.Where(f => f.Number != 77)).Morphs());
        Fails(() => Of(run.Take(300)).Camera());

        // Nobody knows what an entry without a time would have shown.
        Fails(() => Of(run.Append(run[5] with { Time = float.NaN })).Camera());
    }

    /// <summary>Every project against its own log: a difference is a mistake of ours, not of an assumption.</summary>
    [Theory]
    [InlineData("move_basic", 60)]
    [InlineData("camera", 60)]
    [InlineData("move_parent", 30)]
    [InlineData("move_parent_swapped", 30)]
    [InlineData("sample1", 30)]
    [InlineData("sample2", 30)]
    [InlineData("sample3", 30)]
    public void OwnLogs_AgreeWithThemselves(string name, int framesPerSecond)
    {
        var project = ProjectFiles.Load(name);
        var log = new ProjectMotionLog(project).All(framesPerSecond);
        Assert.Equal((project.LastFrame * framesPerSecond / 30) + 1, log.Frames.Count);

        var checks = new MotionChecks(project, log, framesPerSecond == 60);

        checks.Morphs();
        checks.Camera();
        checks.Light();
        checks.Accessories();
        checks.Bones();
    }

    /// <summary>What a camera does between neighbouring keys is decided by half frames; a recording without them decides nothing.</summary>
    [Fact]
    public void Checks_OfSixtyPicturesPerSecond_NeedTheHalfFrames()
    {
        var project = ProjectFiles.Load("camera");
        var log = new ProjectMotionLog(project);
        var all = log.All(60);

        MotionChecks Of(IEnumerable<MotionFrame> frames) => new(project, new MotionLog { Frames = [.. frames] }, true);
        Of(all.Frames).Camera();
        Fails(() => Of(log.All().Frames).Camera());
        Fails(() => Of(all.Frames.Where((_, i) => i != 301)).Camera());
        Fails(() => Of(all.Frames.SkipLast(1)).Camera());

        // A mixture at 150.5 is seen.
        var between = all.Frames[301];
        var mixed = new Camera(new Vector3(0, 13, 0), 32.5f, new Vector3(0, -0.4363f, 0), MathF.PI / 6, 1280 / 720f);
        Fails(() => Of(all.Frames.Select((f, i) => i == 301 ? between with { Camera = between.Camera! with { World = mixed.View, View = Matrix4x4.Identity } } : f)).Camera());
    }

    [Fact]
    public void Checks_FindDifferencesOfAccessories()
    {
        var run = new ProjectMotionLog(ProjectFiles.Load("move_parent")).All().LongestRun();
        MotionChecks With(Func<MotionAccessoryState, MotionAccessoryState> change) =>
            new(ProjectFiles.Load("move_parent"), new MotionLog { Frames = [.. run.Select(f => f.Number == 90 ? f with { Accessories = [change(f.Accessories[0])] } : f)] }, false);

        With(a => a).Accessories();
        Fails(() => With(a => a with { World = a.World * Matrix4x4.CreateTranslation(0, 0.002f, 0) }).Accessories());
        Fails(() => With(a => a with { Values = [.. a.Values[..7], 0.6f] }).Accessories());
        Fails(() => With(a => a with { Displayed = false }).Accessories());
    }

    [Fact]
    public void Log_ContainsWhatTheRecorderWrites()
    {
        var project = ProjectFiles.Load("move_parent");
        var log = new ProjectMotionLog(project);

        var frame = log.Frame(90);

        Assert.Equal((3f, 91 / 30f), (frame.Time, frame.PresentTime));
        Assert.Equal(["初音ミク.pmd", "巡音ルカ.pmd"], frame.Models.Select(m => Path.GetFileName(m.Model.File)));
        Assert.Equal([1, 2, 3, MathF.PI / 2, 0, 0, 15, 0.5f], frame.Accessories[0].Values);
        Assert.Equal(project.Models.Select(m => m.Model.Worlds.ToArray()), frame.Models.Select(m => m.Bones));

        // What hangs on a bone hangs on ours, or in a comparison on the recorded one.
        var hand = Array.IndexOf(frame.Models[0].Model.Bones, "左手首");
        Assert.InRange((new Vector3(1, 2, 3).Length() - (frame.Accessories[0].World.Translation - frame.Models[0].Bones[hand].Translation).Length()), -0.0001f, 0.0001f);
        var aside = frame with { Models = [frame.Models[0] with { Bones = [.. frame.Models[0].Bones.Select(b => b * Matrix4x4.CreateTranslation(0, 0, 50))] }, frame.Models[1]] };
        var like = Assert.Single(log.Like([aside]).Frames);
        Assert.Equal(frame.Accessories[0].World.Translation.Z + 50, like.Accessories[0].World.Translation.Z, 0.0001f);
        Assert.Equal(frame.Models[0].Bones, like.Models[0].Bones);
        Assert.False(log.Frame(180).Accessories[0].Displayed);

        // The order is counted through, negative for accessories that are drawn before the models: as in MMDExport.h.
        Assert.Equal([2, 3], frame.Models.Select(m => m.Order));
        Assert.Equal([-1], frame.Accessories.Select(a => a.Order));

        // MMD draws nothing from which a camera could be read while all models are hidden.
        var basic = new ProjectMotionLog(ProjectFiles.Load("move_basic"));
        Assert.Equal((true, false), (basic.Frame(220).Camera is null, basic.Frame(230).Camera is null));

        // Direct3D's light turns with the camera: 215 looks sideways along a light that goes along Z.
        var camera = new ProjectMotionLog(ProjectFiles.Load("camera"));
        var colour = new Vector4(0.602f, 0.602f, 0.602f, 0);
        Assert.Equal(new MotionLight(Vector4.Zero, colour, colour, Vector3.UnitZ), camera.Frame(170).Light);
        Assert.Equal(1, Math.Abs(camera.Frame(230).Light!.Direction.X), 0.00001f);
        Assert.Equal(0.70710677f, camera.Frame(260).Light!.Direction.Length(), 0.00001f);

        // An accessory has the name of the file that the project names, as in MMD: here a .vac and not the .x behind it.
        var third = ProjectFiles.Load("sample3");
        Assert.Contains("ネギ(右手).vac", new ProjectMotionLog(third).Frame(0).Accessories.Select(a => Path.GetFileName(a.File)));
        Assert.Contains("negi.x", third.Accessories.Select(a => Path.GetFileName(a.File)));
    }
}

/// <summary>
/// Compares a project with the longest run of a recording, frame by frame. Every whole frame of the project has to be there, and
/// every half one if it was recorded with 60 pictures per second. Camera and accessories hang on the recorded bones, so that only
/// <see cref="Bones"/> judges ours.
/// </summary>
internal sealed class MotionChecks
{
    private readonly IReadOnlyList<MotionFrame> _recorded, _ours;
    private readonly MotionResult _result;

    public MotionChecks(Project project, MotionLog recording, bool hasHalfFrames)
    {
        Assert.Equal((0, false), (recording.FramesWithoutTime, recording.IsCut));
        _recorded = recording.LongestRun();
        var there = _recorded.Select(f => FrameTime.ToFrames(f.Time)).ToHashSet();
        var wanted = Enumerable.Range(0, (2 * project.LastFrame) + 1).Where(half => hasHalfFrames || half % 2 == 0).Select(half => half / 2f);
        Assert.Equal([], wanted.Except(there));
        _ours = new ProjectMotionLog(project).Like(_recorded).Frames;
        _result = MotionCompare.Compare(_recorded, _ours);
    }

    public void Morphs()
    {
        Assert.Empty(_result.Problems);
        Assert.True(_result.WorstMorph <= MotionResult.MorphLimit, $"{_result.MorphName}, frame {_result.MorphFrame}: {_result.WorstMorph}");
    }

    /// <summary>The place, and with it the points one unit away from the bone.</summary>
    public void Bones()
    {
        Assert.Empty(_result.Problems);
        Assert.Empty(_result.UnknownBones);
        Assert.True(
            _result.WorstBone <= MotionResult.BoneLimit && _result.WorstTurned <= MotionResult.BoneLimit,
            string.Join('\n', _result.WorstBones.Select(b => $"{b.Model} {b.Bone}, frame {b.Frame}: place {b.Position}, turned {b.Turned}{(b.Displayed ? "" : ", hidden")}")));
    }

    public void Accessories()
    {
        Assert.Empty(_result.Problems);
        Assert.True(_result.WorstAccessory <= MotionResult.AccessoryLimit, $"{_result.AccessoryName}, frame {_result.AccessoryFrame}: {_result.WorstAccessory}");
    }

    public void Light()
    {
        Assert.Empty(_result.Problems);
        Assert.True(_result.WorstLight <= MotionResult.LightLimit, $"{_result.WorstLight}");
    }

    /// <summary>
    /// Place and target within 0.001, angles within 0.0001 radians. The width of the picture is not looked at: for the old
    /// samples it is set by hand and not in the project.
    /// </summary>
    public void Camera()
    {
        Assert.Empty(_result.Problems);
        for (var i = 0; i < _recorded.Count; i++)
        {
            if (_recorded[i].Camera is not { } a || _ours[i].Camera is not { } b)
            {
                continue;    // all models are hidden
            }

            var (from, to) = (Placed(a), Placed(b));

            // How far the target is, is not recorded: ours is taken for both, so a wrong one shows in the place.
            var distance = b.View.M43;
            var place = (from.Translation - to.Translation).Length();
            var target = (from.Translation + (Forward(from) * distance) - to.Translation - (Forward(to) * distance)).Length();
            var angle = Math.Max(Angle(Forward(from), Forward(to)), Angle(Up(from), Up(to)));
            var isPerspective = a.Projection.M34 != 0;
            Assert.True(isPerspective == (b.Projection.M34 != 0), $"perspective, frame {_recorded[i].Number}");
            var view = isPerspective
                ? Math.Abs(2 * Math.Atan(1 / a.Projection.M22) - 2 * Math.Atan(1 / b.Projection.M22))
                : new[] { a.Projection.M11 - b.Projection.M11, a.Projection.M22 - b.Projection.M22, a.Projection.M33 - b.Projection.M33, a.Projection.M43 - b.Projection.M43 }.Max(Math.Abs);
            Assert.True(
                place <= 0.001 && target <= 0.001 && angle <= 0.0001 && view <= 0.0001,
                $"frame {_recorded[i].Time * 30}: place {place}, target {target}, angle {angle}, view angle {view}");
        }
    }

    private static Matrix4x4 Placed(MotionCamera camera)
    {
        Assert.True(Matrix4x4.Invert(camera.World * camera.View, out var place));
        return place;
    }

    private static Vector3 Up(Matrix4x4 m) => new(m.M21, m.M22, m.M23);

    private static Vector3 Forward(Matrix4x4 m) => new(m.M31, m.M32, m.M33);

    private static double Angle(Vector3 a, Vector3 b) => Math.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b));
}
