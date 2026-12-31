using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;
using PmmWriter = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

using BoneKey = FacetStage.Motions.BoneKey;
using Project = FacetStage.Scene.Project;

/// <summary>Order, append, fixed axis, outside parents, morphs and physics of bones. IK is in <see cref="IkTests"/>.</summary>
public sealed class BoneTests
{
    private const BoneFlags Both = BoneFlags.AppendRotation | BoneFlags.AppendTranslation;

    [Fact]
    public void Order_LayerThenIndex()
    {
        var bones = Enumerable.Range(0, 6).Select(i => Bone($"{i}", default, i - 1)).ToArray();
        (bones[0].Layer, bones[2].Layer, bones[4].Layer) = (2, -1, 1);
        bones[1].Flags = bones[2].Flags = BoneFlags.AfterPhysics;

        var steps = BoneOrder.Of(Model(bones));

        Assert.Equal([3, 5, 4, 0, 2, 1], steps.Select(s => s.Bone));
        Assert.Equal([false, false, false, false, true, true], steps.Select(s => s.IsAfterPhysics));
        Assert.All(steps, s => Assert.Equal((s.Bone - 1, -1), (s.Parent, s.AppendParent)));
    }

    /// <summary>A PMD solves its IKs in the order of their list, and then what follows other bones.</summary>
    [Fact]
    public void Order_OfAPmd_IkListThenFollowers()
    {
        var bones = Enumerable.Range(0, 5).Select(i => Bone($"{i}", default)).ToArray();
        bones[0].Append(3, 1);
        bones[1].Ik(3, 1, 1, Free(2));
        bones[4].Ik(3, 1, 1, Free(2));
        var model = Model(ModelFormat.Pmd, bones);
        model.IkOrder = [4, 1];

        Assert.Equal([2, 3, 4, 1, 0], BoneOrder.Of(model).Select(s => s.Bone));
    }

    [Theory]
    [InlineData(60, 0.5f, 30)]
    [InlineData(60, -1, -60)]
    [InlineData(-50, -0.5f, 25)]
    [InlineData(110, 2, 220)]
    [InlineData(220, 0.7f, -98)] // the shorter way round is -140
    [InlineData(60, 0, 0)]
    [InlineData(60, float.NaN, 0)]
    public void Append_Turns(float degrees, float rate, float expected)
    {
        var axis = new Vector3(1, 2, -3);
        var model = new SceneModel(Model(Bone("元", new(0, 5, 0)), Bone("先", new(3, 1, 2)).Append(0, rate)));
        model.Rotations[0] = Around(axis, degrees);
        model.Moves[0] = new Vector3(9, 9, 9);

        model.SolveAll();

        IsTurned(model.Worlds[1], axis, expected);
        Near(new Vector3(3, 1, 2), model.Worlds[1].Translation);
    }

    /// <summary>
    /// Where the other way round is the shorter one, MMD takes 6.28 and not 2 pi from the angle: 200 degrees are -159.8175 (move_rig, frame 80). It
    /// does so for an axis whose largest part is above 0; for the other direction 200 degrees are 160 about the axis turned round, exactly.
    /// </summary>
    [Theory]
    [InlineData(1, 0.5f, -79.90874)]
    [InlineData(1, 2, -319.635)]
    [InlineData(1, 1, -159.8175)]
    [InlineData(-1, 0.5f, -80)]
    [InlineData(-1, 2, -320)]
    public void Append_OfMoreThanHalfATurn(float z, float rate, double expected)
    {
        var model = new SceneModel(Model(Bone("元", default), Bone("先", default).Append(0, rate)));
        model.Rotations[0] = Around(new Vector3(0, 0, z), 200);

        model.SolveAll();

        IsTurned(model.Worlds[1], new Vector3(0, 0, z), expected, 0.00001f);
    }

    /// <summary>A PMD that takes the whole turn takes it as it is.</summary>
    [Fact]
    public void Append_OfTheWholeTurn_InAPmd()
    {
        var model = new SceneModel(Model(ModelFormat.Pmd, Bone("元", default), Bone("先", default).Append(0, 1)));
        model.Rotations[0] = Around(Vector3.UnitZ, 200);

        model.SolveAll();

        IsTurned(model.Worlds[1], Vector3.UnitZ, 200, 0.00001f);
    }

    [Theory]
    [InlineData(BoneFlags.AppendTranslation, 0.5f, 1, 2, -3, 0)]
    [InlineData(Both, -2, -4, -8, 12, -120)]
    public void Append_Moves(BoneFlags what, float rate, float x, float y, float z, float degrees)
    {
        var model = new SceneModel(Model(Bone("元", new(0, 5, 0)), Bone("先", new(3, 1, 2)).Append(0, rate, what)));
        model.Moves[0] = new Vector3(2, 4, -6);
        model.Rotations[0] = Around(Vector3.UnitZ, 60);

        model.SolveAll();

        Near(new Vector3(3 + x, 1 + y, 2 + z), model.Worlds[1].Translation);
        IsTurned(model.Worlds[1], Vector3.UnitZ, degrees);
    }

    /// <summary>What the source gets by append goes on together with its own turn; the parents of the source do not count.</summary>
    [Fact]
    public void Append_Chain()
    {
        var model = new SceneModel(Model(
            Bone("親", default), Bone("元", default, 0), Bone("中", default).Append(1, 0.5f), Bone("先", default).Append(2, 0.5f)));
        model.Rotations[0] = Around(Vector3.UnitZ, 77);
        model.Rotations[1] = Around(Vector3.UnitZ, 60);
        model.SolveAll();
        IsTurned(model.Worlds[2], Vector3.UnitZ, 30);
        IsTurned(model.Worlds[3], Vector3.UnitZ, 15);

        model.Rotations[2] = Around(Vector3.UnitZ, 10);
        model.SolveAll();
        IsTurned(model.Worlds[2], Vector3.UnitZ, 40);
        IsTurned(model.Worlds[3], Vector3.UnitZ, 20);
    }

    /// <summary>What IK does to such a source goes on too.</summary>
    [Fact]
    public void Append_OfAFollowerThatIkTurns()
    {
        var after = Bone("先", default, layer: 1).Append(1, 1);
        var model = new SceneModel(Model(
            Bone("元", default), Bone("中", default).Append(0, 1), Bone("端", new(0, 2, 0), 1), Bone("IK", new(0, 2, 0)).Ik(2, 20, 4, Free(1)), after));
        model.Rotations[0] = Around(Vector3.UnitZ, 20);
        model.Rotations[1] = Around(Vector3.UnitZ, 15);
        model.Moves[3] = new Vector3(-2, -2, 0);    // to the side, which is 90 degrees about Z

        model.SolveAll();

        IsTurned(model.Worlds[1], Vector3.UnitZ, 90, 0.001f);
        IsTurned(model.Worlds[4], Vector3.UnitZ, 90, 0.001f);
    }

    /// <summary>A child turns by the appended turn first, then by the bone's own.</summary>
    [Fact]
    public void Append_ComesBeforeTheBonesOwnTurn()
    {
        var model = new SceneModel(Model(Bone("元", default), Bone("先", default).Append(0, 1)));
        model.Rotations[0] = Around(Vector3.UnitZ, 90);
        model.Rotations[1] = Around(Vector3.UnitX, 90);

        model.SolveAll();

        // About Z, +X goes to +Y, and that about X to +Z. The other way round it would end at +Y.
        Near(Vector3.UnitZ, Direction(model.Worlds[1], Vector3.UnitX));
    }

    [Theory]
    [InlineData(1, 0, 25)] // the source has its part of append already
    [InlineData(0, 0, 5)] // not yet, so its keys: in the same layer the smaller number comes first
    [InlineData(0, 1, 5)]
    public void Append_FromABoneOfAnotherLayer(int followerLayer, int sourceLayer, float expected)
    {
        var follower = Bone("先", default, layer: followerLayer).Append(1, 1);
        var source = Bone("元", default, layer: sourceLayer).Append(2, 1);
        var model = new SceneModel(Model(follower, source, Bone("元の元", default)));
        model.Rotations[1] = Around(Vector3.UnitY, 5);
        model.Rotations[2] = Around(Vector3.UnitY, 20);

        model.SolveAll();

        IsTurned(model.Worlds[0], Vector3.UnitY, expected);
    }

    /// <summary>The flag has no effect in MMD (move_rig, frames 70 to 130): what the parent of the source does is not passed on.</summary>
    [Fact]
    public void Append_Local_IsAsUsual()
    {
        ModelData Data(BoneFlags more) => Model(Bone("親", new(0, 10, 0)), Bone("元", new(2, 10, 0), 0), Bone("先", new(50, 0, 0)).Append(1, 1, Both | more));
        var (local, usual) = (new SceneModel(Data(BoneFlags.AppendLocal)), new SceneModel(Data(BoneFlags.None)));
        foreach (var model in new[] { local, usual })
        {
            model.Rotations[1] = Around(Vector3.UnitZ, 20);
            model.Moves[1] = new Vector3(1, 0, 0);
            model.SolveAll();
        }

        foreach (var model in new[] { local, usual })
        {
            model.Rotations[0] = Around(Vector3.UnitZ, 90);
            model.SolveAll();
            IsTurned(model.Worlds[2], Vector3.UnitZ, 20);
            Near(new Vector3(51, 0, 0), model.Worlds[2].Translation);
        }
    }

    [Theory(Timeout = 5000)]
    [InlineData(BoneFlags.None)]
    [InlineData(BoneFlags.AppendLocal)]
    public async Task Append_Loop_Ends(BoneFlags more)
    {
        // Three in a ring, one that names itself, one that names nothing there is, and a ring of a parent and an append.
        var data = Model(
            Bone("a", default).Append(1, 1, Both | more), Bone("b", default).Append(2, 1, Both | more), Bone("c", default).Append(0, 1, Both | more),
            Bone("自分", default).Append(3, 1, Both | more), Bone("無し", default).Append(99, 1, Both | more), Bone("上", default).Append(6, 1, Both | more), Bone("下", default, 5));
        var model = new SceneModel(data);
        for (var i = 0; i < 7; i++)
        {
            model.Rotations[i] = Around(Vector3.UnitZ, 10);
        }

        await Task.Run(model.SolveAll, TestContext.Current.CancellationToken);

        Assert.True(IsFinite(model));
        Assert.Contains("2 か所", Assert.Single(model.Warnings));
        IsTurned(model.Worlds[3], Vector3.UnitZ, 10);
        IsTurned(model.Worlds[4], Vector3.UnitZ, 10);
        var once = model.Worlds.ToArray();
        model.SolveAll();
        Assert.Equal(once, model.Worlds.ToArray());
    }

    /// <summary>The axis binds only the hand of the user and IK: a key turns the bone as it says (move_rig, frames 60 and 80).</summary>
    [Theory]
    [InlineData(1, 1, 0, 50)] // about the axis
    [InlineData(-1, -1, 0, 50)]
    [InlineData(0, 1, 0, 90)] // off it
    [InlineData(0, -1, 0.2f, 30)]
    [InlineData(1, 1, 0, 250)]
    public void FixedAxis_DoesNotChangeKeys(float x, float y, float z, float degrees)
    {
        var bone = Bone("捩", default);
        (bone.FixedAxis, bone.Flags) = (new Vector3(3, 3, 0), BoneFlags.FixedAxis);
        var free = Bone("零", default);
        free.Flags = BoneFlags.FixedAxis;    // but no direction
        var model = new SceneModel(Model(bone, free));
        model.Rotations[0] = model.Rotations[1] = Around(new Vector3(x, y, z), degrees);

        model.SolveAll();

        IsTurned(model.Worlds[0], new Vector3(x, y, z), degrees);
        IsTurned(model.Worlds[1], new Vector3(x, y, z), degrees);
    }

    /// <summary>Morphs are applied when solving, once however often that is done, and the renderer gets their weights.</summary>
    [Fact]
    public void Morphs_OfGroupsAndBones_AreAppliedOnce()
    {
        var data = Model(Bone("骨", default), Bone("先", default).Append(0, 1, Both));
        data.Morphs =
        [
            new Morph { Type = MorphType.Bone, Bones = [new(0, new Vector3(1, 2, 3), Around(Vector3.UnitZ, 80)), new(77, Vector3.One, Quaternion.Identity)] },
            new Morph { Type = MorphType.Group, Groups = [new(0, 0.5f), new(2, 2), new(-5, 1)] },
            new Morph { Type = MorphType.Material },
        ];
        var model = new SceneModel(data);
        model.Morphs[0] = 0.25f;
        model.Morphs[1] = 0.5f;
        model.Rotations[0] = Around(Vector3.UnitZ, 5);
        model.Moves[0] = Vector3.UnitX;

        for (var i = 0; i < 2; i++)
        {
            model.SolveAll();

            Assert.Equal([0.5f, 0.5f, 1], model.Weights.ToArray());
            Assert.Equal([0.25f, 0.5f, 0], model.Morphs.ToArray());
            Assert.Equal(Vector3.UnitX, model.Moves[0]);
            foreach (var world in model.Worlds)    // append takes the morph too
            {
                IsTurned(world, Vector3.UnitZ, 45);
                Near(new Vector3(1.5f, 1, 1.5f), world.Translation);
            }
        }
    }

    [Fact]
    public void ExternalParent_Follows()
    {
        var other = new SceneModel(Model(Bone("根", default), Bone("手", new(5, 0, 0), 0)));
        var model = new SceneModel(Model(Bone("根", new(0, 1, 0)), Bone("センター", new(0, 8, 0), 0), Bone("頭", new(0, 10, 0), 1)));
        other.Rotations[0] = Around(Vector3.UnitZ, 90);
        model.Moves[0] = new Vector3(100, 0, 0);
        model.Moves[1] = new Vector3(1, 0, 0);
        model.OutsideParents[1] = new OutsideParent(other, 1);
        other.SolveAll();
        model.SolveAll();

        // The hand is at (0, 5) and its X axis points up. The own parent does not count.
        Near(new Vector3(0, 6, 0), model.Place("センター"));
        Near(new Vector3(-2, 6, 0), model.Place("頭"));
        Near(new Vector3(100, 1, 0), model.Place("根"));

        // It lets go.
        model.OutsideParents[1] = OutsideParent.None;
        model.SolveAll();
        Near(new Vector3(101, 8, 0), model.Place("センター"));

        // The whole model: its origin is in the hand, and only bones without a parent hang there.
        model.Moves.Clear();
        model.RootParent = new OutsideParent(other, 1);
        model.SolveAll();
        Near(new Vector3(-1, 5, 0), model.Place("根"));
        Near(new Vector3(-10, 5, 0), model.Place("頭"));

        // What hangs on a model as a whole, that itself hangs somewhere.
        var third = new SceneModel(Model(Bone("根", default))) { RootParent = new OutsideParent(model, -1) };
        third.SolveAll();
        Near(new Vector3(0, 5, 0), third.Place("根"));
        IsTurned(third.Worlds[0], Vector3.UnitZ, 90);
    }

    [Fact]
    public void JumpBetween_AtTheFirstChangeOnTheWay()
    {
        Assert.Equal(140, MmdAssumptions.JumpBetween(0, 300, [140, 180]));
        Assert.Equal(30, MmdAssumptions.JumpBetween(0, 150, [30, 80, 110]));
        Assert.Equal(-1, MmdAssumptions.JumpBetween(150, 300, [30, 80, 110]));
        Assert.Equal(-1, MmdAssumptions.JumpBetween(140, 200, [140]));
        Assert.Equal(-1, MmdAssumptions.JumpBetween(0, 300, []));
    }

    /// <summary>A bone whose own outer parent changes does not move between its keys but jumps there.</summary>
    [Fact]
    public void ExternalParent_OnTheWay_EndsTheMovementBetweenTwoKeys()
    {
        const string bone = RigModel.Source;
        var project = Rigs(models =>
        {
            foreach (var model in models)
            {
                model.Bone(bone, new BoneKey(100, new Vector3(100, 0, 0), Around(Vector3.UnitZ, 100)));
            }

            var parent = new Parent(0, models[0].Info.Bone(RigModel.SourceParent));
            models[1].Display(0);
            models[1].Display(40, parents: (bone, parent));
            models[1].Display(60);
        });
        foreach (var (frame, moved) in new[] { (0f, 0f), (39, 0), (39.5f, 0), (40, 100), (50, 100), (60, 100), (99, 100), (100, 100) })
        {
            project.Apply(frame);
            foreach (var (model, expected) in new[] { (project.Models[0].Model, frame), (project.Models[1].Model, moved) })
            {
                Near(new Vector3(expected, 0, 0), model.Moves[model.IndexOf(bone)], 0.001f);
                IsTurned(Matrix4x4.CreateFromQuaternion(model.Rotations[model.IndexOf(bone)]), Vector3.UnitZ, expected);
            }
        }
    }

    /// <summary>The time of MMD is seconds in single precision. The numbers: 241 / 30f * 30f is 241.00002, one step of a float more.</summary>
    [Fact]
    public void FrameOfBones_IsWhatTheSecondsSay()
    {
        foreach (var frame in new[] { 241, 243, 245, 482, 486, 490, 497, 501, 505 })
        {
            Assert.Equal(MathF.BitIncrement(frame), MmdAssumptions.FrameOfBones(frame));
        }

        foreach (var frame in new[] { 0, 1, 30, 240, 242, 489, 491 })
        {
            Assert.Equal(frame, MmdAssumptions.FrameOfBones(frame));
        }
    }

    [Fact]
    public void ExternalParent_Loop_Ends()
    {
        var a = new SceneModel(Model(Bone("a", new(1, 0, 0))));
        var b = new SceneModel(Model(Bone("b", new(0, 1, 0))));
        a.OutsideParents[0] = new OutsideParent(b, 0);
        b.OutsideParents[0] = new OutsideParent(a, 0);
        a.Moves[0] = b.Moves[0] = Vector3.UnitZ;
        a.SolveAll();
        b.SolveAll();
        Assert.True(IsFinite(a) && IsFinite(b));

        // On itself: none.
        a.OutsideParents[0] = new OutsideParent(a, 0);
        a.RootParent = new OutsideParent(a, -1);
        a.SolveAll();
        a.SolveAll();
        Near(new Vector3(1, 0, 1), a.Place("a"));

        // Numbers that no bone has cannot come from a project, but must not end the program.
        a.OutsideParents[0] = new OutsideParent(b, 7);
        a.SolveAll();
        Near(new Vector3(1, 0, 1), a.Place("a"));
    }

    /// <summary>The same models in every order of times: the matrices depend on nothing but the time.</summary>
    private static void DependsOnNothingButTheTime(Project project, Project again, int[] frames)
    {
        foreach (var frame in frames)
        {
            again.Solve(frame);
            project.Solve(project.LastFrame - frame);
            project.Solve(frame);
            foreach (var (a, b) in project.Models.Zip(again.Models))
            {
                Assert.Equal(a.Model.Worlds.ToArray(), b.Model.Worlds.ToArray());
            }
        }
    }

    [Theory]
    [InlineData("move_parent")]
    [InlineData("move_parent_swapped")]
    public void ExternalParent_InAProject_DependsOnNothingButTheTime(string name) =>
        DependsOnNothingButTheTime(ProjectFiles.Load(name), ProjectFiles.Load(name), [30, 31, 40, 95, 140, 141, 150, 180, 215, 240]);

    /// <summary>
    /// Two models that hang on each other all the time. The first in the order takes the place of the second one frame before, when for its part
    /// the second hung on nothing yet; the second takes that of the first in the same frame.
    /// </summary>
    [Fact]
    public void ExternalParent_Ring_InAProject()
    {
        const string bone = RigModel.Source;
        Project Ring() => Rigs(models =>
        {
            for (var i = 0; i < 2; i++)
            {
                models[i].Bone(bone, new BoneKey(100, i == 0 ? new Vector3(100, 0, 0) : new Vector3(0, 100, 0), Quaternion.Identity));
                models[i].Display(0, parents: (bone, new Parent(1 - i, models[i].Info.Bone(bone))));
            }
        });
        var (project, again) = (Ring(), Ring());

        foreach (var frame in new[] { 50, 1, 80, 0 })
        {
            project.Solve(frame);

            // Each moves by one in a frame, the first along X, the second along Y. A bone that hangs is at the other's place plus its movement;
            // the second hung on nothing is at its own place, 14 high.
            var before = Math.Max(0, frame - 1);
            var first = new Vector3(frame, 14 + before, 0);
            Near(first, project.Models[0].Model.Place(bone), 0.001f);
            Near(first + new Vector3(0, frame, 0), project.Models[1].Model.Place(bone), 0.001f);
        }

        DependsOnNothingButTheTime(project, again, [0, 1, 2, 50, 77, 100]);
    }

    /// <summary>
    /// Without physics both ways to solve a project give the same, also for a model that hangs on a bone calculated after physics: it takes the
    /// place that this bone has in the first half.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the one that hangs is calculated first
    public void BothHalves_AreTheWhole(bool swapped)
    {
        Project Pair() => Rigs(
            models =>
            {
                foreach (var model in models)
                {
                    model.Bone(RigModel.AfterSource, new BoneKey(100, default, Around(Vector3.UnitZ, 100)));
                }

                models[1].Display(0, parents: (RigModel.Source, new Parent(0, models[0].Info.Bone(RigModel.After))));
            },
            swapped);
        var (whole, halves) = (Pair(), Pair());
        foreach (var frame in new[] { 40, 0, 7 })
        {
            whole.Solve(frame);
            halves.SolveBeforePhysics(frame);
            halves.SolveAfterPhysics();

            foreach (var (a, b) in whole.Models.Zip(halves.Models))
            {
                Assert.Equal(a.Model.Worlds.ToArray(), b.Model.Worlds.ToArray());
            }

            // A degree in a frame. From the frame before it takes how the bone stands in the end.
            IsTurned(whole.Models[0].Model.World(RigModel.After), Vector3.UnitZ, frame);
            IsTurned(whole.Models[1].Model.World(RigModel.Source), Vector3.UnitZ, swapped && frame > 0 ? frame - 1 : 0);
        }
    }

    /// <summary>The user hears when a project asks for too much IK.</summary>
    [Fact]
    public void Project_SaysWhenIkIsCutShort()
    {
        var rigs = Rigs(_ => { });
        Assert.False(rigs.IsCutShort);
        rigs.Solve(0);
        Assert.False(rigs.IsCutShort);

        const int count = 4000;
        var bones = Enumerable.Range(0, count).Select(i => Bone($"{i}", new(0, i, 0), i - 1)).ToArray();
        for (var i = 1; i <= 50; i++)
        {
            (bones[^i].Parent, bones[^i].Position) = (-1, new Vector3(i % 2 == 0 ? count : -count, 0, i));    // each to the other side
            bones[^i].Ik(count - 100, int.MaxValue, 0.001f, [.. Enumerable.Range(0, 256).Reverse().Select(Free)]);
        }

        var data = Model(bones);
        var heavy = rigs.Models[0] with { Model = new SceneModel(data), Motion = new ModelMotion(rigs.Models[0].Source, data, _ => OutsideParent.None, []) };
        var project = new Project
        {
            File = rigs.File, Document = rigs.Document, Width = 1, Height = 1, Models = [heavy, rigs.Models[1]], Accessories = [],
            Camera = rigs.Camera, Light = rigs.Light, Gravity = rigs.Gravity, SelfShadow = rigs.SelfShadow, LastFrame = 0, Warnings = [],
            EffectFiles = rigs.EffectFiles, EffectObjects = rigs.EffectObjects,
        };
        var log = new FacetStage.Compare.ProjectMotionLog(project);
        Assert.False(log.IsCutShort);
        log.Frame(0);
        Assert.True(project.IsCutShort && log.IsCutShort);
    }

    /// <summary>A project with two of the models that tools/motions makes.</summary>
    private static Project Rigs(Action<List<ProjectModel>> move, bool swapped = false)
    {
        using var folder = new TempFolder();
        var path = folder.Write("rig.pmx", RigModel.Write());
        var info = ModelInfo.Load(path);
        var project = new FacetStage.Motions.Project
        {
            Models = { new(info, path) { CalculationOrder = swapped ? 2 : 1 }, new(info, path) { CalculationOrder = swapped ? 1 : 2 } },
        };
        move(project.Models);
        var file = folder.Write("pair.pmm", PmmWriter.Write(project));
        var read = Project.Load(file, new AssetLocator(Path.GetDirectoryName(path)!, file));
        Assert.Equal(2, read.Models.Length);
        return read;
    }

    /// <summary>
    /// Whoever is calculated first takes the place that the other had one frame before; whoever comes later takes that of the same frame.
    /// </summary>
    [Theory]
    [InlineData("move_parent", 40, 1, "センター", 0, "左手首", 0)]
    [InlineData("move_parent_swapped", 40, 1, "センター", 0, "左手首", 1)]
    [InlineData("move_parent", 95, 1, "センター", 0, "頭", 0)]
    [InlineData("move_parent", 160, 0, "センター", 1, "右手首", 1)]
    [InlineData("move_parent_swapped", 160, 0, "センター", 1, "右手首", 0)]
    [InlineData("move_parent", 215, 1, "左足ＩＫ", 0, "左手首", 0)]
    [InlineData("move_parent_swapped", 215, 1, "左足ＩＫ", 0, "左手首", 1)]
    public void ExternalParent_OfAProject_FollowsTheOrderOfCalculation(string name, int frame, int child, string bone, int parent, string hand, int framesLate)
    {
        var project = ProjectFiles.Load(name);
        project.Solve(frame - framesLate);
        var place = project.Models[parent].Model.World(hand);

        project.Solve(frame);
        var model = project.Models[child].Model;
        var move = model.Moves[model.IndexOf(bone)];
        Near(place.Translation + Direction(place, move), model.Place(bone), 0.0005f);

        if (hand == "頭")
        {
            return;    // it stands still: センター of ミク jumps at 140 only
        }

        // The hands move so fast that a frame makes a difference that a recording shows.
        var now = project.Models[parent].Model.World(hand);
        project.Solve(frame - 1);
        Assert.True(Distance(now, project.Models[parent].Model.World(hand)) > 0.01f);
    }

    /// <summary>Physics reads all matrices, says where its bones are, and the rest follows.</summary>
    [Fact]
    public void Physics_WritesBetweenTheTwoHalves()
    {
        var after = Bone("後", new(0, 20, 0)).Append(2, 1, Both | BoneFlags.AppendLocal);
        after.Flags |= BoneFlags.AfterPhysics;
        var model = new SceneModel(Model(
            Bone("頭", new(0, 10, 0)), Bone("髪１", new(0, 9, 0), 0), Bone("髪２", new(0, 7, 0), 1), Bone("飾り", new(0, 6, 0), 2), after, Bone("後の子", new(0, 21, 0), 4)));
        model.Moves[0] = new Vector3(3, 0, 0);
        model.Rotations[2] = Around(Vector3.UnitX, 33);
        model.Rotations[3] = Around(Vector3.UnitZ, 90);
        model.SolveBeforePhysics();
        Near(new Vector3(3, 7, 0), model.Place("髪２"));
        Near(new Vector3(0, 20, 0), model.Place("後"));

        // Only the second hair is moved: to (5, 6, 7), turned by 90 degrees about Z, so that its up points to -X.
        var world = new Matrix4x4(0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1);
        Assert.True(model.SetPhysicsWorld(2, world));
        model.SolveAfterPhysics();

        Assert.Equal(world, model.Worlds[2]);
        Near(new Vector3(6, 6, 7), model.Place("飾り"));    // was one below it
        IsTurned(model.Worlds[3], Vector3.UnitZ, 180);
        Near(new Vector3(3, 9, 0), model.Place("髪１"));    // its parent does not feel it
        Near(new Vector3(6, 6, 7), Vector3.Transform(new Vector3(0, 6, 0), model.Skin[2]));

        // Append from a bone of physics, after physics: turned by 90 degrees but not moved.
        Near(new Vector3(0, 20, 0), model.Place("後"));
        Near(new Vector3(-1, 20, 0), model.Place("後の子"));

        // The next frame starts from the keys again, and a broken body leaves the bone there.
        model.SolveBeforePhysics();
        Assert.False(model.SetPhysicsWorld(2, world with { M42 = float.NaN }));
        Assert.False(model.SetPhysicsWorld(2, world with { M11 = float.PositiveInfinity }));
        Assert.False(model.SetPhysicsWorld(2, world with { M41 = 1e30f }));
        model.SolveAfterPhysics();
        Near(new Vector3(3, 7, 0), model.Place("髪２"));
    }

    /// <summary>
    /// Bones after physics take the turn that physics gave their source, as its parent sees it (<see cref="MmdAssumptions.AppendSeesPhysics"/>, undecided), but
    /// are not moved (<see cref="MmdAssumptions.AppendShiftsAfterPhysics"/>). The flag for local append changes nothing.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(-0.5f, false)]
    [InlineData(1, true)] // physics moves the parent too, and says so afterwards
    public void Physics_IsPassedOnByAppend(float rate, bool movesParent)
    {
        static Bone After(Bone bone)
        {
            bone.Flags |= BoneFlags.AfterPhysics;
            return bone;
        }

        var model = new SceneModel(Model(
            Bone("親", new(0, 10, 0)), Bone("髪", new(2, 10, 0), 0), After(Bone("普通", new(20, 0, 0)).Append(1, rate, Both)),
            After(Bone("ローカル", new(30, 0, 0)).Append(1, rate, Both | BoneFlags.AppendLocal))));
        model.Rotations[0] = movesParent ? Quaternion.Identity : Around(Vector3.UnitZ, 90);
        model.Rotations[1] = Around(Vector3.UnitY, 77);    // means nothing while physics has the bone
        model.SolveBeforePhysics();

        // The parent stands at (0, 10) and is turned by 90 degrees: the hair would be at (0, 12). Physics has it one beside, turned by 120.
        Assert.True(model.SetPhysicsWorld(1, Matrix4x4.CreateRotationZ(120 * MathF.PI / 180) * Matrix4x4.CreateTranslation(1, 12, 0)));
        if (movesParent)
        {
            Assert.True(model.SetPhysicsWorld(0, Matrix4x4.CreateRotationZ(90 * MathF.PI / 180) * Matrix4x4.CreateTranslation(0, 10, 0)));
        }

        for (var i = 0; i < 2; i++)    // the second time changes nothing
        {
            model.SolveAfterPhysics();

            IsTurned(model.World("普通"), Vector3.UnitZ, 30 * rate);
            Near(new Vector3(20, 0, 0), model.Place("普通"));
            IsTurned(model.World("ローカル"), Vector3.UnitZ, 30 * rate);
            Near(new Vector3(30, 0, 0), model.Place("ローカル"));
        }

        // The next frame knows nothing of it.
        model.SolveBeforePhysics();
        model.SolveAfterPhysics();
        IsTurned(model.World("普通"), Vector3.UnitY, 77 * rate);
    }

    /// <summary>What physics does to a bone that hangs on another model is taken as seen from there.</summary>
    [Fact]
    public void Physics_OfABoneWithAnOutsideParent_IsPassedOn()
    {
        var other = new SceneModel(Model(Bone("手", new(5, 5, 0))));
        other.Rotations[0] = Around(Vector3.UnitZ, 90);
        other.SolveAll();
        var after = Bone("後", default).Append(0, 1, Both);
        after.Flags |= BoneFlags.AfterPhysics;
        var model = new SceneModel(Model(Bone("飾り", new(1, 2, 3)), after));
        model.OutsideParents[0] = new OutsideParent(other, 0);
        model.SolveBeforePhysics();
        model.SetPhysicsWorld(0, Matrix4x4.CreateRotationZ(100 * MathF.PI / 180) * Matrix4x4.CreateTranslation(5, 7, 0));

        model.SolveAfterPhysics();

        IsTurned(model.Worlds[1], Vector3.UnitZ, 10);
        Near(default, model.Worlds[1].Translation);
        Near(new Vector3(5, 7, 0), model.Worlds[0].Translation);
    }

    [Fact]
    public void SolvingTheSecondHalfAgain_ChangesNothing()
    {
        var after = Bone("後", default).Append(0, 1, Both);
        after.Flags |= BoneFlags.AfterPhysics;
        var model = new SceneModel(Model(Bone("元", default), after));
        model.Rotations[0] = Around(Vector3.UnitZ, 20);
        model.Moves[0] = Vector3.UnitX;
        model.SolveBeforePhysics();
        for (var i = 0; i < 3; i++)
        {
            model.SolveAfterPhysics();
            IsTurned(model.Worlds[1], Vector3.UnitZ, 20);
            Near(default, model.Worlds[1].Translation);
        }
    }

    /// <summary>A link that append turned before physics begins an IK after physics at its keys, each time the second half is solved.</summary>
    [Fact]
    public void SolvingTheSecondHalfAgain_StartsIkAtTheKeys()
    {
        var ik = Bone("IK", new(-2, 0, 0)).Ik(2, 8, 0.05f, Free(1));
        ik.Flags |= BoneFlags.AfterPhysics;
        var model = new SceneModel(Model(Bone("元", default), Bone("中", default).Append(0, 1), Bone("端", new(0, 2, 0), 1), ik));
        model.Rotations[0] = Around(Vector3.UnitZ, 20);
        model.SolveBeforePhysics();
        IsTurned(model.Worlds[1], Vector3.UnitZ, 20);
        for (var i = 0; i < 3; i++)
        {
            model.SolveAfterPhysics();
            IsTurned(model.Worlds[1], Vector3.UnitZ, 8 * 0.05 * 180 / Math.PI);
        }
    }

    /// <summary>The rounding of a file stays in a turn; one that would scale the bones below it does not.</summary>
    [Theory]
    [InlineData(1.00005f, true)]
    [InlineData(0.99995f, true)]
    [InlineData(1.0003f, false)]
    [InlineData(0.995f, false)]
    public void Turn_OfAWrongLength_IsPutRight(float length, bool stays)
    {
        var model = new SceneModel(Model(Bone("骨", default)));
        model.Rotations[0] = Around(Vector3.UnitX, 90) * length;
        model.SolveAll();
        Assert.Equal(stays, Math.Abs(Direction(model.Worlds[0], Vector3.UnitY).Length() - 1) > 0.00002f);
    }

    /// <summary>What is broken in one bone stays there: no number of any model is infinite or none.</summary>
    [Fact]
    public void BrokenNumbers_DoNotSpread()
    {
        ModelData Data() => Model(
            Bone("根", default), Bone("骨", new(0, 1, 0), 0), Bone("子", new(0, 2, 0), 1), Bone("付与", new(3, 0, 0)).Append(1, 1, Both),
            Bone("根本", new(9, 0, 0)), Bone("先", new(9, 2, 0), 4), Bone("IK", new(8, 1, 0), 1).Ik(5, 40, 1, Free(4)));
        foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 1e30f, float.MaxValue })
        {
            var model = new SceneModel(Data());
            var other = new SceneModel(Data()) { RootParent = new OutsideParent(model, 2) };
            model.Moves[0] = new Vector3(3e38f, 0, 0);
            model.Moves[1] = new Vector3(0, bad, 0);
            model.Rotations[1] = new Quaternion(bad, 0, 0, 1);
            model.Rotations[2] = default;
            other.OutsideParents[4] = new OutsideParent(model, 1);

            model.SolveAll();
            other.SolveAll();

            Assert.True(IsFinite(model) && IsFinite(other), $"{bad}");

            // Healthy numbers again: nothing remains.
            model.Reset();
            model.SolveAll();
            Assert.Equal(Matrix4x4.CreateTranslation(0, 2, 0), model.Worlds[2]);
        }

        // Numbers of the file itself.
        var file = Data();
        file.Bones[1].Position = new Vector3(float.NaN, 0, 0);
        file.Bones[3].AppendRate = float.PositiveInfinity;
        file.Morphs = [new Morph { Type = MorphType.Bone, Bones = [new(0, new Vector3(float.NaN), new Quaternion(float.NaN, 0, 0, 0))] }, new Morph { Type = MorphType.Group, Groups = [new(0, float.NaN)] }];
        var damaged = new SceneModel(file);
        damaged.Morphs[0] = 1;
        damaged.Morphs[1] = float.NaN;
        damaged.SolveAll();
        Assert.True(IsFinite(damaged));
        Assert.Equal([1, 0], damaged.Weights.ToArray());
    }

    /// <summary>All forms of damage at once in models made by chance: they end, and say the same each time.</summary>
    [Fact(Timeout = 30000)]
    public async Task DamagedModels_EndWithNumbers()
    {
        await Task.Run(
            () =>
            {
                for (var seed = 0; seed < 300; seed++)
                {
                    var random = new Random(seed);
                    var count = random.Next(1, 40);
                    int Any() => random.Next(-3, count + 3);
                    Vector3 Somewhere() => new(random.Next(-9, 9), random.Next(-9, 9), random.Next(-9, 9));
                    var bones = Enumerable.Range(0, count).Select(i =>
                    {
                        var bone = Bone($"{(random.Next(3) == 0 ? "ひざ" : "骨")}{i}", Somewhere(), Any(), random.Next(-1, 2));
                        bone.Flags = (BoneFlags)random.Next(ushort.MaxValue + 1);
                        (bone.AppendParent, bone.AppendRate, bone.FixedAxis) = (Any(), random.Next(-3, 4), Somewhere());
                        return random.Next(3) > 0 ? bone : bone.Ik(Any(), random.Next(5) == 0 ? int.MaxValue : random.Next(-1, 40), random.Next(-1, 5), [.. Enumerable.Range(0, random.Next(6)).Select(_ => new IkLink(Any(), random.Next(2) == 0, Somewhere(), Somewhere()))]);
                    }).ToArray();
                    var data = Model(random.Next(2) == 0 ? ModelFormat.Pmx : ModelFormat.Pmd, bones);
                    var (first, second) = (new SceneModel(data), new SceneModel(data));
                    foreach (var (model, partner) in new[] { (first, second), (second, first) })
                    {
                        var values = new Random(seed);
                        for (var i = 0; i < count; i++)
                        {
                            model.Moves[i] = new Vector3(values.Next(-9, 9), 0, values.Next(20) == 0 ? float.NaN : 1);
                            model.Rotations[i] = values.Next(9) == 0 ? default : new Quaternion(values.Next(-3, 3), 1, 2, 3);
                            model.OutsideParents[i] = values.Next(9) == 0 ? new OutsideParent(partner, values.Next(-1, count + 2)) : OutsideParent.None;
                        }
                    }

                    for (var round = 0; round < 3; round++)
                    {
                        foreach (var model in new[] { first, second })
                        {
                            model.SolveBeforePhysics();
                            model.SetPhysicsWorld(random.Next(count), Matrix4x4.CreateRotationX(round));
                            model.SolveAfterPhysics();
                            Assert.True(IsFinite(model), $"seed {seed}");
                        }
                    }
                }
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Very long chains, in which each bone also takes from the one before: the time must not grow with the square of the length.</summary>
    [Theory(Timeout = 30000)]
    [InlineData(BoneFlags.None)]
    [InlineData(BoneFlags.AppendLocal)]
    public async Task ManyBones_AreBounded(BoneFlags more)
    {
        const int count = 60000;
        var bones = Enumerable.Range(0, count).Select(i => Bone("骨", new(0, i, 0), i - 1).Append(i - 1, 1, BoneFlags.AppendRotation | more)).ToArray();
        for (var i = 1; i <= 50; i++)
        {
            bones[^i].Ik(count - 100, int.MaxValue, 4, [.. Enumerable.Range(0, count).Select(Free)]);
        }

        var model = new SceneModel(Model(bones));
        model.Rotations[0] = Around(Vector3.UnitX, 1);
        await Task.Run(model.SolveAll, TestContext.Current.CancellationToken);

        Assert.True(IsFinite(model));
        Assert.True(model.IsCutShort);
        Assert.Contains(model.Warnings, w => w.Contains("256 本だけ"));
    }

    /// <summary>
    /// The frames that <see cref="MmdAssumptions"/> names for its assumptions on bones: there the other possibilities are so far away that a
    /// recording decides. The others are calculated here by hand from the keys.
    /// </summary>
    [Fact]
    public void NamedFrames_TellTheAlternativesApart()
    {
        var rig = ProjectFiles.Load("move_rig").Models[0];
        var model = rig.Model;
        void At(float frame)
        {
            rig.Motion.Apply(frame, model);
            model.SolveAll();
        }

        // Fixed axis: as it is, and not only the part about (1, 1, 0), which would be 70.5 degrees, or the whole angle about it.
        At(60);
        IsTurned(model.World("軸固定"), Vector3.UnitY, 90);

        // Append: the keys of 80 say 200 degrees, which count as 159.8175 the other way.
        At(80);
        IsTurned(model.World("軸固定"), Vector3.UnitZ, 90);
        IsTurned(model.World("回転半分"), Vector3.UnitZ, -79.90874);
        IsTurned(model.World("回転二倍"), Vector3.UnitZ, -319.635);
        IsTurned(model.World("付与の付与"), Vector3.UnitZ, -79.90874);

        // Local append is as the usual one, although the parent of the source moves from 70 on.
        foreach (var frame in new[] { 40, 80, 90, 100, 110 })
        {
            At(frame);
            Assert.Equal(0, Distance(model.World("ローカル") * Matrix4x4.CreateTranslation(-2, 0, 0), model.World("回転移動")), 0.00001f);
        }

        // The place of an outside parent: with the bone's own place added it would be 8 or more higher, with the distance in the files elsewhere again.
        var pair = ProjectFiles.Load("move_parent");
        pair.Solve(40);
        var (miku, luka) = (pair.Models[0].Model, pair.Models[1].Model);
        var (rest, hand) = (luka.Data.Bones[luka.IndexOf("センター")].Position, miku.Data.Bones[miku.IndexOf("左手首")].Position);
        Assert.True(rest.Length() > 1 && (rest - hand).Length() > 1);

        // PMD: the hem of the coat stands before the legs in the file, but follows them with what IK does.
        var all = ProjectFiles.Load("sample3");
        var kaito = all.Models.Single(m => m.File.Contains("カイト")).Model;
        var furthest = 0f;
        for (var frame = 0; frame <= all.LastFrame; frame += 10)
        {
            all.Solve(frame);
            var hem = kaito.World("左裾１");
            var key = kaito.Rotations[kaito.IndexOf("左足")];
            var parent = kaito.Worlds[kaito.Data.Bones[kaito.IndexOf("左裾１")].Parent];
            furthest = Math.Max(furthest, Distance(hem with { M41 = 0, M42 = 0, M43 = 0 }, Matrix4x4.CreateFromQuaternion(key) * parent with { M41 = 0, M42 = 0, M43 = 0 }));
        }

        Assert.True(furthest > 0.1f, $"{furthest}");
    }

    /// <summary>A follower in a turned model, by the numbers of the project's keys: the eyes of IA.</summary>
    [Fact]
    public void Append_OfTheEyes_InMovePmx()
    {
        var ia = ProjectFiles.Load("move_pmx").Models[0];
        var head = ia.Model.Data.Bones[ia.Model.IndexOf("右目")].Parent;
        foreach (var (frame, axis, degrees) in new[] { (80, Vector3.UnitY, 30f), (120, Vector3.One, 150), (140, Vector3.UnitY, -139.8175f) })    // 220 degrees less 6.28
        {
            ia.Motion.Apply(frame, ia.Model);
            Assert.True(ia.Model.Rotations[ia.Model.IndexOf("右目")].IsIdentity);
            ia.Model.SolveAll();

            var up = Turned(Vector3.UnitY, axis, degrees * 0.7);
            Near(Direction(ia.Model.Worlds[head], up), Direction(ia.Model.World("右目"), Vector3.UnitY), 0.0005f);
            var side = Turned(Vector3.UnitX, axis, degrees * 0.7);
            Near(Direction(ia.Model.Worlds[head], side), Direction(ia.Model.World("左目"), Vector3.UnitX), 0.0005f);
        }
    }

    /// <summary>A hidden model goes on moving. If it stood still, the bone would stay where it was before it was hidden at 210.</summary>
    [Fact]
    public void HiddenModel_GoesOnMoving()
    {
        var project = ProjectFiles.Load("move_basic");
        var model = project.Models[0].Model;
        float Place(int frame)
        {
            project.Solve(frame);
            return model.Place("ﾈｸﾀｲＩＫ").X - model.Data.Bones[model.IndexOf("ﾈｸﾀｲＩＫ")].Position.X;
        }

        // One unit in ten frames, all the time.
        Assert.Equal([20.9f, 21.5f, 22, 22.5f, 23], new[] { 209, 215, 220, 225, 230 }.Select(Place), (a, b) => MathF.Abs(a - b) < 0.0005f);
        project.Solve(220);
        Assert.False(model.Visible);
    }

    [Fact]
    public void Morphs_OfTheRig_MoveTheirBone()
    {
        var project = ProjectFiles.Load("move_rig");
        foreach (var (frame, weight) in new[] { (220, 1f), (240, 0.5f), (280, 0.5f) })
        {
            project.Solve(frame);
            var world = project.Models[0].Model.World("付与元");
            Near(new Vector3(0, 14, 0) + (new Vector3(1, 2, 3) * weight), world.Translation);
            IsTurned(world, Vector3.UnitZ, 80 * weight);
        }
    }

    /// <summary>
    /// The questions that only move_rig decides, from frame 300 on, by hand from the keys; <see cref="NamedFrames_TellTheAlternativesApart"/> has
    /// the older ones.
    /// </summary>
    [Fact]
    public void LaterQuestions_OfTheRig()
    {
        var project = ProjectFiles.Load("move_rig");
        Assert.Equal(400, project.LastFrame);
        var model = project.Models[0].Model;
        Vector3 Rest(string bone) => model.Data.Bones[model.IndexOf(bone)].Position;
        project.Solve(320);

        // The middle bone takes half of 80 degrees about Z and of 2 along X, and has 60 about X and 1 along Z of its own. The last takes all of it.
        foreach (var v in new[] { Vector3.UnitX, Vector3.UnitY })
        {
            Near(Turned(Turned(v, Vector3.UnitZ, 40), Vector3.UnitX, 60), Direction(model.World(RigModel.ChainEnd), v));
        }

        Near(Rest(RigModel.ChainEnd) + new Vector3(1, 0, 1), model.Place(RigModel.ChainEnd));
        Near(Rest(RigModel.ChainMiddle) + new Vector3(1, 0, 1), model.Place(RigModel.ChainMiddle));

        // A key of 90 about X, then a morph of 90 about Z: +X stays and then goes to +Y. The other way round it ends at +Z.
        Near(Vector3.UnitY, Direction(model.World(RigModel.MorphAndKey), Vector3.UnitX));
        Near(Rest(RigModel.MorphAndKey) + new Vector3(1, 0, -1), model.Place(RigModel.MorphAndKey));

        // The source follows another bone in layer 1. A bone of layer 0 sees that only if it comes after physics; it is turned and not moved. One of
        // layer 2 comes before it and is turned as that was at 319, and a child that comes before it hangs on it as at 319: 47.5 degrees.
        IsTurned(model.World(RigModel.After), Vector3.UnitX, 50);
        Near(Rest(RigModel.After), model.Place(RigModel.After));
        IsTurned(model.World(RigModel.OfAfter), Vector3.UnitX, 47.5);
        Near(Rest(RigModel.OfAfter), model.Place(RigModel.OfAfter));
        Near(model.Place(RigModel.After) + Turned(new Vector3(0, -6, 0), Vector3.UnitX, 47.5), model.Place(RigModel.AfterChild));

        // The flag for local append changes nothing: without the 40 degrees of the source's parent.
        IsTurned(model.World(RigModel.AfterLocal), Vector3.UnitX, 50);
        Near(Rest(RigModel.AfterLocal), model.Place(RigModel.AfterLocal));

        // IK after physics bends its links after the layers.
        Assert.True(Distance(model.World(RigModel.AfterIk + "中") with { M41 = 0, M42 = 0, M43 = 0 }, Matrix4x4.Identity) > 0.3f);
        IsTurned(model.World(RigModel.BesideAfterIk), Vector3.UnitX, 0);

        // A bone of the same layer stands like the link in the end, although it comes before the IK.
        project.Solve(340);
        Assert.True(Matrix4x4.Invert(model.World(RigModel.AppendIk + "根"), out var inverse));
        var link = model.World(RigModel.AppendIk + "中") * inverse;
        Near(Direction(link, Vector3.UnitY), Direction(model.World(RigModel.BeforeIk), Vector3.UnitY));

        // Limits hold for the whole turn of the link: between -120 and -0.5 about X.
        Near(Vector3.UnitX, Direction(link, Vector3.UnitX), 0.0005f);
        Assert.InRange(Math.Atan2(link.M23, link.M33) * 180 / Math.PI, -120.01, -0.49);
    }

    /// <summary>Also with models that hang on each other, for which some frames are calculated twice.</summary>
    [Theory]
    [InlineData("move_basic")]
    [InlineData("move_pmx")]
    [InlineData("move_rig")]
    [InlineData("move_parent")]
    [InlineData("move_parent_swapped")]
    [InlineData("sample1")]
    [InlineData("sample2")]
    [InlineData("sample3")]
    public void Evaluate_AllocatesNothing(string name)
    {
        var project = ProjectFiles.Load(name);
        var last = Math.Min(project.LastFrame, 400);
        var allocated = new long[last + 1];
        Array.Fill(allocated, long.MaxValue);

        // See MotionTests.WholeProject_AllocatesNothing_AndIsFast: other threads can add to the count, but not each time.
        for (var round = 0; round < 8; round++)
        {
            for (var frame = 0; frame <= last; frame++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                project.Solve(frame);
                allocated[frame] = Math.Min(allocated[frame], GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }

        Assert.All(allocated, bytes => Assert.Equal(0, bytes));

        // The time this thread was at work, whatever else the PC does.
        var frames = 0;
        var begin = ThreadTime();
        while (frames < 1500)
        {
            for (var frame = 0; frame <= last; frame++, frames++) project.Solve(frame);
        }

        var each = (ThreadTime() - begin).TotalMilliseconds / frames;
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {project.Models.Length} models, {project.Models.Sum(m => m.Model.Data.Bones.Length)} bones, {each:F3} ms of work per frame");
        Assert.InRange(each, 0, 8);
    }

    private static TimeSpan ThreadTime()
    {
        Assert.True(GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user));
        return TimeSpan.FromTicks(kernel + user);
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern bool GetThreadTimes(nint thread, out long created, out long ended, out long kernel, out long user);
}
