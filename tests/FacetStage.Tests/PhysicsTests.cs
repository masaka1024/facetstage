using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;

namespace FacetStage.Tests;

/// <summary>Physics of one model and of a whole project. Whether it swings as in MMD is in <see cref="SwayTests"/>.</summary>
public sealed class PhysicsTests
{
    private const float Frame = 1 / 30f;
    private static readonly Vector3 Down = new(0, -98, 0);

    private static RigidBody Body(
        string name, int bone, Vector3 position, byte mode = 1, byte shape = 0, Vector3? size = null, byte group = 0, ushort mask = 0xFFFF, float mass = 1) =>
        new(name, "", bone, group, mask, shape, size ?? new Vector3(0.5f), position, default, mass, 0.1f, 0.1f, 0, 0.5f, mode);

    /// <summary>Holds the two bodies together at a point; they can turn there.</summary>
    private static Joint Hinge(int a, int b, Vector3 position) =>
        new("", "", 0, a, b, position, default, default, default, new Vector3(-3), new Vector3(3), default, default);

    private static ModelData Data(Bone[] bones, RigidBody[] bodies, params Joint[] joints)
    {
        var data = Model(bones);
        (data.RigidBodies, data.Joints) = (bodies, joints);
        return data;
    }

    /// <summary>A bone with a body that follows it, and a chain of as many that swing, each two units below the last.</summary>
    private static ModelData Chain(int links, byte mode = 1)
    {
        var bones = Enumerable.Range(0, links + 1).Select(i => Bone($"{i}", new Vector3(0, 20 - (2 * i), 0), i - 1)).ToArray();
        var bodies = bones.Select((b, i) => Body(b.Name, i, b.Position - new Vector3(0, i == 0 ? 0 : 1, 0), i == 0 ? (byte)0 : mode, mask: 0)).ToArray();
        return Data(bones, bodies, [.. Enumerable.Range(0, links).Select(i => Hinge(i, i + 1, bones[i + 1].Position))]);
    }

    private static void Play(ModelPhysics physics, SceneModel model, int frames, Action<int>? move = null, Vector3? gravity = null, int start = 0)
    {
        for (var i = start; i < start + frames; i++)
        {
            model.Reset();
            move?.Invoke(i);
            model.SolveBeforePhysics();
            if (i == 0)
            {
                physics.Reset(model);
            }

            physics.Step(Frame, model, gravity ?? Down);
            physics.WriteBack(model);
            model.SolveAfterPhysics();
        }
    }

    /// <summary>
    /// A film that is repeated begins at the same frame each time, and there the bodies come to rest in the same way. What was found the first time is put back, so that no picture is
    /// missing; it must be the same bit for bit in all that the engine takes on to the next step, and so in the whole turn that follows. Here against the way that always calculates.
    /// </summary>
    [Theory]
    [InlineData("sample1")]
    [InlineData("sample2")]
    [InlineData("sample3")]
    [InlineData("made")]
    public void RepeatedBegin_IsTheSameWithoutCalculating(string name)
    {
        using var folder = new TempFolder();
        var file = name == "made" ? WithKeysOfPhysics(folder) : ProjectFiles.PathOf(name);
        var (physics, always) = (new ProjectPhysics(ProjectFiles.Open(file)) { Time = new StepTime() }, new ProjectPhysics(ProjectFiles.Open(file)) { RemembersRest = false });
        var last = physics.Project.LastFrame;
        for (var turn = 0; turn < 3; turn++)
        {
            var before = physics.Time!.Steps;
            Begin(0);
            Assert.Equal(turn == 0 ? 60 : 0, physics.Time.Steps - before);
            for (var frame = 0.5f; frame <= last; frame += 0.5f)
            {
                physics.Play(frame);
                always.Play(frame);
                Compare(frame);
            }
        }

        // Another frame is another rest, and takes the place of the first; each comes out as if there was nothing to remember.
        foreach (var (frame, steps) in new[] { (300, 60), (300, 0), (0, 60), (300.5f, 61), (300, 0) })
        {
            var before = physics.Time!.Steps;
            Begin(frame);
            Assert.Equal(steps, physics.Time.Steps - before);
        }

        void Begin(float frame)
        {
            physics.Jump(frame);
            always.Jump(frame);
            Compare(frame);
        }

        void Compare(float frame)
        {
            foreach (var (one, other) in physics.Project.Models.Zip(always.Project.Models))
            {
                Assert.True(MemoryMarshal.AsBytes(one.Model.Worlds).SequenceEqual(MemoryMarshal.AsBytes(other.Model.Worlds)), $"{one.Model.Data.Name} at {frame}");
            }

            if (frame == (int)frame)
            {
                Assert.Equal(EngineState.Of(always), EngineState.Of(physics));
            }
        }
    }

    /// <summary>
    /// What the samples do not have: at frame 0 half of the bones with physics are switched off by their keys, and one model is hidden; later both change, and at the end gravity is
    /// another one than at the beginning.
    /// </summary>
    private static string WithKeysOfPhysics(TempFolder folder)
    {
        static Motions.ProjectModel Load(string name)
        {
            var path = Path.GetFullPath(Path.Combine(PmmFiles.Recording, @"UserFile\Model", name));
            return new Motions.ProjectModel(Motions.ModelInfo.Load(path), path);
        }

        static Motions.BoneKey Key(int frame, float x, bool isOff = false) => new(frame, new Vector3(x, 0, 0), Quaternion.Identity) { PhysicsOff = isOff };

        var (luka, miku) = (Load("巡音ルカ.pmd"), Load("初音ミク.pmd"));
        var swinging = ModelLoader.Load(luka.Path).RigidBodies.Where(body => body.Mode != 0 && body.Bone >= 0).Select(body => luka.Info.Bones[body.Bone]).Distinct().ToList();
        Assert.True(swinging.Count > 10);
        foreach (var bone in swinging.Where((_, i) => i % 2 == 0))
        {
            luka.Bone(bone, Key(0, 0, isOff: true), Key(30, 0, isOff: true), Key(40, 0), Key(100, 0));
        }

        // Near enough to touch each other.
        luka.Bone("センター", Key(0, 0), Key(50, 3), Key(100, 0));
        miku.Bone("センター", Key(0, 4), Key(100, 4));
        miku.Display(0, visible: false);
        miku.Display(20);
        miku.Display(60, visible: false);
        miku.Display(80);
        var project = new Motions.Project { Models = { luka, miku }, Physics = Motions.PhysicsNumber.Two };
        project.Gravity.AddRange([Motions.Project.FirstGravity, new(50, 9.8f, Vector3.UnitX), new(100, 20, Vector3.UnitY)]);
        return folder.Write("made.pmm", Motions.PmmWriter.Write(project));
    }

    /// <summary>The rest belongs to all that it came from, and not only to the frame.</summary>
    [Fact]
    public void Rest_IsNotUsedForAnythingElse()
    {
        var project = ProjectFiles.Load("sample1");
        var models = project.Models.Select(model => model.Model).ToArray();
        project.SolveBeforePhysics(0);
        var rest = new RememberedRest();
        Assert.False(rest.IsFor(models, Down));
        rest.Begin(models, Down);
        Assert.False(rest.IsFor(models, Down));
        rest.Complete();
        Assert.True(rest.IsFor(models, Down));
        Assert.False(rest.IsFor(models, Down * 2));
        models[0].Visible = !models[0].Visible;
        Assert.False(rest.IsFor(models, Down));
        models[0].Visible = !models[0].Visible;
        models[0].PhysicsOff[^1] ^= true;
        Assert.False(rest.IsFor(models, Down));
        models[0].PhysicsOff[^1] ^= true;
        models[0].IkOn[^1] ^= true;
        Assert.False(rest.IsFor(models, Down));
        models[0].IkOn[^1] ^= true;
        Assert.True(rest.IsFor(models, Down));
        project.SolveBeforePhysics(100);
        Assert.False(rest.IsFor(models, Down));
    }

    [Fact]
    public void Settings_AreExplicit()
    {
        var data = Chain(1);
        data.RigidBodies = [.. data.RigidBodies, Body("石", -1, default) with { LinearDamping = 0 }];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Assert.Equal((1 / 60f, 1, 10), (physics.World.FixedTimeStep, physics.World.SubSteps, physics.World.SolverIterations));
        Assert.True(physics.World.SolveJointsFirst);
        Assert.Equal(0.5f, Assert.Single(physics.World.Joints).Beta);

        model.SolveAll();
        physics.Reset(model);
        physics.Step(Frame, model, new Vector3(1, 2, 3));

        Assert.Equal(new BulletPhysics.Vec3(1, 2, 3), physics.World.Gravity);
        var speed = physics.World.Bodies[2].LinearVelocity;
        Assert.InRange(Vector3.Distance(new Vector3(speed.x, speed.y, speed.z), new Vector3(1, 2, 3) * Frame), 0, 1e-6f);    // the whole frame, once
    }

    [Theory]
    [InlineData(@"Model\初音ミク.pmd", 45, 27)]
    [InlineData(@"Model\巡音ルカ.pmd", 71, 57)]
    public void Pmd_Miku_HasAllBodies(string file, int bodies, int joints)
    {
        var data = ModelLoader.Load(PmmFiles.UserFile(file));
        Assert.Equal((bodies, joints), (data.RigidBodies.Length, data.Joints.Length));
        var physics = new ModelPhysics(data);
        Assert.Empty(physics.Warnings);
        Assert.Equal((bodies, joints), (physics.World.Bodies.Count, physics.World.Joints.Count));
        foreach (var (body, made) in data.RigidBodies.Zip(physics.World.Bodies))
        {
            var (at, size) = (made.WorldTransform.Origin, body.Size);
            Assert.Equal(body.Position, new Vector3(at.x, at.y, at.z));
            Assert.Equal((body.Name, body.Group, body.Mask, (int)body.Mode), (made.Name, made.Group, made.CollisionMask, (int)made.Mode));
            Assert.Equal((body.LinearDamping, body.AngularDamping, body.Friction, body.Restitution), (made.LinearDamping, made.AngularDamping, made.Friction, made.Restitution));
            Assert.Equal(body.Mode == 0 ? 0 : body.Mass, made.Mass);
            Assert.Equal(size.X, made.Shape switch
            {
                BulletPhysics.SphereShape sphere => sphere.Radius,
                BulletPhysics.BoxShape box => box.HalfExtents.x,
                var other => ((BulletPhysics.CapsuleShape)other).Radius,
            });
        }

        foreach (var (joint, made) in data.Joints.Zip(physics.World.Joints))
        {
            Assert.Equal((data.RigidBodies[joint.RigidBodyA].Name, data.RigidBodies[joint.RigidBodyB].Name), (made.BodyA.Name, made.BodyB.Name));
        }
    }

    /// <summary>A pendulum: the bones follow the bodies, and whatever hangs on them follows too.</summary>
    [Fact]
    public void Bodies_MoveTheirBones()
    {
        var data = Chain(3);
        data.Bones = [.. data.Bones, Bone("先", new Vector3(0, 13, 0), 3)];
        var model = new SceneModel(data);
        Play(new ModelPhysics(data), model, 20, _ => model.Rotations[0] = Quaternion.Identity);
        Assert.InRange(Vector3.Distance(model.Place("3"), new Vector3(0, 14, 0)), 0, 0.05f);

        Play(new ModelPhysics(data), model, 20, i => model.Moves[0] = new Vector3(0.05f * i * i, 0, 0));
        Assert.Equal(new Vector3(18.05f, 20, 0), model.Place("0"));
        for (var i = 1; i <= 4; i++)
        {
            // Dragged behind, but held together. The first hangs at its own place, so only what is below it is behind. It is held where the bone will be in
            // half a frame, see HeldBodies_AreAStepAheadOfAMovingBone.
            var above = model.Worlds[i - 1].Translation + (i == 1 ? new Vector3(0.05f * ((19 * 19) - (18 * 18)) / 2, 0, 0) : default);
            Assert.True(i == 1 || model.Worlds[i].Translation.X < model.Place("0").X - 0.5f, $"{i}: {model.Worlds[i].Translation}");
            Assert.Equal(i == 4 ? 1 : 2, Vector3.Distance(model.Worlds[i].Translation, above), 0.1f);
        }
    }

    /// <summary>The second kind of physics turns a bone, but leaves it where its parent holds it.</summary>
    [Fact]
    public void AlignedBodies_OnlyTurnTheirBones()
    {
        var data = Chain(3, 2);
        data.Joints = [.. data.Joints.Select(j => j with { PositionMin = new Vector3(-1), PositionMax = new Vector3(1) })];    // so that the bodies do leave their places
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Play(physics, model, 19, i => model.Moves[0] = new Vector3(0.4f * i, 0, 0));    // here all three are turned, one frame later the second swings through 0
        var loose = 0f;
        for (var i = 1; i <= 3; i++)
        {
            var local = Vector3.Transform(model.Worlds[i].Translation, Inverse(model.Worlds[i - 1]));
            Assert.InRange(Vector3.Distance(local, new Vector3(0, -2, 0)), 0, 0.0001f);
            Assert.True(MathF.Abs(model.Worlds[i].M12) > 0.05f, $"{i} is not turned");
            var center = physics.World.Bodies[i].WorldTransform.Origin;
            loose = MathF.Max(loose, Vector3.Distance(new Vector3(center.x, center.y, center.z), Vector3.Transform(new Vector3(0, -1, 0), model.Worlds[i])));
        }

        Assert.True(loose > 0.1f, $"The bodies did not leave their places, so this shows nothing: {loose}");
    }

    private static Matrix4x4 Inverse(Matrix4x4 m)
    {
        Assert.True(Matrix4x4.Invert(m, out var inverse));
        return inverse;
    }

    /// <summary>The floor is at 0 for every shape and every group that touches anything; without it all fall on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Floor_StopsBodies(bool hasFloor)
    {
        var bones = Enumerable.Range(0, 6).Select(i => Bone($"{i}", new Vector3(5 * i, 4, 60 * i))).ToArray();
        var data = Data(bones,
        [
            Body("球", 0, bones[0].Position),
            Body("箱", 1, bones[1].Position, shape: 1, size: new Vector3(1, 0.3f, 1)),
            Body("カプセル", 2, bones[2].Position, shape: 2, size: new Vector3(0.3f, 2, 0)),
            Body("最初の組と当たらない", 3, bones[3].Position, group: 5, mask: 0xFFFE),
            Body("別の組だけ", 4, bones[4].Position, group: 9, mask: 0x0040),
            Body("同じ組で別の相手", 5, bones[5].Position, group: 5, mask: 0x0100),
        ]);
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data) { HasFloor = hasFloor };
        Play(physics, model, 90);

        // Balls rest at their radius, the capsule stands. Boxes may lie 0.1 too low.
        (float From, float To)[] heights = [(0.45f, 0.52f), (0.2f, 0.32f), (1.25f, 1.32f), (0.45f, 0.52f), (0.45f, 0.52f), (0.45f, 0.52f)];
        for (var i = 0; i < 6; i++)
        {
            var place = model.Worlds[i].Translation;
            if (hasFloor)
            {
                Assert.True(place.Y > heights[i].From && place.Y < heights[i].To, $"{data.RigidBodies[i].Name}: {place}");
            }
            else
            {
                Assert.True(place.Y < -20, $"{data.RigidBodies[i].Name}: {place}");
            }
        }
    }

    /// <summary>
    /// A box that falls comes to rest flat on what is below: the floor, or a box of another model that stands or lies loose. The engine finds only one corner
    /// in a step, so the others are held only if it keeps them, with the right distance and also under load.
    /// </summary>
    [Theory]
    [InlineData(null, 0, 0, 0.3f)]
    [InlineData(null, 30, 0, 0.3f)]
    [InlineData(null, 20, 25, 0.3f)]
    [InlineData((byte)0, 0, 0, 1.3f)]
    [InlineData((byte)0, 20, 0, 1.3f)]
    [InlineData((byte)1, 0, 0, 1.3f)]
    public void Box_ComesToRestFlat(byte? below, float tilt, float nod, float height)
    {
        var (low, high, turn) = (new Vector3(0, 0.5f, 0), new Vector3(0, 3, 0), new Vector3(nod, 40, tilt) * (MathF.PI / 180));
        List<ModelData> data = [Data([Bone("上", high)], [Body("上", 0, high, shape: 1, size: new Vector3(1, 0.3f, 1)) with { Rotation = turn }])];
        if (below is { } mode)
        {
            data.Add(Data([Bone("下", low)], [Body("下", 0, low, mode, shape: 1, size: new Vector3(1.5f, 0.5f, 1.5f))]));
        }

        var space = new PhysicsSpace();
        var physics = data.Select(d => new ModelPhysics(d, space)).ToArray();
        space.AddFloor();
        var poses = data.Select(d => new SceneModel(d)).ToArray();
        foreach (var (model, pose) in physics.Zip(poses))
        {
            pose.SolveBeforePhysics();
            model.Reset(pose);
        }

        for (var i = 0; i < 300; i++)
        {
            space.Step(Frame, Down);
        }

        var box = space.World.Bodies[0];
        var up = box.WorldTransform.TransformDirection(new BulletPhysics.Vec3(0, 1, 0));
        var text = $"height {box.WorldTransform.Origin.y}, up {up.y}, speed {box.LinearVelocity.Length}";
        Assert.True(MathF.Abs(box.WorldTransform.Origin.y - height) < 0.02f && MathF.Abs(up.y) > 0.999f && box.LinearVelocity.Length < 0.05f, text);
    }

    /// <summary>
    /// No body lies on two floors at once, and each has one: the usual case, where some group is used by no body, and all 16 used, where it takes several.
    /// Also after keys have held a body for a time.
    /// </summary>
    [Theory]
    [InlineData(9, 54)]
    [InlineData(16, 16)]
    public void Floor_IsOneForEachBody(int groups, int count)
    {
        ushort[] masks = [0x0001, 0x0002, 0x0003, 0xFFFF, 0x8000, 0];
        var bones = Enumerable.Range(0, count).Select(i => Bone($"{i}", new Vector3(5 * i, 2, 0))).ToArray();
        var data = Data(bones, [.. bones.Select((b, i) => Body(b.Name, i, b.Position, group: (byte)(i % groups), mask: masks[(i + (i / groups)) % masks.Length]))]);
        var physics = new ModelPhysics(data) { HasFloor = true, FollowsKeysWithoutPhysics = true };
        var model = new SceneModel(data);
        Play(physics, model, 90, i => model.PhysicsOff.Fill(i < 10));
        var bodies = physics.World.Bodies;
        for (var i = 0; i < count; i++)
        {
            var floors = bodies.Skip(count).Count(f => BulletPhysics.PhysicsWorld.ShouldCollide(bodies[i], f));
            Assert.Equal(data.RigidBodies[i].Mask == 0 ? 0 : 1, floors);
            Assert.Equal(floors == 1, model.Worlds[i].Translation.Y > 0.4f);
        }
    }

    /// <summary>
    /// In MMD the hair of one model stops at the legs of another: in sample2_physics 亞北ネル's goes 0.05 deep into those of 鏡音レン at most, in the second run
    /// 0.07. When it cannot touch them, it goes more than 1 deep, about 121.
    /// </summary>
    [Fact]
    public void Models_TouchEachOther()
    {
        Assert.InRange(Deepest(true), 0, 0.3f);
        Assert.InRange(Deepest(false), 0.75f, 5);

        static float Deepest(bool canTouch)
        {
            var project = ProjectFiles.Load("sample2");
            var (neru, len) = (Of("亞北ネル"), Of("鏡音レン"));
            var data = project.Models[len].Model.Data;
            data.RigidBodies = [.. data.RigidBodies.Select(b => canTouch || b.Mode != 0 ? b : b with { Mask = 0 })];
            var bodies = project.Models.SelectMany((m, i) => m.Model.Data.RigidBodies.Select(b => (Model: i, b.Name))).ToList();
            var physics = new ProjectPhysics(project);
            var world = physics.Models[0]!.World;
            Assert.Equal(bodies.Count + 1, world.Bodies.Count);    // and the floor
            var (hair, legs) = (Body(neru, "左髪6"), new[] { "左もも", "右もも" }.Select(n => Body(len, n)).ToArray());
            physics.Jump(90);
            var deepest = 0f;
            for (var frame = 91; frame <= 135; frame++)
            {
                physics.Play(frame);
                deepest = MathF.Max(deepest, legs.Max(leg => DepthTests.Depth(hair, leg)));
            }

            return deepest;

            int Of(string name) => project.Models.Index().First(m => m.Item.Source.Name.Text.Contains(name, StringComparison.Ordinal)).Index;
            BulletPhysics.RigidBody Body(int model, string name) => world.Bodies[bodies.IndexOf((model, name))];
        }
    }

    /// <summary>A model that is hidden stops nothing, and one that comes back does.</summary>
    [Fact]
    public void HiddenModel_TouchesNothing()
    {
        var space = new PhysicsSpace();
        var (ball, table) = (Data([Bone("球", new Vector3(0, 10, 0))], [Body("球", 0, new Vector3(0, 10, 0))]),
            Data([Bone("台", new Vector3(0, 5, 0))], [Body("台", 0, new Vector3(0, 5, 0), mode: 0, shape: 1, size: new Vector3(3, 1, 3))]));
        var (falling, standing) = (new ModelPhysics(ball, space), new ModelPhysics(table, space));
        var (first, second) = (new SceneModel(ball), new SceneModel(table));
        first.SolveBeforePhysics();
        second.SolveBeforePhysics();
        Assert.True(End(false) < 0);
        Assert.InRange(End(true), 6, 7);
        Assert.True(End(false) < 0);

        float End(bool isShown)
        {
            falling.Reset(first);
            standing.Reset(second);
            if (!isShown)
            {
                standing.Leave();
            }

            for (var i = 0; i < 40; i++)
            {
                falling.Step(Frame, first, Down);
            }

            return space.World.Bodies[0].WorldTransform.Origin.y;
        }
    }

    /// <summary>Not even the contacts of what was before a reset remain.</summary>
    [Fact]
    public void Reset_IsAsNew()
    {
        // A pile, as its weight takes the solver many frames; what is left of them would show.
        var bones = Enumerable.Range(0, 6).Select(i => Bone($"{i}", new Vector3(0, 0.5f + i, 0))).ToArray();
        var data = Data(bones, [.. bones.Select((b, i) => Body(b.Name, i, b.Position, mass: 1 + (3 * i)))]);
        var (used, fresh) = (new ModelPhysics(data) { HasFloor = true }, new ModelPhysics(data) { HasFloor = true });
        var (first, second) = (new SceneModel(data), new SceneModel(data));
        Play(used, first, 30);
        Play(used, first, 3);
        Play(fresh, second, 3);
        Assert.Equal(second.Worlds.ToArray(), first.Worlds.ToArray());
    }

    /// <summary>
    /// Bodies without a bone begin beside those that joints tie them to, also over others without one, wherever the model stands. Left at their place in the
    /// file, they would pull the others there at any speed: so 亞北ネル's skirt went through her leg.
    /// </summary>
    [Fact]
    public void Reset_PutsBodiesWithoutBone_BesideTheirNeighbours()
    {
        var data = Chain(1);
        var (side, far) = (new Vector3(2, 17, 0), new Vector3(4, 17, 0));
        data.RigidBodies = [Body("先", -1, far, mask: 0), .. data.RigidBodies, Body("横", -1, side, mask: 0), Body("杭", -1, default, mode: 0, mask: 0), Body("石", -1, default, mask: 0)];
        data.Joints = [Hinge(0, 3, new Vector3(3, 17, 0)), Hinge(1, 2, new Vector3(0, 18, 0)), Hinge(2, 3, new Vector3(1, 17, 0))];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        var (move, turn) = (new Vector3(20, 5, -8), Quaternion.CreateFromYawPitchRoll(1, 0, 0));
        (model.Moves[0], model.Rotations[0]) = (move, turn);
        model.SolveAll();

        physics.Reset(model);

        var bodies = physics.World.Bodies;
        foreach (var (body, rest) in new[] { (0, far), (3, side) })
        {
            var place = bodies[body].WorldTransform.Origin;
            Assert.Equal(0, Vector3.Distance(Vector3.Transform(rest - data.Bones[0].Position, model.Worlds[0]), new Vector3(place.x, place.y, place.z)), 1e-4f);
            Assert.Equal(1, MathF.Abs(Quaternion.Dot(turn, bodies[body].WorldTransform.Rotation is var q ? new Quaternion(q.x, q.y, q.z, q.w) : default)), 1e-5f);
        }

        Assert.All(bodies.Skip(4), b => Assert.Equal(0, b.WorldTransform.Origin.Length));    // nothing ties these to a bone

        Play(physics, model, 30, _ => (model.Moves[0], model.Rotations[0]) = (move, turn), Vector3.Zero, start: 1);
        Assert.All(bodies.Take(4), b => Assert.InRange(b.LinearVelocity.Length, 0, 1e-2f));    // so that nothing pulls
    }

    /// <summary>
    /// Joints are solved in the order that Bullet's sort by islands leaves, which turns around what is equal: of four in one island 2, 3, 0, 1. Bodies are
    /// in one island when joints tie them together or when they are near each other, and one that follows a bone ties nothing.
    /// </summary>
    [Fact]
    public void Joints_AreSolvedInTheOrderOfBullet()
    {
        var data = Chain(4);
        var aside = new Vector3(5, 0, 0);
        data.RigidBodies = [.. new[] { default, aside }.SelectMany(d => data.RigidBodies.Select(b => b with { Position = b.Position + d, Mask = 0xFFFF, Bone = -1 }))];
        data.Joints = [.. data.Joints, .. data.Joints.Select(j => j with { Position = j.Position + aside, RigidBodyA = j.RigidBodyA + 5, RigidBodyB = j.RigidBodyB + 5 })];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        var file = physics.World.Joints.ToArray();
        model.SolveAll();
        physics.Reset(model);

        physics.Step(Frame, model, default);
        Assert.Equal([2, 3, 0, 1, 6, 7, 4, 5], Order());    // two islands

        foreach (var body in physics.World.Bodies.Skip(6))
        {
            body.WorldTransform.Origin.x -= 4.2f;
        }

        physics.Step(Frame, model, default);
        Assert.Equal([5, 4, 7, 6, 1, 0, 3, 2], Order());    // one

        int[] Order() => [.. physics.World.Joints.Select(j => Array.IndexOf(file, j))];
    }

    /// <summary>
    /// The number of an island is not the largest of its bodies: what is tied together goes under that of the second body, first for all that are near each
    /// other, then for the joints. By hand, for two joints: of 5 to 0 and of 1 to 2 the islands are 0 and 2, so they keep their order; of 6 to 3 and of 4 to 5
    /// they are 3 and 5, but 6 and 5 when 3 and 6 are near, as the lower goes under the higher there: then the sort changes them.
    /// </summary>
    [Theory]
    [InlineData(5, 0, 1, 2, false, 0, 1)]
    [InlineData(6, 3, 4, 5, false, 0, 1)]
    [InlineData(6, 3, 4, 5, true, 1, 0)]
    public void Islands_HaveTheNumberThatBulletGivesThem(int a, int b, int c, int d, bool near, int first, int second)
    {
        var places = Enumerable.Range(0, 7).Select(i => new Vector3(10 * (near && i == b ? a + 0.05f : i), 0, 0)).ToArray();
        var data = Data([Bone("0", default)], [.. places.Select((p, i) => Body($"{i}", -1, p))], Hinge(a, b, places[b]), Hinge(c, d, places[d]));
        var (model, physics) = (new SceneModel(data), new ModelPhysics(data));
        var file = physics.World.Joints.ToArray();
        model.SolveAll();
        physics.Reset(model);
        physics.Step(Frame / 2, model, default);
        Assert.Equal([file[first], file[second]], physics.World.Joints);
    }

    /// <summary>What is near is listed in the order in which it came to be so: what is new goes to the end, and the last one takes the place of what is gone.</summary>
    [Fact]
    public void PairsThatAreNear_KeepTheirPlaces()
    {
        var places = Enumerable.Range(0, 6).Select(i => new Vector3(10 * i, 0, 0)).ToArray();
        var data = Data([Bone("0", default)], [.. places.Select((p, i) => Body($"{i}", -1, p, mode: (byte)(i >= 4 ? 0 : 1)))], Hinge(0, 1, places[0]), Hinge(2, 3, places[2]));
        var space = new PhysicsSpace();
        var physics = new ModelPhysics(data, space);

        Assert.Equal([(0, 1)], After((1, 0.9f)));
        Assert.Equal([(0, 1), (3, 4)], After((3, 40.9f), (5, 39.5f)));    // 3 and 5 are too far apart, and 4 and 5 both follow bones
        Assert.Equal([(0, 1), (3, 4), (0, 2)], After((2, -0.9f)));
        Assert.Equal([(0, 2), (3, 4)], After((1, 10)));
        Assert.Equal([(0, 2), (3, 4), (0, 1)], After((1, 0.9f)));

        var model = new SceneModel(data);
        model.SolveAll();
        physics.Reset(model);    // forgets that order
        Assert.Equal([(0, 1), (0, 2), (3, 4)], After((1, 0.9f), (2, -0.9f), (3, 40.9f), (5, 39.5f)));

        List<(int First, int Second)> After(params (int Body, float X)[] moves)
        {
            foreach (var (body, x) in moves)
            {
                space.World.Bodies[body].WorldTransform.Origin.x = x;
            }

            space.Order.Sort();
            return [.. space.Order.Pairs];
        }
    }

    /// <summary>A jump leaves nothing of what was before, neither what touched nor what was near.</summary>
    [Fact]
    public void Jump_IsTheSameAfterAnyOther()
    {
        var (physics, fresh) = (new ProjectPhysics(ProjectFiles.Load("sample3")), new ProjectPhysics(ProjectFiles.Load("sample3")));
        physics.Jump(100);
        physics.Play(120);
        fresh.Jump(250);
        physics.Jump(250);
        for (var frame = 250; frame <= 280; frame++)
        {
            fresh.Play(frame);
            physics.Play(frame);
            foreach (var (one, other) in physics.Project.Models.Zip(fresh.Project.Models))
            {
                Assert.Equal(other.Model.Worlds.ToArray(), one.Model.Worlds.ToArray());
            }
        }
    }

    /// <summary>
    /// Physics against MMD where that can be compared frame by frame: how the film starts, and to which side, by how much, gravity pulls most of the hair
    /// about the key at 210. In mode 3 the first frame is one step from the pose of the file, in 1 and 2 the hair has come to rest.
    /// <para>
    /// This does NOT say that all hair hangs as in MMD: from 180 to there 1 to 3 of the 57 bones go more than 1 beside MMD's way, 右後髪前列３ by 2.0 to 2.1 in
    /// all three, 後髪前列４ by 3.66 in physics_2, and that is no scatter. It depends on which side of the shoulder a strand fell to before. Between two runs of MMD it is one bone at most,
    /// by 1.03. The limits are 3 bones, and the 2.7 of an earlier order of the joints with that 1.03 on top.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData("physics_1")]
    [InlineData("physics_2")]
    [InlineData("physics_3")]
    public void Start_IsAsInMmd_AndGravityPullsMostHairAsThere(string name)
    {
        var physics = new ProjectPhysics(ProjectFiles.Load(name));
        var model = physics.Project.Models[0].Model;
        var recorded = SwayTests.Recording(name).LongestRun();
        var bones = model.Data.RigidBodies.Where(b => b.Mode != 0 && b.Bone >= 0).Select(b => b.Bone).Distinct().ToArray();
        physics.Jump(0);
        var other = SwayTests.Recording(name == "physics_3" ? "physics_1" : "physics_3").LongestRun();
        var (own, others) = (FromMmd(recorded), FromMmd(other));
        Assert.True(own < 0.02f && own < others, $"{own}, from the other start {others}");

        physics.Play(180);
        var (ours, inMmd) = (bones.Select(b => -model.Worlds[b].Translation).ToArray(), bones.Select(b => -recorded[180].Models[0].Bones[b].Translation).ToArray());
        for (var frame = 205; frame < 240; frame++)
        {
            physics.Play(frame);
            for (var i = 0; i < bones.Length; i++)
            {
                ours[i] += model.Worlds[bones[i]].Translation / 35;
                inMmd[i] += recorded[frame].Models[0].Bones[bones[i]].Translation / 35;
            }
        }

        Assert.True(inMmd.Max(v => v.Length()) > 5);
        var apart = ours.Zip(inMmd, Vector3.Distance).ToArray();
        var far = apart.Index().Where(a => a.Item > 1).OrderByDescending(a => a.Item).ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{far.Length} of {bones.Length} bones are off by more than 1: {string.Join(", ", far.Select(a => $"{model.Data.Bones[bones[a.Index]].Name} {a.Item:F2}"))}");
        Assert.InRange(Median(apart), 0, 0.2f);
        Assert.InRange(far.Length, 0, 3);
        Assert.InRange(apart.Max(), 0, 3.7f);

        float FromMmd(IReadOnlyList<FacetStage.Compare.MotionFrame> run) => Median(bones.Select(b => Vector3.Distance(model.Worlds[b].Translation, run[0].Models[0].Bones[b].Translation)));
        static float Median(IEnumerable<float> values)
        {
            var sorted = values.Order().ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine($"{sorted[sorted.Length / 2]}");
            return sorted[sorted.Length / 2];
        }
    }

    /// <summary>
    /// What hardly swings can be compared frame by frame. Where it is fastest, it must be ahead of its bone as in MMD: without that it is 0.29 to 0.39 away.
    /// </summary>
    [Theory]
    [InlineData("physics_3", "巡音ルカ", "胸飾り")]
    [InlineData("sample2", "鏡音リン", "左リボン")]
    [InlineData("sample2", "咲音メイコ", "腰飾り")]
    [InlineData("sample2", "弱音ハク", "左胸")]
    public void StiffBones_AreWhereMmdHasThem(string name, string model, string bone)
    {
        var physics = new ProjectPhysics(ProjectFiles.Load(name));
        var (place, ours) = physics.Project.Models.Index().First(m => m.Item.Source.Name.Text.Contains(model, StringComparison.Ordinal));
        var index = ours.Model.Data.Bones.Index().First(b => b.Item.Name == bone).Index;
        var recorded = SwayTests.Recording(name.StartsWith("sample", StringComparison.Ordinal) ? name + "_physics" : name).LongestRun()
            .Select(f => f.Models[place].Bones[index]).ToArray();
        var (way, turn) = (new List<(float Speed, float Off)>(), new List<(float Speed, float Off)>());
        physics.Jump(0);
        for (var frame = 1; frame < recorded.Length; frame++)
        {
            physics.Play(frame);
            var world = ours.Model.Worlds[index];
            way.Add((Vector3.Distance(recorded[frame].Translation, recorded[frame - 1].Translation), Vector3.Distance(recorded[frame].Translation, world.Translation)));
            turn.Add((Turn(recorded[frame], recorded[frame - 1]), Turn(recorded[frame], world)));
        }

        var (off, turned) = (Fastest(way), Fastest(turn));
        TestContext.Current.TestOutputHelper!.WriteLine($"{off} away, {turned} degrees");
        Assert.InRange(off, 0, 0.05f);    // 0.006 to 0.037
        Assert.True(bone != "左リボン" || turned < 2, $"{turned}");    // 1.05, and 7 without; the others are turned mostly by their own swinging

        static float Fastest(List<(float Speed, float Off)> frames) => frames.OrderByDescending(f => f.Speed).Take(frames.Count / 10).Average(f => f.Off);
        static float Turn(in Matrix4x4 a, in Matrix4x4 b)
        {
            var between = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(a * Inverse(b)));
            return float.RadiansToDegrees(2 * MathF.Acos(MathF.Min(MathF.Abs(between.W), 1)));
        }
    }

    /// <summary>Broken numbers put one model back to its pose and are told once; no bone gets them, and the other models go on.</summary>
    [Fact]
    public void NaN_ResetsOneModel()
    {
        var project = ProjectFiles.Load("sample2");
        var (quiet, broken) = (new ProjectPhysics(ProjectFiles.Load("sample2")), new ProjectPhysics(project));
        var miku = broken.Models.Index().First(m => project.Models[m.Index].Source.Name.Text.Contains("初音ミク", StringComparison.Ordinal)).Index;
        quiet.Jump(100);
        broken.Jump(100);
        for (var frame = 101; frame <= 110; frame++)
        {
            if (frame is 105 or 107)
            {
                // The first is no number, the second only far away.
                var body = broken.Models[miku]!.World.Bodies.First(b => b.Name == "左髪6" && !b.IsStaticOrKinematic);
                body.LinearVelocity = new BulletPhysics.Vec3(frame == 105 ? float.NaN : 1e12f, 0, 0);
            }

            quiet.Play(frame);
            broken.Play(frame);
            for (var i = 0; i < project.Models.Length; i++)
            {
                var worlds = project.Models[i].Model.Worlds.ToArray();
                var usual = quiet.Project.Models[i].Model.Worlds.ToArray();
                var farthest = worlds.Zip(usual).Max(w => Vector3.Distance(w.First.Translation, w.Second.Translation));
                Assert.True(farthest <= (frame < 105 ? 0 : i == miku ? 15 : 0.5f), $"{frame}, {project.Models[i].Source.Name}: {farthest}");    // no hair is longer than 15
            }
        }

        Assert.Equal(broken.Models.Select((_, i) => i == miku ? 2 : 0), broken.Models.Select(m => m!.Restarts));
        Assert.Contains("初音ミク", Assert.Single(broken.Warnings));
        Assert.Empty(quiet.Warnings);
    }

    /// <summary>
    /// The same for a body that lies on one of another model just then. The engine calculates both together, so what is no number goes over to that one,
    /// and it is put back too; a third one that touches neither goes on. After every frame all are where they belong.
    /// </summary>
    [Theory]
    [InlineData(float.NaN, 1)]
    [InlineData(1e12f, 0)]
    public void NaN_WhileTouching_ResetsNoMoreThanThoseTwo(float speed, int restartsOfTheOther)
    {
        var space = new PhysicsSpace();
        ModelData[] data = [Ball(new Vector3(0, 5, 0)), Ball(new Vector3(0, 5.9f, 0)), Ball(new Vector3(5, 5, 0))];
        ModelPhysics[] physics = [.. data.Select(d => new ModelPhysics(d, space))];
        SceneModel[] models = [.. data.Select(d => new SceneModel(d))];
        space.World.DebugContacts = [];
        for (var i = 0; i < 20; i++)
        {
            for (var m = 0; m < 3; m++)
            {
                models[m].Reset();
                models[m].SolveBeforePhysics();
                if (i == 0)
                {
                    physics[m].Reset(models[m]);
                }

                physics[m].BeforeStep(models[m]);
            }

            if (i == 10)
            {
                Assert.NotEmpty(space.World.DebugContacts);
                physics[1].World.Bodies[2].LinearVelocity = new BulletPhysics.Vec3(speed, 0, 0);
            }

            space.Step(Frame, Down);
            for (var m = 0; m < 3; m++)
            {
                physics[m].AfterStep(models[m]);
                Assert.True(Vector3.Distance(Place(space.World.Bodies[2 * m]), data[m].Bones[0].Position) < 1);
            }
        }

        Assert.Equal([restartsOfTheOther, 1, 0], physics.Select(p => p.Restarts));

        static Vector3 Place(BulletPhysics.RigidBody body) => new(body.WorldTransform.Origin.x, body.WorldTransform.Origin.y, body.WorldTransform.Origin.z);
        static ModelData Ball(Vector3 place) => Data([Bone("球", place)], [Body("球", 0, place), Body("元", 0, place, mode: 0, mask: 0)], Hinge(0, 1, place));
    }

    /// <summary>Far away is only what is far from its bone: a file may place a model anywhere.</summary>
    [Fact]
    public void FarModel_IsNotBroken()
    {
        var data = Chain(3);
        var far = new Vector3(50_000, 0, 0);
        data.Bones = [.. data.Bones.Select(b => Bone(b.Name, b.Position + far, b.Parent))];
        data.RigidBodies = [.. data.RigidBodies.Select(b => b with { Position = b.Position + far })];
        data.Joints = [.. data.Joints.Select(j => j with { Position = j.Position + far })];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Play(physics, model, 30, i => model.Moves[0] = new Vector3(0, 0, 0.01f * i * i));
        Assert.Equal(0, physics.Restarts);
        Assert.Empty(physics.Warnings);
        Assert.True(model.Place("0").Z - model.Place("3").Z > 0.1f, "It does not swing, so this shows nothing.");
    }

    /// <summary>But a body at the end of the hair is held too, in whatever order the joints stand in the file.</summary>
    [Fact]
    public void FarEndOfHair_IsBroken()
    {
        var data = Chain(4);
        data.Joints = [.. data.Joints.Reverse()];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Play(physics, model, 5);
        var body = physics.World.Bodies[4];
        body.WorldTransform = new BulletPhysics.RigidTransform(BulletPhysics.Quat.Identity, new BulletPhysics.Vec3(20_000, 0, 0));    // alone, as a push would take the others along
        physics.AfterStep(model);
        Assert.Equal(1, physics.Restarts);
        Assert.Single(physics.Warnings);
        Assert.InRange(body.WorldTransform.Origin.y, 10, 12);
    }

    /// <summary>What nothing holds falls for ever without a floor. That is as it should be and does not disturb the hair of the model.</summary>
    [Fact]
    public void FallingBodies_DoNotResetTheirModel()
    {
        var data = Chain(2);
        data.Bones = [.. data.Bones, Bone("石", default)];
        data.RigidBodies = [.. data.RigidBodies, Body("骨なし", -1, default), Body("石", 3, default), Body("石２", -1, new Vector3(0, -2, 0))];
        data.Joints = [.. data.Joints, Hinge(4, 5, new Vector3(0, -1, 0))];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Play(physics, model, 1500);
        Assert.True(physics.World.Bodies[3].WorldTransform.Origin.y < -11_000);
        Assert.Equal(0, physics.Restarts);
        Assert.Empty(physics.Warnings);
        Assert.InRange(Vector3.Distance(model.Place("2"), new Vector3(0, 16, 0)), 0, 0.5f);
    }

    /// <summary>But at some time it is further away than a bone can be shown. Then it begins anew, with what hangs on it, and nothing else does.</summary>
    [Theory]
    [InlineData(0, 1e9f)]             // thrown
    [InlineData(-999_990, -1_000)]    // after a long fall
    public void LooseBody_TooFarAway_IsPutBackAlone(float height, float speed)
    {
        var data = Chain(2);
        data.Bones = [.. data.Bones, Bone("石", default)];
        data.RigidBodies = [.. data.RigidBodies, Body("石", 3, default), Body("石２", -1, new Vector3(0, -2, 0))];
        data.Joints = [.. data.Joints, Hinge(3, 4, new Vector3(0, -1, 0))];
        var (model, quiet) = (new SceneModel(data), new SceneModel(data));
        var (physics, usual) = (new ModelPhysics(data), new ModelPhysics(data));
        Play(usual, quiet, 40, i => Swing(i));
        Play(physics, model, 40, i =>
        {
            Swing(i, model);
            if (i is 10 or 30)
            {
                foreach (var body in physics.World.Bodies.Skip(3))
                {
                    body.WorldTransform.Origin.y += height;
                    body.LinearVelocity = new BulletPhysics.Vec3(0, speed, 0);
                }
            }

            if (i > 10)
            {
                Assert.InRange(model.Place("石").Length(), 0, 1000);
                var (one, other) = (physics.World.Bodies[3].WorldTransform.Origin, physics.World.Bodies[4].WorldTransform.Origin);
                Assert.InRange((one - other).Length, 0, 5);
            }
        });

        Assert.Equal(0, physics.Restarts);
        Assert.Contains("石", Assert.Single(physics.Warnings));
        Assert.Equal(quiet.Worlds[..3].ToArray(), model.Worlds[..3].ToArray());

        void Swing(int i, SceneModel? of = null) => (of ?? quiet).Moves[0] = new Vector3(MathF.Sin(i), 0, 0);
    }

    /// <summary>
    /// The engine has the limit to the speed at which joints pull together, and the switch that drops deep contacts, in static fields. Our worlds have
    /// neither, and leave to all others, on whatever thread and in whatever order, what was there.
    /// </summary>
    [Fact]
    public void StaticFieldsOfTheEngine_AreOursOnlyWhileWeStep()
    {
        lock (PhysicsSpace.Engine)
        {
            var before = (BulletPhysics.Joint.MaxCorrectionVel, BulletPhysics.PersistentManifold.SymmetricBreakingDistance);
            try
            {
                (BulletPhysics.Joint.MaxCorrectionVel, BulletPhysics.PersistentManifold.SymmetricBreakingDistance) = (7, true);
                var data = Chain(1);
                var (model, physics) = (new SceneModel(data), new ModelPhysics(data));
                Play(physics, model, 1);
                physics.World.Bodies[1].WorldTransform.Origin.y -= 10;    // the joint takes back half of it in the first of two steps, a quarter in the second
                Play(physics, model, 1, start: 1);

                Assert.Equal(-2.5f, model.Worlds[1].Translation.Y - 18, 0.2f);
                Assert.Equal((7, true), (BulletPhysics.Joint.MaxCorrectionVel, BulletPhysics.PersistentManifold.SymmetricBreakingDistance));
            }
            finally
            {
                (BulletPhysics.Joint.MaxCorrectionVel, BulletPhysics.PersistentManifold.SymmetricBreakingDistance) = before;
            }
        }
    }

    /// <summary>
    /// What hangs on a moving bone is ahead of it by the way of 1/60 second, straight on and turning, as in MMD; and it is not when the bone stands.
    /// Without gravity: a joint that is exactly where it belongs holds nothing for one step, and the body falls a little.
    /// </summary>
    [Fact]
    public void HeldBodies_AreAStepAheadOfAMovingBone()
    {
        var data = Chain(1);
        data.Joints = [data.Joints[0] with { RotationMin = default, RotationMax = default }];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        var (way, turn) = (new Vector3(0.3f, 0.1f, 0), 0.04f);
        Play(physics, model, 80, i =>
        {
            i = Math.Min(i, 40);
            model.Moves[0] = way * i;
            model.Rotations[0] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * i);
            if (i is > 20 and < 40)
            {
                // From the last frame.
                Assert.InRange(Vector3.Distance(Ahead().Translation, way / 2), 0, 0.01f);
                Assert.Equal(turn / 2, Quaternion.CreateFromRotationMatrix(Ahead()).Y * 2, 0.001f);
            }
        }, gravity: Vector3.Zero);
        Assert.InRange(Ahead().Translation.Length(), 0, 0.01f);
        Assert.Equal(0, Quaternion.CreateFromRotationMatrix(Ahead()).Y * 2, 0.001f);

        // Where the second bone is, against the place at which the first one holds it.
        Matrix4x4 Ahead()
        {
            var held = Matrix4x4.CreateTranslation(0, -2, 0) * model.Worlds[0];
            var turned = model.Worlds[1] * Inverse(held);
            return turned with { Translation = model.Worlds[1].Translation - held.Translation };
        }
    }

    /// <summary>Whatever stands in the file, playing goes on and all bones have places.</summary>
    [Fact]
    public void DamagedBodies_DoNoHarm()
    {
        var data = Chain(4);
        var bad = new Vector3(float.NaN);
        data.RigidBodies =
        [
            data.RigidBodies[0], data.RigidBodies[1],
            data.RigidBodies[2] with { Position = bad }, data.RigidBodies[3] with { Size = bad }, data.RigidBodies[4] with { Mass = float.NaN },
            Body("負", 1, default, mass: -3), Body("無い骨", 77, default), Body("骨なし", -1, new Vector3(0, 3, 0)), Body("種類", 2, default, mode: 9, shape: 9),
            Body("大きい", 2, default, size: new Vector3(1e30f), mass: float.PositiveInfinity), Body("回転", 3, default) with { Rotation = bad },
            Body("減衰", 3, default) with { LinearDamping = float.NaN, AngularDamping = -5, Friction = float.NaN, Restitution = float.PositiveInfinity },
        ];
        data.Joints = [.. data.Joints, Hinge(0, 99, default), Hinge(-1, 1, default), Hinge(1, 1, default), Hinge(1, 2, bad), Hinge(0, 1, default) with { RotationSpring = bad, RotationMax = bad }];
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data) { HasFloor = true };
        Assert.NotEmpty(physics.Warnings);
        Play(physics, model, 60, i =>
        {
            model.Moves[0] = i % 7 == 3 ? new Vector3(float.MaxValue, 0, 0) : default;
        });
        Assert.All(model.Worlds.ToArray(), w => Assert.True(float.IsFinite(w.Translation.Length())));
        Assert.InRange(Vector3.Distance(model.Place("1"), new Vector3(0, 18, 0)), 0, 3);    // what is sound goes on
    }

    [Fact]
    public void TooManyBodies_AreLeftOut()
    {
        var data = Data([Bone("0", default)], [.. Enumerable.Repeat(Body("", 0, default), 70_000)]);
        var model = new SceneModel(data);
        var physics = new ModelPhysics(data);
        Assert.Contains("70000", Assert.Single(physics.Warnings));
        Play(physics, model, 3);
        Assert.Equal(Matrix4x4.Identity, model.Worlds[0]);
    }

    /// <summary>An impulse morph pushes its body while it is on; what a group morph passes on counts.</summary>
    [Fact]
    public void ImpulseMorph_PushesItsBody()
    {
        Vector3 End(float weight, bool isLocal)
        {
            var data = Data([Bone("0", new Vector3(0, 10, 0))], [Body("球", 0, new Vector3(0, 10, 0)) with { Rotation = new Vector3(0, 0, MathF.PI / 2) }]);
            data.Morphs =
            [
                new Morph { Type = MorphType.Impulse, Impulses = [new ImpulseOffset(0, isLocal, new Vector3(6, 0, 0), default), new ImpulseOffset(7, false, default, default)] },
                new Morph { Type = MorphType.Group, Groups = [new GroupOffset(0, 0.5f)] },
            ];
            var model = new SceneModel(data);
            Play(new ModelPhysics(data), model, 10, i => model.Morphs[1] = i < 5 ? weight : 0);
            return model.Place("0");
        }

        Assert.Equal(0, End(0, false).X);
        Assert.True(End(1, false).X > 1);
        Assert.Equal(2 * End(1, false).X, End(2, false).X, 0.01f);
        var (still, local) = (End(0, true), End(1, true));
        Assert.Equal(0, local.X, 0.001f);
        Assert.True(local.Y > still.Y + 1);    // the body lies on its side
    }

    private static Matrix4x4[] Worlds(Project project) => [.. project.Models.SelectMany(m => m.Model.Worlds.ToArray())];

    /// <summary>
    /// Several runs at the same time are the same to the last bit; also after another part was played before. Without the lock of
    /// <see cref="PhysicsSpace"/> they are not: the engine has a static field.
    /// </summary>
    [Theory]
    [InlineData("sample2", 0, 120)]
    [InlineData("sample3", 300, 50)]
    [InlineData("physics_2", 410, 60)]
    public async Task SameInput_SameResult(string name, int start, int frames)
    {
        var runs = await Task.WhenAll(Enumerable.Range(0, 3).Select(run => Task.Run(() => Run(run), TestContext.Current.CancellationToken)));
        Assert.All(runs, Assert.NotEmpty);
        for (var i = 0; i <= frames; i++)
        {
            Assert.True(runs[0][i].SequenceEqual(runs[1][i]) && runs[0][i].SequenceEqual(runs[2][i]), $"{start + i}");
        }

        Assert.NotEqual(runs[0][0], runs[0][^1]);

        List<Matrix4x4[]> Run(int run)
        {
            var physics = new ProjectPhysics(ProjectFiles.Load(name));
            if (run == 1)
            {
                physics.Jump(60);
                physics.Play(70);
            }

            physics.Jump(start);
            return [.. Enumerable.Range(start, frames + 1).Select(frame =>
            {
                physics.Play(frame);
                return Worlds(physics.Project);
            })];
        }
    }

    /// <summary>
    /// Pictures that are left out, or shown between two frames, change nothing in those that are shown later. The keys of physics_2 switch physics of
    /// some bones off at 420 and on again at 460.
    /// </summary>
    [Theory]
    [InlineData("physics_2", 400)]
    [InlineData("sample2", 0)]
    public void SlowDrawing_SameResult(string name, int start)
    {
        var (all, few) = (new ProjectPhysics(ProjectFiles.Load(name)), new ProjectPhysics(ProjectFiles.Load(name)));
        var expected = new Dictionary<float, Matrix4x4[]>();
        for (var half = 0; half <= 140; half++)
        {
            all.Play(start + (half / 2f));
            expected.Add(start + (half / 2f), Worlds(all.Project));
        }

        foreach (var after in new[] { 0, 0.5f, 7, 12.5f, 13, 19, 20, 20.5f, 26, 45, 61.5f, 62, 70 })
        {
            few.Play(start + after);
            Assert.True(Worlds(few.Project).SequenceEqual(expected[start + after]), $"{start + after}");
        }
    }

    /// <summary>A picture between two frames stands between them.</summary>
    [Fact]
    public void BetweenFrames_IsBetween()
    {
        var physics = new ProjectPhysics(ProjectFiles.Load("physics_1"));
        var model = physics.Project.Models[0].Model;
        var bone = model.IndexOf("肩髪５");
        physics.Jump(35);
        physics.Play(40);
        var from = model.Worlds[bone].Translation;
        physics.Play(40.25f);
        var between = model.Worlds[bone].Translation;
        physics.Play(41);
        var to = model.Worlds[bone].Translation;
        Assert.True(Vector3.Distance(from, to) > 0.1f);
        Assert.InRange(Vector3.Distance(Vector3.Lerp(from, to, 0.25f), between), 0, 0.02f * Vector3.Distance(from, to));
    }

    /// <summary>Asking for the picture that is shown again changes nothing.</summary>
    [Fact]
    public void SameFrame_StaysAsItIs()
    {
        var physics = new ProjectPhysics(ProjectFiles.Load("physics_1"));
        physics.Jump(30);
        physics.Play(45);
        var worlds = Worlds(physics.Project);
        physics.Play(45);
        Assert.Equal(worlds, Worlds(physics.Project));
    }

    /// <summary>For each bone of physics how far it goes from its middle place, as the first bone above without physics sees it.</summary>
    private static float[] Extents(ProjectPhysics physics, int from, int to)
    {
        var model = physics.Project.Models[^1].Model;
        var bones = model.Data.RigidBodies.Where(b => b.Mode != 0 && b.Bone >= 0).Select(b => b.Bone).ToHashSet();
        var places = bones.Select(_ => new List<Vector3>()).ToArray();
        for (var frame = from; frame <= to; frame++)
        {
            physics.Play(frame);
            foreach (var (i, bone) in bones.Index())
            {
                var parent = model.Data.Bones[bone].Parent;
                while (bones.Contains(parent))
                {
                    parent = model.Data.Bones[parent].Parent;
                }

                places[i].Add(Vector3.Transform(model.Worlds[bone].Translation, Inverse(model.Worlds[parent])));
            }
        }

        return [.. places.Select(p => p.Max(x => Vector3.Distance(x, p.Aggregate((a, b) => a + b) / p.Count)))];
    }

    /// <summary>After jumps hair and skirt swing as if all had been played from the beginning, not further.</summary>
    [Fact]
    public void Seek_DoesNotExplode()
    {
        var whole = new ProjectPhysics(ProjectFiles.Load("sample1"));
        var usual = Extents(whole, 0, 450);
        var physics = new ProjectPhysics(ProjectFiles.Load("sample1"));
        physics.Jump(700);
        physics.Jump(0);
        physics.Jump(350);
        var after = Extents(physics, 350, 450);
        Assert.True(usual.Max() > 0.5f);
        foreach (var (a, b) in usual.Zip(after))
        {
            Assert.True(b <= (1.5f * a) + 0.02f, $"{b} instead of {a}");
        }
    }

    /// <summary>Playing again from the beginning, or from any earlier frame, starts anew and gives the same pictures.</summary>
    [Fact]
    public void Loop_Resets()
    {
        var physics = new ProjectPhysics(ProjectFiles.Load("sample1"));
        var first = Enumerable.Range(0, 40).Select(f => Shown(f)).ToList();
        physics.Play(120);
        Assert.Equal(first, Enumerable.Range(0, 40).Select(f => Shown(f)));
        physics.Play(10);
        Assert.NotEqual(first[10], Worlds(physics.Project));    // starts at 10, so nothing of what is before
        var jumped = new ProjectPhysics(ProjectFiles.Load("sample1"));
        jumped.Jump(10);
        Assert.Equal(Worlds(jumped.Project), Worlds(physics.Project));

        Matrix4x4[] Shown(int frame)
        {
            physics.Play(frame);
            return Worlds(physics.Project);
        }
    }

    /// <summary>A model that comes back starts from its pose, and not from where its hair was when it went: 210 to 230 of move_basic.</summary>
    [Fact]
    public void ShownAgain_Resets()
    {
        var physics = new ProjectPhysics(ProjectFiles.Load("move_basic"), PhysicsMode.Always);
        physics.Jump(200);
        physics.Play(240);
        var after = Worlds(physics.Project);
        var other = new ProjectPhysics(ProjectFiles.Load("move_basic"), PhysicsMode.Always);
        other.Jump(150);
        other.Play(209);
        var before = Worlds(other.Project);
        other.Play(240);
        Assert.Equal(after, Worlds(other.Project));

        // Without that it would have been another motion.
        physics.Jump(200);
        physics.Play(209);
        Assert.NotEqual(before, Worlds(physics.Project));
    }

    /// <summary>
    /// The four modes against their recordings, for the bone 肩髪１ with the keys 420 (on), 430 and 450 (off), 460 (on). In 0 all bones follow
    /// their keys; in 1 it never does; in 2 and 3 from 430 to 459, and before that from where physics left it. 460 has it swinging again.
    /// </summary>
    [Theory]
    [InlineData("physics_0", PhysicsMode.Off)]
    [InlineData("physics_1", PhysicsMode.Always)]
    [InlineData("physics_2", PhysicsMode.PlayingOnly)]
    [InlineData("physics_3", PhysicsMode.Trace)]
    public void Modes_AreThoseOfThePmm(string name, PhysicsMode mode)
    {
        var physics = new ProjectPhysics(ProjectFiles.Load(name));
        Assert.Equal(mode, physics.Mode);
        var keys = ProjectFiles.Load(name);
        var recorded = SwayTests.Recording(name).LongestRun();
        var model = physics.Project.Models[0].Model;
        var (bone, parent) = (model.IndexOf("肩髪１"), model.Data.Bones[model.IndexOf("肩髪１")].Parent);
        physics.Jump(400);
        var last = Matrix4x4.Identity;
        for (var frame = 400; frame <= 480; frame++)
        {
            physics.Play(frame);
            keys.Solve(frame);
            var local = Local(model.Worlds);
            var (byKeys, inMmd) = (Local(keys.Models[0].Model.Worlds), Local(recorded[frame].Models[0].Bones));
            bool Follows(Matrix4x4 m) => Distance(m, byKeys) < 0.001f;
            Assert.True(Follows(local) == Follows(inMmd), $"{frame}: {Distance(local, byKeys)}, in MMD {Distance(inMmd, byKeys)}");
            if (mode is PhysicsMode.PlayingOnly or PhysicsMode.Trace)
            {
                if (frame == 420)
                {
                    Assert.True(Distance(local, last) < 0.00001f, $"{Distance(local, last)}");
                }
                else if (frame is > 420 and < 430)
                {
                    // MMD had it somewhere else at 420, so only the way from there is the same.
                    var turn = Interpolation.Turn(Quaternion.CreateFromRotationMatrix(last), Quaternion.CreateFromRotationMatrix(KeyAt430()), (frame - 420) / 10f);
                    Assert.True(Distance(local with { Translation = default }, Matrix4x4.CreateFromQuaternion(turn)) < 0.001f, $"{frame}");
                }
            }

            if (frame <= 420)
            {
                last = local;
            }
        }

        Matrix4x4 Local(ReadOnlySpan<Matrix4x4> worlds) => worlds[bone] * Inverse(worlds[parent]);

        Matrix4x4 KeyAt430()
        {
            keys.Solve(430);
            return Local(keys.Models[0].Model.Worlds);
        }
    }

    /// <summary>After a jump into the time without physics nobody knows where physics had the bone, so it starts from its key.</summary>
    [Fact]
    public void JumpToWithoutPhysics_FollowsTheKeys()
    {
        var (physics, keys) = (new ProjectPhysics(ProjectFiles.Load("physics_2")), ProjectFiles.Load("physics_2"));
        physics.Jump(400);
        physics.Play(424);
        var bone = physics.Project.Models[0].Model.IndexOf("肩髪１");
        keys.Solve(425);
        physics.Play(425);
        Assert.True(Distance(physics.Project.Models[0].Model.Worlds[bone], keys.Models[0].Model.Worlds[bone]) > 0.01f);
        physics.Jump(425);
        Assert.Equal(keys.Models[0].Model.Worlds[bone], physics.Project.Models[0].Model.Worlds[bone]);
    }

    private static readonly string[] Hair = ["肩髪１", "肩髪２", "肩髪３", "肩髪４", "肩髪５"];

    /// <summary>
    /// The project physics_2 with other keys for some bones of the hair, and if asked hidden for a time. Between the keys the turn goes evenly.
    /// </summary>
    private static Project WithKeys(string[] bones, (int Frame, float Degrees, bool IsOff)[] keys, (int From, int To)? hidden = null)
    {
        var project = ProjectFiles.Load("physics_2");
        var played = project.Models[0];
        var source = played.Source;
        var first = source.Bones[0][0];
        var track = keys.Select(k => first with
        {
            Frame = k.Frame, Move = default, Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, k.Degrees * MathF.PI / 180), IsPhysicsOff = k.IsOff,
        }).ToImmutableArray();
        source = source with { Bones = [.. source.Bones.Select((b, i) => bones.Contains(source.BoneNames[i]) ? track : b)] };
        if (hidden is { } h)
        {
            var display = source.Display[0];
            source = source with { Display = [display with { Frame = 0, IsVisible = true }, display with { Frame = h.From, IsVisible = false }, display with { Frame = h.To, IsVisible = true }] };
        }

        return new Project
        {
            File = project.File, Document = project.Document, Width = 1, Height = 1, Accessories = [], Camera = project.Camera, Light = project.Light,
            Gravity = project.Gravity, SelfShadow = project.SelfShadow, LastFrame = project.LastFrame, Warnings = [], EffectFiles = project.EffectFiles,
            EffectObjects = project.EffectObjects,
            Models = [played with { Source = source, Motion = new ModelMotion(source, played.Model.Data, _ => OutsideParent.None, []) }],
        };
    }

    /// <summary>
    /// Pictures between two frames stand between them also where keys take bones out of physics and give them back: with keys on neighbouring frames and
    /// with some apart, for hair that leaves as a whole and for one bone in hair that swings. That one hangs on how the bones above it swung one frame before.
    /// </summary>
    [Theory]
    [InlineData(false, 225, 226)]
    [InlineData(true, 225, 226)]
    [InlineData(false, 220, 230)]
    [InlineData(true, 220, 230)]
    public void AroundKeysWithoutPhysics_IsBetween(bool isOneBone, int on, int off)
    {
        var project = WithKeys(isOneBone ? [Hair[2]] : Hair, [(0, 0, false), (on, 0, false), (off, 0, true), (off + 2, 10, true), (off + 3, 10, false)]);
        var model = project.Models[0].Model;
        var physics = new ProjectPhysics(project);
        var bones = Hair.Select(model.IndexOf).ToArray();
        physics.Jump(200);
        physics.Play(on - 4);
        var swungBefore = Swung();
        physics.Play(on - 3);
        var from = model.Worlds.ToArray();
        var swung = Swung();
        var (farthest, widest) = (0f, 0f);
        for (var frame = on - 2; frame <= off + 6; frame++)
        {
            Matrix4x4[][] between = [.. new[] { 0.75f, 0.5f, 0.25f }.Select(before =>
            {
                physics.Play(frame - before);
                return model.Worlds.ToArray();
            })];
            physics.Play(frame);
            var to = model.Worlds.ToArray();
            var lateFrom = Carriers(swungBefore, swungBefore, 1, from);
            var lateTo = Carriers(swung, swung, 1, to);
            var late = between.Select((worlds, i) => Carriers(swungBefore, swung, (i + 1) / 4f, worlds)).ToArray();
            foreach (var (place, bone) in bones.Index())
            {
                var way = Vector3.Distance(from[bone].Translation, to[bone].Translation);
                var turn = Angle(from[bone], to[bone]);
                var parent = model.Data.Bones[bone].Parent;
                (farthest, widest) = (MathF.Max(farthest, way), MathF.Max(widest, turn));
                for (var i = 0; i < 3; i++)
                {
                    var rate = (i + 1) / 4f;
                    // Physics goes straight on; between keys the bones turn on their parents, so the end of the hair goes in an arc.
                    var straight = Between(from[bone], to[bone], rate);
                    var onParent = Between(from[bone] * Inverse(from[parent]), to[bone] * Inverse(to[parent]), rate) * between[i][parent];
                    var onLate = Between(from[bone] * Inverse(lateFrom[place]), to[bone] * Inverse(lateTo[place]), rate) * late[i][place];
                    var expected = new[] { straight, onParent, onLate }.MinBy(e => Distance(e, between[i][bone]));
                    var gap = Vector3.Distance(expected.Translation, between[i][bone].Translation);
                    var angle = Angle(expected, between[i][bone]);
                    Assert.True(gap <= 0.02f + (0.1f * way), $"{frame - 1 + rate}, {model.Data.Bones[bone].Name}: {gap} beside a way of {way}");
                    Assert.True(angle <= 0.5f + (0.1f * turn), $"{frame - 1 + rate}, {model.Data.Bones[bone].Name}: {angle} degrees beside a turn of {turn}");
                }
            }

            from = to;
            (swungBefore, swung) = (swung, Swung());
        }

        // How the bones of the hair stand to their parents, and on what each hangs when those above it stand so.
        Matrix4x4[] Swung() => [.. bones.Select(b => model.Worlds[b] * Inverse(model.Worlds[model.Data.Bones[b].Parent]))];
        Matrix4x4[] Carriers(Matrix4x4[] first, Matrix4x4[] second, float rate, Matrix4x4[] worlds)
        {
            var carriers = new Matrix4x4[bones.Length];
            carriers[0] = worlds[model.Data.Bones[bones[0]].Parent];
            for (var i = 1; i < bones.Length; i++)
            {
                carriers[i] = Between(first[i - 1], second[i - 1], rate) * carriers[i - 1];
            }

            return carriers;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{farthest}, {widest} degrees");
        Assert.True(farthest > 0.3f && widest > 3, $"Nothing moved, so this shows nothing: {farthest}, {widest}");

        static Quaternion Turn(Matrix4x4 m) => Quaternion.CreateFromRotationMatrix(m);
        static float Angle(Matrix4x4 a, Matrix4x4 b) => 2 * MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(Turn(a), Turn(b))), 1)) * 180 / MathF.PI;
        static Matrix4x4 Between(Matrix4x4 a, Matrix4x4 b, float rate) =>
            Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(Turn(a), Turn(b), rate)) with { Translation = Vector3.Lerp(a.Translation, b.Translation, rate) };
    }

    /// <summary>What physics left is for physics only: the same project without it is as if it had never been played.</summary>
    [Fact]
    public void AfterPhysics_NothingRemains()
    {
        var (project, fresh) = (ProjectFiles.Load("physics_2"), ProjectFiles.Load("physics_2"));
        var physics = new ProjectPhysics(project);
        physics.Jump(400);
        physics.Play(424.5f);
        fresh.Solve(425);
        project.Solve(425);
        Assert.Equal(Worlds(fresh), Worlds(project));
        physics.Play(424.75f);
        var off = new ProjectPhysics(project, PhysicsMode.Off);
        off.Jump(425);
        Assert.Equal(Worlds(fresh), Worlds(project));
        off.Play(425.5f);
        fresh.Solve(425.5f);
        Assert.Equal(Worlds(fresh), Worlds(project));

        // Nor does it disturb what goes on.
        var other = new ProjectPhysics(ProjectFiles.Load("physics_2"));
        other.Jump(400);
        other.Play(426);
        physics.Play(426);
        Assert.Equal(Worlds(other.Project), Worlds(project));
    }

    /// <summary>A model that comes back while its keys take a bone out of physics starts from the key, not from where the bone was when the model went.</summary>
    [Fact]
    public void ShownAgainWithoutPhysics_FollowsTheKeys()
    {
        (int, float, bool)[] keys = [(0, 0, false), (220, 0, false), (230, 20, true), (240, 20, true)];
        var (project, onlyKeys) = (WithKeys([Hair[0]], keys, (222, 225)), WithKeys([Hair[0]], keys, (222, 225)));
        var physics = new ProjectPhysics(project);
        var bone = project.Models[0].Model.IndexOf(Hair[0]);
        physics.Jump(200);
        physics.Play(221);
        onlyKeys.Solve(221);
        Assert.True(Gap() > 0.01f, "Physics left nothing, so this shows nothing.");
        foreach (var frame in new[] { 225, 225.5f, 226, 229 })
        {
            physics.Play(frame);
            onlyKeys.Solve(frame);
            Assert.True(Gap() < 0.0001f, $"{frame}: {Gap()}");
        }

        // The bodies too start from there.
        var fresh = new ProjectPhysics(WithKeys([Hair[0]], keys, (222, 225)));
        fresh.Jump(223);
        fresh.Play(229);
        Assert.Equal(Worlds(fresh.Project), Worlds(project));

        float Gap() => Distance(project.Models[0].Model.Worlds[bone], onlyKeys.Models[0].Model.Worlds[bone]);
    }

    /// <summary>When keys give a bone back and take it away again at once, there is nothing that physics left: what it left the time before is over.</summary>
    [Fact]
    public void WithoutPhysicsAgain_StartsFromTheKey()
    {
        (int, float, bool)[] keys = [(0, 0, false), (220, 0, false), (222, 20, true), (226, 40, false), (236, 50, true)];
        var (project, onlyKeys) = (WithKeys([Hair[0]], keys), WithKeys([Hair[0]], keys));
        var physics = new ProjectPhysics(project);
        var bone = project.Models[0].Model.IndexOf(Hair[0]);
        physics.Jump(200);
        foreach (var frame in new[] { 222, 224.5f, 226, 226.5f, 230 })
        {
            physics.Play(frame);
            onlyKeys.Solve(frame);
            Assert.True(Distance(project.Models[0].Model.Worlds[bone], onlyKeys.Models[0].Model.Worlds[bone]) < 0.0001f, $"{frame}");
        }
    }
}

/// <summary>How much memory playing takes. Not at the same time as other tests, which load whole projects.</summary>
[Collection(MemoryCollection.Name)]
public sealed class PhysicsMemoryTests
{
    /// <summary>What a frame with physics leaves behind does not grow, and warnings are not repeated for ever.</summary>
    [Fact]
    public void Playing_DoesNotGrow()
    {
        var physics = new ProjectPhysics(ProjectFiles.Load("sample1"));
        physics.Play(100);
        var (first, second) = (Bytes(100, 200), Bytes(200, 300));
        var (third, held) = (Bytes(600, 700), GC.GetTotalMemory(true));
        physics.Jump(0);
        physics.Play(300);
        TestContext.Current.TestOutputHelper!.WriteLine($"{first} {second} {third} bytes per frame");
        Assert.True(third < 1.5 * Math.Max(first, second) + 1024, $"{first} {second} {third}");
        Assert.InRange(GC.GetTotalMemory(true) - held, long.MinValue, 20_000_000);

        long Bytes(int from, int to)
        {
            physics.Play(from);
            var before = GC.GetAllocatedBytesForCurrentThread();
            physics.Play(to);
            return (GC.GetAllocatedBytesForCurrentThread() - before) / (to - from);
        }
    }
}
