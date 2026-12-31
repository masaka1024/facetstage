using System.Drawing;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Which bone the mouse means, and what a drag does to it. What MMD made of the same drags is compared in <see cref="MmdDragTests"/>.</summary>
public sealed class PickingTests
{
    private const BoneFlags Usual = BoneFlags.Rotatable | BoneFlags.Movable | BoneFlags.Visible | BoneFlags.Operable;
    private const int Width = 1280, Height = 720;

    private static Bone Bone(string name, Vector3 position, BoneFlags flags = Usual, int parent = -1) => new() { Name = name, Position = position, Flags = flags, Parent = parent };

    /// <summary>A model at rest, seen from the front. In the project its bones stand the other way round, as the two orders need not be the same.</summary>
    private static PoseState Pose(params Bone[] bones)
    {
        var data = new ModelData { Bones = bones };
        var pose = new SceneModel(data);
        pose.SolveAll();
        var worlds = pose.Worlds.ToArray();
        return new PoseState(ModelEdits.NewProject(), 0, new Camera(new Vector3(0, 10, 0), 45, Vector3.Zero, MathF.PI / 6, (float)Width / Height), Width, Height,
            [new ModelPose(3, data, true, [.. Enumerable.Range(0, bones.Length).Reverse()], [.. worlds], [.. bones.Select(_ => ((Vector3, Quaternion)?)null)], [.. bones.Select(_ => Matrix4x4.Identity)])]);
    }

    /// <summary>By the angle of view alone: half the height is seen under 15 degrees.</summary>
    private static Vector2 Seen(Vector3 place)
    {
        var perUnit = Height / 2 / MathF.Tan(MathF.PI / 12) / (45 + place.Z);
        return new Vector2((Width / 2) + (place.X * perUnit), (Height / 2) - ((place.Y - 10) * perUnit));
    }

    [Fact]
    public void Pick_Nearest()
    {
        var (left, right) = (new Vector3(-1, 12, 0), new Vector3(1, 12, 5));
        var pose = Pose(Bone("a", left), Bone("b", right));
        Assert.Equal(1, BonePicking.Find(pose, 3, Seen(left), 8));
        Assert.Equal(0, BonePicking.Find(pose, 3, Seen(right), 8));
        Assert.Equal(1, BonePicking.Find(pose, 3, Vector2.Lerp(Seen(left), Seen(right), 0.4f), 100));
        Assert.Equal(0, BonePicking.Find(pose, 3, Vector2.Lerp(Seen(left), Seen(right), 0.6f), 100));
        Assert.Equal(1, BonePicking.Find(pose, 3, Seen(left) + new Vector2(0, 7.9f), 8));
        Assert.Null(BonePicking.Find(pose, 3, Seen(left) + new Vector2(0, 8.1f), 8));
        Assert.Null(BonePicking.Find(pose, 0, Seen(left), 8));
    }

    [Fact]
    public void Pick_HiddenBone_IsSkipped()
    {
        var place = new Vector3(0, 12, 0);
        var pose = Pose(Bone("a", place, Usual & ~BoneFlags.Visible), Bone("b", place, Usual & ~BoneFlags.Operable), Bone("c", place + new Vector3(0.1f, 0, 0)));
        Assert.Equal(0, BonePicking.Find(pose, 3, Seen(place), 8));
        Assert.Equal([0], BonePicking.Inside(pose, 3, new RectangleF(0, 0, Width, Height)));

        // One that the file of the model has no more, and one behind the camera, which would be seen upside down.
        Assert.Null(BonePicking.Find(pose with { Models = [pose.Models[0] with { Places = [-1, 1, 0] }] }, 3, Seen(place), 8));
        Assert.Null(BonePicking.Find(Pose(Bone("a", new Vector3(0, 10, -60))), 3, new Vector2(Width / 2, Height / 2), 8));
    }

    /// <summary>Without perspective too: what is not drawn cannot be meant.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pick_BehindTheCamera_IsSkipped(bool isPerspective)
    {
        var camera = new Camera(new Vector3(0, 10, 0), 45, Vector3.Zero, MathF.PI / 6, (float)Width / Height, isPerspective);
        var middle = new Vector2(Width / 2, Height / 2);
        var behind = Pose(Bone("a", new Vector3(0, 10, -60))) with { Camera = camera };
        Assert.Null(BonePicking.Find(behind, 3, middle, 8));
        Assert.Empty(BonePicking.Inside(behind, 3, new RectangleF(0, 0, Width, Height)));
        Assert.Equal(0, BonePicking.Find(Pose(Bone("a", new Vector3(0, 10, -40))) with { Camera = camera }, 3, middle, 8));
    }

    [Fact]
    public void Pick_FrontOfTwo()
    {
        var (near, far) = (new Vector3(0, 10, -4), new Vector3(0, 10, 3));
        Assert.Equal(1, BonePicking.Find(Pose(Bone("near", near), Bone("far", far)), 3, Seen(near) + new Vector2(3, 0), 8));
        Assert.Equal(0, BonePicking.Find(Pose(Bone("far", far), Bone("near", near)), 3, Seen(near) + new Vector2(3, 0), 8));
    }

    [Fact]
    public void Inside_IsWhatTheRectangleHolds()
    {
        Vector3[] places = [new(-3, 12, 0), new(0, 10, 0), new(3, 8, 0)];
        var pose = Pose([.. places.Select((place, i) => Bone($"{i}", place))]);
        var (from, to) = (Seen(places[0]), Seen(places[1]));
        Assert.Equal([1, 2], BonePicking.Inside(pose, 3, RectangleF.FromLTRB(from.X - 1, from.Y - 1, to.X + 1, to.Y + 1)));
        Assert.Equal([1], BonePicking.Inside(pose, 3, RectangleF.FromLTRB(from.X + 1, from.Y - 1, to.X + 1, to.Y + 1)));
        Assert.Empty(BonePicking.Inside(pose, 3, new RectangleF(0, 0, 1, 1)));
    }

    private static BoneDragStart Start(Quaternion turn, Matrix4x4? parent = null, Vector3? axis = null) => new(new Vector3(1, 2, 3), turn, parent ?? Matrix4x4.Identity, axis);

    private static void IsTurned(Quaternion expected, Quaternion actual)
    {
        actual = Quaternion.Dot(expected, actual) < 0 ? -actual : actual;
        Assert.True((expected - actual).Length() < 1e-5f, $"expected {expected}, actual {actual}");
    }

    [Fact]
    public void Drag_Global_And_Local()
    {
        // The bone looks to the side: its own X points along -Z of the model.
        var side = BoneModels.Around(Vector3.UnitY, 90);
        var start = Start(side);
        BoneModels.Near(start.Move + new Vector3(0.5f, 0, 0), BoneDrag.Apply(start, DragAxis.MoveX, 10, DragSpace.Global).Move);
        BoneModels.Near(start.Move + new Vector3(0, 0.5f, 0), BoneDrag.Apply(start, DragAxis.MoveY, 10, DragSpace.Global).Move);
        BoneModels.Near(start.Move - new Vector3(0, 0, 0.5f), BoneDrag.Apply(start, DragAxis.MoveZ, 10, DragSpace.Global).Move);
        BoneModels.Near(start.Move + (BoneModels.Turned(Vector3.UnitX, Vector3.UnitY, 90) * 0.5f), BoneDrag.Apply(start, DragAxis.MoveX, 10, DragSpace.Local).Move);
        Assert.Equal(side, BoneDrag.Apply(start, DragAxis.MoveX, 10, DragSpace.Local).Turn);

        var about = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.1f);
        IsTurned(about * side, BoneDrag.Apply(start, DragAxis.TurnX, 10, DragSpace.Global).Turn);
        IsTurned(side * about, BoneDrag.Apply(start, DragAxis.TurnX, 10, DragSpace.Local).Turn);
        IsTurned(side * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.1f), BoneDrag.Apply(start, DragAxis.TurnZ, 10, DragSpace.Local).Turn);
        Assert.Equal(start.Move, BoneDrag.Apply(start, DragAxis.TurnX, 10, DragSpace.Global).Move);
        Assert.Equal((start.Move, start.Turn), BoneDrag.Apply(start, DragAxis.TurnX, 0, DragSpace.Global));
    }

    [Fact]
    public void Drag_FixedAxis_StaysOnIt()
    {
        var axis = Vector3.Normalize(new Vector3(0.8f, -0.6f, 0));
        var before = Quaternion.CreateFromAxisAngle(axis, 0.3f);
        var start = Start(before, Matrix4x4.CreateRotationX(1), axis);
        var expected = Quaternion.CreateFromAxisAngle(axis, 0.5f);
        foreach (var space in Enum.GetValues<DragSpace>())
        {
            Assert.All([DragAxis.TurnX, DragAxis.TurnY, DragAxis.TurnZ], turn => IsTurned(expected, BoneDrag.Apply(start, turn, 20, space).Turn));
        }

        IsTurned(expected, BoneDrag.Turn(start, Vector3.UnitZ, 0.2f));
        IsTurned(Quaternion.CreateFromAxisAngle(axis, 0.1f), BoneDrag.Turn(start, Vector3.UnitZ, -0.2f));
    }

    /// <summary>What the model hangs on is turned and elsewhere: "global" and the picture still mean the axes of the scene.</summary>
    [Fact]
    public void Drag_UnderOuterParent()
    {
        var parent = Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 20, 30);
        var start = Start(BoneModels.Around(Vector3.UnitZ, 40), parent);
        var before = World(start.Move, start.Turn);

        var moved = BoneDrag.Apply(start, DragAxis.MoveX, 10, DragSpace.Global).Move;
        BoneModels.Near(before.Translation + new Vector3(0.5f, 0, 0), World(moved, start.Turn).Translation);
        BoneModels.Near(before.Translation + new Vector3(0, 0, 0.7f), World(BoneDrag.Move(start, new Vector3(0, 0, 0.7f)), start.Turn).Translation);

        foreach (var turn in new[] { BoneDrag.Apply(start, DragAxis.TurnX, 10, DragSpace.Global).Turn, BoneDrag.Turn(start, Vector3.UnitX, 0.1f) })
        {
            var after = World(start.Move, turn);
            BoneModels.Near(BoneModels.Turned(BoneModels.Direction(before, Vector3.UnitY), Vector3.UnitX, 0.1 * 180 / Math.PI), BoneModels.Direction(after, Vector3.UnitY));
        }

        // Local is the same wherever the bone hangs.
        IsTurned(start.Turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.1f), BoneDrag.Apply(start, DragAxis.TurnX, 10, DragSpace.Local).Turn);

        Matrix4x4 World(Vector3 move, Quaternion turn) => Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(move) * parent;
    }

    [Fact]
    public void Drag_ShiftAndCtrl()
    {
        Assert.Equal(1, BoneDrag.Factor(shift: false, ctrl: false));
        Assert.Equal(10, BoneDrag.Factor(shift: true, ctrl: false));
        Assert.Equal(0.1f, BoneDrag.Factor(shift: false, ctrl: true));
        Assert.Equal(1, BoneDrag.Factor(shift: true, ctrl: true));
    }

    /// <summary>A point under the mouse stays there while it goes along the picture.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Units_KeepTheBoneUnderTheMouse(bool isPerspective)
    {
        var camera = new Camera(new Vector3(1, 2, 3), 45, new Vector3(0.3f, 0.7f, 0.2f), MathF.PI / 6, (float)Width / Height, isPerspective);
        var place = new Vector3(4, 1, -7);
        var right = new Vector3(camera.View.M11, camera.View.M21, camera.View.M31);
        var moved = place + (right * 50 * BoneDrag.UnitsPerPixel(camera, place, Height));
        Assert.Equal(50, (Pixel(moved) - Pixel(place)).X, 2);
        Assert.Equal(0, (Pixel(moved) - Pixel(place)).Y, 2);

        Vector2 Pixel(Vector3 point)
        {
            var clip = Vector4.Transform(point, camera.View * camera.Projection);
            return new Vector2(clip.X / clip.W * Width / 2, clip.Y / clip.W * Height / 2);
        }
    }

    [Fact]
    public void Axes_AreThoseOfTheFile_OrOfTheArm()
    {
        var written = Bone("左腕", default, Usual | BoneFlags.LocalAxis);
        (written.LocalAxisX, written.LocalAxisZ) = (Vector3.UnitY, Vector3.UnitZ);
        var arm = Bone("左腕", default, Usual | BoneFlags.TailIsBone);
        arm.TailBone = 3;
        var model = new ModelData { Bones = [written, arm, Bone("頭", default), Bone("左ひじ", new Vector3(3, -4, 2))] };
        BoneModels.Near(Vector3.UnitY, BoneModels.Direction(BoneAxes.Of(model, 0), Vector3.UnitX));
        BoneModels.Near(-Vector3.UnitX, BoneModels.Direction(BoneAxes.Of(model, 0), Vector3.UnitY));
        BoneModels.Near(new Vector3(0.6f, -0.8f, 0), BoneModels.Direction(BoneAxes.Of(model, 1), Vector3.UnitX));
        BoneModels.Near(new Vector3(0.8f, 0.6f, 0), BoneModels.Direction(BoneAxes.Of(model, 1), Vector3.UnitY));
        BoneModels.Near(Vector3.UnitZ, BoneModels.Direction(BoneAxes.Of(model, 1), Vector3.UnitZ));
        Assert.Equal(Matrix4x4.Identity, BoneAxes.Of(model, 2));
    }
}
