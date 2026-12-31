using System.Numerics;
using System.Text;
using System.Text.Json;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

public sealed class SceneTests : IDisposable
{
    private const float Degrees = MathF.PI / 180;
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void BindPose_KeepsVertices()
    {
        var model = ModelLoader.Load(TestPaths.Require("mmd:UserFile/Model/初音ミク.pmd"));
        var warnings = new List<string>();

        var state = StillScene.BuildObject(model, Settings(), warnings, inverseKinematics: false);

        var (positions, normals) = (state.Positions, state.Normals);
        Assert.NotEmpty(positions);
        for (var i = 0; i < model.Vertices.Length; i++)
        {
            Near(model.Vertices[i].Position, positions[i], 0.00001f);
            Near(model.Vertices[i].Normal, normals[i], 0.001f);
        }

        Assert.Empty(warnings);

        // With IK the toes move, as in MMD; nothing is unsupported in the rest pose.
        var solved = StillScene.BuildObject(model, Settings(), warnings).Positions;
        Assert.Empty(warnings);
        Assert.Contains(Enumerable.Range(0, model.Vertices.Length), i => Vector3.Distance(positions[i], solved[i]) > 0.01f);
    }

    [Fact]
    public void ParentMove_MovesChild()
    {
        var model = Model([Bone("親", new(0, 1, 0)), Bone("子", new(0, 3, 0), 0)], Bound(new(1, 3, 0), 1));

        var state = StillScene.BuildObject(model, Posed("親", move: [2, 0, 0], rotate: [0, 0, 90]), []);

        // +90 degrees about Z turns +X into +Y around the parent, then the parent moves by (2,0,0).
        Near(new(0, 2, 0), state.Positions[0], 0.00001f);
        Near(new(0, 1, 0), state.Normals[0], 0.00001f);
        Near(new(0, 1, 0), state.BoneWorlds[1].Translation, 0.00001f);
    }

    [Fact]
    public void Parent_AfterChild_IsEvaluatedFirst_AndALoopDoesNotHang()
    {
        var reversed = Model([Bone("子", new(0, 3, 0), 1), Bone("親", new(0, 1, 0))], Bound(new(0, 3, 0), 0));
        Near(new(5, 3, 0), StillScene.BuildObject(reversed, Posed("親", move: [5, 0, 0]), []).Positions[0], 0.00001f);

        // a hangs on b, which takes its turn from a: no loop, as a's own turn needs no parent. c and d do hang on each other.
        var a = Bone("a", default, 1);
        var b = Bone("b", default);
        (b.AppendParent, b.AppendRate, b.Flags) = (0, 1, BoneFlags.AppendRotation);
        var c = Bone("c", default, 3);
        var d = Bone("d", default, 2);
        var looped = Model([a, b, c, d], Bound(Vector3.UnitX, 0));

        var warnings = new List<string>();
        var state = StillScene.BuildObject(looped, Posed("a", rotate: [0, 0, 90]), warnings);

        Near(-Vector3.UnitX, state.Positions[0], 0.00001f);
        Assert.Contains("輪", Assert.Single(warnings));
    }

    [Fact]
    public void Sdef_StraightBone_EqualsBdef2()
    {
        var bones = new[] { Bone("親", default), Bone("a", new(0, 1, 0), 0), Bone("b", new(0, 2, 0), 1) };
        var linear = Bound(new(0.5f, 1.5f, 0.25f), 1) with { WeightType = WeightType.Bdef2, Bone1 = 2, Weight0 = 0.3f, Weight1 = 0.7f };
        var spherical = linear with
        {
            WeightType = WeightType.Sdef, SdefC = new(0, 2, 0), SdefR0 = new(0, 1.5f, 0.1f), SdefR1 = new(0, 2.5f, -0.1f),
        };
        var dual = linear with { WeightType = WeightType.Qdef };
        var model = Model(bones, linear, spherical, dual);

        // Both bones turn with their parent, so there is no bend between them.
        var state = StillScene.BuildObject(model, Posed("親", move: [1, 2, 3], rotate: [20, 40, 60]), []);

        Near(state.Positions[0], state.Positions[1], 0.00001f);
        Near(state.Positions[0], state.Positions[2], 0.00001f);
        Near(state.Normals[0], state.Normals[1], 0.00001f);
        Near(state.Normals[0], state.Normals[2], 0.00001f);
    }

    [Fact]
    public void Sdef_AndQdef_KeepTheirRadiusWhereBdef2Shrinks()
    {
        var bones = new[] { Bone("a", default), Bone("b", default, 0) };
        var linear = Bound(new(1, 0, 0), 0) with { WeightType = WeightType.Bdef2, Bone1 = 1, Weight0 = 0.5f, Weight1 = 0.5f };
        var spherical = linear with { WeightType = WeightType.Sdef };
        var dual = linear with { WeightType = WeightType.Qdef };
        var zero = spherical with { Normal = default };

        var state = StillScene.BuildObject(Model(bones, linear, spherical, dual, zero), Posed("b", rotate: [0, 0, 90]), []);

        var half = new Vector3(MathF.Cos(45 * Degrees), MathF.Sin(45 * Degrees), 0);
        Near(new(0.5f, 0.5f, 0), state.Positions[0], 0.00001f);
        Near(half, state.Positions[1], 0.00001f);
        Near(half, state.Positions[2], 0.00001f);
        Near(half, state.Normals[0], 0.00001f); // blended normals are renormalised
        Near(half, state.Normals[1], 0.00001f);
        Assert.Equal(default, state.Normals[3]);
    }

    [Fact]
    public void Sdef_BentBone_MatchesTheFormula()
    {
        var bent = Bound(new(1, 2.5f, 0.25f), 0) with
        {
            WeightType = WeightType.Sdef, Bone1 = 1, Weight0 = 0.25f, Weight1 = 0.75f,
            SdefC = new(0, 2, 0.5f), SdefR0 = new(0, 1, 0.5f), SdefR1 = new(0, 4, 0.5f),
        };
        var model = Model([Bone("a", default), Bone("b", new(0, 2, 0), 0)], bent);

        var state = StillScene.BuildObject(model, Posed("b", rotate: [0, 0, 90]), []);

        // By hand: the weighted mean of R0 and R1 is (0, 3.25, 0.5), so bone a places (0, 0.875, 0.5) and
        // bone b places (0, 2.375, 0.5), which its turn takes to (-0.375, 2, 0.5). The blend of those two is
        // (-0.28125, 1.71875, 0.5). Around it, position - C = (1, 0.5, -0.25) turns by 0.75 * 90 degrees.
        var (sin, cos) = MathF.SinCos(67.5f * Degrees);
        Near(new(cos - 0.5f * sin - 0.28125f, sin + 0.5f * cos + 1.71875f, 0.25f), state.Positions[0], 0.00001f);
        Near(new(cos, sin, 0), state.Normals[0], 0.00001f);
    }

    [Fact]
    public void Bdef4_AndQdef_BlendFourBones_AlsoWhenTheWeightsDoNotAddUpToOne()
    {
        // Each bone turns about Z and moves along it, by its own amounts.
        float[] angles = [0, 90, 120, -60];
        float[] moves = [1, 2, 3, 4];
        float[] weights = [0.4f, 0.3f, 0.2f, 0.3f];
        var four = Bound(new(1, 0, 0), 0) with
        {
            WeightType = WeightType.Bdef4, Bone1 = 1, Bone2 = 2, Bone3 = 3,
            Weight0 = weights[0], Weight1 = weights[1], Weight2 = weights[2], Weight3 = weights[3],
        };
        var model = Model(
            [Bone("a", default), Bone("b", default), Bone("c", default), Bone("d", default)],
            four, four with { WeightType = WeightType.Qdef });
        var pose = new SceneObject
        {
            File = "試験",
            Bones = Enumerable.Range(0, 4).ToDictionary(
                i => model.Bones[i].Name, i => new SceneBonePose { Move = [0, 0, moves[i]], Rotate = [0, 0, angles[i]] }),
        };

        var state = StillScene.BuildObject(model, pose, []);

        // BDEF4: the mean of the four places, over the total weight of 1.2.
        var total = weights.Sum();
        var mean = Vector3.Zero;
        for (var i = 0; i < 4; i++)
        {
            var (sin, cos) = MathF.SinCos(angles[i] * Degrees);
            mean += new Vector3(cos, sin, moves[i]) * (weights[i] / total);
        }

        Near(mean, state.Positions[0], 0.00001f);
        Near(Vector3.Normalize(new(mean.X, mean.Y, 0)), state.Normals[0], 0.00001f);

        // QDEF, for turns about one axis: the half-angle sines and cosines are summed, and each move counts
        // by how close its bone's half angle is to the blended one.
        var (s, c) = (0f, 0f);
        for (var i = 0; i < 4; i++)
        {
            s += weights[i] * MathF.Sin(angles[i] * Degrees / 2);
            c += weights[i] * MathF.Cos(angles[i] * Degrees / 2);
        }

        var z = 0f;
        for (var i = 0; i < 4; i++)
        {
            var (si, ci) = MathF.SinCos(angles[i] * Degrees / 2);
            z += weights[i] * moves[i] * (ci * c + si * s) / (s * s + c * c);
        }

        var (turnSin, turnCos) = MathF.SinCos(2 * MathF.Atan2(s, c));
        Near(new(turnCos, turnSin, z), state.Positions[1], 0.00001f);
        Near(new(turnCos, turnSin, 0), state.Normals[1], 0.00001f);
    }

    [Fact]
    public void Accessory_ScaleIsTen()
    {
        var model = new ModelData { Format = ModelFormat.X, Vertices = [Bound(new(1, 2, 3), -1)] };

        var state = StillScene.BuildObject(model, Settings(), []);
        var doubled = StillScene.BuildObject(model, new SceneObject { File = "a.x", Size = 2 }, []);

        Assert.Equal(Matrix4x4.CreateScale(10), state.World);
        Assert.Equal(Matrix4x4.CreateScale(20), doubled.World);
        Assert.Equal(new Vector3(1, 2, 3), state.Positions[0]); // the scale is in World, not in the vertices
    }

    [Fact]
    public void GroupMorph_Applies()
    {
        var model = Model([], Bound(default, -1));
        model.Morphs =
        [
            Group("まとめ", (1, 0.5f), (2, 1)),
            Vertices("上", Vector3.UnitY),
            Group("孫", (3, 2)),
            Vertices("右", Vector3.UnitX),
        ];

        var state = StillScene.BuildObject(model, Morphs(("まとめ", 0.5f)), []);

        Near(new(1, 0.25f, 0), state.Positions[0], 0.00001f);
        Assert.Equal([0.5f, 0, 0, 0], state.MorphWeights); // the sliders, as MMD reports them
    }

    [Fact(Timeout = 5000)]
    public async Task GroupMorph_SelfReference_DoesNotHang()
    {
        var model = Model([], Bound(default, -1));
        model.Morphs = [Group("自分", (0, 1), (1, 1)), Group("輪", (0, 1), (2, 1)), Vertices("上", Vector3.UnitY)];

        var state = await Task.Run(
            () => StillScene.BuildObject(model, Morphs(("自分", 1)), []), TestContext.Current.CancellationToken);

        Near(Vector3.UnitY, state.Positions[0], 0.00001f);

        // Each morph names the next one twice: following every path would take 2^60 steps.
        model.Morphs = [.. Enumerable.Range(0, 60).Select(i => Group($"{i}", (i + 1, 0.5f), (i + 1, 0.5f))), Vertices("上", Vector3.UnitY)];
        var chain = await Task.Run(
            () => StillScene.BuildObject(model, Morphs(("0", 1)), []), TestContext.Current.CancellationToken);
        Near(Vector3.UnitY, chain.Positions[0], 0.00001f);
    }

    [Fact]
    public void BoneUvAndMaterialMorphs_Apply_AndImpulseIsIgnoredWithAWarning()
    {
        var model = Model([Bone("骨", default)], Bound(new(1, 0, 0), 0));
        model.Materials = [new Material { Diffuse = new(0.5f, 0.5f, 0.5f, 1), EdgeSize = 2 }];
        MaterialOffset Offset(int material, byte operation, float value) => new(
            material, operation, new(value), new(value), value, new(value), new(value), value,
            new(value), new(value), new(value));
        model.Morphs =
        [
            new Morph { Name = "曲", Type = MorphType.Bone, Bones = [new(0, new(0, 2, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 90 * Degrees))] },
            new Morph { Name = "UV", Type = MorphType.Uv, Uvs = [new(0, new(0.5f, 0.25f, 0, 0))] },
            new Morph { Name = "掛", Type = MorphType.Material, Materials = [Offset(-1, 0, 3)] },
            new Morph { Name = "足", Type = MorphType.Material, Materials = [Offset(0, 1, 0.2f)] },
            new Morph { Name = "撃力", Type = MorphType.Impulse, Impulses = [new(0, false, Vector3.UnitY, default)] },
        ];
        var warnings = new List<string>();

        var state = StillScene.BuildObject(
            model, Morphs(("曲", 0.5f), ("UV", 1), ("掛", 0.5f), ("足", 0.5f), ("撃力", 1), ("無い", 1)), warnings);

        Near(new(MathF.Cos(45 * Degrees), MathF.Sin(45 * Degrees) + 1, 0), state.Positions[0], 0.00001f); // half of both
        Assert.Equal(new Vector2(0.5f, 0.25f), state.Uvs[0]);
        var material = state.Materials[0];
        Assert.Equal(1.1f, material.Diffuse.X, 0.00001f); // 0.5 * (1 + (3 - 1) * 0.5) + 0.2 * 0.5
        Assert.Equal(4.1f, material.EdgeSize, 0.00001f);
        Assert.Equal(2, material.TextureMultiply.X, 0.00001f);
        Assert.Equal(0.1f, material.TextureAdd.X, 0.00001f);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("無い", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("インパルス", StringComparison.Ordinal));
    }

    /// <summary>The rule itself is an assumption: <see cref="MmdAssumptions.FlipChoice"/>.</summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0.3f, 0, 0)]
    [InlineData(0.34f, 0.5f, 0)]
    [InlineData(0.66f, 0.5f, 0)]
    [InlineData(0.67f, 0, 2)]
    [InlineData(1, 0, 2)]
    [InlineData(-1, 0, 0)]
    [InlineData(9, 0, 2)]
    public void FlipMorph_SwitchesOneOfItsMorphsOn(float slider, float right, float up)
    {
        var model = Model([], Bound(default, -1));
        model.Morphs = [new Morph { Name = "切替", Type = MorphType.Flip, Groups = [new(1, 0.5f), new(2, 2)] }, Vertices("右", Vector3.UnitX), Vertices("上", Vector3.UnitY)];
        var warnings = new List<string>();

        var state = StillScene.BuildObject(model, Morphs(("切替", slider)), warnings);

        Near(new(right, up, 0), state.Positions[0], 0.00001f);
        Assert.Empty(warnings);
    }

    /// <summary>The materials are the same objects in each frame, and go back when the morph does.</summary>
    [Fact]
    public void MaterialMorph_FollowsItsSlider()
    {
        var model = Model([], Bound(default, -1));
        model.Materials = [new Material { EdgeSize = 2 }, new Material { EdgeSize = 3 }];
        model.Morphs = [new Morph { Name = "太", Type = MorphType.Material, Materials = [new(1, 1, default, default, 0, default, default, 1, default, default, default)] }];
        var scene = new SceneModel(model);
        var materials = scene.Materials;
        foreach (var weight in new[] { 0, 1, 0.5f, 0 })
        {
            scene.Morphs[0] = weight;
            scene.SolveAll();
            Assert.Equal([2, 3 + weight], scene.Materials.Select(material => material.EdgeSize));
            Assert.Same(materials, scene.Materials);
        }
    }

    /// <summary>Physics finds in the same places how strong an impulse morph is, and what it says.</summary>
    [Fact]
    public void ImpulseMorph_CanBeReadWithItsWeight()
    {
        var model = Model([], Bound(default, -1));
        var impulse = new ImpulseOffset(3, true, Vector3.UnitY, Vector3.UnitX);
        model.Morphs = [Group("まとめ", (1, 0.5f)), new Morph { Name = "撃力", Type = MorphType.Impulse, Impulses = [impulse] }];
        var scene = new SceneModel(model);
        scene.Morphs[0] = 0.5f;
        scene.SolveAll();
        Assert.Equal(0.25f, scene.Weights[1]);
        Assert.Equal([impulse], scene.Data.Morphs[1].Impulses);
    }

    /// <summary>A file can have only zeros where a morph does not turn a bone.</summary>
    [Fact]
    public void BoneMorph_WithARotationOfZeros_DoesNotTurn()
    {
        var model = Model([Bone("骨", default)], Bound(new(1, 0, 0), 0));
        model.Morphs = [new Morph { Name = "動", Type = MorphType.Bone, Bones = [new(0, new(0, 2, 0), default)] }];

        var state = StillScene.BuildObject(model, Morphs(("動", 0.5f)), []);

        Assert.Equal(new Vector3(1, 1, 0), state.Positions[0]);
        Assert.Equal(Matrix4x4.CreateTranslation(0, 1, 0), state.BoneWorlds[0]);
    }

    /// <summary>As MMD does: move_rig, bone モーフとキー.</summary>
    [Fact]
    public void BoneMorph_TurnsAfterTheBonesOwnRotation()
    {
        var model = Model([Bone("骨", default)], Bound(new(1, 0, 0), 0));
        model.Morphs =
        [
            new Morph { Name = "曲", Type = MorphType.Bone, Bones = [new(0, default, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 90 * Degrees))] },
        ];
        var settings = new SceneObject
        {
            File = "試験",
            Bones = new() { ["骨"] = new SceneBonePose { Rotate = [90, 0, 0] } },
            Morphs = new() { ["曲"] = 1 },
        };

        var state = StillScene.BuildObject(model, settings, []);

        // X first leaves +X where it is, then Z takes it to +Y. The other order would end at +Z.
        Near(new(0, 1, 0), state.Positions[0], 0.00001f);
    }

    [Fact]
    public void Ik_OneLink_TurnsTowardsItsGoal()
    {
        foreach (var goal in new[] { new Vector3(0, 1, 0), new Vector3(-0.8f, 0.6f, 0), new Vector3(0, 0, -1) })
        {
            var model = Chain(goal, [Bone("根", default), Bone("先", new(1, 0, 0), 0)], 4, 4, 0);

            var state = StillScene.BuildObject(model, Settings(), []);

            Near(goal, state.BoneWorlds[1].Translation, 0.00001f);
            Near(goal, state.Positions[0], 0.00001f);
            Near(new(1, 0, 0), StillScene.BuildObject(model, Settings(), [], inverseKinematics: false).Positions[0], 0);
        }

        // Straight away from the goal there is no axis to turn around, which is an end for MMD's IK.
        Near(new(1, 0, 0), StillScene.BuildObject(Chain(new(-1, 0, 0), [Bone("根", default), Bone("先", new(1, 0, 0), 0)], 4, 4, 0), Settings(), []).Positions[0], 0);
    }

    [Fact]
    public void Ik_StepsNoFurtherThanItsLimitAngle()
    {
        var model = Chain(new(0, 1, 0), [Bone("根", default), Bone("先", new(1, 0, 0), 0)], 8, 0.1f, 0);

        var state = StillScene.BuildObject(model, Settings(), []);

        Near(new(MathF.Cos(0.8f), MathF.Sin(0.8f), 0), state.BoneWorlds[1].Translation, 0.00001f);
    }

    [Fact]
    public void Ik_TwoLinks_ReachAGoal_UnderATurnedParent()
    {
        var model = Chain(
            new(1, 1, 0),
            [Bone("親", default), Bone("根", default, 0), Bone("中", new(1, 0, 0), 1), Bone("先", new(2, 0, 0), 2)],
            100, 4, 2, 1);

        var state = StillScene.BuildObject(model, Posed("親", rotate: [30, 45, 60]), []);

        // The goal is not below the turned parent, so the chain has to undo that turn.
        Near(new(1, 1, 0), state.BoneWorlds[3].Translation, 0.001f);
        Near(new(1, 1, 0), state.Positions[0], 0.001f);
        Assert.Equal(1, Vector3.Distance(state.BoneWorlds[2].Translation, state.BoneWorlds[3].Translation), 0.0001f);
    }

    [Fact]
    public void Ik_UnreachableGoal_StaysFinite()
    {
        var model = Chain(
            new(0, 10, 0), [Bone("根", default), Bone("中", new(1, 0, 0), 0), Bone("先", new(2, 0, 0), 1)], 100, 4, 1, 0);

        var state = StillScene.BuildObject(model, Settings(), []);

        Near(new(0, 2, 0), state.BoneWorlds[2].Translation, 0.01f);
    }

    [Fact]
    public void Ik_ZeroLengthLink_ChangesNothing()
    {
        var model = Chain(new(0, 1, 0), [Bone("根", new(1, 0, 0)), Bone("先", new(1, 0, 0), 0)], 40, 4, 0);

        var state = StillScene.BuildObject(model, Settings(), []);

        Near(new(1, 0, 0), state.Positions[0], 0);
    }

    [Fact(Timeout = 5000)]
    public async Task Ik_OddChains_DoNotHang()
    {
        // The links name the target, the IK bone, a bone twice, and bones whose parents form a loop.
        var model = Chain(
            new(0, 5, 0), [Bone("輪a", default, 1), Bone("輪b", new(1, 0, 0), 0), Bone("先", new(2, 0, 0), 1)],
            int.MaxValue, float.MaxValue, 2, 3, 1, 1, 0);
        model.Bones[3].Parent = 2;

        var state = await Task.Run(
            () => StillScene.BuildObject(model, Settings(), []), TestContext.Current.CancellationToken);

        Assert.All(state.BoneWorlds.ToArray(), m => Assert.True(float.IsFinite(Difference(m, default))));
        Assert.All(state.Positions, p => Assert.True(float.IsFinite(p.Length())));
    }

    [Theory]
    [InlineData(0, false, 0, false, false)] // the file's order: the follower is solved before its goal moves
    [InlineData(1, false, 0, false, true)] // a later layer
    [InlineData(0, true, 1, false, true)] // after physics comes last, whatever the layer
    [InlineData(1, false, 0, true, false)]
    public void Ik_SolvesByAfterPhysicsThenLayer(
        int followerLayer, bool followerAfter, int leaderLayer, bool leaderAfter, bool leaderFirst)
    {
        // The leader turns "根" from +X to +Y. The follower's IK bone hangs on that chain, and pulls another arm.
        var leader = Bone("先導IK", new(0, 1, 0));
        leader.Ik = new IkData { Target = 1, LoopCount = 4, LimitAngle = 4, Links = [new IkLink(0, false, default, default)] };
        var follower = Bone("追従IK", new(1, 0, 1), 1);
        follower.Ik = new IkData { Target = 3, LoopCount = 4, LimitAngle = 4, Links = [new IkLink(2, false, default, default)] };
        (leader.Layer, follower.Layer) = (leaderLayer, followerLayer);
        leader.Flags = leaderAfter ? BoneFlags.AfterPhysics : BoneFlags.None;
        follower.Flags = followerAfter ? BoneFlags.AfterPhysics : BoneFlags.None;
        var model = Model(
            [Bone("根", default), Bone("先", new(1, 0, 0), 0), Bone("腕", default), Bone("手", new(0, 0, 1), 2), follower, leader],
            Bound(new(0, 0, 1), 3));
        model.IkOrder = [4, 5];

        var state = StillScene.BuildObject(model, Settings(), []);

        var half = MathF.Sqrt(0.5f);
        Near(leaderFirst ? new(0, half, half) : new(half, 0, half), state.Positions[0], 0.00001f);
    }

    /// <summary>The work is counted, so that it ends at the same place however busy the computer is. The time is only there so that a test that hangs ends too.</summary>
    [Fact(Timeout = 60000)]
    public async Task Ik_TooMuchWork_IsCutShortWithAWarning()
    {
        // 400 IKs, each pulling the same chain of 255 links towards a goal it cannot reach, and each to the other side.
        var bones = Enumerable.Range(0, 256).Select(i => Bone($"{i}", new(i, 0, 0), i - 1)).ToList();
        var links = Enumerable.Range(0, 255).Reverse().Select(i => new IkLink(i, false, default, default)).ToArray();
        for (var i = 0; i < 400; i++)
        {
            var ik = Bone($"IK{i}", new(0, i % 2 == 0 ? 1000 : -1000, i));
            ik.Ik = new IkData { Target = 255, LoopCount = 255, LimitAngle = 4, Links = links };
            bones.Add(ik);
        }

        var model = Model([.. bones], Bound(new(255, 0, 0), 255));
        model.IkOrder = [.. Enumerable.Range(256, 400)];
        var warnings = new List<string>();

        var state = await Task.Run(
            () => StillScene.BuildObject(model, Settings(), warnings), TestContext.Current.CancellationToken);

        Assert.Contains("打ち切り", Assert.Single(warnings));
        Assert.True(float.IsFinite(state.Positions[0].Length()));

        // What is under way is brought to its end: one link with all that hangs on it.
        var solved = new SceneModel(model);
        await Task.Run(solved.SolveBeforePhysics, TestContext.Current.CancellationToken);
        Assert.True(solved.IsCutShort);
        Assert.InRange(solved.WorkDone, SceneModel.Budget, SceneModel.Budget + model.Bones.Length);
    }

    [Fact]
    public void Physics_WarnsOnlyWhenItsBoneIsMoved_AlsoByIk()
    {
        var model = Chain(new(1, 0, 0), [Bone("根", default), Bone("先", new(1, 0, 0), 0)], 4, 4, 0);
        model.RigidBodies =
            [new RigidBody("髪", "", 1, 0, 0, 0, default, default, default, 1, 0, 0, 0, 0, Mode: 1)];
        var warnings = new List<string>();

        StillScene.BuildObject(model, Settings(), warnings);
        Assert.Empty(warnings);

        StillScene.BuildObject(model, Posed("IK", move: [-1, 1, 0]), warnings);
        Assert.Contains("物理", Assert.Single(warnings));
    }

    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    public void Light_MatchesMmd(string scene)
    {
        using var pose = Reference(scene, "pose.json");
        using var log = Reference(scene, "frame.json");
        var frame = Build(scene);
        var miku = pose.RootElement.GetProperty("models").EnumerateArray()
            .Single(m => m.GetProperty("file").GetString()!.EndsWith("初音ミク.pmd", StringComparison.Ordinal));
        var draw = log.RootElement.GetProperty("events").EnumerateArray().First(
            e => e.GetProperty("kind").GetString() == "Draw" && e.GetProperty("technic").GetInt32() == 2
                && e.GetProperty("object").GetInt32() == miku.GetProperty("order").GetInt32());
        var material = miku.GetProperty("materials")[draw.GetProperty("material").GetInt32()];
        var constants = draw.GetProperty("psConstants");

        // Pixel constant 4 is MMD's ambient * light colour + emissive; constant 5 is the light's direction.
        var colour = Three(material.GetProperty("ambient")) * frame.Light.Color + Three(material.GetProperty("emissive"));

        Near(Three(constants[4]), Vector3.Min(colour, Vector3.One), 0.00001f);
        Near(Three(constants[5]), frame.Light.Direction, 0.00001f);

        static Vector3 Three(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    }

    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene3")]
    [InlineData("check_ray_mat")]
    [InlineData("check_ia")]
    [InlineData("check_luka")]
    [InlineData("check_stage")]
    [InlineData("check_opacity")]
    public void Pose_MatchesMmd(string scene)
    {
        using var pose = Reference(scene, "pose.json");
        var frame = Build(scene);
        var models = pose.RootElement.GetProperty("models").EnumerateArray().ToArray();
        var accessories = pose.RootElement.GetProperty("accessories").EnumerateArray().ToArray();
        Assert.Equal(frame.Objects.Length, models.Length + accessories.Length);
        float boneError = 0, morphError = 0, accessoryError = 0;
        var differing = new List<string>();

        foreach (var expected in models)
        {
            var actual = Object(frame, expected);
            var bones = expected.GetProperty("bones").EnumerateArray().ToArray();
            Assert.Equal(bones.Length, actual.BoneWorlds.Length);
            for (var i = 0; i < bones.Length; i++)
            {
                Assert.Equal(bones[i].GetProperty("name").GetString(), actual.Model.Bones[i].Name);
                var error = Difference(Matrix(bones[i].GetProperty("world")), actual.BoneWorlds[i]);
                if (error > 0.001f)
                {
                    differing.Add($"{actual.Model.Bones[i].Name} ({error:F6})");
                }

                boneError = Math.Max(boneError, error);
            }

            var morphs = expected.GetProperty("morphs").EnumerateArray().ToArray();
            Assert.Equal(morphs.Length, actual.MorphWeights.Length);
            for (var i = 0; i < morphs.Length; i++)
            {
                Assert.Equal(morphs[i].GetProperty("name").GetString(), actual.Model.Morphs[i].Name);
                morphError = Math.Max(morphError, Math.Abs(morphs[i].GetProperty("value").GetSingle() - actual.MorphWeights[i]));
            }
        }

        foreach (var expected in accessories)
        {
            accessoryError = Math.Max(
                accessoryError, Difference(Matrix(expected.GetProperty("world")), Object(frame, expected).World));
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{scene}: bone {boneError:R}, morph {morphError:R}, accessory {accessoryError:R}");
        Assert.Empty(differing);
        Assert.InRange(boneError, 0, 0.001f);
        Assert.InRange(morphError, 0, 0.0001f);
        Assert.InRange(accessoryError, 0, 0.0001f);
    }

    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    public void ViewProjection_MatchesMmd(string scene)
    {
        using var matrices = Reference(scene, "matrices.json");
        using var log = Reference(scene, "frame.json");
        var frame = Build(scene);
        var main = matrices.RootElement.GetProperty("main");
        var pair = matrices.RootElement.GetProperty("pairs")[main.GetProperty("pair").GetInt32()];
        var view = Matrix(pair.GetProperty("view"));
        var projection = Matrix(pair.GetProperty("projection"));
        var draw = log.RootElement.GetProperty("events").EnumerateArray().First(
            e => e.GetProperty("kind").GetString() == "Draw" && e.GetProperty("draw").GetInt32() == main.GetProperty("draw").GetInt32());

        // MMD moves the camera target into each object's world matrix, so only the products can be compared.
        var expected = Matrix(draw.GetProperty("world")) * view * projection;
        var model = frame.Objects.First(o => !o.Model.IsAccessory);
        var projectionError = Difference(projection, frame.Camera.Projection);
        var combinedError = Difference(expected, model.World * frame.Camera.View * frame.Camera.Projection);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{scene}: projection {projectionError:R}, world*view*projection {combinedError:R}");
        Assert.InRange(projectionError, 0, 0.0001f);
        Assert.InRange(combinedError, 0, 0.0001f);
        Near(new(0, 10, -45), frame.Camera.Position, 0.0001f);
        Assert.Equal((1280, 720, 0f, 0f), (frame.Width, frame.Height, frame.Time, frame.Elapsed));
        Assert.Equal((scene == "scene1_aa", ShadowMode.Mode1), (frame.Antialias, frame.ShadowMode));
    }

    [Fact]
    public void Scene_ResolvesEffects()
    {
        TestPaths.Require("mmd:");
        TestPaths.Require("rayfull:");

        var frame = Build("scene2_full");

        Assert.Equal(["ray.x", "初音ミク.pmd", "Sky with box.pmx", "ray_controller.pmx"], frame.Objects.Select(o => Path.GetFileName(o.File)));
        Assert.Equal(["main", "EnvLightMap"], frame.Objects[2].Effects.Select(e => e.Tab));
        Assert.All(frame.Objects.SelectMany(o => o.Effects), e => Assert.True(File.Exists(e.File)));
    }

    [Fact]
    public void JapanesePath_Loads()
    {
        _folder.Write("模型/試験用.pmx", new PmxBuilder().Build());
        _folder.Write("模型/効果.fx", []);
        var scene = SceneFile.Load(Write("場面/一.json", """
            { "width":640, "height":360, // comments are allowed
              "camera":{"target":[0,0,0],"distance":10,"rotation":[0,0,0],"fov":30},
              "light":{"direction":[0,-1,0],"color":[1,0.5,0]},
              "objects":[{"file":"user:模型/試験用.pmx",
                "materialEffects":[{"target":"MaterialMap","materials":"0-3,5","file":"../模型/効果.fx"}]}] }
            """));

        var frame = StillScene.Build(scene, new TestData { User = _folder.Path });

        var state = Assert.Single(frame.Objects);
        Assert.Equal("試験", state.Model.Name);
        Assert.Equal(new Vector3(1, 0.5f, 0), frame.Light.Color);
        var effect = Assert.Single(state.Effects);
        Assert.Equal(("MaterialMap", _folder.Path + @"\模型\効果.fx"), (effect.Tab, effect.File));
        Assert.Contains(frame.Warnings, w => w.Contains("材質", StringComparison.Ordinal)); // the model has none
    }

    [Theory]
    [InlineData("\"antialiasing\":true,", "antialiasing")]
    [InlineData("\"selfShadow\":3,", "selfShadow")]
    [InlineData("\"width\":0,", "width")]
    public void WrongKeysAndValues_AreErrors(string extra, string named)
    {
        var path = Write("a.json", $$"""
            { {{extra}} "height":360,
              "camera":{"target":[0,0,0],"distance":10,"rotation":[0,0,0],"fov":30},
              "light":{"direction":[0,-1,0],"color":[0,0,0]}, "objects":[] {{(extra.Contains("width") ? "" : ",\"width\":1")}} }
            """);

        var error = Assert.Throws<FormatException>(() => SceneFile.Load(path));

        Assert.Contains(named, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1e39", "[0,0,0]", "{\"file\":\"a\"}", "camera.distance")]
    [InlineData("10", "[154,154,154]", "{\"file\":\"a\"}", "light.color")]
    [InlineData("10", "[0,-0.1,0]", "{\"file\":\"a\"}", "light.color")]
    [InlineData("10", "[0,0,0]", "{\"file\":\"a\",\"morphs\":{\"笑い\":1e39}}", "morphs")]
    [InlineData("10", "[0,0,0]", "{\"file\":\"a\",\"size\":1e39}", "size")]
    public void NumbersOutOfRange_AreErrors(string distance, string colour, string item, string named)
    {
        var path = Write("a.json", $$"""
            { "width":1, "height":1,
              "camera":{"target":[0,0,0],"distance":{{distance}},"rotation":[0,0,0],"fov":30},
              "light":{"direction":[0,-1,0],"color":{{colour}}}, "objects":[{{item}}] }
            """);

        var error = Assert.Throws<FormatException>(() => SceneFile.Load(path));

        Assert.Contains(named, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFolderOrFile_IsAnError()
    {
        var scene = SceneFile.Load(Write("a.json", """
            { "width":1, "height":1,
              "camera":{"target":[0,0,0],"distance":10,"rotation":[0,0,0],"fov":30},
              "light":{"direction":[0,-1,0],"color":[0,0,0]}, "objects":[{"file":"ray:ray.x"}] }
            """));

        Assert.Contains("ray", Assert.Throws<FormatException>(() => StillScene.Build(scene, new TestData())).Message);
        Assert.Throws<FileNotFoundException>(() => StillScene.Build(scene, new TestData { Ray = _folder.Path }));
    }

    private string Write(string name, string text) => _folder.Write(name, Encoding.UTF8.GetBytes(text));

    private static FrameState Build(string scene)
    {
        TestPaths.Require("mmd:");
        TestPaths.Require(scene.EndsWith("full", StringComparison.Ordinal) ? "rayfull:" : "ray:");
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder!.FullName, "scenes")))
        {
            folder = folder.Parent;
        }

        return StillScene.Build(
            SceneFile.Load(Path.Combine(folder.FullName, "scenes", scene + ".json")), TestData.Find(folder.FullName));
    }

    private static JsonDocument Reference(string scene, string file) =>
        JsonDocument.Parse(File.ReadAllBytes(TestPaths.Require($"reference:{scene}/run1/{file}")));

    private static ObjectState Object(FrameState frame, JsonElement recorded)
    {
        var name = Path.GetFileName(recorded.GetProperty("file").GetString());
        return Assert.Single(frame.Objects, o => Path.GetFileName(o.File) == name);
    }

    private static Matrix4x4 Matrix(JsonElement element)
    {
        var v = element.EnumerateArray().Select(e => e.GetSingle()).ToArray();
        Assert.Equal(16, v.Length);
        return new Matrix4x4(
            v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
    }

    private static float Difference(Matrix4x4 a, Matrix4x4 b)
    {
        var largest = 0f;
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                largest = Math.Max(largest, Math.Abs(a[row, column] - b[row, column]));
            }
        }

        return largest;
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static ModelData Model(Bone[] bones, params Vertex[] vertices) =>
        new() { Format = ModelFormat.Pmx, Bones = bones, Vertices = vertices };

    private static Bone Bone(string name, Vector3 position, int parent = -1) =>
        new() { Name = name, Position = position, Parent = parent };

    /// <summary>
    /// The given bones, then an IK bone named "IK" at <paramref name="goal"/> that pulls the last of them. One
    /// vertex follows that last bone.
    /// </summary>
    private static ModelData Chain(Vector3 goal, Bone[] bones, int loops, float limit, params int[] links)
    {
        var target = bones.Length - 1;
        var ik = Bone("IK", goal);
        ik.Flags = BoneFlags.Ik;
        ik.Ik = new IkData
        {
            Target = target, LoopCount = loops, LimitAngle = limit,
            Links = [.. links.Select(l => new IkLink(l, false, default, default))],
        };
        var model = Model([.. bones, ik], Bound(bones[target].Position, target));
        model.IkOrder = [bones.Length];
        return model;
    }

    private static Vertex Bound(Vector3 position, int bone) => new()
    {
        Position = position, Normal = Vector3.UnitX, WeightType = WeightType.Bdef1,
        Bone0 = bone, Bone1 = -1, Bone2 = -1, Bone3 = -1, Weight0 = 1,
    };

    private static Morph Vertices(string name, Vector3 offset) =>
        new() { Name = name, Type = MorphType.Vertex, Vertices = [new(0, offset)] };

    private static Morph Group(string name, params (int Morph, float Rate)[] children) =>
        new() { Name = name, Type = MorphType.Group, Groups = [.. children.Select(c => new GroupOffset(c.Morph, c.Rate))] };

    private static SceneObject Settings() => new() { File = "試験" };

    private static SceneObject Posed(string bone, float[]? move = null, float[]? rotate = null) =>
        new() { File = "試験", Bones = new() { [bone] = new SceneBonePose { Move = move, Rotate = rotate } } };

    private static SceneObject Morphs(params (string Name, float Weight)[] morphs) =>
        new() { File = "試験", Morphs = morphs.ToDictionary(m => m.Name, m => m.Weight) };
}
