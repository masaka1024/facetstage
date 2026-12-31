using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What hangs on bones of physics follows their swing one picture late: <see cref="MmdAssumptions.SwingsOnePictureLate"/>.</summary>
public sealed class SwingTests
{
    /// <summary>Loads the project of a recording with physics.</summary>
    internal static Scene.Project Load(string recording)
    {
        var name = recording.Replace("_physics", "", StringComparison.Ordinal);
        if (name is not ("alicia" or "ik_bones" or WorkScenes.Hair))
        {
            return ProjectFiles.Load(name);
        }

        var path = Path.Combine(TestPaths.Require("check:" + Folders.WorkName), name + ".pmm");
        Assert.SkipUnless(File.Exists(path), $"{name}.pmm がありません（dotnet run --project tools\\motions -- work{(name == WorkScenes.Hair ? "。testdata.json の v4x も要ります" : "")}）。");
        return ProjectFiles.Open(path);
    }

    /// <summary>For each bone, whether physics moves it, and whether one of its parents is such a bone.</summary>
    private static (bool[] IsMoved, bool[] IsBelow) Bones(ModelData data)
    {
        var (moved, below) = (new bool[data.Bones.Length], new bool[data.Bones.Length]);
        foreach (var body in data.RigidBodies.Where(b => b.Mode != 0 && (uint)b.Bone < (uint)moved.Length))
        {
            moved[body.Bone] = true;
        }

        foreach (var bone in BoneOrder.ParentsFirst([.. data.Bones.Select(b => b.Parent)]))
        {
            below[bone] = data.Bones[bone].Parent is >= 0 and var parent && (moved[parent] || below[parent]);
        }

        return (moved, below);
    }

    /// <summary>
    /// Physics is not the same twice, so the bones of physics get the places that MMD's physics gave them, picture by picture; from there on it is the rule of the program, with its own
    /// memory of the picture before, that places all others.
    /// </summary>
    /// <param name="nudge">Added to the places from the recording, to see what rounding can do.</param>
    /// <returns>For each picture but the first, and each bone that physics does not move itself, how far it is from MMD's.</returns>
    internal static IEnumerable<(int Frame, int Model, int Bone, bool IsBelow, float Distance)> FedWithMmdsSwing(
        Scene.Project project, IReadOnlyList<MotionFrame> run, Vector3 nudge = default)
    {
        var models = project.Models.Select(m => m.Model).ToArray();
        var bones = models.Select(m => Bones(m.Data)).ToArray();
        var physics = models.Select(m => new ModelPhysics(m.Data)).ToArray();
        var followsKeys = project.Document.Settings.PhysicsMode != (int)PhysicsMode.Always;
        for (var i = 0; i < run.Count; i++)
        {
            for (var m = 0; m < models.Length; m++)
            {
                physics[m].GoOn();
                models[m].PhysicsPoses = physics[m].Poses;
            }

            project.Apply(run[i].Number);
            for (var m = 0; m < models.Length; m++)
            {
                physics[m].Swing.GoOn(models[m], followsKeys);
                models[m].Swing = physics[m].Swing.At(1);
                (models[m].PhysicsMoves, models[m].KeysCanStopPhysics) = (physics[m].Moves, followsKeys);
            }

            project.SolveBeforePhysics(run[i].Number);
            for (var m = 0; m < models.Length; m++)
            {
                for (var bone = 0; bone < bones[m].IsMoved.Length; bone++)
                {
                    if (bones[m].IsMoved[bone] && !(followsKeys && models[m].PhysicsOff[bone]))
                    {
                        Assert.True(models[m].SetPhysicsWorld(bone, run[i].Models[m].Bones[bone] * Matrix4x4.CreateTranslation(nudge)));
                    }
                }
            }

            project.SolveAfterPhysics();
            for (var m = 0; m < models.Length; m++)
            {
                physics[m].Swing.Keep(models[m]);
                physics[m].Keep(models[m]);
                for (var bone = 0; bone < bones[m].IsMoved.Length && i > 0; bone++)
                {
                    if (!bones[m].IsMoved[bone] || (followsKeys && models[m].PhysicsOff[bone]))
                    {
                        yield return (run[i].Number, m, bone, bones[m].IsBelow[bone], BoneModels.Distance(models[m].Worlds[bone], run[i].Models[m].Bones[bone]));
                    }
                }
            }
        }
    }

    /// <summary>
    /// All bones that physics does not move, in all pictures but the first. Among them are the ends of chains with IK whose links swing, and in physics_2 and 3 those below hair that keys take out of
    /// physics at 420 and give back at 460.
    /// </summary>
    [Theory]
    [InlineData("alicia_physics", 4)]
    [InlineData("sample1_physics", 11)]
    [InlineData("sample2_physics", 58)]
    [InlineData("sample3_physics", 99)]
    [InlineData("physics_1", 33)]
    [InlineData("physics_1_nofloor", 33)]
    [InlineData("physics_2", 33)]
    [InlineData("physics_3", 33)]
    public void FedWithMmdsSwing_AllOthersMatchMmd(string recording, int below)
    {
        var project = Load(recording);
        var run = MotionLog.Read(Recorded(recording)).LongestRun();
        var bones = project.Models.Select(m => Bones(m.Model.Data)).ToArray();
        var worst = (Distance: -1f, What: "");
        HashSet<(int, int)> hanging = [];
        foreach (var (frame, model, bone, isBelow, distance) in FedWithMmdsSwing(project, run))
        {
            if (isBelow && !bones[model].IsMoved[bone])
            {
                hanging.Add((model, bone));
            }

            if (!(distance <= worst.Distance))
            {
                worst = (distance, $"{project.Models[model].Model.Data.Bones[bone].Name} at {frame}");
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{hanging.Count} bones below swinging ones, worst of all {worst}");
        Assert.Equal(below, hanging.Count);
        Assert.True(worst.Distance <= MotionResult.BoneLimit, $"{worst}");
    }

    private static string Recorded(string name)
    {
        var path = Path.Combine(TestPaths.Require("motion:"), name, "run", "motion.bin");
        Assert.SkipUnless(File.Exists(path), $"MMDの記録 {name} がありません。");
        return path;
    }

    /// <summary>
    /// The program as a whole, with its own physics: the bones that hang directly on a chain of physics are where the chain of the frame before would be on its bearer of now. Seen from the
    /// matrices alone, which know nothing of how they came about.
    /// </summary>
    [Theory]
    [InlineData("alicia_physics")]
    [InlineData("sample1_physics")]
    [InlineData("physics_1")]
    public void Playing_ShowsTheSwingOfTheFrameBefore(string recording)
    {
        var project = Load(recording);
        var physics = new ProjectPhysics(project);
        var model = project.Models[Array.FindIndex([.. project.Models], m => m.Model.Data.RigidBodies.Any(b => b.Mode != 0))].Model;
        var (isMoved, _) = Bones(model.Data);
        var hanging = Enumerable.Range(0, isMoved.Length).Where(b => !isMoved[b] && ParentOf(b) >= 0 && isMoved[ParentOf(b)]).ToArray();
        Assert.NotEmpty(hanging);
        physics.Jump(0);
        var before = model.Worlds.ToArray();
        var (worst, ofNow) = (0f, 0f);
        for (var frame = 1; frame <= 200; frame++)
        {
            physics.Play(frame);
            var now = model.Worlds.ToArray();
            foreach (var bone in hanging)
            {
                var parent = ParentOf(bone);
                var bearer = parent;
                while (bearer >= 0 && isMoved[bearer])
                {
                    bearer = ParentOf(bearer);
                }

                var rest = Matrix4x4.CreateTranslation(model.Data.Bones[bone].Position - model.Data.Bones[parent].Position);
                Assert.True(Matrix4x4.Invert(before[bearer], out var fromBearer));
                worst = MathF.Max(worst, BoneModels.Distance(now[bone], rest * before[parent] * fromBearer * now[bearer]));
                ofNow = MathF.Max(ofNow, BoneModels.Distance(now[bone], rest * now[parent]));
            }

            before = now;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{hanging.Length} bones, worst {worst}, against the frame itself {ofNow}");
        Assert.True(worst <= MotionResult.BoneLimit, $"{worst}");
        Assert.True(ofNow > 0.1f, $"Nothing swung, so this shows nothing: {ofNow}");

        int ParentOf(int bone) => model.Data.Bones[bone].Parent;
    }

    /// <summary>However many pictures are shown, also the same twice, a whole frame is the same to the last bit; and what lies between lies between.</summary>
    [Fact]
    public void Swing_DoesNotHangOnTheSpeedOfTheDisplay()
    {
        var (slow, fast) = (Load("physics_2"), Load("physics_2"));
        var (bySteps, byQuarters) = (new ProjectPhysics(slow), new ProjectPhysics(fast));
        var (one, other) = (slow.Models[0].Model, fast.Models[0].Model);
        var tip = one.IndexOf("肩髪先");
        bySteps.Jump(400);
        byQuarters.Jump(400);
        for (var frame = 401; frame <= 470; frame++)
        {
            var from = other.Worlds[tip].Translation;
            var way = 0f;
            var last = from;
            for (var i = 1; i <= 4; i++)
            {
                byQuarters.Play(frame - 1 + (i / 4f));
                way += Vector3.Distance(last, other.Worlds[tip].Translation);
                last = other.Worlds[tip].Translation;
                if (i == 2)
                {
                    var shown = other.Worlds.ToArray();
                    byQuarters.Play(frame - 0.5f);
                    Assert.Equal(shown, other.Worlds.ToArray());
                }
            }

            Assert.InRange(way, 0, (1.6f * Vector3.Distance(from, last)) + 0.1f);
            if (frame % 3 == 0)
            {
                bySteps.Play(frame);    // two are never shown
                Assert.Equal(one.Worlds.ToArray(), other.Worlds.ToArray());
            }
        }
    }

    /// <summary>After it has come to rest a bone hangs where its parent is; the keys alone have it elsewhere.</summary>
    [Fact]
    public void FirstPicture_HangsOnThePoseAtRest()
    {
        var project = Load("physics_1");
        var model = project.Models[0].Model;
        var (tip, parent) = (model.IndexOf("肩髪先"), model.IndexOf("肩髪５"));
        project.Solve(0);
        var keyed = model.Worlds[tip].Translation;
        new ProjectPhysics(project).Jump(0);
        var rest = Matrix4x4.CreateTranslation(model.Data.Bones[tip].Position - model.Data.Bones[parent].Position);
        Assert.Equal(0, BoneModels.Distance(rest * model.Worlds[parent], model.Worlds[tip]), 0.0001f);
        Assert.True(Vector3.Distance(keyed, model.Worlds[tip].Translation) > 0.1f);
    }

    /// <summary>
    /// Bones after physics follow at once what they hang on or follow, those before it keep the swing of the picture before; and the second half can be repeated.
    /// </summary>
    [Fact]
    public void AfterPhysics_FollowsAtOnce()
    {
        static Bone Bone(string name, Vector3 at, int parent = -1) => BoneModels.Bone(name, at, parent);
        var after = Bone("後", new(0, 7, 0), 0);
        after.Flags |= BoneFlags.AfterPhysics;
        var model = new SceneModel(BoneModels.Model(Bone("髪", new(0, 10, 0)), Bone("前", new(0, 8, 0), 0), after, Bone("前の子", new(0, 6, 0), 1)));
        var swing = new BoneSwing(4);
        swing.To[0] = new SwungBone(new Vector3(1, 0, 0), Quaternion.Identity, true);
        model.Swing = swing;
        model.SolveBeforePhysics();
        Assert.True(model.SetPhysicsWorld(0, Matrix4x4.CreateTranslation(5, 10, 0)));
        for (var i = 0; i < 2; i++)
        {
            model.SolveAfterPhysics();
            BoneModels.Near(new Vector3(5, 10, 0), model.Worlds[0].Translation);
            BoneModels.Near(new Vector3(1, 8, 0), model.Worlds[1].Translation);
            BoneModels.Near(new Vector3(5, 7, 0), model.Worlds[2].Translation);
            BoneModels.Near(new Vector3(1, 6, 0), model.Worlds[3].Translation);
        }

        var kept = new SwungBone?[4];
        model.KeepSwing(kept, new bool[4]);
        Assert.Equal(new Vector3(5, 0, 0), kept[0]!.Value.Move);
        Assert.All(kept[1..], k => Assert.Null(k));

        // Without it all hangs on what physics says now.
        model.Swing = null;
        model.SolveBeforePhysics();
        Assert.True(model.SetPhysicsWorld(0, Matrix4x4.CreateTranslation(5, 10, 0)));
        model.SolveAfterPhysics();
        BoneModels.Near(new Vector3(5, 6, 0), model.Worlds[3].Translation);
    }

    /// <summary>
    /// The same with the real model, in five seconds of a dance: the first links of its hair, which carry the ribbons and the roots, stay as they are without IK. They turned by 147 degrees in
    /// most pictures when IK had them alone.
    /// </summary>
    [Fact]
    public void V4x_HairStaysOnTheHead()
    {
        var project = Load(WorkScenes.Hair);
        var run = Played(project, MmdAssumptions.IkOnSwinging);
        TestContext.Current.TestOutputHelper!.WriteLine(string.Join('\n', Enum.GetValues<SwingingChain>().Select(way => $"{way}: {FirstLinks(project, Played(project, way))}")));
        foreach (var name in new[] { "右髪１", "左髪１" })
        {
            var bone = project.Models[0].Model.IndexOf(name);
            Assert.All(run.Skip(1), f => Assert.InRange(Degrees(f.Models[0].Bones[project.Models[0].Model.Data.Bones[bone].Parent], f.Models[0].Bones[bone]), 0, 0.1f));
        }
    }

    /// <summary>
    /// Whatever of the three ways MMD has, the recording v4x_hair shows which: a run that is made with one of them fits that one alone, by far.
    /// </summary>
    [Fact]
    public void V4x_TheRecordingWillTellTheWaysApart()
    {
        var project = Load(WorkScenes.Hair);
        foreach (var made in Enum.GetValues<SwingingChain>())
        {
            var run = Played(project, made);
            foreach (var asked in Enum.GetValues<SwingingChain>())
            {
                var worst = Worst(project, run, asked);
                TestContext.Current.TestOutputHelper!.WriteLine($"made with {made}, asked for {asked}: worst {worst}");
                Assert.InRange(worst.Distance, asked == made ? 0 : 1, asked == made ? MotionResult.BoneLimit : float.MaxValue);
            }
        }
    }

    private static IReadOnlyList<MotionFrame> Played(Scene.Project project, SwingingChain way)
    {
        project.Models[0].Model.IkOnSwinging = way;
        return new ProjectMotionLog(project, new ProjectPhysics(project)).All().Frames;
    }

    /// <summary>How far the bones that physics does not move are from a run at most, when IK treats chains that swing in this way.</summary>
    internal static (float Distance, string Bone, int Frame) Worst(Scene.Project project, IReadOnlyList<MotionFrame> run, SwingingChain way)
    {
        Array.ForEach([.. project.Models], m => m.Model.IkOnSwinging = way);
        return FedWithMmdsSwing(project, run).Select(d => (d.Distance, project.Models[d.Model].Model.Data.Bones[d.Bone].Name, d.Frame)).Max();
    }

    /// <summary>For the links of IK without a body whose chain has some with one: how far they are turned against their parents.</summary>
    internal static string FirstLinks(Scene.Project project, IReadOnlyList<MotionFrame> run)
    {
        var data = project.Models[0].Model.Data;
        var (isMoved, _) = Bones(data);
        var links = data.Bones.Where(b => b.Ik is not null && b.Ik.Links.Any(l => isMoved[l.Bone])).SelectMany(b => b.Ik!.Links).Select(l => l.Bone).Where(b => !isMoved[b]);
        return string.Join(", ", links.Select(bone =>
        {
            var angles = run.Skip(1).Select(f => Degrees(f.Models[0].Bones[data.Bones[bone].Parent], f.Models[0].Bones[bone])).Order().ToArray();
            return $"{data.Bones[bone].Name} {angles[angles.Length / 2]:F1} degrees at the median, up to {angles[^1]:F1}";
        }));
    }

    /// <summary>The angle from one matrix to the other.</summary>
    internal static float Degrees(in Matrix4x4 from, in Matrix4x4 to)
    {
        var turn = to * Matrix4x4.Transpose(@from with { Translation = default });
        var sine = new Vector3(turn.M23 - turn.M32, turn.M31 - turn.M13, turn.M12 - turn.M21).Length();
        return MathF.Atan2(sine, turn.M11 + turn.M22 + turn.M33 - 1) * 180 / MathF.PI;
    }

    /// <summary>
    /// Hair of which only the lower links have bodies, as that of Tda式初音ミクV4X. When IK turned the links that physics leaves alone, these had to make up for the whole swing, and the hair
    /// tore off at the head. Confirmed by v4x_hair. The whole model is then as if the IK were off, also in what the free link takes from another bone.
    /// </summary>
    [Fact]
    public void ChainThatSwingsInPart_IsLeftAloneByIk()
    {
        var ear = BoneModels.Bone("髪１", new(1, 20, 0), 0).Append(4, 0.5f);
        var model = new SceneModel(BoneModels.Model(
            BoneModels.Bone("頭", new(0, 20, 0)), ear, BoneModels.Bone("髪２", new(3, 20, 0), 1), BoneModels.Bone("髪先", new(5, 20, 0), 2), BoneModels.Bone("元", new(0, 0, 0)),
            BoneModels.Bone("髪ＩＫ", new(5, 20, 0), 0).Ik(3, 10, 1, BoneModels.Free(2), BoneModels.Free(1))));
        model.Moves[5] = new(0, -1, 0);
        model.Rotations[1] = BoneModels.Around(Vector3.UnitZ, 10);
        model.Rotations[4] = BoneModels.Around(Vector3.UnitZ, 20);
        var swing = new BoneSwing(6);
        swing.To[2] = new SwungBone(null, BoneModels.Around(Vector3.UnitZ, 90), true);
        model.Swing = swing;
        model.SolveAll();
        var withIk = model.Worlds.ToArray();
        BoneModels.IsTurned(withIk[1], Vector3.UnitZ, 20);
        BoneModels.IsTurned(withIk[2], Vector3.UnitZ, 110);
        model.IkOn[5] = false;
        model.SolveAll();
        Assert.Equal(model.Worlds.ToArray(), withIk);

        // The same before physics has moved anything: from there it takes how the free link stands, for its own bodies and for the picture after.
        model.IkOn[5] = true;
        model.Swing = null;
        (model.PhysicsMoves, model.KeysCanStopPhysics) = ([false, false, true, false, false, false], true);
        model.SolveBeforePhysics();
        BoneModels.IsTurned(model.Worlds[1], Vector3.UnitZ, 20);

        // When physics has nothing to say, by the keys or at all, IK works on both.
        model.PhysicsOff[2] = true;
        model.SolveAll();
        BoneModels.Near(model.Place("髪ＩＫ"), model.Place("髪先"), 0.3f);
        model.PhysicsOff[2] = false;
        model.PhysicsMoves = null;
        model.SolveAll();
        BoneModels.Near(model.Place("髪ＩＫ"), model.Place("髪先"), 0.3f);
    }
}
