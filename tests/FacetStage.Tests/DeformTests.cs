using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>The vertices as the graphics card moves them, against <see cref="CpuMesh"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed class DeformTests(GpuFixture gpu)
{
    private const float Tolerance = 0.0005f;

    /// <summary>More than one group of threads takes, and not a multiple of it.</summary>
    private const int VertexCount = 5000;

    /// <summary>Of a vertex of <see cref="Mixed"/>: how many kinds there are.</summary>
    private const int Kinds = 5;

    /// <summary>
    /// Every kind of weights in strong poses, also with bones that hardly turn, that stand opposite to each other, weights that do not add up to 1,
    /// and places without a bone. With and without additional texture coordinates, which are two layouts.
    /// </summary>
    [Theory]
    [InlineData(WeightType.Bdef1)]
    [InlineData(WeightType.Bdef2)]
    [InlineData(WeightType.Bdef4)]
    [InlineData(WeightType.Sdef)]
    [InlineData(WeightType.Qdef)]
    [InlineData(null)]
    [InlineData(null, false)]
    public void Deform_MatchesCpu(WeightType? kind, bool hasExtraUvs = true)
    {
        var random = new Random(6);
        var model = new SceneModel(Mixed(random, kind, hasExtraUvs));
        using var deformer = new MeshDeformer(gpu.Gpu, model.Data);
        Assert.Equal(hasExtraUvs ? 96 : 32, deformer.Layout.Stride);
        foreach (var strength in new[] { 0, 0.001f, 0.1f, 1, 1 })
        {
            Pose(model, random, strength);
            Update(deformer, model);
            Compare(deformer, model);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>Models as they are used, in the middle of their motions.</summary>
    [Theory]
    [InlineData("sample1", 300)]
    [InlineData("sample3", 500)]
    [InlineData("move_pmx", 110)]
    [InlineData("move_basic", 315)]
    public void Deform_MatchesCpu_InAProject(string name, int frame)
    {
        var project = ProjectFiles.Load(name);
        project.Solve(frame);
        foreach (var model in project.Models.Select(played => played.Model).Where(model => model.Data.Vertices.Length > 0))
        {
            using var deformer = new MeshDeformer(gpu.Gpu, model.Data);
            gpu.Gpu.Submit(context => deformer.Update(context, model));
            Compare(deformer, model);
        }

        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(MorphType.Vertex)]
    [InlineData(MorphType.Uv)]
    [InlineData(MorphType.Uv1)]
    [InlineData(MorphType.Uv2)]
    [InlineData(MorphType.Uv3)]
    [InlineData(MorphType.Uv4)]
    [InlineData(MorphType.Bone)]
    public void Morph_IsSeen_AlsoThroughAGroupAndAFlip(MorphType type)
    {
        var data = Mixed(new Random(1), WeightType.Bdef1);
        data.Morphs =
        [
            new Morph
            {
                Type = type,
                Vertices = type == MorphType.Vertex ? [new(70, new(1, 2, 3)), new(4000, new(-1, 0, 0)), new(70, new(1, 0, 0))] : [],
                Uvs = type is >= MorphType.Uv and <= MorphType.Uv4 ? [new(70, new(1, 2, 3, 4)), new(4000, new(5, 6, 7, 8))] : [],
                Bones = type == MorphType.Bone ? [new(data.Vertices[70].Bone0, new(1, 2, 3), BoneModels.Around(Vector3.UnitY, 40))] : [],
            },
            new Morph { Type = MorphType.Group, Groups = [new(0, 0.5f)] },
            new Morph { Type = MorphType.Flip, Groups = [new(0, 0.25f)] },
        ];
        var model = new SceneModel(data);
        using var deformer = new MeshDeformer(gpu.Gpu, data);
        Update(deformer, model);
        var before = Numbers(deformer);
        foreach (var (morph, weight) in new[] { (0, 1f), (0, 0.3f), (1, 1f), (2, 1f) })
        {
            model.Morphs.Clear();
            model.Morphs[morph] = weight;
            Update(deformer, model);
            Compare(deformer, model);
            Assert.NotEqual(before, Numbers(deformer));
        }

        model.Morphs.Clear();
        Update(deformer, model);
        Assert.Equal(before, Numbers(deformer));
        gpu.CheckDebugLayer();
    }

    /// <summary>A material that a morph makes red is drawn red, and as before when the morph goes back.</summary>
    [Fact]
    public void MaterialMorph_IsDrawn()
    {
        using var scene = new FxScene(gpu);
        var state = scene.Add("a.pmx", FxScene.Vs + $$"""
            float4 Color : DIFFUSE;
            float4 ps() : COLOR0 { return Color; }
            technique T { pass P { {{FxScene.Pass("ps()")}} } }
            """, change: model => model.Morphs =
        [
            new Morph { Type = MorphType.Material, Materials = [new(-1, 1, new(1, 0, -1, 0), default, 0, default, default, 0, default, default, default)] },
        ]);
        state.Model.Materials[0].Diffuse = new Vector4(0, 0, 1, 1);
        foreach (var (weight, color) in new[] { (0f, "0 0 255"), (1f, "255 0 0"), (0f, "0 0 255") })
        {
            state.Pose.Morphs[0] = weight;
            state.Pose.SolveAll();
            Assert.Equal([color], scene.Render());
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>What morphs change costs nothing while their sliders stand still.</summary>
    [Fact]
    public void Morphs_AreSentOnlyWhenTheyChange()
    {
        var random = new Random(2);
        var model = new SceneModel(Mixed(random, null));
        using var deformer = new MeshDeformer(gpu.Gpu, model.Data);
        Pose(model, random, 1);
        Update(deformer, model);
        Assert.Equal(1, deformer.TimesSent);
        model.Moves[3] += Vector3.One;
        Update(deformer, model);
        Assert.Equal((1, 2), (deformer.TimesSent, deformer.TimesDeformed));
        model.Morphs[0] += 0.1f;
        Update(deformer, model);
        Assert.Equal((2, 3), (deformer.TimesSent, deformer.TimesDeformed));
        Compare(deformer, model);
        gpu.CheckDebugLayer();
    }

    /// <summary>When a recording is dropped, the next one brings what was lost with it, although no slider has moved since.</summary>
    [Fact]
    public void DroppedRecording_IsMadeUpFor()
    {
        var random = new Random(3);
        var model = new SceneModel(Mixed(random, null));
        using var deformer = new MeshDeformer(gpu.Gpu, model.Data);
        Update(deformer, model);
        Pose(model, random, 1);
        model.SolveAll();
        Assert.Throws<InvalidDataException>(() => gpu.Gpu.Submit(context =>
        {
            deformer.Update(context, model);
            throw new InvalidDataException();
        }));
        deformer.NotSent();
        Update(deformer, model);
        Compare(deformer, model);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Outlines_StandOutByTheirWidth()
    {
        var random = new Random(4);
        var model = new SceneModel(Mixed(random, null));
        using var deformer = new MeshDeformer(gpu.Gpu, model.Data);
        Pose(model, random, 1);
        model.SolveAll();
        var mesh = CpuMesh.Of(model);

        // The second time there are more of them than there was room for.
        foreach (var keys in new[] { new[] { (0xFF102030u, 0.5f) }, [(0xFF102030u, 0.5f), (0x80FFFFFFu, 0.5f), (0xFF102030u, 0.25f), (0xFF102030u, 0.5f)] })
        {
            gpu.Gpu.Submit(context =>
            {
                deformer.Update(context, model);
                foreach (var (color, width) in keys)
                {
                    deformer.WantOutline(color, width);
                }

                deformer.MakeOutlines(context);
            });
            var numbers = MemoryMarshal.Cast<byte, float>(gpu.Gpu.ReadBack(deformer.Outlines!));
            var different = keys.Distinct().ToArray();
            for (var i = 0; i < different.Length * VertexCount; i++)
            {
                var ((color, width), vertex) = (different[i / VertexCount], i % VertexCount);
                var expected = mesh.Positions[vertex] + (mesh.Normals[vertex] * width * model.Data.Vertices[vertex].EdgeScale);
                Assert.True(Vector3.Distance(expected, new Vector3(numbers.Slice(i * 4, 3))) <= Tolerance, $"{i}");
                Assert.Equal(color, BitConverter.SingleToUInt32Bits(numbers[(i * 4) + 3]));
            }
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>One object that shadow map, ground shadow, body, outline and an offscreen target draw.</summary>
    [Fact]
    public void Deform_OncePerFrame()
    {
        using var scene = new FxScene(gpu) { Shadow = ShadowMode.Mode1, GroundShadow = true };
        var state = scene.Add("a.pmx", $$"""
            {{FxScene.Vs}}
            texture2D Mirror : OFFSCREENRENDERTARGET < int Width = 8; int Height = 8; string DefaultEffect = "* = none"; >;
            sampler S = sampler_state { texture = <Mirror>; };
            float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
            technique T < string MMDPass = "object_ss"; > { pass P { {{FxScene.Pass("ps()")}} } }
            """, materials: 2, bones: [default, new(0, 1, 0)]);
        scene.Assign(state, "Mirror", "mirror.fx", FxScene.Solid("1, 0, 0, 1"));
        Array.ForEach(state.Model.Materials, material => material.Flags |= MaterialFlags.Edge);
        for (var frame = 1; frame <= 3; frame++)
        {
            state.Pose.Moves[1] = new Vector3(frame, 0, 0);
            state.Pose.SolveAll();
            Assert.Equal(["255 0 0"], scene.Render());

            // The log counts techniques as MMD: body with self shadow, ground shadow, outline, shadow map.
            Assert.Superset(new HashSet<int> { 2, 3, 4, 5 }, scene.Renderer.Log.Draws.Select(draw => draw.Technic).ToHashSet());
            Assert.Contains(scene.Renderer.Log.Draws, draw => draw.Effect == "mirror.fx");
            Assert.Equal(frame, scene.Renderer.Meshes.Find(state.Pose)!.TimesDeformed);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>An accessory only moves as a whole, which costs nothing here; a model that leaves the scene takes its memory with it.</summary>
    [Fact]
    public void Deformers_LastAsLongAsTheirModels()
    {
        using var scene = new FxScene(gpu);
        var accessory = scene.Add("a.x");
        var model = scene.Add("b.pmx", bones: [default]);
        scene.Render();
        accessory.World = Matrix4x4.CreateTranslation(1, 0, 0);
        model.Visible = false;
        scene.Render();
        Assert.Equal(1, scene.Renderer.Meshes.Find(accessory.Pose)!.TimesDeformed);
        Assert.NotNull(scene.Renderer.Meshes.Find(model.Pose));
        scene.Objects.RemoveAt(1);
        scene.Render();
        Assert.Null(scene.Renderer.Meshes.Find(model.Pose));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// What a wrong place in a buffer must never do is to stop the graphics card, which takes the screen of the whole PC with it. First on the software
    /// renderer: when that fails, the card does not get to see it.
    /// </summary>
    [Fact]
    public void PlacesOutsideOfTheBuffers_ReadNothing()
    {
        using (var warp = Gpu.Create(gpu.Gpu.DebugActive, warp: true))
        {
            DrawWrongPlaces(warp);
            Assert.Empty(warp.DebugErrors);
        }

        DrawWrongPlaces(gpu.Gpu);
        gpu.CheckDebugLayer();
    }

    private static void DrawWrongPlaces(Gpu on)
    {
        const int size = 80, bones = 32, kind = 68, morph = 72, sphere = 76; // as Rest in deform.hlsl
        int[] places = [40, 41, 1000, 100_000, 5_000_000, 100_000_000, int.MaxValue, int.MinValue, -2];
        foreach (var hasExtraUvs in new[] { true, false })
        {
            var random = new Random(8);
            var model = new SceneModel(Mixed(random, null, hasExtraUvs));
            Pose(model, random, 1);
            model.SolveAll();
            using var deformer = new MeshDeformer(on, model.Data);
            Update(on, deformer, model);
            Compare(on, deformer, model);
            var right = Numbers(on, deformer);
            var rest = on.ReadBack(deformer.RestVertices);
            Assert.Equal(VertexCount * size, rest.Length);
            var wrong = (byte[])rest.Clone();
            for (var i = 0; i < VertexCount; i += 2)
            {
                // All kinds get here, each with another field that is wrong, or all of them.
                var place = places[i / 2 % places.Length];
                var fields = (i / 2 % 4) switch { 0 => [bones, bones + 4, bones + 8, bones + 12], 1 => [morph], 2 => [sphere], _ => new[] { bones, bones + 4, bones + 8, bones + 12, morph, sphere } };
                foreach (var field in fields)
                {
                    MemoryMarshal.Write(wrong.AsSpan((i * size) + field), place);
                }
            }

            // Read as one bone only, which stands just behind the last one: without a view of the right size that is what lies next in the same memory.
            MemoryMarshal.Write(wrong.AsSpan(bones), 40);
            MemoryMarshal.Write(wrong.AsSpan(kind), 0);
            Send(wrong);
            on.Submit(context =>
            {
                deformer.Update(context, model);
                context.Upload(1024, 16).Bytes.Fill(0x41); // 12.08 as a number
                deformer.WantOutline(0xFFFFFFFF, 0.5f);
                deformer.MakeOutlines(context);
            });
            var numbers = Numbers(on, deformer);
            var width = deformer.Layout.Stride / sizeof(float);
            Assert.Equal([0, 0, 0, 0, 0, 0], numbers[..6]);
            for (var i = 1; i < VertexCount; i += 2)
            {
                Assert.Equal(right.AsSpan(i * width, width), numbers.AsSpan(i * width, width));
            }

            Send(rest);
            Update(on, deformer, model);
            Assert.Equal(right, Numbers(on, deformer));

            void Send(byte[] bytes) => on.Submit(context =>
            {
                var slice = context.Upload(bytes.Length, 16);
                bytes.CopyTo(slice.Bytes);
                context.List.CopyBufferRegion(deformer.RestVertices.Resource, 0, slice.Resource, slice.Offset, (ulong)bytes.Length);
            });
        }
    }

    /// <summary>What the renderer keeps to use again must not hold on to models that nobody else has any more.</summary>
    [Fact]
    public void RemovedModel_IsLetGo()
    {
        using var scene = new FxScene(gpu) { Shadow = ShadowMode.Mode1, GroundShadow = true };
        var gone = AddAndRemove(scene);
        scene.Render(); // nothing, which would take the place of the model in what is used again
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(gone.IsAlive);
        gpu.CheckDebugLayer();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference AddAndRemove(FxScene scene)
        {
            var state = scene.Add("a.pmx", bones: [default]);
            state.Model.Materials[0].SharedToon = true;
            state.Model.Materials[0].ToonIndex = 9;
            scene.Render();
            scene.Objects.Remove(state);
            return new WeakReference(state.Model);
        }
    }

    private void Update(MeshDeformer deformer, SceneModel model) => Update(gpu.Gpu, deformer, model);

    private static void Update(Gpu on, MeshDeformer deformer, SceneModel model)
    {
        model.SolveAll();
        on.Submit(context => deformer.Update(context, model));
    }

    private float[] Numbers(MeshDeformer deformer) => Numbers(gpu.Gpu, deformer);

    private static float[] Numbers(Gpu on, MeshDeformer deformer) => MemoryMarshal.Cast<byte, float>(on.ReadBack(deformer.Vertices)).ToArray();

    private void Compare(MeshDeformer deformer, SceneModel model) => Compare(gpu.Gpu, deformer, model);

    /// <summary>All that the graphics card has made, with nothing off by more than <see cref="Tolerance"/>.</summary>
    private static void Compare(Gpu on, MeshDeformer deformer, SceneModel model)
    {
        var mesh = CpuMesh.Of(model);
        var numbers = Numbers(on, deformer).AsSpan();
        var size = deformer.Layout.Stride / sizeof(float);
        var (worst, where) = (0f, "");
        for (var i = 0; i < mesh.Positions.Length; i++)
        {
            var vertex = numbers.Slice(i * size, size);
            Look("position", Vector3.Distance(new Vector3(vertex), mesh.Positions[i]));
            Look("normal", Vector3.Distance(new Vector3(vertex[3..]), mesh.Normals[i]));
            Look("uv", Vector2.Distance(new Vector2(vertex[6..]), mesh.Uvs[i]));
            for (var k = 0; k < 4; k++)
            {
                Look($"uv{k + 1}", size > 8 ? Vector4.Distance(new Vector4(vertex[(8 + (k * 4))..]), mesh.ExtraUvs[(i * 4) + k]) : mesh.ExtraUvs[(i * 4) + k].Length());
            }

            void Look(string what, float error)
            {
                if (!(error <= worst))
                {
                    (worst, where) = (error, $"{what} of vertex {i}, {model.Data.Vertices[i].WeightType}");
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{model.Data.Name}: {worst} ({where})");
        Assert.True(worst <= Tolerance, $"{worst}: {where}");
    }

    /// <summary>Other values for everything that moves a model.</summary>
    private static void Pose(SceneModel model, Random random, float strength)
    {
        for (var i = 0; i < model.Moves.Length; i++)
        {
            model.Moves[i] = Direction(random) * strength;
            model.Rotations[i] = Quaternion.CreateFromAxisAngle(Direction(random), random.NextSingle() * MathF.PI * strength);
        }

        foreach (ref var weight in model.Morphs)
        {
            weight = random.NextSingle() * strength;
        }
    }

    /// <summary>A model as large as a person, with morphs of each kind that the graphics card gets.</summary>
    private static ModelData Mixed(Random random, WeightType? only, bool hasExtraUvs = true)
    {
        const int bones = 40;
        var data = BoneModels.Model([.. Enumerable.Range(0, bones).Select(i => BoneModels.Bone($"{i}", Direction(random) * 10, i < 4 ? -1 : random.Next(i)))]);
        data.Vertices = [.. Enumerable.Range(0, VertexCount).Select(i => Vertex(random, only ?? (WeightType)(i % Kinds), bones, hasExtraUvs))];
        data.Indices = [0, 1, 2];
        data.Morphs =
        [
            .. (hasExtraUvs ? new[] { MorphType.Uv, MorphType.Uv1, MorphType.Uv2, MorphType.Uv3, MorphType.Uv4 } : [MorphType.Uv]).Select(type => new Morph
                { Type = type, Uvs = [.. Some().Select(vertex => new UvOffset(vertex, new Vector4(Direction(random), 0.5f)))] }),
            .. Enumerable.Range(0, 3).Select(_ => new Morph
                { Type = MorphType.Vertex, Vertices = [.. Some().Select(vertex => new VertexOffset(vertex, Direction(random)))] }),
        ];
        return data;

        int[] Some() => [.. Enumerable.Range(0, 300).Select(_ => random.Next(VertexCount))];
    }

    private static Vertex Vertex(Random random, WeightType type, int bones, bool hasExtraUvs)
    {
        var vertex = new Vertex
        {
            Position = Direction(random) * 10, Normal = Direction(random), Uv = new Vector2(random.NextSingle(), random.NextSingle()),
            AddUv1 = hasExtraUvs ? new Vector4(Direction(random), 1) : default, AddUv3 = hasExtraUvs ? new Vector4(Direction(random), 2) : default, WeightType = type,
            Bone0 = random.Next(bones), Bone1 = -1, Bone2 = -1, Bone3 = -1, Weight0 = 1, EdgeScale = random.NextSingle(),
        };
        if (type != WeightType.Bdef1)
        {
            (vertex.Bone1, vertex.Weight0) = (random.Next(bones), random.NextSingle());
            vertex.Weight1 = 1 - vertex.Weight0;
        }

        if (type is WeightType.Bdef4 or WeightType.Qdef)
        {
            // Some vertices have a place without a bone, and most have weights that are not exactly 1 together.
            (vertex.Bone2, vertex.Bone3) = (random.Next(bones), random.Next(-5, bones) is >= 0 and var last ? last : -1);
            (vertex.Weight2, vertex.Weight3) = (random.NextSingle(), vertex.Bone3 < 0 ? 0 : random.NextSingle());
        }

        if (type == WeightType.Sdef)
        {
            vertex.SdefC = vertex.Position + (Direction(random) * 0.5f);
            (vertex.SdefR0, vertex.SdefR1) = (vertex.SdefC + Direction(random), vertex.SdefC + Direction(random));
            vertex.Bone1 = random.Next(20) == 0 ? -1 : vertex.Bone1; // then it is an ordinary one
        }

        return vertex;
    }

    private static Vector3 Direction(Random random)
    {
        while (true)
        {
            var direction = new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * 2 - Vector3.One;
            if (direction.LengthSquared() is > 0.01f and < 1)
            {
                return Vector3.Normalize(direction);
            }
        }
    }
}
