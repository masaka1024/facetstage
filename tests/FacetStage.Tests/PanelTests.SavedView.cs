using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.MainFormTests;

namespace FacetStage.Tests;

/// <content>
/// What the file says of the view and of the buttons for the bones, against files that MMD saved: those of the trial in testdata\trial_view and some of the recordings. All of it goes through the
/// window: it opens, is used by buttons and the mouse, draws and saves.
/// </content>
public sealed partial class PanelTests
{
    private static readonly Command[] BoneButtons = [Command.SelectBones, Command.SelectBox, Command.TurnBones, Command.MoveBones];

    /// <summary>A file by a folder below testdata, copied to where the test may write.</summary>
    private string CopyOf(string name)
    {
        var path = Path.Combine(TestPaths.Require("edit:"), "..", name + ".pmm");
        Assert.SkipUnless(File.Exists(path), $"testdata\\{name}.pmm がありません。");
        return _folder.Write($"{name.Replace('/', '_')}.pmm", File.ReadAllBytes(path));
    }

    /// <summary>As the user opens it: nothing else is done.</summary>
    private PlayerWindow Shown(string file, TimeProvider? clock = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording, clock: clock);
        window.Open(file);
        return window;
    }

    /// <summary>Of a picture that was drawn after all that was done before.</summary>
    private static Camera Drawn(PlayerWindow window)
    {
        window.WaitForPictures(3);
        return window.Session.Pose!.Camera;
    }

    private static PmmCameraNow Saved(PlayerWindow window, string file)
    {
        window.Run(Command.Save);
        return Read(file).CameraNow;
    }

    private static void Same(Matrix4x4 expected, Matrix4x4 actual, float limit = 0.001f)
    {
        for (var i = 0; i < 16; i++)
        {
            Assert.True(MathF.Abs(expected[i / 4, i % 4] - actual[i / 4, i % 4]) <= limit, $"{i / 4}, {i % 4}: {expected} {actual}");
        }
    }

    private static Command[] Pressed(PlayerWindow window) => window.Get(form => BoneButtons.Where(c => form.Panels.Bone[c].IsPressed).ToArray());

    /// <summary>How many shapes lie over the last picture.</summary>
    private static int Marks(PlayerWindow window)
    {
        window.WaitForPictures(3);
        return window.Get(form => form.Session.Look!.Overlay!(form.Session.Pose!)!.Shapes.Length);
    }

    /// <summary>
    /// What MMD had on the screen when it saved is drawn again. In all but the first two that was the camera by its numbers, here written out; there it is drawn too high by the middle, which
    /// counts only in camera mode.
    /// </summary>
    [Theory]
    [InlineData("trial_view/original", 0, 0, 0, 45, true)]
    [InlineData("trial_view/facetstage", 0, 0, 0, 45, true)]
    [InlineData("trial_view/mmd", 0.5f, 10.5f, 0.25f, 45, false)]
    [InlineData("trial_view/mmd_wheel", 0.5f, 10.5f, 0.25f, 27, false)]
    [InlineData("reference_edit/mouse_far/after", 0.5f, -8, 0.25f, 90, false)]
    [InlineData("reference_edit/mouse_far/after_3", 0.5f, -8, 0.25f, 90, false)]
    [InlineData("reference_edit/mouse_far/after_4", 0.5f, -8, 0.25f, 90, false)]
    [InlineData("reference_edit/mouse_local/after", 0, 7, 0, 45, false)]
    [InlineData("reference_edit/model_delete/after_2", 17.2f, 19.8f, -7.4f, 77.8f, false)]
    public void SavedView_IsDrawnAsMmdHadIt(string name, float x, float y, float z, float distance, bool isTooHigh)
    {
        var file = CopyOf(name);
        var angle = Read(file).CameraNow.Angle;
        using var window = Shown(file);
        var expected = new Camera(new Vector3(x, y, z), distance, new Vector3(-angle.X, angle.Y, angle.Z), MathF.PI / 6, 16f / 9).View;
        Same(expected, Drawn(window).View);
        Assert.Equal((false, null, null), window.Get(form => (form.Editor.Project!.IsUnsaved, form.Editor.Edit!.UndoName, form.Editor.Edit.RedoName)));
        if (isTooHigh)
        {
            // MMD had the hip at the upper edge.
            var hip = window.Get(form => BonePicking.InPicture(form.Session.Pose!, new Vector3(0, 10.5f, 0))!.Value.Y / form.Session.Pose!.Height);
            Assert.InRange(hip, 0, 0.12f);
        }

        // The camera of the project is that of its keys, as MMD goes back to it in カメラ編 and with カメラ.
        if (name.StartsWith("trial_view", StringComparison.Ordinal))
        {
            window.Run(Command.SwitchMode);
            Same(new Camera(new Vector3(0.5f, 10.5f, 0.25f), 45, new Vector3(-angle.X, angle.Y, angle.Z), MathF.PI / 6, 16f / 9).View, Drawn(window).View);
        }
    }

    /// <summary>Opened and saved, all of MMD's numbers are there to the last bit.</summary>
    [Theory]
    [InlineData("trial_view/original")]
    [InlineData("trial_view/mmd")]
    [InlineData("trial_view/mmd_wheel")]
    [InlineData("reference_edit/mouse_far/after")]
    [InlineData("reference_edit/mouse_far/after_3")]
    [InlineData("reference_edit/mouse_far/after_4")]
    [InlineData("reference_edit/mouse_local/after_10")]
    [InlineData("reference_edit/model_delete/after_2")]
    [InlineData("reference_edit/keys_tab_numpad/after")]
    [InlineData("reference_edit/keys_tab_numpad/before")]
    [InlineData("reference_edit/control_models/after")]
    [InlineData("reference_edit/orders/after")]
    public void SavedView_OfMmd_StaysToTheLastBit(string name)
    {
        var file = CopyOf(name);
        var before = Read(file);
        using var window = Shown(file);
        Drawn(window);
        window.Run(Command.Save);
        var after = Read(file);
        Assert.Equal((before.CameraNow, before.Settings.TimelineState[2]), (after.CameraNow, after.Settings.TimelineState[2]));
        Assert.True(before.Camera.AsSpan().SequenceEqual(after.Camera.AsSpan()) || !PmmCompare.Differences(before, after).Any(d => d.Contains("カメラ")));
    }

    /// <summary>The trial again, step by step: カメラ編 and back, saved, the wheel, saved. The files are MMD's.</summary>
    [Fact]
    public void SavedView_GoesTheWayOfTheTrial()
    {
        var file = CopyOf("trial_view/original");
        var (there, near) = (Read(CopyOf("trial_view/mmd")), Read(CopyOf("trial_view/mmd_wheel")));
        using var window = Shown(file);
        window.Run(Command.SwitchMode);
        Assert.Equal(new Vector3(0, 0, -45), Saved(window, file).Eye);
        window.Run(Command.SwitchMode);
        window.Run(Command.ViewCamera);
        Near(there.CameraNow, Saved(window, file));
        Assert.Equal(there.Settings.TimelineState[2], Read(file).Settings.TimelineState[2]);
        Drawn(window);
        Turn(window, form => form.Picture, 3);
        Near(near.CameraNow, Saved(window, file));

        static void Near(PmmCameraNow expected, PmmCameraNow actual)
        {
            BoneModels.Near(expected.Position, actual.Position, 0.001f);
            BoneModels.Near(expected.Angle, actual.Angle, 0.00001f);
            BoneModels.Near(expected.Eye, actual.Eye, 0.001f);
        }
    }

    /// <summary>The view of the user is no edit, but it is there again: after wheel, right and middle button, and after a button of the view.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnView_IsSavedAndComesBack(bool byButton)
    {
        var file = CopyOf("trial_view/mmd");
        using var window = Shown(file);
        Drawn(window);
        if (byButton)
        {
            window.Run(Command.ViewLeft);
        }

        Turn(window, form => form.Picture, 2);
        Drawn(window);
        if (!byButton)
        {
            Drag(window, new Point(100, 100), new Size(60, 30), RightDown, RightHeld);
            Drag(window, new Point(100, 100), new Size(-40, 50), MiddleDown, MiddleHeld);
        }

        var (view, keys) = (Drawn(window).View, Document(window).Camera);
        Assert.Equal((false, null), window.Get(form => (form.Editor.Project!.IsUnsaved, form.Editor.Edit!.UndoName)));
        Assert.DoesNotContain("*", Title(window));
        var now = Saved(window, file);
        Same(MmdView(now), view);
        window.Open(file);
        Same(view, Drawn(window).View);
        Assert.True(keys.AsSpan().SequenceEqual(Document(window).Camera.AsSpan()) || keys.Length == Document(window).Camera.Length);
        Assert.Equal((false, null), window.Get(form => (form.Editor.Project!.IsUnsaved, form.Editor.Edit!.UndoName)));

        // Saved once more it is the same file, and カメラ goes back to the camera of the project.
        Assert.Equal(now, Saved(window, file));
        window.Run(Command.ViewCamera);
        var angle = Read(CopyOf("trial_view/original")).CameraNow.Angle;
        Same(new Camera(new Vector3(0.5f, 10.5f, 0.25f), 45, new Vector3(-angle.X, angle.Y, angle.Z), MathF.PI / 6, 16f / 9).View, Drawn(window).View);
        Assert.Empty(window.Dialogs.Said);
    }

    /// <summary>
    /// 追従 is kept from one project to the next, and with it the view in the file is not to be seen. Saving leaves it there, also after another frame and カメラ編; a view that was turned here too.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void OwnView_StaysInTheFile_WhileTheCameraIsFollowed(bool isTurnedHere, bool goesAway)
    {
        var file = CopyOf("trial_view/mmd_wheel");
        var there = Read(file).CameraNow;
        using var window = Shown(file);
        var view = Drawn(window).View;
        if (isTurnedHere)
        {
            Turn(window, form => form.Picture, 2);
            view = Drawn(window).View;
        }

        window.Run(Command.FollowCamera);
        if (!isTurnedHere)
        {
            window.Open(file);
        }

        var film = Drawn(window).View;
        Assert.NotEqual(view, film);
        if (goesAway)
        {
            window.Run(Command.NextFrame);
            window.Run(Command.SwitchMode);
            window.Run(Command.SwitchMode);
            Drawn(window);
        }

        var saved = Saved(window, file);
        Same(MmdView(saved), view);
        if (!isTurnedHere && !goesAway)
        {
            Assert.Equal(there, saved);
        }

        // Without 追従 it is seen again.
        window.Run(Command.FollowCamera);
        window.Open(file);
        Same(view, Drawn(window).View);
    }

    /// <summary>
    /// A camera that was moved in カメラ編 without a key is what the user sees with 追従. The file has one place for both, so the view that he does not see gives way. When the camera is that of its
    /// keys again, nothing is lost with it, and the view is written.
    /// </summary>
    [Fact]
    public void FollowedCamera_WithoutAKey_IsSavedAsItIsSeen()
    {
        var file = CopyOf("trial_view/mmd_wheel");
        var there = Read(file).CameraNow;
        using var window = Shown(file);
        window.Run(Command.FollowCamera);
        window.Open(file);
        window.Run(Command.SwitchMode);
        window.Do(form => form.Editor.Do("カメラ", d => SceneEdits.ChangeCamera(d, now => now with { Position = now.Position + new Vector3(5, 0, 0) })));
        window.Run(Command.SwitchMode);
        var seen = Drawn(window).View;
        Same(MmdView(Saved(window, file)), seen);

        // Back in カメラ編, where it was moved.
        window.Run(Command.Undo);
        window.Run(Command.SwitchMode);
        Assert.NotEqual(seen, Drawn(window).View);
        Same(MmdView(Saved(window, file)), MmdView(there));
    }

    /// <summary>A view that goes along with a model is kept as it was seen last, not with the middle that it had when that was chosen.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnView_ThatLooksAtAModel_IsKeptAsItWasSeen(bool inCameraMode)
    {
        var file = CopyOf("trial_view/mmd_wheel");
        using var window = Shown(file);
        Drawn(window);
        window.Run(Command.LookAtModel);
        var before = Drawn(window).View;
        window.Do(form => form.Editor.Do("動かす", d => PoseEdits.SetBone(d, 0, EditingView.CentreOf(d.Models[0]), new Vector3(10, 0, 0), Quaternion.Identity)));
        var seen = Drawn(window).View;
        Assert.NotEqual(before, seen);
        if (inCameraMode)
        {
            window.Run(Command.SwitchMode);
            Drawn(window);
        }

        window.Run(Command.FollowCamera);
        if (inCameraMode)
        {
            window.Run(Command.SwitchMode);
        }

        Assert.NotEqual(seen, Drawn(window).View);
        Same(MmdView(Saved(window, file)), seen);
    }

    /// <summary>ASSUMED: switched off, 追従 leaves the view where the camera stands, and that is the user's own from then on. What he sees is saved; the view from before does not come back.</summary>
    [Fact]
    public void FollowedCamera_SwitchedOff_IsTheOwnView()
    {
        var file = CopyOf("trial_view/mmd_wheel");
        using var window = Shown(file);
        var own = Drawn(window).View;
        window.Run(Command.FollowCamera);
        var film = Drawn(window).View;
        Assert.NotEqual(own, film);
        window.Run(Command.FollowCamera);
        Same(film, Drawn(window).View);
        Same(MmdView(Saved(window, file)), film);
    }

    /// <summary>What MMD draws of a file saved in model mode, by the words of the trial: the turn, and the eye alone.</summary>
    private static Matrix4x4 MmdView(PmmCameraNow now) =>
        Matrix4x4.CreateRotationY(now.Angle.Y) * Matrix4x4.CreateRotationX(now.Angle.X) * Matrix4x4.CreateRotationZ(now.Angle.Z) * Matrix4x4.CreateTranslation(-now.Eye);

    /// <summary>A copy is written because of an edit; the view in it is the one of that moment, also when it was turned after the edit.</summary>
    [Fact]
    public void OwnView_IsInTheAutomaticCopy()
    {
        var clock = new AutoSaveTests.Clock();
        using var window = Shown(CopyOf("trial_view/mmd"), clock);
        Drawn(window);
        Enter(window, form => form.Values.Angle[0], "5");
        Turn(window, form => form.Picture, 3);
        var view = Drawn(window).View;
        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        window.Do(_ => { });
        clock.Advance(TimeSpan.FromSeconds(1));
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(_folder.Path, "設定", "AutoSave"), "*.pmm", SearchOption.AllDirectories));
        Same(MmdView(Read(copy).CameraNow), view);
    }

    /// <summary>It is saved where it stands, whatever it looks at.</summary>
    [Fact]
    public void OwnView_ThatLooksAtABone_IsSavedAsItStands()
    {
        var file = CopyOf("trial_view/mmd");
        using var window = Shown(file);
        Drawn(window);
        window.Run(Command.LookAtBone);
        Drawn(window);
        Drag(window, Icon(window, DragAxis.TurnX), new Size(0, -30));
        var view = Drawn(window).View;
        Same(MmdView(Saved(window, file)), view);
        window.Open(file);
        Same(view, Drawn(window).View);
        Assert.Equal((false, false), window.Get(form => (form.Panels.View.LooksAtModel, form.Panels.View.LooksAtBone)));
    }

    /// <summary>The camera follows a bone here. Tab three times and back once, as it was recorded.</summary>
    [Fact]
    public void FollowingCamera_IsWrittenAsMmdDoes()
    {
        var file = CopyOf("reference_edit/keys_tab_numpad/before");
        var expected = Read(CopyOf("reference_edit/keys_tab_numpad/after")).CameraNow;
        using var window = Shown(file);
        var view = Drawn(window).View;
        for (var i = 0; i < 3; i++)
        {
            window.Run(Command.NextModel);
        }

        window.Run(Command.PreviousModel);
        Same(view, Drawn(window).View);
        var now = Saved(window, file);
        Assert.Equal((expected.Position, expected.Angle, expected.Follow), (now.Position, now.Angle, now.Follow));
        BoneModels.Near(expected.Eye, now.Eye, 0.001f);
        window.Open(file);
        Same(view, Drawn(window).View);

        // A view of the user beside such a camera.
        Turn(window, form => form.Picture, 2);
        Drag(window, new Point(100, 100), new Size(60, 30), RightDown, RightHeld);
        var own = Drawn(window).View;
        Same(MmdView(Saved(window, file)), own);
        window.Open(file);
        Same(own, Drawn(window).View);
        window.Run(Command.SwitchMode);
        Same(view, Drawn(window).View);
    }

    /// <summary>The bone that the camera follows.</summary>
    private static void ChooseFollowed(PlayerWindow window) => window.Do(form => form.Editor.Select(document =>
    {
        var follow = document.CameraNow.Follow;
        var model = document.Models.Index().Single(m => m.Item.Number == follow.Model).Index;
        return KeySelection.Bones(document with { View = document.View with { IsEditingCamera = false, SelectedModel = model } }, model, [follow.Bone], SelectMode.Only);
    }));

    public enum Saving { AfterAStep, WithATypedNumber, WhilePlaying, Minimised, LookingAtABone, LookingAtABoneSinceNow }

    /// <summary>
    /// With a camera that follows a bone, or a view that looks at one, only the calculated bones say where the eye is. The picture is always a little behind what the user does: the file has
    /// the eye of the project that is in it, and not that of the picture before. It is the same as when he saves a while later.
    /// </summary>
    [Theory]
    [InlineData(Saving.AfterAStep)]
    [InlineData(Saving.WithATypedNumber)]
    [InlineData(Saving.WhilePlaying)]
    [InlineData(Saving.Minimised)]
    [InlineData(Saving.LookingAtABone)]
    [InlineData(Saving.LookingAtABoneSinceNow)]
    public void Eye_IsThatOfTheSavedProject(Saving how)
    {
        var isLooking = how is Saving.LookingAtABone or Saving.LookingAtABoneSinceNow;
        var file = CopyOf(isLooking ? "trial_view/mmd" : "reference_edit/keys_tab_numpad/after");
        using var window = Shown(file);
        if (!isLooking)
        {
            ChooseFollowed(window);
        }
        else if (how == Saving.LookingAtABone)
        {
            window.Run(Command.LookAtBone);
        }

        // Nothing is written as it was read any more.
        Enter(window, form => form.Values.Place[2], "3");
        Drawn(window);
        var before = Saved(window, file).Eye;
        var camera = Document(window).CameraNow.Eye;
        switch (how)
        {
            case Saving.AfterAStep:
                window.Do(form =>
                {
                    form.Editor.GoTo(form.Editor.Edit!.Frame + 5);
                    form.Commands.Run(Command.Save);
                });
                break;
            case Saving.WhilePlaying:
                window.Run(Command.Play);
                window.WaitForPictures(10);
                window.Run(Command.Save);
                Assert.True(window.Playback.IsPlaying);
                Assert.Equal(before, Read(file).CameraNow.Eye);
                return;
            case Saving.Minimised:
                window.Minimize();
                window.WaitUntil(form => form.Session.IsResting);
                Enter(window, form => form.Values.Place[0], "7");
                window.Run(Command.Save);
                window.Restore();
                break;
            default:
                Type(window, form => form.Values.Place[0], "7");
                window.Do(form =>
                {
                    if (how == Saving.LookingAtABoneSinceNow)
                    {
                        form.Commands.Run(Command.LookAtBone);
                    }

                    form.Commands.Run(Command.Save);
                });
                break;
        }

        var atOnce = Read(file).CameraNow.Eye;
        Drawn(window);
        var later = Saved(window, file).Eye;
        BoneModels.Near(later, atOnce, 0.001f);
        Assert.True(Vector3.Distance(later, before) > 0.5f && Vector3.Distance(later, camera) > 0.5f, $"{before} {camera} {later}");
    }

    /// <summary>When no picture comes, for example because effects are converted for minutes, the project is saved all the same, soon and with all that was done.</summary>
    [Fact]
    public void Save_WithoutAnyPicture_DoesNotHang()
    {
        var file = CopyOf("reference_edit/keys_tab_numpad/after");
        using var window = Shown(file);
        Drawn(window);
        using var goesOn = window.Stop();
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            window.Do(form =>
            {
                form.Editor.GoTo(form.Editor.Edit!.Frame + 5);
                Assert.InRange(watch.Elapsed.TotalSeconds, 0, 1);
                form.Commands.Run(Command.Save);
            });
            Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
            var (saved, document) = (Read(file), Document(window));
            Assert.Equal((document.Settings.CurrentFrame, document.CameraNow), (saved.Settings.CurrentFrame, saved.CameraNow));
            Assert.False(window.Get(form => form.Editor.Project!.IsUnsaved));
        }
        finally
        {
            goesOn.Set();
        }
    }

    /// <summary>
    /// While saving waits for a picture Windows still gives the window what other programs send, for example one that reads the screen aloud and presses a button. What that changes is in no
    /// file: it is not taken for saved, nor lost with the window or without a copy.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_LeavesOpenWhatWasChangedMeanwhile(bool closes)
    {
        var clock = new AutoSaveTests.Clock();
        var file = CopyOf("reference_edit/keys_tab_numpad/after");
        using var window = Shown(file, clock);
        ChooseFollowed(window);
        Enter(window, form => form.Values.Place[0], "3");
        Drawn(window);
        Saved(window, file);
        var isOpen = false;
        using (var goesOn = window.Stop())
        {
            try
            {
                Enter(window, form => form.Values.Place[0], "7");

                // The next copy is announced already: whoever is not offered again now is not in it.
                clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
                window.Do(_ => { });
                window.Dialogs.Save = SaveAnswer.Save;
                Thread? other = null;
                window.Do(form =>
                {
                    var button = form.Side.UndoButton.Handle;
                    other = new Thread(() =>
                    {
                        // By then the saving waits: it does so for 3 seconds.
                        Thread.Sleep(1000);
                        PlayerWindow.Click(button);
                        goesOn.Set();
                    });
                    other.Start();
                    if (closes)
                    {
                        form.Close();
                    }
                    else
                    {
                        form.Commands.Run(Command.Save);
                    }

                    isOpen = form.Visible;
                });
                Assert.True(other!.Join(PlayerWindow.Patience));
            }
            finally
            {
                goesOn.Set();
            }
        }

        // The step back was taken while the project from before was being written.
        Assert.Contains(7, Moves(Read(file)));
        Assert.True(isOpen);
        Assert.DoesNotContain(7, Moves(Document(window)));
        Assert.True(window.Get(form => form.Editor.Project!.IsUnsaved));
        Assert.Contains("*", Title(window));

        // Why the window is still there, or the mark of a change.
        Assert.Contains(Texts.ChangedWhileSaving, window.Get(form => form.Notice.Message));
        clock.Advance(TimeSpan.FromSeconds(1));
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(_folder.Path, "設定", "AutoSave"), "*.pmm", SearchOption.AllDirectories));
        Assert.DoesNotContain(7, Moves(Read(copy)));

        // What was written then counts as saved, once the user goes back to it.
        window.Run(Command.Redo);
        Assert.False(window.Get(form => form.Editor.Project!.IsUnsaved));

        static IEnumerable<float> Moves(PmmDocument document) => document.Models.SelectMany(m => m.Now.Bones).Select(b => b.Move.X);
    }

    /// <summary>The automatic copy waits for a picture too, and what is changed then is in it: not the project from before, for which nothing would ask again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_HasWhatWasChangedWhileItWaited(bool isBackAtSaved)
    {
        var clock = new AutoSaveTests.Clock();
        var file = CopyOf("reference_edit/keys_tab_numpad/after");
        using var window = Shown(file, clock);
        ChooseFollowed(window);
        Enter(window, form => form.Values.Place[0], "3");
        Drawn(window);
        if (isBackAtSaved)
        {
            Saved(window, file);
        }

        using (var goesOn = window.Stop())
        {
            try
            {
                Enter(window, form => form.Values.Place[0], "7");
                var button = window.Get(form => form.Side.UndoButton.Handle);
                var other = new Thread(() =>
                {
                    // By then the copy waits: it does so for 3 seconds.
                    Thread.Sleep(1000);
                    PlayerWindow.Click(button);
                    goesOn.Set();
                });
                other.Start();
                clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
                window.Do(_ => { });
                Assert.True(other.Join(PlayerWindow.Patience));
            }
            finally
            {
                goesOn.Set();
            }
        }

        Assert.DoesNotContain(7, Moves(Document(window)));
        clock.Advance(TimeSpan.FromSeconds(1));
        var folder = Path.Combine(_folder.Path, "設定", "AutoSave");
        var copies = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.pmm", SearchOption.AllDirectories) : [];
        if (isBackAtSaved)
        {
            Assert.Empty(copies);
        }
        else
        {
            var moves = Moves(Read(Assert.Single(copies)));
            Assert.Contains(3, moves);
            Assert.DoesNotContain(7, moves);
        }

        static IEnumerable<float> Moves(PmmDocument document) => document.Models.SelectMany(m => m.Now.Bones).Select(b => b.Move.X);
    }

    /// <summary>What is typed and not confirmed is in the automatic copy, and the eye belongs to it.</summary>
    [Fact]
    public void Eye_InTheAutomaticCopy_IsThatOfTheProject()
    {
        var clock = new AutoSaveTests.Clock();
        var file = CopyOf("trial_view/mmd");
        using var window = Shown(file, clock);
        window.Run(Command.LookAtBone);
        Drawn(window);
        Enter(window, form => form.Values.Place[2], "3");
        Type(window, form => form.Values.Place[0], "7");
        clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        window.Do(_ => { });
        clock.Advance(TimeSpan.FromSeconds(1));
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(_folder.Path, "設定", "AutoSave"), "*.pmm", SearchOption.AllDirectories));
        var inCopy = Read(copy);
        Drawn(window);
        BoneModels.Near(Saved(window, file).Eye, inCopy.CameraNow.Eye, 0.001f);
        Assert.Contains(inCopy.Models.SelectMany(m => m.Now.Bones), b => b.Move.X == 7);
    }

    [Fact]
    public void Compare_NamesEachNumberOfTheEye()
    {
        var (a, b) = (Read(CopyOf("trial_view/facetstage")), Read(CopyOf("trial_view/mmd")));
        Assert.Equal(["カメラ 今の値 目のX", "カメラ 今の値 目のY", "カメラ 今の値 距離"], PmmCompare.Differences(a, b).Where(d => d.StartsWith("カメラ", StringComparison.Ordinal)));
    }

    /// <summary>0 is 選択 pressed, 2 nothing: MMD opens such a file without the marks of the bones, and its handles at the lower right work all the same.</summary>
    [Fact]
    public void BoneButtons_AreAsInTheFile()
    {
        var file = CopyOf("trial_view/original");
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        Assert.Equal([Command.SelectBones], Pressed(window));
        window.Open(file);
        Assert.Equal([], Pressed(window));
        var without = Marks(window);
        var chosen = Chosen(window);
        Click(window, Seen(window, "センター"));
        Click(window, Seen(window, "左腕"));
        Assert.Equal(chosen, Chosen(window));

        var bone = Assert.Single(chosen);
        var before = Now(window, bone);
        Drag(window, Icon(window, DragAxis.TurnX), new Size(0, -30));
        Assert.NotEqual(before.Turn, Now(window, bone).Turn);
        window.Run(Command.Undo);

        Push(window, form => form.Panels.Bone[Command.SelectBones]);
        Assert.Equal([Command.SelectBones], Pressed(window));
        Assert.True(Marks(window) > without + 20);
        Click(window, Seen(window, "左腕"));
        Assert.Equal(["左腕"], Chosen(window));
        Assert.Equal(0, State());

        // Each lets go when it is pressed once more.
        foreach (var command in BoneButtons)
        {
            if (Pressed(window) is not [var pressed] || pressed != command)
            {
                window.Run(command);
            }

            Assert.Equal([command], Pressed(window));
            window.Run(command);
            Assert.Equal([], Pressed(window));
            Assert.Equal(without, Marks(window));
            Assert.Equal(2, State());
        }

        // From カメラ編 it comes back with 選択, and there the file says 2.
        window.Run(Command.SwitchMode);
        Assert.Equal(2, State());
        window.Run(Command.SwitchMode);
        Assert.Equal([Command.SelectBones], Pressed(window));
        Assert.Equal(0, State());
        window.Open(CopyOf("trial_view/mmd"));
        Assert.Equal([Command.SelectBones], Pressed(window));

        int State()
        {
            window.Run(Command.Save);
            return Read(file).Settings.TimelineState[2];
        }
    }

    /// <summary>An automatic copy between typing and Enter makes no difference to what the Enter key does.</summary>
    [Theory]
    [InlineData("-50", "")]
    [InlineData("-3", "0")]

    // Such an angle it has by then already, so the first half changes nothing.
    [InlineData("-5", "0")]
    public void Angle_OfAFixedAxis_CountsOnce(string typed, string later)
    {
        var turns = new Quaternion[2];
        for (var i = 0; i < 2; i++)
        {
            var clock = new AutoSaveTests.Clock();
            using var window = Opened(clock: clock);
            Choose(window, RigModel.Fixed);
            Enter(window, form => form.Values.Angle[1], "10");
            Type(window, form => form.Values.Angle[0], typed);
            if (i == 1)
            {
                clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
                window.Do(_ => { });
                Assert.Equal(typed, window.Get(form => form.Values.Angle[0].Text));
            }

            foreach (var digit in later)
            {
                PressThere(window, Keys.D0 + (digit - '0'), digit);
            }

            PressThere(window, Keys.Enter);
            turns[i] = Now(window, RigModel.Fixed).Turn;
        }

        BoneModels.Near(BoneAngles.Of(turns[0]), BoneAngles.Of(turns[1]), 0.001f);
    }

    /// <summary>A key moves the slider on, whatever the mouse does above it meanwhile.</summary>
    [Fact]
    public void Slider_ByKey_IsNotTakenBackByTheMouse()
    {
        using var window = Opened();
        Func<MainForm, Control> slider = form => form.Bar.Slider;
        var x = Enumerable.Range(0, window.Get(form => form.Bar.Slider.Width)).First(at =>
        {
            window.Mouse(slider, TimelineHand.LeftDown, LeftHeld, at);
            window.Mouse(slider, TimelineHand.LeftUp, 0, at);
            return Document(window).Settings.CurrentFrame == 0;
        });
        window.Do(form => form.ActiveControl = form.Bar.Slider);
        for (var i = 1; i <= 3; i++)
        {
            Key(0x100);
            window.Mouse(slider, TimelineHand.MouseMove, 0, x);
            Key(0x101);
            Assert.Equal(i, window.Get(form => form.Bar.Slider.Value));
        }

        void Key(int message) => window.Do(form => PlayerWindow.Send(Message.Create(form.Bar.Slider.Handle, message, (int)Keys.Right, 0)));
    }

    /// <summary>The boxes for a frame are no other than lists and sliders.</summary>
    [Fact]
    public void Wheel_LeavesAFrameBoxThatIsNotChosen()
    {
        using var window = Opened();
        window.Do(form => form.ActiveControl = form.Picture);
        foreach (var where in new Func<MainForm, NumberBox>[] { form => form.Bar.FrameBox, form => form.Side.FrameBox })
        {
            var before = window.Get(form => where(form).Value);
            foreach (var part in new Func<MainForm, Control>[] { form => where(form), form => where(form).Controls.OfType<TextBox>().Single() })
            {
                Turn(window, part, 1);
                Assert.Equal(before, window.Get(form => where(form).Value));
            }
        }

        window.Do(form => form.ActiveControl = form.Bar.FrameBox);
        Turn(window, form => form.Bar.FrameBox.Controls.OfType<TextBox>().Single(), 1);
        Assert.True(window.Get(form => form.Bar.FrameBox.Value) > 0);
    }

    /// <summary>What was said behind the question about lost work is said again after it, as the start of the window does. It has the sentence about the crash in it already.</summary>
    [Fact]
    public void Crash_IsSaidOnce()
    {
        const string crash = "前回は、思わぬ問題が起きて終了しました。";
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, _mmd);
        window.Do(form =>
        {
            var settings = new PlayerSettings(_settings);
            settings.Errors.WriteLast(new InvalidOperationException("x"));
            var finder = new MmdFinder(settings, _mmd, new Questions(window.Dialogs), form);
            using var list = new TextBox();
            var messages = new Messages(form.Notice, form.Bar, list, finder, null, settings.Errors, isRead: true);
            messages.Say("だめ。");
            Assert.Contains(crash, form.Notice.Message);
            messages.Say(form.Notice.Message);
            Assert.Equal(1, form.Notice.Message.Split(crash).Length - 1);
            Assert.StartsWith("だめ。", form.Notice.Message);
            messages.Say("");
            messages.Say(form.Notice.Message);
            Assert.Equal(1, form.Notice.Message.Split(crash).Length - 1);
        });
    }

    /// <summary>Whatever comes when the window is gone is said to nobody, and that an error ended the program stays for the next start.</summary>
    [Fact]
    public void Messages_AreOverWithTheWindow()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, _mmd);
        window.Do(form =>
        {
            var settings = new PlayerSettings(_settings);
            settings.Errors.WriteLast(new InvalidOperationException("x"));
            using var list = new TextBox();
            var messages = new Messages(form.Notice, form.Bar, list, new MmdFinder(settings, _mmd, new Questions(window.Dialogs), form), null, settings.Errors, isRead: true) { AreOver = true };
            var changes = 0;
            form.Notice.Changed += () => changes++;
            messages.Say("a");
            messages.SayWhenFree("a");
            messages.WaitMeanwhile(Wording.Same("b"), true, () => { });
            messages.WaitMeanwhile(Wording.Same("b"), false, () => { });
            messages.SayMeanwhile(Wording.Same("c"), true);
            messages.Owe("d");
            messages.SayOwed();
            messages.Warn(["e"]);
            messages.KnowsMmd(false);
            Assert.Equal((0, ""), (changes, list.Text));
            Assert.NotNull(settings.Errors.TakeUnsaid());
        });
    }
}
