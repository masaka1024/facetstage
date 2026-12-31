using System.Numerics;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;
using PmmWriter = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

using BoneKey = FacetStage.Motions.BoneKey;
using Project = FacetStage.Scene.Project;

/// <summary>
/// Bones that hang on or follow one that is calculated later. MMD takes it as it was in the frame before, and so do we, by solving that
/// frame too. The bones have the names of those of the rig, as the keys are written for it; "mover" is always the one with keys, which goes 1
/// along X and turns 1 degree about Z in a frame.
/// </summary>
public sealed class LaterBonesTests
{
    private const string Mover = RigModel.Source;
    private static readonly string[] Names = ["全ての親", RigModel.Fixed, "軸固定の先", RigModel.SourceParent, "回転半分", "回転逆", "回転二倍", "移動半分", "回転移動", "ローカル", "付与の付与", RigModel.Late];
    private static readonly float[] Frames = [20, 0, 3, 2.5f, 19, 1, 2, 0.5f, 20, 20, 1.5f, 40];

    /// <summary>A project whose models have the bones of <paramref name="models"/>, in this order of calculation. The outer parents hold all the time.</summary>
    private static Project Play(ModelData[] models, Vector3 shift, params (int Model, string Bone, int OnModel, string On)[] parents)
    {
        using var folder = new TempFolder();
        var path = folder.Write("rig.pmx", RigModel.Write());
        var info = ModelInfo.Load(path);
        var written = new FacetStage.Motions.Project();
        for (var i = 0; i < models.Length; i++)
        {
            var model = new ProjectModel(info, path) { CalculationOrder = i + 1 };
            model.Bone(Mover, new BoneKey(100, shift, Around(Vector3.UnitZ, 100)));
            if (parents.Where(p => p.Model == i).ToArray() is { Length: > 0 } own)
            {
                model.Display(0, parents: [.. own.Select(p => (p.Bone, new Parent(p.OnModel, info.Bone(p.On))))]);
            }

            written.Models.Add(model);
        }

        var file = folder.Write("later.pmm", PmmWriter.Write(written));
        var read = Project.Load(file, new AssetLocator(Path.GetDirectoryName(path)!, file));
        var scenes = models.Select(m => new SceneModel(m)).ToArray();
        var numbers = read.Models.Select(m => m.Source.Number).ToList();
        return new Project
        {
            File = read.File, Document = read.Document, Width = 1, Height = 1, Accessories = [], Camera = read.Camera, Light = read.Light, Gravity = read.Gravity,
            SelfShadow = read.SelfShadow, LastFrame = 100, Warnings = [], EffectFiles = read.EffectFiles, EffectObjects = read.EffectObjects,
            Models =
            [
                .. read.Models.Select((m, i) => m with
                {
                    Model = scenes[i],
                    Motion = new ModelMotion(m.Source, models[i], Find, []),
                }),
            ],
        };

        OutsideParent Find(PmmBoneRef parent)
        {
            var at = numbers.IndexOf(parent.Model);
            return at < 0 ? OutsideParent.None : new OutsideParent(scenes[at], scenes[at].IndexOf(info.Bones[parent.Bone]));
        }
    }

    private static Project Play(ModelData model) => Play([model], new Vector3(100, 0, 0));

    /// <summary>What the mover does at a frame that lies some frames before this one, but not before 0.</summary>
    private static float Back(float frame, int by) => Math.Max(0, frame - by);

    [Fact]
    public void Child_OfALaterParent_StandsOnTheFrameBefore()
    {
        var project = Play(Model(Bone(Names[1], new(0, 2, 0), 1), Bone(Mover, default)));
        Assert.Equal(1, project.Models[0].Model.EarlierFrames);
        foreach (var frame in Frames)
        {
            project.Solve(frame);
            var (model, before) = (project.Models[0].Model, Back(frame, 1));
            Near(new Vector3(frame, 0, 0), model.Place(Mover));
            IsTurned(model.World(Names[1]), Vector3.UnitZ, before);
            Near(new Vector3(before, 0, 0) + Turned(new Vector3(0, 2, 0), Vector3.UnitZ, before), model.Place(Names[1]));
        }
    }

    /// <summary>The turn is of the frame before, the movement of the same one: move_rig, bone 先の階層.</summary>
    [Theory]
    [InlineData(1, BoneFlags.None)]
    [InlineData(0, BoneFlags.None)]
    [InlineData(0, BoneFlags.AfterPhysics)]
    public void Follower_OfALaterSource_TurnsAsInTheFrameBefore(int layer, BoneFlags source)
    {
        var mover = Bone(Mover, default, layer: layer);
        mover.Flags = source;
        var project = Play(Model(Bone(Names[1], default).Append(1, 1, BoneFlags.AppendRotation | BoneFlags.AppendTranslation), mover));
        foreach (var frame in Frames)
        {
            project.Solve(frame);
            IsTurned(project.Models[0].Model.World(Names[1]), Vector3.UnitZ, Back(frame, 1));
            Near(new Vector3(frame, 0, 0), project.Models[0].Model.Place(Names[1]));
        }
    }

    /// <summary>A later source that itself follows an earlier bone has what that gives it in the frame before: one frame is enough.</summary>
    [Fact]
    public void Follower_OfALaterFollower_NeedsOneFrame()
    {
        var project = Play(Model(Bone(Mover, default), Bone(Names[1], default).Append(2, 1), Bone(Names[2], default, layer: 1).Append(0, 2)));
        Assert.Equal(1, project.Models[0].Model.EarlierFrames);
        project.Solve(20);
        IsTurned(project.Models[0].Model.World(Names[1]), Vector3.UnitZ, 2 * 19);
        IsTurned(project.Models[0].Model.World(Names[2]), Vector3.UnitZ, 2 * 20);
    }

    /// <summary>Each step of a chain is one frame later than the one after it.</summary>
    [Fact]
    public void Chain_OfTwo_GoesTwoFramesBack()
    {
        var project = Play(Model(
            Bone(Names[1], default, 1), Bone(Names[2], default, 2), Bone(Mover, default), Bone(Names[3], default).Append(4, 1), Bone(Names[4], default, layer: 1).Append(5, 1), Bone(Names[5], default, layer: 2).Append(2, 1)));
        var model = project.Models[0].Model;
        Assert.Equal(2, model.EarlierFrames);
        Assert.Empty(model.Warnings);
        foreach (var frame in Frames)
        {
            project.Solve(frame);
            Near(new Vector3(Back(frame, 1), 0, 0), model.Place(Names[2]));
            Near(new Vector3(Back(frame, 2), 0, 0), model.Place(Names[1]));
            IsTurned(model.World(Names[5]), Vector3.UnitZ, frame);
            IsTurned(model.World(Names[4]), Vector3.UnitZ, Back(frame, 1));
            IsTurned(model.World(Names[3]), Vector3.UnitZ, Back(frame, 2));
        }
    }

    /// <summary>Eleven steps, of which eight are done; the earliest of these frames takes the rest as if it were calculated in time.</summary>
    [Fact]
    public void Chain_BeyondTheBound_EndsThere()
    {
        var project = Play(Model([.. Enumerable.Range(1, 11).Select(i => Bone(Names[i], default, i)), Bone(Mover, default)]));
        var model = project.Models[0].Model;
        Assert.Equal(MmdAssumptions.MostEarlierFrames, model.EarlierFrames);
        Assert.Contains("8 フレーム", Assert.Single(model.Warnings));
        foreach (var frame in Frames)
        {
            var before = model.TimesSolved;
            project.Solve(frame);
            Assert.Equal(1 + Math.Min(8, (int)Math.Ceiling(frame)), model.TimesSolved - before);
            for (var i = 1; i <= 11; i++)
            {
                Near(new Vector3(Back(frame, Math.Min(12 - i, 8)), 0, 0), model.Place(Names[i]));
            }
        }
    }

    /// <summary>
    /// A real ring: the goal of IK hangs on a later bone, which hangs on the link that the IK turns. MMD would go back to where it began to play.
    /// </summary>
    [Fact]
    public void Ring_ThroughIk_IsBounded_AndDependsOnTheFrameOnly()
    {
        static ModelData Data() => Model(
            Bone(Mover, default), Bone(Names[1], default, 0), Bone(Names[2], new(0, 2, 0), 1), Bone(Names[3], new(1, 2, 0), 4).Ik(2, 8, 0.05f, Free(1)), Bone(Names[4], new(0, 2, 0), 1));
        var project = Play(Data());
        Assert.Equal(MmdAssumptions.MostEarlierFrames, project.Models[0].Model.EarlierFrames);
        Assert.Contains("8 フレーム", Assert.Single(project.Models[0].Model.Warnings));
        DependsOnTheFrameOnly(project, () => Play(Data()));
        Assert.True(IsFinite(project.Models[0].Model));
    }

    [Fact]
    public void LaterBones_DependOnTheFrameOnly()
    {
        ModelData Chain() => Model(Bone(Names[1], default, 1), Bone(Names[2], new(0, 1, 0), 2), Bone(Mover, default));
        Project Pair() => Play([Chain(), Chain()], new Vector3(100, 0, 0), (0, Mover, 1, Names[1]), (1, Mover, 0, Names[1]));
        DependsOnTheFrameOnly(Play(Chain()), () => Play(Chain()));
        DependsOnTheFrameOnly(Pair(), Pair);
        DependsOnTheFrameOnly(ProjectFiles.Load("move_rig"), () => ProjectFiles.Load("move_rig"));
    }

    /// <summary>In any order, twice, between frames, with an only half solved one before: always as in a project that never showed anything else.</summary>
    private static void DependsOnTheFrameOnly(Project project, Func<Project> anew)
    {
        foreach (var frame in new[] { 20, 0, 60, 2.5f, 19, 19, 1, 340, 0.5f, 20, 361, 1.5f })
        {
            project.SolveBeforePhysics(Math.Abs(project.LastFrame - frame));
            for (var i = 0; i < 2; i++)
            {
                project.Solve(frame);
                var fresh = anew();
                fresh.Solve(frame);
                foreach (var (a, b) in project.Models.Zip(fresh.Models))
                {
                    Assert.Equal(b.Model.Worlds.ToArray(), a.Model.Worlds.ToArray());
                }
            }
        }
    }

    /// <summary>No model is solved more often than what hangs on it asks for.</summary>
    [Fact]
    public void Solving_OnlyAsOftenAsNeeded()
    {
        ModelData Usual() => Model(Bone(Mover, default), Bone(Names[1], default, 0));
        ModelData Late() => Model(Bone(Names[1], default, 1), Bone(Mover, default));
        void Counts(int[] expected, float frame, Project project)
        {
            project.Solve(3);
            var before = project.Models.Select(m => m.Model.TimesSolved).ToArray();
            project.Solve(frame);
            Assert.Equal(expected, project.Models.Select((m, i) => m.Model.TimesSolved - before[i]));
        }

        var x = new Vector3(100, 0, 0);
        Counts([1], 50, Play(Usual()));
        Counts([2], 50, Play(Late()));
        Counts([1], 0, Play(Late()));
        Counts([1, 2, 1], 50, Play([Usual(), Late(), Usual()], x));
        Counts([2, 2, 1], 50, Play([Usual(), Late(), Usual()], x, (1, Mover, 0, Mover)));    // it hangs on the first
        Counts([1, 2], 50, Play([Usual(), Late()], x, (0, Mover, 0, Mover)));    // on itself is on nothing
        Counts([2, 2], 50, Play([Usual(), Usual()], x, (0, Mover, 1, Mover)));    // on a later model, as before
        Counts([2, 3], 50, Play([Usual(), Late()], x, (0, Mover, 1, Names[1])));    // on a later one that needs one more
        Counts([1], 50, ProjectFiles.Load("move_basic"));
        Counts([1, 1, 1], 50, ProjectFiles.Load("sample1"));
        Counts([2], 50, ProjectFiles.Load("move_rig"));
    }

    [Fact]
    public void LaterBones_BetweenModels()
    {
        static ModelData Late() => Model(Bone(Names[1], default, 1), Bone(Mover, default));
        static ModelData Usual() => Model(Bone(Mover, default));
        var x = new Vector3(100, 0, 0);
        foreach (var frame in Frames)
        {
            // The later bone hangs on another model: both as they were in the frame before.
            var on = Play([Usual(), Late()], x, (1, Mover, 0, Mover));
            on.Solve(frame);
            IsTurned(on.Models[1].Model.World(Mover), Vector3.UnitZ, 2 * frame);
            IsTurned(on.Models[1].Model.World(Names[1]), Vector3.UnitZ, 2 * Back(frame, 1));

            // It hangs on a bone that is late, of a model that is calculated later: two frames.
            var later = Play([Usual(), Late()], default, (0, Mover, 1, Names[1]));
            later.Solve(frame);
            IsTurned(later.Models[1].Model.World(Names[1]), Vector3.UnitZ, Back(frame, 1));
            IsTurned(later.Models[0].Model.World(Mover), Vector3.UnitZ, frame + Back(frame, 2));
        }
    }

    /// <summary>In a PMD the number counts, not that IK and followers come after the others: its tips of IK bones are exact in the recordings.</summary>
    [Fact]
    public void Pmd_LaterIsTheLargerNumber()
    {
        var ik = Model(ModelFormat.Pmd, Bone("上", default), Bone("下", new(0, 1, 0), 0), Bone(Mover, default).Ik(1, 8, 1, Free(0)), Bone(Names[1], default, 2));
        Assert.Equal(0, new SceneModel(ik).EarlierFrames);
        Assert.Equal(1, new SceneModel(Model(ModelFormat.Pmd, Bone(Names[1], default, 1), Bone(Mover, default))).EarlierFrames);
    }

    /// <summary>The links of an IK that stand in the wrong order in the file still hang together: IK calculates them one after the other.</summary>
    [Fact]
    public void Links_OfAnIk_HangOnTheSameFrame()
    {
        var project = Play(Model(Bone(Names[1], new(0, 2, 0), 1), Bone(Names[2], default, 2), Bone(Mover, default), Bone(Names[3], new(-2, 0, 0), 2).Ik(0, 40, 4, Free(1))));
        var model = project.Models[0].Model;
        project.Solve(30);

        // The link hangs on the mover of the frame before; the target on the link as IK turns it in this frame.
        Near(new Vector3(29, 0, 0), model.Place(Names[2]));
        Near(new Vector3(29, 0, 0) + Direction(model.World(Names[2]), new Vector3(0, 2, 0)), model.Place(Names[1]));
        Near(Vector3.Normalize(model.Place(Names[3]) - model.Place(Names[2])), Direction(model.World(Names[2]), Vector3.UnitY), 0.0005f);
    }

    /// <summary>The frames before are solved without physics. What physics moves in this frame, its children follow at once, not to where it was without.</summary>
    [Fact]
    public void Physics_OfALaterParent_IsFollowed()
    {
        var project = Play(Model(Bone(Names[1], default, 1), Bone(Names[2], default, 2), Bone(Mover, default)));
        var model = project.Models[0].Model;
        for (var round = 0; round < 2; round++)
        {
            project.SolveBeforePhysics(20);
            Near(new Vector3(18, 0, 0), model.Place(Names[1]));
            Assert.True(model.SetPhysicsWorld(2, Matrix4x4.CreateTranslation(5, 6, 7)));
            for (var i = 0; i < 2; i++)
            {
                project.SolveAfterPhysics();
                Near(new Vector3(5, 6, 7), model.Place(Names[2]));
                Near(new Vector3(5, 6, 7), model.Place(Names[1]));
            }
        }

        project.Solve(20);
        Near(new Vector3(18, 0, 0), model.Place(Names[1]));
    }

    /// <summary>
    /// The work of IK counts for the picture and not for each of the frames solved for it. One frame of this model is far from the limit, nine are not.
    /// </summary>
    [Fact]
    public void WorkOfIk_IsCountedOverAllFrames()
    {
        const int length = 80;    // A chain this long that never arrives takes all 256 passes.
        static ModelData Heavy(bool isLate)
        {
            var chain = Enumerable.Range(0, length).Select(i => Bone($"{i}", new(i, 0, 0), i - 1));
            var iks = Enumerable.Range(0, 2).Select(i => Bone($"IK{i}", new(0, i % 2 == 0 ? 1000 : -1000, 1)).Ik(length - 1, 40, 0.000001f, [.. Enumerable.Range(0, length - 1).Reverse().Select(Free)]));
            var late = Enumerable.Range(0, 9).Select(i => Bone(i == 8 ? Mover : Names[i + 1], default, isLate && i < 8 ? length + 2 + i + 1 : -1));
            return Model([.. chain, .. iks, .. late]);
        }

        var (usual, later) = (Play(Heavy(false)), Play(Heavy(true)));
        Assert.Equal((0, 8), (usual.Models[0].Model.EarlierFrames, later.Models[0].Model.EarlierFrames));
        usual.Solve(50);
        Assert.False(usual.IsCutShort);
        for (var i = 0; i < 2; i++)
        {
            later.Solve(50);
            Assert.True(later.IsCutShort);
            var once = later.Models[0].Model.Worlds.ToArray();
            later.SolveAfterPhysics();
            Assert.Equal(once, later.Models[0].Model.Worlds.ToArray());
        }

        later.Solve(0);    // one frame only
        Assert.False(later.IsCutShort);
    }

    /// <summary>A long file with many of them stays quick to load and is still bounded.</summary>
    [Fact(Timeout = 20000)]
    public async Task ManyLaterBones_AreBounded() => await Task.Run(
        () =>
        {
            const int count = 60000;
            var model = new SceneModel(Model([.. Enumerable.Range(0, count).Select(i => Bone("骨", default, i + 1).Append(i + 1, 1))]));
            Assert.Equal(MmdAssumptions.MostEarlierFrames, model.EarlierFrames);
        },
        TestContext.Current.CancellationToken);
}
