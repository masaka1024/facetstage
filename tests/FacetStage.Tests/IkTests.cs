using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;

namespace FacetStage.Tests;

/// <summary>IK in the solving of a model. The very small bends that MMD leaves out are in <see cref="SceneTests"/> (Pose_MatchesMmd).</summary>
public sealed class IkTests
{
    /// <summary>A leg of 4 and 3, hung at 7, whose knee is <paramref name="bend"/> in front of the line. +Z is behind the model, as MMD's models look to -Z.</summary>
    private static ModelData Leg(ModelFormat format, string knee, IkLink kneeLink, float bend, int loops = 40) => Model(
        format, Bone("足", new(0, 7, 0)), Bone(knee, new(0, 3, bend), 0), Bone("足首", new(0, 0, 0), 1), Bone("足ＩＫ", default).Ik(2, loops, 2, kneeLink, Free(0)));

    /// <summary>The knee of the file's shape, whether by the limits of a PMX or by the name in a PMD.</summary>
    [Theory]
    [InlineData(ModelFormat.Pmx, -0.05f)]
    [InlineData(ModelFormat.Pmx, 0.05f)] // even if the file has it bent the wrong way
    [InlineData(ModelFormat.Pmd, -0.05f)]
    [InlineData(ModelFormat.Pmd, 0.05f)]
    public void Ik_KneeBendsOneWay(ModelFormat format, float bend)
    {
        var link = format == ModelFormat.Pmx ? Limited(1, new(-180, 0, 0), new(-0.5f, 0, 0)) : Free(1);
        var model = new SceneModel(Leg(format, "左ひざ", link, bend, loops: 250));
        foreach (var goal in new[] { new Vector3(0, 2, 0), new Vector3(0, 3, 2), new Vector3(0, 1, -3), new Vector3(1, 2.5f, 1) })
        {
            model.Moves[3] = goal;
            model.SolveAll();

            // IK ends as soon as one link sees the target in the direction of the goal, to 0.0003 radians. The knee has the goal in a line with the
            // ankle then and the hip not, or the other way round, which leaves up to this much, however many passes there are.
            Near(goal, model.Place("足首"), 0.01f);

            // The knee stays before the line from hip to ankle: on the side of -Z.
            var (hip, ankle, knee) = (model.Place("足"), model.Place("足首"), model.Place("左ひざ"));
            var along = Vector3.Normalize(ankle - hip);
            var out_ = knee - hip - (along * Vector3.Dot(knee - hip, along));
            Assert.True(out_.Z < -0.5f, $"{goal}: {out_}");

            // Between the two bones is the angle that the law of cosines gives for three sides.
            var (thigh, shin) = (Math.Sqrt(16 + (bend * bend)), Math.Sqrt(9 + (bend * bend)));
            var reach = (double)(goal - hip).Length();
            var expected = Math.Acos(((thigh * thigh) + (shin * shin) - (reach * reach)) / (2 * thigh * shin));
            var actual = Math.Acos(Vector3.Dot(Vector3.Normalize(hip - knee), Vector3.Normalize(ankle - knee)));
            Assert.Equal(expected, actual, 0.01);
        }
    }

    /// <summary>
    /// The passes of a leg that stays in one plane, calculated with two plain angles in double precision: each pass turns the shin and then the
    /// thigh towards the goal. A knee that would bend to the front bends as far to the back. All ends when a link sees both in one direction.
    /// Also with goals just below the hip, where few passes do not suffice: there the way they go shows, not only the end. The models are in
    /// single precision, in which an arccosine knows an angle only to 0.0003; what that adds up to is the tolerance. That each bit is as
    /// in MMD is for the recordings to say.
    /// </summary>
    [Theory]
    [InlineData(6.7f, 0, 40)]
    [InlineData(6.7f, 0, 15)]
    [InlineData(6.3f, 0.2f, 40)]
    [InlineData(5, -1, 10)]
    [InlineData(4, 3, 7)]
    [InlineData(7.5f, 0, 40)]
    [InlineData(3, -4, 40)]
    public void Ik_PassesOfAKnee_AsCalculatedInAPlane(float below, float z, int loops)
    {
        var model = new SceneModel(Leg(ModelFormat.Pmd, "左ひざ", Free(1), -0.05f, loops));
        model.Moves[3] = new Vector3(0, 7 - below, z);
        model.SolveAll();

        // Directions as (y, z), seen from the hip; an angle about X takes y to z.
        (double Y, double Z) Turn((double Y, double Z) v, double by) => ((v.Y * Math.Cos(by)) - (v.Z * Math.Sin(by)), (v.Y * Math.Sin(by)) + (v.Z * Math.Cos(by)));
        double Between((double Y, double Z) a, (double Y, double Z) b) => Math.Atan2((a.Y * b.Z) - (a.Z * b.Y), (a.Y * b.Y) + (a.Z * b.Z));
        var (thigh, shin, hip, knee) = ((-4.0, -0.05), (-3.0, 0.05), 0.0, 0.0);
        (double Y, double Z) goal = (-(double)below, z);
        bool IsDone(double angle) => Math.Sin(angle) * Math.Sin(angle) <= 0.9999e-7;
        for (var pass = 0; pass < loops; pass++)
        {
            var k = Turn(thigh, hip);
            var turn = Between(Turn(shin, hip + knee), (goal.Y - k.Item1, goal.Z - k.Item2));
            if (IsDone(turn))
            {
                break;
            }

            knee = -Math.Abs(knee + Math.Clamp(turn, -2, 2));
            k = Turn(thigh, hip);
            var s = Turn(shin, hip + knee);
            turn = Between((k.Item1 + s.Item1, k.Item2 + s.Item2), goal);
            if (IsDone(turn))
            {
                break;
            }

            hip += Math.Clamp(turn, -4, 4);
        }

        var (at, foot) = (Turn(thigh, hip), Turn(shin, hip + knee));
        Near(new Vector3(0, (float)(7 + at.Item1), (float)at.Item2), model.Place("左ひざ"), 0.005f);
        Near(new Vector3(0, (float)(7 + at.Item1 + foot.Item1), (float)(at.Item2 + foot.Item2)), model.Place("足首"), 0.005f);
    }

    [Fact]
    public void Ik_PmxKnee_IsNotLimitedByItsName()
    {
        var model = new SceneModel(Leg(ModelFormat.Pmx, "左ひざ", Free(1), 0.05f));
        model.Moves[3] = new Vector3(0, 2, 0);
        model.SolveAll();
        Assert.True(model.Place("左ひざ").Z > 0.5f);
    }

    [Theory]
    [InlineData(0, -20, 0)]
    [InlineData(30, 7, 0)]
    [InlineData(5, -9, -6)]
    public void Ik_Unreachable_Straight(float x, float y, float z)
    {
        var goal = new Vector3(x, y, z);
        var free = new SceneModel(Leg(ModelFormat.Pmx, "膝", Free(1), -0.05f, loops: 200));
        var knee = new SceneModel(Leg(ModelFormat.Pmd, "左ひざ", Free(1), -0.05f, loops: 200));
        var hip = new Vector3(0, 7, 0);
        foreach (var model in new[] { free, knee })
        {
            model.Moves[3] = goal;
            model.SolveAll();
            Assert.True(IsFinite(model));

            // Stretched towards the goal; half a degree must remain in a knee.
            Assert.InRange((model.Place("足首") - hip).Length(), 6.99f, 7.01f);
            Near(hip + (Vector3.Normalize(goal - hip) * 7), model.Place("足首"), 0.1f);
        }
    }

    [Fact]
    public void Ik_Off_KeepsPose()
    {
        var model = new SceneModel(Leg(ModelFormat.Pmd, "左ひざ", Free(1), -0.05f));
        model.Moves[3] = new Vector3(0, 3, 0);
        model.Rotations[0] = Around(Vector3.UnitX, 90);
        model.IkOn[3] = false;
        model.SolveAll();

        // The leg points along -Z: 90 degrees about X take +Y to +Z.
        Near(Turned(new Vector3(0, -7, 0), Vector3.UnitX, 90) + new Vector3(0, 7, 0), model.Place("足首"));
        Near(new Vector3(0, 3, 0), model.Place("足ＩＫ"));

        model.IkOn[3] = true;
        model.SolveAll();
        Near(new Vector3(0, 3, 0), model.Place("足首"), 0.003f);

        // The keys are as before: IK works on its own copy.
        Assert.Equal(Around(Vector3.UnitX, 90), model.Rotations[0]);
        Assert.True(model.Rotations[1].IsIdentity);
    }

    /// <summary>IK begins with the turns of the keys. A leg that is turned about itself and already ends at the goal stays so.</summary>
    [Fact]
    public void Ik_StartsFromTheKeys()
    {
        var model = new SceneModel(Leg(ModelFormat.Pmx, "膝", Free(1), -0.05f));
        model.Rotations[0] = Around(Vector3.UnitY, 40);
        model.SolveAll();
        IsTurned(model.World("足"), Vector3.UnitY, 40, 0.002f);
        Near(default, model.Place("足首"), 0.002f);
    }

    /// <summary>
    /// The same method written in another way, in double precision and without bones: the points of a chain without limits, each
    /// pass turning all points below a link about it.
    /// </summary>
    private static Vector3[] Points(Vector3[] chain, Vector3 goal, int loops, double step, bool isStepLargerAbove)
    {
        var points = chain.Select(p => (X: (double)p.X, Y: (double)p.Y, Z: (double)p.Z)).ToArray();
        for (var loop = 0; loop < loops; loop++)
        {
            for (var link = points.Length - 2; link >= 0; link--)
            {
                var o = points[link];
                var (a, b) = ((points[^1].X - o.X, points[^1].Y - o.Y, points[^1].Z - o.Z), (goal.X - o.X, goal.Y - o.Y, goal.Z - o.Z));
                var cross = ((a.Item2 * b.Item3) - (a.Item3 * b.Item2), (a.Item3 * b.Item1) - (a.Item1 * b.Item3), (a.Item1 * b.Item2) - (a.Item2 * b.Item1));
                var sine = Math.Sqrt((cross.Item1 * cross.Item1) + (cross.Item2 * cross.Item2) + (cross.Item3 * cross.Item3));
                var angle = Math.Atan2(sine, (a.Item1 * b.Item1) + (a.Item2 * b.Item2) + (a.Item3 * b.Item3));
                if (sine * sine <= 0.9999e-7 * ((a.Item1 * a.Item1) + (a.Item2 * a.Item2) + (a.Item3 * a.Item3)) * ((b.Item1 * b.Item1) + (b.Item2 * b.Item2) + (b.Item3 * b.Item3)))
                {
                    return Rounded();    // in one direction: that ends it for all links
                }

                var number = points.Length - 2 - link;
                angle = Math.Min(angle, step * (isStepLargerAbove ? number + 1 : 1));
                var axis = new Vector3((float)(cross.Item1 / sine), (float)(cross.Item2 / sine), (float)(cross.Item3 / sine));
                for (var i = link + 1; i < points.Length; i++)
                {
                    var turned = Turned(new Vector3((float)(points[i].X - o.X), (float)(points[i].Y - o.Y), (float)(points[i].Z - o.Z)), axis, angle * 180 / Math.PI);
                    points[i] = (o.X + turned.X, o.Y + turned.Y, o.Z + turned.Z);
                }
            }
        }

        return Rounded();

        Vector3[] Rounded() => [.. points.Select(p => new Vector3((float)p.X, (float)p.Y, (float)p.Z))];
    }

    /// <summary>The file says 3 passes, which are 25 for MMD. That the second link turns twice as far in one step still shows after them.</summary>
    [Fact]
    public void Ik_StepOfEachLink_InMoveRig()
    {
        var project = ProjectFiles.Load("move_rig");
        var model = project.Models[0].Model;
        var (other, fewer) = (0f, 0f);
        Vector3[] rest = [new(-4.5f, 8, 0), new(-4.5f, 4.5f, -0.3f), new(-4.5f, 1, 0)];
        for (var frame = 100; frame <= 200; frame++)
        {
            project.Solve(frame);
            var goal = model.Place("IK制限なし");

            var expected = Points(rest, goal, 25, 0.5, true);

            // The tolerance is as in Ik_PassesOfAKnee_AsCalculatedInAPlane.
            Near(expected[1], model.Place("IK制限なし中"), 0.005f);
            Near(expected[2], model.Place("IK制限なし先"), 0.005f);
            other = Math.Max(other, (Points(rest, goal, 25, 0.5, false)[1] - model.Place("IK制限なし中")).Length());
            fewer = Math.Max(fewer, (Points(rest, goal, 3, 0.5, true)[1] - model.Place("IK制限なし中")).Length());
        }

        Assert.True(other > 0.1f && fewer > 0.1f, $"{other}, {fewer}");
    }

    /// <summary>The angles of a link as its limits count them, taken from the directions of its axes.</summary>
    [Fact]
    public void Ik_Limits_AreKept_InMoveRig()
    {
        var project = ProjectFiles.Load("move_rig");
        var model = project.Models[0].Model;
        var reached = 0;
        for (var frame = 100; frame <= 200; frame++)
        {
            project.Solve(frame);
            Matrix4x4 Middle(string leg)
            {
                Assert.True(Matrix4x4.Invert(model.World(leg + "根"), out var inverse));
                return model.World(leg + "中") * inverse;
            }

            // One axis only: that axis does not move, and the others turn within the plane by an allowed angle.
            var (y, z) = (Middle("IKのY"), Middle("IKのZ"));
            Near(Vector3.UnitY, Direction(y, Vector3.UnitY), 0.0005f);
            Assert.InRange(Math.Atan2(-y.M13, y.M11) * 180 / Math.PI, -120.01, 120.01);
            Near(Vector3.UnitZ, Direction(z, Vector3.UnitZ), 0.0005f);
            Assert.InRange(Math.Atan2(z.M12, z.M11) * 180 / Math.PI, -150.01, 0.01);

            // Three: X first, then Y, then Z.
            var m = Middle("IK三軸");
            Assert.InRange(Math.Atan2(m.M23, m.M33) * 180 / Math.PI, -90.01, 30.01);
            Assert.InRange(Math.Asin(Math.Clamp(-m.M13, -1, 1)) * 180 / Math.PI, -45.01, 45.01);
            Assert.InRange(Math.Atan2(m.M12, m.M11) * 180 / Math.PI, -30.01, 30.01);
            reached += (model.Place("IK三軸") - model.Place("IK三軸先")).Length() < 0.01f ? 1 : 0;

            // The follower in the next layer takes the bend.
            var follower = model.World("IKの付与");
            Near(Direction(m, Vector3.UnitX), Direction(follower, Vector3.UnitX), 0.0005f);
            Near(Direction(m, Vector3.UnitY), Direction(follower, Vector3.UnitY), 0.0005f);
        }

        Assert.InRange(reached, 10, 100);
    }

    /// <summary>A link with a fixed axis is turned by IK about that axis only, as far as that brings the target nearer.</summary>
    [Theory]
    [InlineData(1, 0.5f, 90)] // the target is above and in front, and the axis goes up
    [InlineData(-1, 0.5f, 90)]
    [InlineData(1, 1, 90)]
    public void Ik_FixedAxis_TurnsAboutItOnly(float up, float height, float expected)
    {
        var twist = Bone("捩", default);
        (twist.FixedAxis, twist.Flags) = (new Vector3(0, up * 3, 0), BoneFlags.FixedAxis);
        var model = new SceneModel(Model(twist, Bone("先", new(0, height, 2), 0), Bone("IK", new(4, 5, 0)).Ik(1, 40, 4, Free(0))));

        model.SolveAll();

        // About Y, +Z goes to +X, whatever the heights are.
        IsTurned(model.Worlds[0], Vector3.UnitY, expected, 0.0005f);

        // Straight above, no turn brings it nearer.
        model.Moves[2] = new Vector3(-4, 0, 0);
        model.SolveAll();
        IsTurned(model.Worlds[0], Vector3.UnitY, 0);
    }

    [Fact]
    public void Ik_FixedAxis_InMoveRig()
    {
        var project = ProjectFiles.Load("move_rig");
        var model = project.Models[0].Model;
        var furthest = 0f;
        for (var frame = 300; frame <= 400; frame++)
        {
            project.Solve(frame);
            Assert.True(Matrix4x4.Invert(model.World("捩IK根"), out var inverse));
            var turn = model.World("捩IK軸") * inverse;
            Near(FacetStage.Motions.RigModel.TwistAxis, Direction(turn, FacetStage.Motions.RigModel.TwistAxis), 0.0005f);
            furthest = Math.Max(furthest, (Direction(turn, Vector3.UnitY) - Vector3.UnitY).Length());
        }

        Assert.True(furthest > 0.3f);
    }

    /// <summary>What append gave a link is not there any more when IK turns it: the limits are those of the turn in the end.</summary>
    [Fact]
    public void Ik_Limits_WithoutAppend()
    {
        var model = new SceneModel(Model(
            Bone("元", default), Bone("中", default).Append(0, 1), Bone("先", new(0, 0, 2), 1),
            Bone("IK", new(0, -2, 0)).Ik(2, 40, 4, Limited(1, default, new(60, 0, 0)))));
        model.Rotations[0] = Around(Vector3.UnitX, 50);

        model.SolveAll();

        IsTurned(model.Worlds[1], Vector3.UnitX, 60, 0.0005f);    // the goal is at 90
    }

    /// <summary>So few and small steps that the beginning shows: 8 of 0.05 radians from the 10 degrees of the key, without the 20 of append.</summary>
    [Fact]
    public void Ik_StartsWithoutAppend_AndFollowersSeeItsEnd()
    {
        var model = new SceneModel(Model(
            Bone("元", default), Bone("前", default).Append(2, 1), Bone("中", default).Append(0, 1), Bone("端", new(0, 2, 0), 2), Bone("IK", new(-2, 0, 0)).Ik(3, 8, 0.05f, Free(2)),
            Bone("後", default, layer: 1).Append(2, -1)));
        model.Rotations[0] = Around(Vector3.UnitZ, 20);
        model.Rotations[2] = Around(Vector3.UnitZ, 10);

        model.SolveAll();

        var expected = 10 + (0.4 * 180 / Math.PI);
        IsTurned(model.World("中"), Vector3.UnitZ, expected);
        IsTurned(model.World("前"), Vector3.UnitZ, expected);    // calculated before the IK, and again after it
        IsTurned(model.World("後"), Vector3.UnitZ, -expected);
    }

    /// <summary>A bone on a leg that has nothing to do with the IK: in a PMD it stays where it was before, as the telephone of 亞北ネル does.</summary>
    [Theory]
    [InlineData(ModelFormat.Pmd)]
    [InlineData(ModelFormat.Pmx)]
    public void Ik_LeavesBonesBehind_InAPmd(ModelFormat format)
    {
        var model = new SceneModel(Model(
            format, Bone("足", new(0, 7, 0)), Bone("足首", new(0, 0, 0), 0), Bone("足ＩＫ", new(0, 7, -7)).Ik(1, 40, 2, Free(0)), Bone("携帯", new(1, 6, 0), 0), Bone("携帯先", new(1, 5, 0), 3)));
        model.Moves[3] = new Vector3(0, 0, 3);

        for (var i = 0; i < 2; i++)
        {
            model.SolveAll();

            // The leg goes 90 degrees about X, which takes -Y to -Z and +Z to -Y.
            Near(new Vector3(0, 7, -7), model.Place("足首"), 0.003f);
            Near(format == ModelFormat.Pmd ? new Vector3(1, 6, 3) : new Vector3(1, 4, -1), model.Place("携帯"), 0.003f);
            Near(format == ModelFormat.Pmd ? new Vector3(1, 5, 3) : new Vector3(1, 4, -2), model.Place("携帯先"), 0.003f);
        }
    }

    /// <summary>
    /// The leg of a PMD with something on it that IK leaves behind, solved: 飾り is at (1, 6, 3), which is where it was before IK took the leg to the side
    /// of -Z.
    /// </summary>
    private static SceneModel WithThingsLeftBehind()
    {
        var model = new SceneModel(Model(
            ModelFormat.Pmd, Bone("腰", new(0, 10, 0)), Bone("足", new(0, 7, 0), 0), Bone("足首", new(0, 0, 0), 1), Bone("足ＩＫ", new(0, 7, -7)).Ik(2, 40, 2, Free(1)),
            Bone("飾り", new(1, 6, 0), 1), Bone("飾り先", new(1, 5, 0), 4)));
        model.Moves[4] = new Vector3(0, 0, 3);
        model.SolveBeforePhysics();
        Near(new Vector3(1, 6, 3), model.Place("飾り"));
        Near(new Vector3(0, 7, -7), model.Place("足首"), 0.003f);
        return model;
    }

    /// <summary>What physics does to a bone above makes the bones left behind move along rigidly, wherever above it is, also when it is the link itself.</summary>
    [Theory]
    [InlineData("腰", 0)]
    [InlineData("腰", 90)]
    [InlineData("足", 0)]
    [InlineData("足", 90)]
    public void Physics_AboveBonesLeftBehind_TakesThemAlong(string moved, float degrees)
    {
        var model = WithThingsLeftBehind();
        var before = model.Worlds.ToArray();

        // Turned about the Z axis through the origin, then 10 to the side.
        var movement = Matrix4x4.CreateRotationZ(degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(10, 0, 0);
        Assert.True(model.SetPhysicsWorld(model.IndexOf(moved), model.World(moved) * movement));
        for (var i = 0; i < 2; i++)
        {
            model.SolveAfterPhysics();
            Near(degrees == 0 ? new Vector3(11, 6, 3) : new Vector3(4, 1, 3), model.Place("飾り"), 0.0001f);
            Near(degrees == 0 ? new Vector3(11, 5, 3) : new Vector3(5, 1, 3), model.Place("飾り先"), 0.0001f);
            foreach (var bone in new[] { "足", "足首", "飾り", "飾り先" })
            {
                Assert.Equal(0, Distance(before[model.IndexOf(bone)] * movement, model.World(bone)), 0.0001f);
            }
        }
    }

    /// <summary>Physics that leaves a bone where it is changes nothing below it: no jump when it takes a bone over.</summary>
    [Theory]
    [InlineData("腰")]
    [InlineData("足")]
    [InlineData("飾り")]
    public void Physics_WithoutMovement_LeavesBonesBehindWhereTheyAre(string moved)
    {
        var model = WithThingsLeftBehind();
        var before = model.Worlds.ToArray();
        Assert.True(model.SetPhysicsWorld(model.IndexOf(moved), model.World(moved)));
        for (var i = 0; i < 2; i++)
        {
            model.SolveAfterPhysics();
            Assert.All(before.Zip(model.Worlds.ToArray()), p => Assert.Equal(0, Distance(p.First, p.Second), 0.00001f));
        }
    }

    /// <summary>A bone left behind that hangs on another one left behind, which physics moves.</summary>
    [Fact]
    public void Physics_OfABoneLeftBehind_TakesItsChildAlong()
    {
        var model = WithThingsLeftBehind();
        Assert.True(model.SetPhysicsWorld(4, Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(8, 8, 8)));
        model.SolveAfterPhysics();
        Near(new Vector3(9, 8, 8), model.Place("飾り先"));    // was one below it
        Near(new Vector3(0, 7, -7), model.Place("足首"), 0.003f);
    }

    /// <summary>
    /// A damaged PMD with bones after physics: its IK then leaves 飾り behind, which must not count yet when the second half is solved again. 房 is turned by
    /// 50 degrees as its parent sees it before that IK, and 追 follows it.
    /// </summary>
    [Fact]
    public void SolveAfterPhysics_Again_WithIkAfterPhysics()
    {
        static Bone After(Bone bone)
        {
            bone.Flags |= BoneFlags.AfterPhysics;
            return bone;
        }

        var model = new SceneModel(Model(
            ModelFormat.Pmd, Bone("元", default), After(Bone("腰", new(0, 10, 0)).Append(0, 1)), Bone("足", new(0, 7, 0), 1), Bone("足首", default, 2), Bone("飾り", new(1, 6, 0), 2), Bone("房", new(1, 5, 0), 4),
            After(Bone("追", new(9, 0, 0)).Append(5, 1)), After(Bone("足ＩＫ", new(0, 7, -7)).Ik(3, 40, 2, Free(2)))));
        model.Rotations[0] = Around(Vector3.UnitZ, 30);
        model.SolveBeforePhysics();
        Assert.True(model.SetPhysicsWorld(5, Matrix4x4.CreateRotationZ(50 * MathF.PI / 180) * Matrix4x4.CreateTranslation(1, 5, 0)));
        model.SolveAfterPhysics();
        IsTurned(model.World("追"), Vector3.UnitZ, 50);
        var once = model.Worlds.ToArray();

        model.SolveAfterPhysics();

        Assert.Equal(once, model.Worlds.ToArray());
    }

    /// <summary>Only 3 was recorded, and what is 8 or more. That 1 is as 3 is taken for likely.</summary>
    [Theory]
    [InlineData(1, 2, 25)]
    [InlineData(3, 1, 25)]
    [InlineData(8, 5, 8)]
    [InlineData(40, 2, 40)]
    [InlineData(int.MaxValue, 2, 256)]
    [InlineData(10, 8, 256)]
    public void IkPasses_OfTheFile(int file, int links, int expected) => Assert.Equal(expected, MmdAssumptions.IkPasses(file, links));

    /// <summary>The two squares between which the recordings put the end.</summary>
    [Fact]
    public void IkIsDone_WhenTheDirectionsAgree()
    {
        static Vector3 Across(double square) => new(0, (float)Math.Sqrt(square), 0);
        Assert.False(MmdAssumptions.IkIsDone(Across(9.99972e-8)));
        Assert.True(MmdAssumptions.IkIsDone(Across(9.99832e-8)));
        Assert.True(MmdAssumptions.IkIsDone(new Vector3(float.NaN)));
    }

    /// <summary>With X between -90 and 90 degrees, the limits are those of the angles about Z, then X, then Y.</summary>
    [Fact]
    public void Ik_ThreeFreeAxes_InMoveRig()
    {
        var project = ProjectFiles.Load("move_rig");
        var model = project.Models[0].Model;
        for (var frame = 300; frame <= 400; frame++)
        {
            project.Solve(frame);
            Assert.True(Matrix4x4.Invert(model.World("広いIK根"), out var inverse));
            var m = model.World("広いIK中") * inverse;
            Assert.InRange(Math.Asin(Math.Clamp(-m.M32, -1, 1)) * 180 / Math.PI, -80.01, 80.01);
            Assert.InRange(Math.Atan2(m.M31, m.M33) * 180 / Math.PI, -120.01, 120.01);
            Assert.InRange(Math.Atan2(m.M12, m.M22) * 180 / Math.PI, -110.01, 100.01);
        }
    }

    /// <summary>Limits that allow nothing, stand the wrong way round, or are no numbers.</summary>
    [Fact]
    public void Ik_OddLimits()
    {
        SceneModel Bent(IkLink link)
        {
            var model = new SceneModel(Leg(ModelFormat.Pmx, "膝", link, -0.05f));
            model.Moves[3] = new Vector3(0, 2, 0);
            model.SolveAll();
            Assert.True(IsFinite(model));
            return model;
        }

        Assert.Equal(Direction(Bent(Limited(1, default, default)).World("足"), Vector3.UnitY), Direction(Bent(Limited(1, default, default)).World("膝"), Vector3.UnitY));
        Assert.Equal(Bent(Limited(1, new(-180, 0, 0), new(-0.5f, 0, 0))).Worlds.ToArray(), Bent(Limited(1, new(-0.5f, 0, 0), new(-180, 0, 0))).Worlds.ToArray());
        Bent(Limited(1, new(float.NaN), new(float.NaN)));
        Bent(Limited(1, new(float.NegativeInfinity), new(float.PositiveInfinity)));
    }

    /// <summary>
    /// Goals of well bent legs are reached, and knees only bend one way. Nearly straight legs are left out: with the goal just below the hip the
    /// 40 passes of these models end up to 0.37 away, in MMD too (move_basic, frames 33 to 45 and 252).
    /// </summary>
    [Theory]
    [InlineData("move_basic", 0, 300)]
    [InlineData("move_pmx", 0, 260)]
    [InlineData("sample1", 0, 700)]
    public void Ik_LegsOfProjects_ReachTheirGoals(string name, int first, int last)
    {
        var project = ProjectFiles.Load(name);
        var (near, checkedFrames) = (0, 0);
        for (var frame = first; frame <= last; frame += 3)
        {
            project.Solve(frame);
            foreach (var model in project.Models.Select(m => m.Model))
            {
                foreach (var side in new[] { "左", "右" })
                {
                    if (!model.Data.Bones.Any(b => b.Name == side + "足ＩＫ") || !model.IkOn[model.IndexOf(side + "足ＩＫ")])
                    {
                        continue;
                    }

                    var (hip, knee, ankle, goal) = (model.Place(side + "足"), model.Place(side + "ひざ"), model.Place(side + "足首"), model.Place(side + "足ＩＫ"));
                    if ((goal - hip).Length() < 0.88f * ((hip - knee).Length() + (knee - ankle).Length()))
                    {
                        checkedFrames++;
                        near += (goal - ankle).Length() < 0.02f ? 1 : 0;
                    }

                    // The shin as the thigh sees it is turned about X only, backwards.
                    Assert.True(Matrix4x4.Invert(model.World(side + "足"), out var inverse));
                    var bend = model.World(side + "ひざ") * inverse;
                    Near(Vector3.UnitX, Direction(bend, Vector3.UnitX), 0.001f);
                    Assert.InRange(Math.Atan2(bend.M23, bend.M33) * 180 / Math.PI, -180.01, 0.01);
                }
            }
        }

        Assert.True(checkedFrames > 20);
        Assert.True(near == checkedFrames, $"{near} of {checkedFrames}");
    }

    /// <summary>Only with keys on the links does a recording tell where IK begins.</summary>
    [Fact]
    public void Samples_HaveKeysOnLinks()
    {
        var found = new List<string>();
        foreach (var name in new[] { "move_basic", "move_pmx", "move_rig", "move_parent", "sample1", "sample2", "sample3" })
        {
            var project = ProjectFiles.Load(name);
            for (var frame = 0; frame <= project.LastFrame; frame += 15)
            {
                project.Apply(frame);
                foreach (var model in project.Models.Select(m => m.Model))
                {
                    var bones = model.Data.Bones;
                    foreach (var link in Enumerable.Range(0, bones.Length).Where(i => bones[i].Ik is not null && model.IkOn[i]).SelectMany(i => bones[i].Ik!.Links))
                    {
                        if (MathF.Abs(model.Rotations[link.Bone].W) < 0.999f)
                        {
                            found.Add($"{name}, {model.Data.Name}, {bones[link.Bone].Name}, {frame}");
                        }
                    }
                }
            }
        }

        Assert.NotEmpty(found);
    }
}
