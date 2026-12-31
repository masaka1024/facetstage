using System.Runtime.InteropServices;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// The values of whole projects at a time. The numbers are those of 内容と読み方.txt, which says what the projects of
/// tools/motions contain. Comparing with MMD itself is in <see cref="MotionRecordingTests"/>.
/// </summary>
public sealed class MotionTests
{
    /// <summary>Every bone stands where the model file puts it, but turned and shifted by its number.</summary>
    private static Matrix4x4 Somewhere(SceneModel model, int bone) =>
        Matrix4x4.CreateRotationY(bone * 0.1f) * Matrix4x4.CreateTranslation(bone, 100 + model.Data.Bones.Length, -bone);

    private static float Degrees(float radians) => radians * 180 / MathF.PI;

    /// <summary>Radians.</summary>
    private static float Angle(float degrees) => degrees * MathF.PI / 180;

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 0.0002f) =>
        Assert.True((expected - actual).Length() <= tolerance, $"expected {expected}, actual {actual}");

    private static int Bone(SceneModel model, string name) => Array.FindIndex(model.Data.Bones, b => b.Name == name);

    private static float Morph(PlayedModel model, string name, float frame)
    {
        model.Motion.Apply(frame, model.Model);
        return model.Model.Morphs[Array.FindIndex(model.Model.Data.Morphs, m => m.Name == name)];
    }

    [Fact]
    public void Bones_EachAxisHasItsCurve()
    {
        var miku = ProjectFiles.Load("move_basic").Models[0];
        var hair = Bone(miku.Model, "右髪ＩＫ");

        // From the recording: X, Y, Z of 10, and the turn of 90 degrees. At 15 Z is beside its curve, which is vertical there.
        foreach (var (frame, x, y, z, turn) in new[]
        {
            (0, 0, 0, 0, 0), (10, 0.002017f, 0.971200f, 0.063218f, 0.409444f), (15, 0.008796f, 0.991203f, 0.508605f, 0.500096f),
            (20, 0.028799f, 0.997983f, 0.936781f, 0.590756f), (30, 1, 1, 1, 1),
            (40, 1 - 0.391613f, 1 - 0.348481f, 1 - 0.070691f, 1 - 0.707794f), (45, 1 - 0.502884f, 1 - 0.619569f, 1 - 0.159847f, 1 - 0.839909f),
            (50, 1 - 0.622720f, 1 - 0.827261f, 1 - 0.292099f, 1 - 0.928921f),
        })
        {
            miku.Motion.Apply(frame, miku.Model);
            Near(new Vector3(x, y, z) * 10, miku.Model.Moves[hair], 0.00003f);
            var front = Vector3.Transform(Vector3.UnitZ, miku.Model.Rotations[hair]);
            Assert.Equal(turn * 90, Degrees(MathF.Atan2(front.X, front.Z)), 0.01f);
        }
    }

    [Fact]
    public void Bones_MoveEvenly_AndTurnTheShortWay()
    {
        var miku = ProjectFiles.Load("move_basic").Models[0];
        foreach (var frame in new[] { 0, 1, 77.5f, 150, 299, 300 })
        {
            miku.Motion.Apply(frame, miku.Model);
            Near(new Vector3(frame * 0.1f, 0, 0), miku.Model.Moves[Bone(miku.Model, "ﾈｸﾀｲＩＫ")]);
        }

        // 200 degrees in one step: at half the time 80 degrees the other way.
        miku.Motion.Apply(115, miku.Model);
        var arm = Vector3.Transform(Vector3.UnitX, miku.Model.Rotations[Bone(miku.Model, "左腕")]);
        Assert.Equal(-80, Degrees(MathF.Atan2(arm.Y, arm.X)), 0.01f);

        // Twice round in steps of 100 degrees.
        miku.Motion.Apply(155, miku.Model);
        var head = Vector3.Transform(Vector3.UnitZ, miku.Model.Rotations[Bone(miku.Model, "頭")]);
        Assert.Equal(550 - 720, Degrees(MathF.Atan2(head.X, head.Z)), 0.01f);
    }

    [Fact]
    public void Morphs_AreStraight()
    {
        var miku = ProjectFiles.Load("move_basic").Models[0];

        foreach (var (name, frame, value) in new[]
        {
            ("まばたき", 0, 0), ("まばたき", 15, 0.5f), ("まばたき", 20, 1), ("まばたき", 27.5f, 0.5f), ("まばたき", 200, 0),
            ("あ", 40, 0), ("あ", 40.5f, 0.5f), ("あ", 41, 1), ("あ", 42, 0.25f), ("あ", 57, 0.5f), ("あ", 300, 0.75f),
            ("真面目", 0, 0.5f), ("真面目", 150, 0.75f), ("真面目", 999, 1),
        })
        {
            Assert.Equal(value, Morph(miku, name, frame), 0.00001f);
        }
    }

    [Fact]
    public void StepValues_HoldUntilNextKey()
    {
        var project = ProjectFiles.Load("move_basic");
        var miku = project.Models[0].Model;
        var (foot, toe, other) = (Bone(miku, "左足ＩＫ"), Bone(miku, "左つま先ＩＫ"), Bone(miku, "右足ＩＫ"));
        foreach (var (frame, ik, visible) in new[]
        {
            (-3, true, true), (0, true, true), (154.9f, true, true), (155, false, true), (184.5f, false, true), (185, true, true),
            (209.9f, true, true), (210, true, false), (229.5f, true, false), (230, true, true), (1000, true, true),
        })
        {
            project.Apply(frame);
            Assert.Equal((frame, ik, ik, true, visible), (frame, miku.IkOn[foot], miku.IkOn[toe], miku.IkOn[other], miku.Visible));
        }
    }

    [Fact]
    public void OutsideParents_HoldUntilNextKey()
    {
        var project = ProjectFiles.Load("move_parent");
        var (miku, luka) = (project.Models[0].Model, project.Models[1].Model);
        var (hand, head) = (new OutsideParent(miku, Bone(miku, "左手首")), new OutsideParent(miku, Bone(miku, "頭")));
        var none = OutsideParent.None;
        foreach (var (frame, centre, foot, whole, mikuCentre) in new[]
        {
            (29.5f, none, none, none, none), (30, hand, none, none, none), (79.9f, hand, none, none, none), (80, head, none, none, none), (110, none, none, none, none),
            (140, none, none, none, new OutsideParent(luka, Bone(luka, "右手首"))), (180, none, none, none, none),
            (200, none, hand, none, none), (230, none, none, hand, none), (260, none, none, none, none),
        })
        {
            project.Apply(frame);
            Assert.Equal((frame, centre, foot, whole), (frame, luka.OutsideParents[Bone(luka, "センター")], luka.OutsideParents[Bone(luka, "左足ＩＫ")], luka.RootParent));
            Assert.Equal((mikuCentre, none), (miku.OutsideParents[Bone(miku, "センター")], miku.RootParent));
        }
    }

    /// <summary>
    /// The key at 430 switches physics off, the one at 460 on. In the recordings of physics_2 and physics_3 the bone leaves the physics from the
    /// key before, at 420, and gets back to it at 460.
    /// </summary>
    [Fact]
    public void PhysicsOff_FromTheKeyBefore_UntilTheOneThatEndsIt()
    {
        var luka = ProjectFiles.Load("physics_2").Models[0];
        var (hair, other) = (Bone(luka.Model, "肩髪１"), Bone(luka.Model, "センター"));
        foreach (var (frame, isOff) in new[]
            { (0, false), (400, false), (419.5f, false), (420, true), (425, true), (431, true), (440, true), (449.5f, true), (455, true),
              (459.5f, true), (460, false), (470, false), (999, false) })
        {
            luka.Motion.Apply(frame, luka.Model);
            Assert.Equal((isOff, false), (luka.Model.PhysicsOff[hair], luka.Model.PhysicsOff[other]));
        }
    }

    [Fact]
    public void Camera_TurnsMovesAndZooms()
    {
        var project = ProjectFiles.Load("camera");
        CameraValues At(float frame) => project.Camera.At(frame, Somewhere);

        Assert.Equal(new CameraValues(new Vector3(0, 10, 0), 45, Vector3.Zero, Angle(30), true), At(0));
        // MMD stores X the other way round: -30 looks down, so the camera stands above.
        Near(new Vector3(0, 10 + (45 * MathF.Sin(Angle(30))), -45 * MathF.Cos(Angle(30))), At(20).ToCamera(1).Position);
        Near(new Vector3(Angle(20), Angle(130), Angle(-60)), At(60).Rotation);
        Assert.Equal([30, 52.5f, 75, 42.5f, 10, 20, 30], new[] { 70, 80, 90, 95, 100, 105, 110 }.Select(f => MathF.Round(Degrees(At(f).FieldOfView), 3)));

        // The table: X, Y and Z have their own curves, then rotation, distance and view angle.
        foreach (var (after, x, y, z) in new[] { (0, 0, 0, 0), (10, 0.0020f, 0.9712f, 0.0632f), (15, 0.0088f, 0.9912f, 0.5f), (20, 0.0288f, 0.9980f, 0.9368f) })
        {
            Near(new Vector3(x * 10, 10 + (y * 10), z * 10), At(170 + after).Target, 0.001f);
            Assert.Equal((45, 0), (At(170 + after).Distance, At(170 + after).Rotation.Y));

            var later = At(200 + after);
            Near(new Vector3(10, 20, 10), later.Target);
            Assert.Equal(x * 90, Degrees(later.Rotation.Y), 0.01f);
            Assert.Equal(45 + (y * 20), later.Distance, 0.002f);
            Assert.Equal(30 + (z * 30), Degrees(later.FieldOfView), 0.003f);
        }

        Assert.Equal(-5, At(350).Distance);
        Assert.Equal(-5, At(9999).Distance);
    }

    [Fact]
    public void Camera_Cut_IsNotInterpolated()
    {
        var project = ProjectFiles.Load("camera");
        CameraValues At(float frame) => project.Camera.At(frame, Somewhere);

        Assert.Equal(At(150), At(150.5f));
        Assert.Equal(At(150), At(150.99f));
        Assert.Equal((20, new Vector3(0, 16, 0)), (At(151).Distance, At(151).Target));
        Assert.Equal(At(160), At(160.5f));
        Assert.NotEqual(At(160), At(161));
        Assert.NotEqual(At(170), At(171));
    }

    [Fact]
    public void Camera_WithoutPerspective()
    {
        var project = ProjectFiles.Load("camera");
        Assert.Equal([true, true, false, false, false, true], new[] { 110, 119.5f, 120, 130, 139.5f, 140 }.Select(f => project.Camera.At(f, Somewhere).IsPerspective));

        // At distance 45 the picture is 45 wide, and here half as high; the place does not depend on the depth, which grows by 0.0013.
        var camera = project.Camera.At(120, Somewhere).ToCamera(2);
        foreach (var depth in new[] { -20, 0, 300 })
        {
            var corner = Vector4.Transform(new Vector4(22.5f, 10 + 11.25f, depth, 1), camera.View * camera.Projection);
            Near(new Vector3(1, 1, (45 + depth) * 0.0013f), new Vector3(corner.X, corner.Y, corner.Z));
            Assert.Equal(1, corner.W);
        }

        // The matrices of the recording at 120 and 130.
        foreach (var (frame, across, up) in new[] { (120, 0.0444444455f, 0.0790123492f), (130, 0.0666666701f, 0.118518524f) })
        {
            var projection = project.Camera.At(frame, Somewhere).ToCamera(1280 / 720f).Projection;
            Assert.Equal(across, projection.M11, 0.0000001f);
            Assert.Equal(up, projection.M22, 0.0000001f);
            Assert.Equal((0.0013f, 0f, 0f, 1f), (projection.M33, projection.M34, projection.M43, projection.M44));
        }
    }

    /// <summary>The bone 右手首 and where the camera stands, from the recording of camera: it turns with the bone.</summary>
    [Fact]
    public void Camera_FollowsPlaceAndTurnOfABone()
    {
        var project = ProjectFiles.Load("camera");
        foreach (var (frame, bone, eye, forward, up) in new[]
        {
            (270, new Matrix4x4(0.64279f, 0.54168f, -0.54168f, 0, -0.54168f, 0.82139f, 0.17861f, 0, 0.54168f, 0.17861f, 0.82139f, 0, -2.19615f, 11.34413f, 1.87179f, 1),
                new Vector3(0.44202f, 17.17177f, -2.01133f), new Vector3(0.31000f, -0.20866f, 0.92756f), new Vector3(-0.49537f, 0.79727f, 0.34491f)),
            (300, new Matrix4x4(-0.17365f, 0.69636f, -0.69636f, 0, -0.69636f, 0.41318f, 0.58682f, 0, 0.69636f, 0.58682f, 0.41318f, 0, 6.37253f, 13.83152f, 1.38440f, 1),
                new Vector3(2.94331f, 15.69996f, 1.88382f), new Vector3(0.67223f, 0.57338f, 0.46833f), new Vector3(-0.72638f, 0.38854f, 0.56694f)),
            (330, new Matrix4x4(0.5f, -0.86603f, 0, 0, 0.86603f, 0.5f, 0, 0, 0, 0, 1, 0, -5.44456f, 17.67557f, 0.25202f, 1),
                new Vector3(-2.11417f, 22.60170f, 1.87737f), new Vector3(0.38933f, -0.15670f, 0.90767f), new Vector3(0.79226f, 0.55962f, -0.24321f)),
        })
        {
            var camera = project.Camera.At(frame, (_, _) => bone).ToCamera(1);
            Near(eye, camera.Position);
            Near(forward, new Vector3(camera.View.M13, camera.View.M23, camera.View.M33), 0.00005f);
            Near(up, new Vector3(camera.View.M12, camera.View.M22, camera.View.M32), 0.00005f);
        }

        // The place of the key says how far it stands away, not the distance, which is 45 here.
        Assert.Equal(4, project.Camera.At(270, Somewhere).Distance);

        // Before the key nothing follows, but place and turn are on their way. Between neighbouring frames there is nothing.
        Near(new Vector3(3, 6, -2), project.Camera.At(265, Somewhere).Target);
        Assert.Equal(45, project.Camera.At(265, Somewhere).Distance);
        Assert.Equal(project.Camera.At(330, Somewhere), project.Camera.At(330.5f, Somewhere));
        Near(new Vector3(0, 10, 0), project.Camera.At(331, Somewhere).Target);
    }

    /// <summary>The camera is taken apart into three angles again; that also works where it looks straight down.</summary>
    [Fact]
    public void Camera_FollowsABone_InAnyDirection()
    {
        var follow = new PmmBoneRef(0, 0);
        var model = ProjectFiles.Load("camera").Models[0].Model;
        var random = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            float Quarter() => i % 2 == 0 ? random.Next(-4, 5) * MathF.PI / 2 : (random.NextSingle() - 0.5f) * 7;
            var (angle, place) = (new Vector3(Quarter(), Quarter(), Quarter()), new Vector3(1, 2, -3));
            var bone = Matrix4x4.CreateFromYawPitchRoll(Quarter(), Quarter(), Quarter()) * Matrix4x4.CreateTranslation(4, 5, 6);
            var track = new ProjectCamera([new PmmCameraKey(0, -45, place, angle, follow, [.. new byte[24]], false, 30, false)], _ => new OutsideParent(model, 0));

            var view = track.At(0, (_, _) => bone).ToCamera(1).View;

            Assert.True(Matrix4x4.Invert(bone, out var back));
            var expected = back * Matrix4x4.CreateRotationY(angle.Y) * Matrix4x4.CreateRotationX(angle.X) * Matrix4x4.CreateRotationZ(angle.Z) * Matrix4x4.CreateTranslation(-place);
            Assert.True(Enumerable.Range(0, 16).Max(n => Math.Abs(view[n / 4, n % 4] - expected[n / 4, n % 4])) < 0.00001f, $"{angle}, {bone}");
        }
    }

    [Fact]
    public void Light_ChangesEvenly()
    {
        var light = ProjectFiles.Load("camera").Light;

        Near(new Vector3((0.602f + 1) / 2, (0.602f + 0.5f) / 2, 0.301f), light.At(15).Color);
        Assert.Equal((new Vector3(0, 0.25f, 1), Vector3.UnitX), (light.At(60).Color, light.At(60).Direction));
        Assert.Equal((new Vector3(0.602f), Vector3.UnitZ), (light.At(144.5f).Color, light.At(144.5f).Direction));
        Near(new Vector3(-0.25f, -0.25f, 0.5f), light.At(245).Direction);
        Near(Vector3.Normalize(new Vector3(-1, -1, 2)), light.At(245).ToLight().Direction);
        Assert.Equal(0.612372f, light.At(245).ToLight().Length, 0.00001f);
    }

    /// <summary>Half way between two opposite directions there is none.</summary>
    [Fact]
    public void Light_AlwaysHasADirection()
    {
        PmmLightKey Key(int frame, Vector3 direction) => new(frame, Vector3.One, direction, false);
        var light = new ProjectLight([Key(0, Vector3.UnitY), Key(10, -Vector3.UnitY)]);
        Assert.Equal([Vector3.UnitY, Vector3.UnitY, -Vector3.UnitY], new[] { 4, 5, 6 }.Select(f => light.At(f).ToLight().Direction));
        Near(new Vector3(-1, -2, 1) / MathF.Sqrt(6), new ProjectLight([Key(0, Vector3.Zero)]).At(3).ToLight().Direction);
        Near(new Vector3(-1, -2, 1) / MathF.Sqrt(6), new ProjectLight([]).At(3).ToLight().Direction);
    }

    [Fact]
    public void Accessory_MovesOnItsParent()
    {
        var project = ProjectFiles.Load("move_parent");
        var negi = Assert.Single(project.Accessories);
        var (miku, luka) = (project.Models[0].Model, project.Models[1].Model);
        var hand = Bone(miku, "左手首");
        AccessoryValues At(float frame) => negi.At(frame, Somewhere);

        Assert.Equal("negi.x", Path.GetFileName(negi.File));
        Assert.Equal(Matrix4x4.CreateScale(10), At(0).World);
        // 90 degrees about X: up becomes forward (left-handed), 5 above the ground, ten times the size.
        Near(new Vector3(0, 5, 10), Vector3.Transform(Vector3.UnitY, At(20).World));
        // In MMD's recording place and turn stay as in the last key; only size and transparency go to the next one.
        Assert.Equal((Vector3.Zero, Vector3.Zero), (At(10).Position, At(19.5f).Turn));
        Assert.Equal((2, 1.5f), (At(40).Size, At(30).Size));
        Near(new Vector3(Angle(90), 0, 0), At(30).Turn);
        Near(new Vector3(Angle(30), Angle(50), Angle(70)), At(40).Turn);

        // The same on the way to another parent.
        Assert.Equal((OutsideParent.None, new Vector3(0, 5, 0), 1.5f), (At(50).Parent, At(50).World.Translation, At(50).Size));
        Assert.Equal(new OutsideParent(miku, hand), At(60).Parent);
        Near(Somewhere(miku, hand).Translation, At(60).World.Translation);
        Near(Vector3.Transform(new Vector3(1, 2, 3), Somewhere(miku, hand)), At(90).World.Translation);
        Assert.Equal((15, luka), (MathF.Round(new Vector3(At(90).World.M11, At(90).World.M12, At(90).World.M13).Length(), 3), At(120).Parent.Model));

        Assert.Equal([1, 0.75f, 0.5f, 0.75f, 1, 0.5f, 0, 1], new[] { 60, 75, 90, 105, 120, 135, 150, 170 }.Select(f => MathF.Round(At(f).Opacity, 5)));
        Assert.Equal([true, true, false, false, true], new[] { 0, 169.5f, 170, 189.5f, 190 }.Select(f => At(f).IsVisible));
        Assert.Equal(new Vector3(0, 10, 0), At(300).World.Translation);
    }

    [Fact]
    public void Gravity_ChangesEvenly_NoiseToo()
    {
        var gravity = ProjectFiles.Load("physics_1").Gravity;
        Assert.Equal(9.8f, gravity.At(0).Strength);
        Assert.Equal((9.8f + 30) / 2, gravity.At(165).Strength, 0.0001f);
        Near(new Vector3(0.5f, -0.5f, 0), gravity.At(195).Direction);
        Near(Vector3.UnitY, gravity.At(240).Direction);
        Assert.Equal((9.8f, -Vector3.UnitY, null), (gravity.At(480).Strength, gravity.At(480).Direction, gravity.At(480).Noise));

        PmmGravityKey Key(int frame, bool uses, int noise) => new(frame, uses, noise, 9.8f, -Vector3.UnitY, false);
        var noisy = new ProjectGravity([Key(0, true, 10), Key(10, true, 50), Key(20, false, 50)]);
        Assert.Equal([10, 46, 50, 50, null], new[] { 0, 9, 10, 19, 20 }.Select(f => noisy.At(f).Noise));
        Assert.Equal(new GravityValues(9.8f, -Vector3.UnitY, null), new ProjectGravity([]).At(0));
    }

    [Fact]
    public void SelfShadow_Holds()
    {
        var shadow = new ProjectSelfShadow([new(0, 1, 0.01f, false), new(10, 0, 0.05f, false), new(20, 2, 0.05f, false), new(30, 9, 0.05f, false)]);
        Assert.Equal(
            [(ShadowMode.Mode1, 0.01f), (ShadowMode.Mode1, 0.01f), (ShadowMode.Off, 0.05f), (ShadowMode.Mode2, 0.05f), (ShadowMode.Mode1, 0.05f)],
            new[] { -1, 9.5f, 10, 20, 30 }.Select(f => (shadow.At(f).Mode, shadow.At(f).Distance)));
    }

    /// <summary>Every value of a frame, as bits.</summary>
    private static List<int> Everything(Project project, float frame)
    {
        project.Apply(frame);
        var values = new List<float>();
        void Add(Vector3 v) => values.AddRange([v.X, v.Y, v.Z]);
        foreach (var model in project.Models.Select(m => m.Model))
        {
            foreach (var move in model.Moves) Add(move);
            foreach (var turn in model.Rotations) values.AddRange([turn.X, turn.Y, turn.Z, turn.W]);
            foreach (var isOn in model.IkOn) values.Add(isOn ? 1 : 0);
            foreach (var isOff in model.PhysicsOff) values.Add(isOff ? 1 : 0);
            foreach (var parent in model.OutsideParents) values.Add(parent.Bone + (parent.Model?.Data.Bones.Length ?? 0));
            values.AddRange(model.Morphs);
            values.AddRange([model.Visible ? 1 : 0, model.RootParent.Bone]);
        }

        var camera = project.Camera.At(frame, Somewhere);
        Add(camera.Target);
        Add(camera.Rotation);
        values.AddRange([camera.Distance, camera.FieldOfView, camera.IsPerspective ? 1 : 0]);
        Add(project.Light.At(frame).Color);
        Add(project.Light.At(frame).Direction);
        Add(project.Gravity.At(frame).Direction);
        values.AddRange([project.Gravity.At(frame).Strength, project.SelfShadow.At(frame).Distance]);
        foreach (var accessory in project.Accessories)
        {
            var at = accessory.At(frame, Somewhere);
            values.AddRange([at.World.M11, at.World.M23, at.World.M31, at.World.M41, at.World.M42, at.World.M43, at.Opacity, at.IsVisible ? 1 : 0]);
        }

        return [.. values.Select(BitConverter.SingleToInt32Bits)];
    }

    [Theory]
    [InlineData("move_basic")]
    [InlineData("move_parent")]
    [InlineData("camera")]
    [InlineData("physics_2")]
    [InlineData("sample2")]
    public void Jumping_GivesTheSameAsPlaying(string name)
    {
        var project = ProjectFiles.Load(name);
        var last = project.LastFrame;
        var played = Enumerable.Range(0, (2 * last) + 20).Select(i => Everything(project, i / 2f)).ToList();

        Assert.True(played.Distinct(EqualityComparer<List<int>>.Create((a, b) => a!.SequenceEqual(b!), _ => 0)).Count() > 100);
        Assert.All(played, values => Assert.DoesNotContain(values, v => !float.IsFinite(BitConverter.Int32BitsToSingle(v))));
        var random = new Random(3);
        var order = Enumerable.Range(0, played.Count).Reverse().Concat(Enumerable.Range(0, 1000).Select(_ => random.Next(played.Count)));
        Assert.All(order, i => Assert.Equal(played[i], Everything(project, i / 2f)));
        Assert.Equal(played[0], Everything(project, float.NaN));
        Assert.Equal(played[0], Everything(project, -100));
        Assert.Equal(played[^1], Everything(project, float.PositiveInfinity));
    }

    /// <summary>
    /// The frames that <see cref="MmdAssumptions"/> names must tell its assumptions from what MMD could do instead; otherwise a
    /// recording would seem to confirm them. The alternatives are calculated here from the values of the keys.
    /// </summary>
    [Fact]
    public void NamedFrames_TellTheAlternativesApart()
    {
        var camera = ProjectFiles.Load("camera");
        CameraValues At(float frame) => camera.Camera.At(frame, Somewhere);

        // View angles that are no whole numbers.
        Assert.All([80, 95, 210], f => Assert.True(Math.Abs(Degrees(At(f).FieldOfView) - MathF.Round(Degrees(At(f).FieldOfView))) > 0.05f));

        // Without perspective: the size by the distance is not the one by the view angle, and holds on both sides of a key.
        Assert.All([120, 125, 130, 135], f =>
        {
            var byAngle = 2 * At(f).Distance * MathF.Tan(At(f).FieldOfView / 2);
            Assert.True(MathF.Abs(byAngle - (MmdAssumptions.OrthographicWidth(At(f).Distance) * 9 / 16)) > 0.5f);
        });
        Assert.Equal([true, false], new[] { 115, 135 }.Select(f => At(f).IsPerspective));

        // Three turns at once: another order or sign of Z looks elsewhere or stands otherwise.
        var turn = At(60).Rotation;
        var ours = MmdAssumptions.CameraTurn(turn);
        var (x, y, z) = (Matrix4x4.CreateRotationX(turn.X), Matrix4x4.CreateRotationY(-turn.Y), Matrix4x4.CreateRotationZ(-turn.Z));
        Assert.All([Matrix4x4.Transpose(z) * x * y, x * z * y, z * y * x, y * x * z, x * y * z, y * z * x], other => Assert.True(Far(ours, other)));
        static bool Far(Matrix4x4 a, Matrix4x4 b) => Enumerable.Range(0, 16).Max(i => Math.Abs(a[i / 4, i % 4] - b[i / 4, i % 4])) > 0.1f;

        // A light whose length is not 1, and a mixture of two that is not a turn at even speed.
        Assert.All([0, 245, 260], f => Assert.True(Math.Abs(camera.Light.At(f).Direction.Length() - 1) > 0.2f));
        var middle = Vector3.Normalize(camera.Light.At(245).Direction);
        Assert.True((middle - Vector3.Normalize(Vector3.UnitZ + Vector3.Normalize(new Vector3(-1, -1, 0)))).Length() > 0.1f);

        // Transparency between whole percents.
        var negi = ProjectFiles.Load("move_parent").Accessories[0];
        Assert.True(Math.Abs((negi.At(76, Somewhere).Opacity * 100) - MathF.Round(negi.At(76, Somewhere).Opacity * 100)) > 0.2f);

        // Gravity that already points aside, or still down: hair shows that, which more of the same direction would not.
        var gravity = ProjectFiles.Load("physics_1").Gravity;
        Assert.Equal((-Vector3.UnitY, Vector3.UnitX), (gravity.At(180).Direction, gravity.At(210).Direction));

        // Keys on neighbouring frames, for what is between them.
        var basic = ProjectFiles.Load("move_basic").Models[0].Source;
        int[] Frames(int bone) => [.. basic.Bones[bone].Select(k => k.Frame)];
        Assert.Superset(new HashSet<int> { 240, 241, 242 }, Frames(basic.BoneNames.IndexOf("右足ＩＫ")).ToHashSet());
        Assert.Superset(new HashSet<int> { 40, 41, 42 }, basic.Morphs[basic.MorphNames.IndexOf("あ")].Select(k => k.Frame).ToHashSet());
        Assert.Superset(new HashSet<int> { 60, 61 }, camera.Document.Light.Select(k => k.Frame).ToHashSet());

        // The self shadow: only its range changes from 310 to 330, only its mode from 340 on, and all else stands still.
        var shadow = ProjectFiles.Load("move_basic").SelfShadow;
        Assert.True(shadow.At(330).Distance > 5 * shadow.At(310).Distance);
        Assert.Equal([ShadowMode.Mode1, ShadowMode.Mode1, ShadowMode.Mode1, ShadowMode.Mode2, ShadowMode.Off], new[] { 310, 330, 340, 360, 380 }.Select(f => shadow.At(f).Mode));
        Assert.Equal([shadow.At(310).Distance, shadow.At(310).Distance, shadow.At(310).Distance], new[] { 340, 360, 380 }.Select(f => shadow.At(f).Distance));
        Assert.All(basic.Bones.SelectMany(k => k).Select(k => k.Frame).Concat(basic.Morphs.SelectMany(k => k).Select(k => k.Frame)), f => Assert.InRange(f, 0, 300));
    }

    private static float Evaluate(Project project, float frame, BoneWorldSource bones)
    {
        project.Apply(frame);
        var sum = project.Camera.At(frame, bones).Distance + project.Light.At(frame).Color.X + project.Gravity.At(frame).Strength + project.SelfShadow.At(frame).Distance;
        foreach (var accessory in project.Accessories)
        {
            sum += accessory.At(frame, bones).World.M11;
        }

        return sum;
    }

    [Theory]
    [InlineData("move_parent")]
    [InlineData("sample1")]
    [InlineData("sample2")]
    [InlineData("sample3")]
    public void WholeProject_AllocatesNothing_AndIsFast(string name)
    {
        var project = ProjectFiles.Load(name);
        BoneWorldSource bones = Somewhere;
        var last = project.LastFrame;
        for (var i = 0; i < 3; i++)
        {
            for (var frame = 0; frame <= last; frame++) Evaluate(project, frame, bones);
        }

        // A collection caused by a test on another thread adds up to 8 KB to the count of this one, although nothing was allocated.
        // What a frame really allocates it allocates each time; so for every frame the least of all rounds counts.
        var allocated = new long[last + 1];
        Array.Fill(allocated, long.MaxValue);
        for (var i = 0; i < 8; i++)
        {
            for (var frame = 0; frame <= last; frame++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                Evaluate(project, frame, bones);
                allocated[frame] = Math.Min(allocated[frame], GC.GetAllocatedBytesForCurrentThread() - before);
            }

        }

        // The time that this thread was at work, not the time that passed: that depends on what else the PC does. It is counted in
        // steps of 16 ms, so it needs many frames. When all processors are busy it still takes longer, for a while; so the best of several runs counts.
        var each = double.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var frames = 0;
            var begin = ThreadTime();
            while (frames < 1500)
            {
                for (var frame = 0; frame <= last; frame++, frames++) Evaluate(project, frame, bones);
            }

            each = Math.Min(each, (ThreadTime() - begin).TotalMilliseconds / frames);
        }

        Assert.All(allocated, bytes => Assert.Equal(0, bytes));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{name}: {project.Models.Length} models, {project.Models.Sum(m => m.Model.Data.Bones.Length)} bones, {last + 1} frames, {each * 1000:F0} µs of work per frame");
        Assert.InRange(each, 0, 0.25);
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
