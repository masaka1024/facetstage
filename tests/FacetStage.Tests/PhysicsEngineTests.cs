using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BulletPhysics;
using BulletPhysics.Pmx;
using FacetStage.Physics;
using PhysicsMode = BulletPhysics.PhysicsMode;

namespace FacetStage.Tests;

/// <summary>
/// The engine itself: that it is the one of its own repository, and its own tests (tools/compilecheck, tools/diagnostics/signtest and glbrobust there) with
/// the setting that we use. Its other tools measure without judging, or need recordings of PmxEditor that are not at hand; see Engine/SOURCE.md.
/// </summary>
public sealed class PhysicsEngineTests
{
    private const float Step = 1 / 30f;

    private static string EngineFolder => Path.GetFullPath(Path.Combine(TestPaths.Scenes, "..", "src", "FacetStage.Physics", "Engine"));

    /// <summary>
    /// The names that git gives the contents. They are the same in the engine's repository at the commit that SOURCE.md names, but for the one file that the
    /// user let us change in this copy, which has the name written down beside that of the original.
    /// </summary>
    [Fact]
    public void Engine_IsUnchanged()
    {
        var source = File.ReadAllText(Path.Combine(EngineFolder, "SOURCE.md"));
        var expected = Regex.Matches(source, @"^\| `([^`]+)` \| `([0-9a-f]{40})` \|\r?$", RegexOptions.Multiline).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var changed = Assert.Single(Regex.Matches(source, @"^\| `([^`]+)` \| `([0-9a-f]{40})` \| `([0-9a-f]{40})` \|\r?$", RegexOptions.Multiline));
        Assert.Equal(("Core/Collision.cs", expected["Core/Collision.cs"]), (changed.Groups[1].Value, changed.Groups[2].Value));
        expected["Core/Collision.cs"] = changed.Groups[3].Value;
        var found = Directory.GetFiles(EngineFolder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(EngineFolder, f).Replace('\\', '/'), GitName);
        found.Remove("SOURCE.md");

        Assert.Equal(14, expected.Count);
        Assert.Equal(expected.OrderBy(f => f.Key, StringComparer.Ordinal), found.OrderBy(f => f.Key, StringComparer.Ordinal));

        static string GitName(string file)
        {
            // Git may write the ends of the lines as Windows does; in its store they are single.
            var bytes = File.ReadAllBytes(file);
            byte[] content = [.. bytes.Where((b, i) => b != '\r' || i + 1 == bytes.Length || bytes[i + 1] != '\n')];
            return Convert.ToHexStringLower(SHA1.HashData([.. Encoding.ASCII.GetBytes($"blob {content.Length}\0"), .. content]));
        }
    }

    private static PhysicsWorld World(float gravity) => new() { Gravity = new Vec3(0, gravity, 0), FixedTimeStep = 1 / 60f, SubSteps = 1, SolverIterations = 10, SolveJointsFirst = true };

    private static RigidBody Body(CollisionShape shape, Vec3 place, float mass = 1)
    {
        var body = new RigidBody(shape) { Mode = mass > 0 ? PhysicsMode.Dynamic : PhysicsMode.BoneFollow, CollisionMask = 0xFFFF, WorldTransform = new(Quat.Identity, place) };
        body.SetMassProps(mass);
        return body;
    }

    private static void Run(PhysicsWorld world, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            lock (PhysicsSpace.Engine)
            {
                world.StepSimulation(Step);
            }
        }
    }

    /// <summary>
    /// A contact that is kept says, after the bodies have moved, how far they are apart now: a gap is a gap, and an overlap an overlap. The original takes
    /// one for the other; see SOURCE.md for this change in our copy.
    /// </summary>
    [Theory]
    [InlineData(0.004f, 0)]
    [InlineData(-0.004f, 0)]
    [InlineData(0.004f, 0.006f)]
    [InlineData(-0.004f, 0.006f)]
    [InlineData(-0.004f, -0.006f)]
    [InlineData(-0.004f, -0.1f)]
    [InlineData(0.004f, 0.1f)]
    public void KeptContact_KnowsGapFromOverlap(float distance, float move)
    {
        var (low, high) = (Body(new SphereShape(1), default, 0), Body(new SphereShape(1), new Vec3(0, 2 + distance, 0)));
        foreach (var (a, b) in new[] { (low, high), (high, low) })
        {
            high.WorldTransform.Origin.y = 2 + distance;
            var (found, manifold) = (new List<ContactPoint>(), new PersistentManifold(a, b));
            lock (PhysicsSpace.Engine)
            {
                GjkEpa.Detect(a, b, found);
            }

            manifold.AddPoint(Assert.Single(found));
            Assert.Equal(distance, manifold.Points[0].Distance, 1e-4f);

            high.WorldTransform.Origin.y += move;
            manifold.Refresh();

            if (distance + move > 0.05f)
            {
                Assert.Empty(manifold.Points);
            }
            else
            {
                Assert.Equal(distance + move, Assert.Single(manifold.Points).Distance, 1e-4f);
            }
        }
    }

    [Fact]
    public void FreeFall()
    {
        var (world, body) = (World(-9.8f), Body(new SphereShape(0.5f), new Vec3(0, 10, 0)));
        world.AddBody(body);
        Run(world, 30);
        Assert.InRange(body.WorldTransform.Origin.y, 4, 6);
    }

    [Fact]
    public void GroundRest()
    {
        var (world, body) = (World(-9.8f), Body(new SphereShape(0.5f), new Vec3(0, 3, 0)));
        body.Friction = 0.5f;
        world.AddBody(Body(new BoxShape(new Vec3(20, 1, 20)), new Vec3(0, -1, 0), 0));
        world.AddBody(body);
        Run(world, 150);
        Assert.InRange(body.WorldTransform.Origin.y, 0.49f, 0.51f);
    }

    [Fact]
    public void JointHold()
    {
        var box = new Vec3(0.3f, 0.3f, 0.3f);
        var (world, anchor, body) = (World(-9.8f), Body(new BoxShape(box), new Vec3(0, 5, 0), 0), Body(new BoxShape(box), new Vec3(0, 4, 0)));
        world.AddBody(anchor);
        world.AddBody(body);
        world.AddJoint(Joint.FromPmx(JointType.Generic6Dof, anchor, body, new(Quat.Identity, new Vec3(0, 4.5f, 0)), Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero, Vec3.Zero));
        Run(world, 150);
        Assert.InRange(body.WorldTransform.Origin.y, 3.5f, 4.5f);
    }

    [Fact]
    public void SpringPendulum()
    {
        var (world, anchor, body) = (World(-9.8f), Body(new SphereShape(0.2f), new Vec3(0, 5, 0), 0), Body(new SphereShape(0.2f), new Vec3(0, 4, 0)));
        world.AddBody(anchor);
        world.AddBody(body);
        world.AddJoint(Joint.FromPmx(
            JointType.Spring6Dof, anchor, body, new(Quat.Identity, new Vec3(0, 4.5f, 0)), new Vec3(-2, -2, -2), new Vec3(2, 2, 2), new Vec3(1), new Vec3(-1), new Vec3(50, 50, 50), Vec3.Zero));
        for (var i = 0; i < 300; i++)
        {
            Run(world, 1);
            Assert.True(i <= 100 || body.WorldTransform.Origin.y is > 0 and < 5, $"{i}: {body.WorldTransform.Origin.y}");
        }
    }

    /// <summary>The engine's "modelA". Its limit of 50 ms for a step is left out: other tests run at the same time.</summary>
    [Fact]
    public void ModelA_StaysTogether()
    {
        var world = ModelA().World;
        Configure(world, -98);
        var bodies = world.Bodies.Where(b => !b.IsStaticOrKinematic).ToList();
        var starts = bodies.Select(b => b.WorldTransform.Origin).ToList();
        for (var i = 0; i < 300; i++)
        {
            Run(world, 1);
            foreach (var (body, start) in bodies.Zip(starts))
            {
                Assert.True(body.LinearVelocity.Length <= 100, $"{i}, {body.Name}: {body.LinearVelocity.Length}");    // false also for no number
                Assert.True((body.WorldTransform.Origin - start).Length < 15, $"{i}, {body.Name}");
            }
        }
    }

    /// <summary>A contact that does not yet touch must not push.</summary>
    [Fact]
    public void ModelA_IsNotPushedByWhatDoesNotTouch()
    {
        var world = ModelA().World;
        Configure(world, 0);
        world.DebugContacts = [];
        Run(world, 1);
        Assert.NotEmpty(world.DebugContacts);
        Assert.DoesNotContain(world.DebugContacts, c => c.dist > 0 && Math.Abs(c.ni) > 1e-8f);
    }

    [Theory]
    [InlineData(1 / 30f, 1)]
    [InlineData(1 / 30f, 2)]
    [InlineData(1 / 30f, 4)]
    [InlineData(1 / 60f, 1)]
    [InlineData(1 / 60f, 2)]
    [InlineData(1 / 120f, 1)]
    public void MovedBody_GoesEvenly(float step, int parts)
    {
        var world = new PhysicsWorld { Gravity = Vec3.Zero, FixedTimeStep = step, SubSteps = parts, SolverIterations = 10 };
        var body = Body(new BoxShape(new Vec3(0.5f, 0.5f, 0.5f)), Vec3.Zero, 0);
        world.AddBody(body);
        body.KinematicTarget = new(Quat.Identity, new Vec3(1, 0, 0));
        Run(world, 1);
        Assert.Equal(30, body.LinearVelocity.x, 0.01f);
    }

    [Fact]
    public void ModelA_FollowsItsBones()
    {
        var model = ModelA();
        static RigidTransform Pose(int i) => new(new Quat(MathF.Sin(i * 0.1f) * 0.3f, 0.1f, MathF.Cos(i * 0.2f) * 0.2f, 1).Normalized, new Vec3(i * 0.01f, 1 + (i * 0.02f), -i * 0.005f));
        model.ApplyKinematicTargets(i => Pose(i));
        var followers = model.BoneLinks.Where(l => l.Mode == PhysicsMode.BoneFollow && l.BoneIndex >= 0).ToList();
        Assert.NotEmpty(followers);
        foreach (var link in followers)
        {
            var (expected, found) = (Pose(link.BoneIndex) * link.BodyOffsetFromBone, link.Body.KinematicTarget);
            Assert.True((expected.Origin - found.Origin).Length < 1e-6f);
            Assert.Equal(1, Math.Abs((expected.Rotation.x * found.Rotation.x) + (expected.Rotation.y * found.Rotation.y) + (expected.Rotation.z * found.Rotation.z) + (expected.Rotation.w * found.Rotation.w)), 1e-6f);
        }
    }

    [Fact]
    public void PairsOfBodies_AreMadeAnew()
    {
        var world = new PhysicsWorld();
        world.AddBody(Body(new SphereShape(0.5f), Vec3.Zero));
        world.AddBody(Body(new SphereShape(0.5f), new Vec3(1, 0, 0)));
        Assert.Equal(1, world.DebugCollisionPairCount);
        world.AddBody(Body(new SphereShape(0.5f), new Vec3(2, 0, 0)));
        Assert.Equal(3, world.DebugCollisionPairCount);
        world.Bodies[2].CollisionMask = 0;
        world.InvalidateCollisionPairs();
        Assert.Equal(1, world.DebugCollisionPairCount);
    }

    public static MatrixTheoryData<bool, int, int> JointCases => new([true, false], [0, 1, 2], [1, -1]);

    /// <summary>A spring, and a limit that is passed, turn back about each axis and to both sides.</summary>
    [Theory]
    [MemberData(nameof(JointCases))]
    public void Joint_TurnsBack(bool isSpring, int axis, int side)
    {
        var world = new PhysicsWorld { Gravity = Vec3.Zero, FixedTimeStep = 1 / 60f, SubSteps = 1, SolverIterations = 10, SolveJointsFirst = true };
        var shape = new BoxShape(new Vec3(0.3f, 0.3f, 0.3f));
        var (anchor, body) = (Body(shape, new Vec3(0, 2, 0), 0), Body(shape, Vec3.Zero));
        anchor.CollisionMask = body.CollisionMask = 0;
        world.AddBody(anchor);
        world.AddBody(body);
        var limit = new Vec3(isSpring ? 3 : 0.1f);
        var joint = Joint.FromPmx(
            isSpring ? JointType.Spring6Dof : JointType.Generic6Dof, anchor, body, new(Quat.Identity, new Vec3(0, 1, 0)),
            new Vec3(1), new Vec3(-1), -limit, limit, Vec3.Zero, isSpring ? new Vec3(50) : Vec3.Zero);
        world.AddJoint(joint);
        var around = axis switch { 0 => Vec3.XAxis, 1 => Vec3.YAxis, _ => Vec3.ZAxis };
        body.WorldTransform = new(Quat.FromAxisAngle(around, side * (isSpring ? 0.3f : 0.35f)), Vec3.Zero);
        body.UpdateInertiaWorld();
        float Angle()
        {
            var relative = ((anchor.WorldTransform * joint.FrameInA).Rotation.Conjugated() * (body.WorldTransform * joint.FrameInB).Rotation).Normalized;
            return Joint.ToEulerXYZ(relative)[axis];
        }

        var before = Angle();
        Run(world, 1);
        Assert.True(Math.Abs(Angle()) < Math.Abs(before) - 1e-5f, $"{before} -> {Angle()}");
        Assert.Equal(-side, Math.Sign(body.AngularVelocity.Dot(around)));
    }

    /// <summary>The engine also reads its data out of a .glb, which we do not use.</summary>
    [Theory]
    [InlineData("""{"nodes":[{"name":"root","translation":[0,0,0],"children":[1]},{"name":"child","translation":[0,1,0]}],"skins":[{"joints":[0,1]}]}""", 0)]
    [InlineData("""{"skins":[{"joints":[]}],"extras":{"mmd":{"unitScale":0,"rigidBodies":[],"joints":[]}}}""", 0)]
    [InlineData("""{"extras":{"mmd":{"unitScale":0.08,"softBodies":[{"name":"s","shape":0,"anchors":[1,2,3]}],"rigidBodies":[{"name":"b","bone":99,"shape":0,"size":[1,0,0],"pos":[0,0,0],"rot":[0,0,0],"mass":1,"mode":1}],"joints":[{"name":"j","type":0,"rigid_a":0,"rigid_b":5,"pos":[0,0,0],"rot":[0,0,0],"pos_min":[0,0,0],"pos_max":[0,0,0],"rot_min":[0,0,0],"rot_max":[0,0,0],"spring_pos":[0,0,0],"spring_rot":[0,0,0]}]}}}""", 1)]
    public void Glb_WithOddContents_IsRead(string json, int bodies)
    {
        var text = Encoding.UTF8.GetBytes(json.PadRight((Encoding.UTF8.GetByteCount(json) + 3) / 4 * 4));
        byte[] file = [.. "glTF"u8, .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(20 + text.Length), .. BitConverter.GetBytes(text.Length), .. "JSON"u8, .. text];
        var built = PmxPhysicsBuilder.Build(GlbPhysicsReader.LoadBytes(file, out _, out _));
        Assert.Equal((bodies, 0), (built.Bodies.Count, built.World.Joints.Count));
    }

    [Fact]
    public void Glb_ThatIsNone_IsRefused() => Assert.ThrowsAny<Exception>(() => GlbPhysicsReader.LoadBytes([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], out _, out _));

    private static void Configure(PhysicsWorld world, float gravity) =>
        (world.Gravity, world.FixedTimeStep, world.SubSteps, world.SolverIterations) = (new Vec3(0, gravity, 0), 1 / 60f, 1, 10);

    private static PmxPhysicsBuilder ModelA() => PmxPhysicsBuilder.Build(PmxReader.LoadFile(TestPaths.Require("ia:IA.pmx")));
}
