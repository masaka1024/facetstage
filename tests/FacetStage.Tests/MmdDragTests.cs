using System.Globalization;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The drags in the picture that were recorded with MMD, done here to the project before each. Pixels are MMD's: those of the screen divided by its scaling, 1.25.</summary>
public sealed class MmdDragTests
{
    private const float Limit = 0.001f;

    /// <summary>
    /// What a pixel moved the circle, as a height of the picture: the size of MMD's window was not written down. The first drag to the right and the first one upwards say it, for the
    /// window of mouse_free; the same drag of mouse_far, in a window of its own, for that one. All others there are compared with it.
    /// </summary>
    private const float FreeAcross = 772.8184f, FreeUp = 736.0177f, FarAcross = 753.5589f;

    /// <summary>Of the keys that were held in the last piece of a camera drag.</summary>
    private float _factor = 1;

    /// <summary>
    /// The way of the mouse on the screen, right and up, goes through what the window uses: <see cref="BoneHold"/>. What says nothing about the amounts, as it was taken from the recording
    /// itself: the sizes of the window, so the lengths of mouse_free/after, after_2 and mouse_far/after_4, of which only the directions are compared; and the whole pixel more that
    /// mouse_free/after_5 and mouse_local/after_10 have. Those that go only across show that this does nothing. mouse_free/after_3 and after_4, the middle of the ring, do not get
    /// as far as here: MainFormTests has them.
    /// </summary>
    private static readonly Dictionary<string, Func<Hand, PmmDocument>> Drags = new()
    {
        ["mouse_icons/after"] = hand => hand.Icon(hand.Icon(hand.Icon(hand.Before, DragAxis.MoveX, 40), DragAxis.MoveY, 60), DragAxis.MoveZ, 80),
        ["mouse_icons/after_2"] = hand => hand.Icon(hand.Before, DragAxis.TurnX, 40),
        ["mouse_icons/after_3"] = hand => hand.Icon(hand.Before, DragAxis.TurnY, 60),
        ["mouse_icons/after_4"] = hand => hand.Icon(hand.Before, DragAxis.TurnZ, 0, right: 80),
        ["mouse_icons/after_5"] = hand => hand.Icon(hand.Before, DragAxis.MoveX, 40, DragSpace.Local),

        ["mouse_free/after"] = hand => hand.Handle(PicturePart.Circle, 100, 0, FreeAcross),
        ["mouse_free/after_2"] = hand => hand.Handle(PicturePart.Circle, 0, 60, FreeUp),

        // 50 of the screen are 40 of MMD, if both ends are on whole ones; from between two it can be one more, and here it was.
        ["mouse_free/after_5"] = hand => hand.Handle(PicturePart.RedBar, 0, 51.25f),
        ["mouse_free/after_6"] = hand => hand.Handle(PicturePart.RedBar, 50, 0),
        ["mouse_free/after_7"] = hand => hand.Handle(PicturePart.BlueBar, 0, 50),
        ["mouse_free/after_8"] = hand => hand.Handle(PicturePart.BlueBar, 50, 0),

        // From 51 beside the middle, which is 40 whole ones of MMD, 50 up.
        ["mouse_free/after_9"] = hand => hand.Handle(PicturePart.Ring, 0, 50),
        ["mouse_free/after_10"] = hand => hand.Handle(PicturePart.RedArrow, 50, 50, FreeAcross),
        ["mouse_free/after_11"] = hand => hand.Handle(PicturePart.GreenArrow, 50, -50, FreeUp),

        ["mouse_local/after"] = hand => hand.Icon(hand.Before, DragAxis.TurnX, 40, DragSpace.Local),
        ["mouse_local/after_2"] = hand => hand.Icon(hand.Before, DragAxis.TurnY, 40, DragSpace.Local),
        ["mouse_local/after_3"] = hand => hand.Icon(hand.Before, DragAxis.TurnZ, 40, DragSpace.Local),
        ["mouse_local/after_4"] = hand => hand.Handle(PicturePart.BlueBar, 100, 0),
        ["mouse_local/after_5"] = hand => hand.Handle(PicturePart.RedBar, 0, 60),
        ["mouse_local/after_6"] = hand => hand.Icon(hand.Before, DragAxis.TurnX, 40, DragSpace.Local),
        ["mouse_local/after_7"] = hand => hand.Icon(hand.Before, DragAxis.TurnY, 40, DragSpace.Local),
        ["mouse_local/after_8"] = hand => hand.Icon(hand.Before, DragAxis.TurnZ, 40, DragSpace.Local),
        ["mouse_local/after_9"] = hand => hand.Handle(PicturePart.BlueBar, 100, 0),

        // One more of MMD's than 60 are, as above.
        ["mouse_local/after_10"] = hand => hand.Handle(PicturePart.RedBar, 0, 61.25f),

        ["mouse_far/after_3"] = hand => hand.Icon(hand.Before, DragAxis.MoveX, 40, DragSpace.Local),
        ["mouse_far/after_4"] = hand => hand.Handle(PicturePart.Circle, 100, 0, FarAcross),
    };

    public static TheoryData<string> Names => [.. Drags.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void Drag_AmountMatchesMmd(string name)
    {
        var (folder, file) = (name.Split('/')[0], name.Split('/')[1]);
        var recording = EditRecordings.Get(folder);
        var after = recording.Project(file);
        var bone = after.Models[0].Now.Bones.IndexOf(after.Models[0].Now.Bones.Single(b => b.IsSelected));

        var made = Drags[name](new Hand(recording, FileBefore(folder, file), after, bone));

        var (expected, got) = (after.Models[0].Now.Bones[bone], made.Models[0].Now.Bones[bone]);
        var (move, turn) = (Largest((expected.Move - got.Move).AsVector4()), Largest((expected.Turn - (Quaternion.Dot(expected.Turn, got.Turn) < 0 ? -got.Turn : got.Turn)).AsVector4()));
        TestContext.Current.TestOutputHelper!.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"| {name} | {after.Models[0].BoneNames[bone].Text} | {expected.Move:0.0000} {expected.Turn.AsVector4():0.0000} | {got.Move:0.0000} {got.Turn.AsVector4():0.0000} | {move:0.000000} | {turn:0.000000} |"));
        Assert.True(move <= Limit && turn <= Limit, $"{name}: {move} {turn}");
        for (var i = 0; i < made.Models[0].Now.Bones.Length; i++)
        {
            Assert.True(i == bone || made.Models[0].Now.Bones[i].Turn == after.Models[0].Now.Bones[i].Turn, $"{after.Models[0].BoneNames[i].Text} has changed too.");
        }

        static float Largest(Vector4 v) => Math.Max(Math.Max(Math.Abs(v.X), Math.Abs(v.Y)), Math.Max(Math.Abs(v.Z), Math.Abs(v.W)));
    }

    /// <summary>Each drag goes on from the save before it that was not left out.</summary>
    private static string FileBefore(string folder, string file) => (folder, file) switch
    {
        (_, "after") => "before",
        (_, "after_2") or ("mouse_far", "after_3") => "after",
        _ => $"after_{int.Parse(file[6..], CultureInfo.InvariantCulture) - 1}",
    };

    /// <summary>Wherever the camera is held: amounts per pixel, and turned views of MMD.</summary>
    private sealed class Hand(EditRecording recording, string before, PmmDocument after, int bone)
    {
        private const float Scaling = 1.25f;
        private static readonly Vector2 Middle = new(500, 400);

        private readonly PoseState _pose = PoseOf(recording.PathOf(before + ".pmm"), after);

        public PmmDocument Before { get; } = KeySelection.Bones(recording.Project(before), 0, [bone], SelectMode.Only);

        public PmmDocument Icon(PmmDocument document, DragAxis axis, float up, DragSpace space = DragSpace.Global, float right = 0) =>
            BoneHold.Icon(Take(document, axis <= DragAxis.MoveZ), axis, space, Middle, Scaling).To(Middle + new Vector2(right, -up), default)(document);

        /// <param name="height">Of the picture, in MMD's pixels.</param>
        public PmmDocument Handle(PicturePart part, float right, float up, float height = 1)
        {
            var place = _pose.Models[0].Worlds[_pose.Models[0].Places[bone]].Translation;
            var from = part == PicturePart.Ring ? Middle + new Vector2(50, 0) : Middle;
            var bones = Take(Before, part is PicturePart.Circle or PicturePart.RedArrow or PicturePart.GreenArrow);
            return BoneHold.Handle(bones, part, _pose.Camera, place, height * Scaling, Middle, from, Scaling).To(from + new Vector2(right, -up), default)(Before);
        }

        private BoneDrags Take(PmmDocument document, bool moves) => BoneDrags.Take(document, _pose, 0, moves)!;

        private static PoseState PoseOf(string file, PmmDocument after)
        {
            var project = FacetStage.Scene.Project.Load(file, new AssetLocator(PmmFiles.Recording, file));
            Assert.Empty(project.Warnings);
            var frame = project.Document.Settings.CurrentFrame;
            project.Solve(frame, PoseSource.Now);

            // While a model is edited MMD writes the eye in another way, from the middle of the scene, and its distance then in that; with it each distance was 45 or 90.
            var now = after.CameraNow;
            var camera = new Camera(now.Position, now.Eye.Z < -80 ? 90 : 45, new Vector3(-now.Angle.X, now.Angle.Y, now.Angle.Z), MathF.PI / 6, 16f / 9);
            var keeper = new PoseKeeper();
            keeper.Take(project, new FrameState { Camera = camera, Light = new Light(-Vector3.UnitY, Vector3.One), Objects = [], Width = 1280, Height = 720 }, frame, 1);
            return keeper.Pose!;
        }
    }

    [Fact]
    public void Camera_GoesAsInMmd()
    {
        var recording = EditRecordings.Get("mouse_camera");
        var file = recording.PathOf("ドラッグ.txt");
        Assert.SkipUnless(File.Exists(file), "「mouse_camera」の ドラッグ.txt がありません。");
        CameraValues? view = null;
        (int Button, int Held, int X, int Y)? from = null;
        var drags = 0;
        foreach (var line in File.ReadLines(file).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Length > 1))
        {
            if (Array.IndexOf(line, "values") is > 0 and var at)
            {
                var v = line[(at + 1)..].Select(n => float.Parse(n, CultureInfo.InvariantCulture)).ToArray();
                const float degree = MathF.PI / 180;
                var written = new CameraValues(new Vector3(v[0], v[1], v[2]), v[6], new Vector3(v[3], v[4], v[5]) * degree, MathF.PI / 6, true);
                if (view is { } got && drags > 0)
                {
                    // The place of the mouse was read every 15 ms, so the first and last pixels of a way are not in the file: up to 2 of MMD's in ways of 350 to 570, long or short.
                    const float pixel = 3;
                    var (slid, turned) = (Vector3.Distance(got.Target, written.Target), Vector3.Distance(got.Rotation, written.Rotation));
                    TestContext.Current.TestOutputHelper!.WriteLine(string.Create(CultureInfo.InvariantCulture, $"| {drags} | {written.Target} {written.Rotation / degree} {written.Distance} | {got.Target} {got.Rotation / degree} {got.Distance} |"));
                    Assert.True(slid <= (_factor * CameraDrags.SlidePerPixel * pixel) + 0.02f, $"{drags}: {slid}");
                    Assert.True(turned <= (CameraDrags.TurnPerPixel * pixel) + (0.1f * degree), $"{drags}: {turned}");

                    // Before the last one the wheel was turned, which is not in the file: 89 notches of 6.
                    Assert.Equal(written.Distance - (drags == 10 ? 89 * 6 : 0), got.Distance, 0.1f * pixel);
                }

                (view, from) = (written, null);
                continue;
            }

            if (view is not { } now || line.Length < 5)
            {
                continue;
            }

            var button = line[1] switch { "010" => 1, "001" => 2, _ => 0 };
            var (held, x, y) = (int.Parse(line[2], CultureInfo.InvariantCulture), int.Parse(line[3], CultureInfo.InvariantCulture), int.Parse(line[4], CultureInfo.InvariantCulture));
            if (button == 0)
            {
                from = null;
                continue;
            }

            if (from is { } last && last.Button == button)
            {
                var (right, down) = ((x - last.X) / 1.25f, (y - last.Y) / 1.25f);
                var (shift, ctrl) = (held / 10 == 1, held % 10 == 1);
                _factor = BoneDrag.Factor(shift, ctrl);
                view = button == 1 ? CameraDrags.Turned(now, right, down, ctrl) : CameraDrags.Slid(now, right, down, _factor);
            }
            else
            {
                drags++;
            }

            from = (button, held, x, y);
        }

        Assert.Equal(10, drags);
    }

    [Fact]
    public void Wheel_GoesAsInMmd()
    {
        var recording = EditRecordings.Get("mouse_camera");
        Compare(CameraDrags.Change(recording.Before, view => CameraDrags.Zoomed(view, -1)), "after_3");
        Compare(CameraDrags.Change(recording.Project("after_3"), view => CameraDrags.Zoomed(view, -2)), "after_4");
        Compare(CameraDrags.Change(recording.Project("after_4"), view => CameraDrags.Zoomed(view, 1)), "after_5");
        Compare(CameraDrags.Change(recording.Project("after_5"), view => CameraDrags.Zoomed(view, 5)), "after_6");

        void Compare(PmmDocument made, string file) => Assert.Equal(recording.Project(file).CameraNow, made.CameraNow);
    }

    [Theory]
    [InlineData("after", ViewSide.Front)]
    [InlineData("after_2", ViewSide.Back)]
    [InlineData("after_3", ViewSide.Top)]
    [InlineData("after_4", ViewSide.Left)]
    [InlineData("after_5", ViewSide.Right)]
    [InlineData("after_6", ViewSide.Bottom)]
    public void ViewButtons_GoAsInMmd(string file, ViewSide side)
    {
        var recording = EditRecordings.Get("view_buttons");
        var expected = recording.Project(file).CameraNow;
        var made = CameraDrags.Change(recording.Before, view => CameraDrags.From(view, side)).CameraNow;
        BoneModels.Near(expected.Position, made.Position, Limit);
        BoneModels.Near(expected.Angle, made.Angle, 0.00001f);
        Assert.Equal(expected.Eye.Z, made.Eye.Z, 0.001f);
    }
}
