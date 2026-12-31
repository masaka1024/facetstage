using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>What the panels of the camera mode do to the project. The window with them stands in the other part.</summary>
[Collection(GpuCollection.Name)]
public sealed partial class SceneEditTests
{
    private static readonly TrackRef Camera = new(TrackKind.Camera, 0, 0), Light = new(TrackKind.Light, 0, 0), SelfShadow = new(TrackKind.SelfShadow, 0, 0),
        Gravity = new(TrackKind.Gravity, 0, 0), Hat = new(TrackKind.Accessory, 0, 0);

    /// <summary>In camera mode at a frame of <see cref="Small"/>: from 10 on its camera follows a bone, from 30 on nothing.</summary>
    private static PmmDocument At(int frame) => new NowValues(Small().InCameraMode()).At(frame);

    private static PmmDocument Register(PmmDocument document, TrackRef track) => KeyEdits.Register(document, [track], document.Settings.CurrentFrame, Usual);

    private static T KeyOf<T>(PmmDocument document, TrackRef track) where T : PmmKey => (T)document.Keys(track).Single(k => k.Frame == document.Settings.CurrentFrame);

    [Fact]
    public void Camera_IsSetAndRegistered()
    {
        var before = At(40);
        var now = new PmmCameraNow(new Vector3(1, 2, 3), new Vector3(0, 0, -47), new Vector3(0.1f, 0.2f, 0.3f), true, PmmBoneRef.None);

        var after = SceneEdits.SetCamera(before, now, 41);

        Assert.Equal((now, 41f), (after.CameraNow, after.View.ViewAngle));
        Assert.True(before.Camera == after.Camera);
        var key = KeyOf<PmmCameraKey>(Register(after, Camera), Camera);
        Assert.Equal((now.Position, -47f, now.Angle, true, 41), (key.Position, key.Distance, key.Angle, key.IsPerspectiveOff, key.ViewAngle));
        Assert.Same(after, SceneEdits.SetCamera(after, now with { }, 41));
        IsWhole(after);
    }

    /// <summary>Between two keys the view angle is no whole number. It stays as it is when something else is changed.</summary>
    [Fact]
    public void Camera_KeepsTheAngleBetweenTwoKeys()
    {
        var before = At(20);
        before = before with { View = before.View with { ViewAngle = 40.25f } };

        Assert.Equal(40.25f, SceneEdits.SetCamera(before, before.CameraNow with { Angle = Vector3.One }, 40).View.ViewAngle);
        Assert.Equal(41, SceneEdits.SetCamera(before, before.CameraNow, 41).View.ViewAngle);
    }

    [Fact]
    public void Camera_RefusesWhatIsNotPossible()
    {
        var before = At(40);
        Assert.Throws<EditException>(() => SceneEdits.SetCamera(before, before.CameraNow, 0));
        Assert.Throws<EditException>(() => SceneEdits.SetCamera(before, before.CameraNow, 126));
        Assert.Throws<EditException>(() => SceneEdits.SetCamera(before, before.CameraNow with { Position = new Vector3(float.NaN, 0, 0) }, 30));
        Assert.Throws<EditException>(() => SceneEdits.SetLight(before, before.LightNow with { Color = new Vector3(float.PositiveInfinity) }));
        Assert.Throws<EditException>(() => SceneEdits.SetSelfShadow(before, 3, 0.05f));
        Assert.Throws<EditException>(() => SceneEdits.SetSelfShadow(before, 1, float.NaN));
        Assert.Throws<EditException>(() => SceneEdits.SetGravity(before, before.GravityNow with { Strength = float.NaN }));
        Assert.Throws<EditException>(() => SceneEdits.SetAccessory(before, 0, before.Accessories[0].Now with { Transparency = 101 }));
        Assert.Throws<EditException>(() => SceneEdits.SetAccessory(before, 0, before.Accessories[0].Now with { Size = float.NaN }));
    }

    /// <summary>Zeros in all fields when a model is chosen, the numbers as they are for another bone of it, and the place of the bone and 20 after it: camera_follow.</summary>
    [Fact]
    public void Camera_Follows()
    {
        var before = SceneEdits.SetCamera(At(40), At(40).CameraNow with { Angle = Vector3.One }, 50);

        var following = SceneEdits.Follow(before, new PmmBoneRef(5, 1), default);
        Assert.Equal(before.CameraNow with { Position = default, Eye = default, Angle = default, Follow = new PmmBoneRef(5, 1) }, following.CameraNow);
        Assert.Equal(50, following.View.ViewAngle);
        Assert.Same(following, SceneEdits.Follow(following, new PmmBoneRef(5, 1), Vector3.One));

        var beside = SceneEdits.SetCamera(following, following.CameraNow with { Position = new Vector3(1, 2, -30), Angle = Vector3.One }, 50);
        Assert.Equal(beside.CameraNow with { Follow = new PmmBoneRef(5, 2) }, SceneEdits.Follow(beside, new PmmBoneRef(5, 2), default).CameraNow);
        Assert.Equal(following.CameraNow with { Follow = new PmmBoneRef(0, 0) }, SceneEdits.Follow(beside, new PmmBoneRef(0, 0), default).CameraNow);

        var alone = SceneEdits.Follow(beside, PmmBoneRef.None, new Vector3(4, 5, 6));
        Assert.Equal(beside.CameraNow with { Position = new Vector3(4, 5, 6), Eye = new Vector3(0, 0, -20), Follow = PmmBoneRef.None }, alone.CameraNow);
        Assert.Equal(-20, KeyOf<PmmCameraKey>(Register(alone, Camera), Camera).Distance);
        Assert.Same(alone, SceneEdits.Follow(alone, PmmBoneRef.None, default));
    }

    /// <summary>Whoever only says that the camera follows nothing any more gets no distance that was a place: MMD's 20.</summary>
    [Fact]
    public void Camera_FollowsNoMore_HasADistance()
    {
        var before = At(20);
        Assert.True(before.CameraNow.Follow.IsBone);

        var after = SceneEdits.SetCamera(before, before.CameraNow with { Follow = PmmBoneRef.None }, 77);
        Assert.Equal(-20, KeyOf<PmmCameraKey>(Register(after, Camera), Camera).Distance);
        after = SceneEdits.SetCamera(before, before.CameraNow with { Follow = PmmBoneRef.None, Eye = new Vector3(0, 0, -33) }, 77);
        Assert.Equal(-33, KeyOf<PmmCameraKey>(Register(after, Camera), Camera).Distance);
    }

    /// <summary>While the camera follows a bone its distance is Z of its place, in the project, the file and the key. Untouched, a key keeps the distance that it had.</summary>
    [Fact]
    public void Camera_DistanceWhileFollowing()
    {
        var before = At(10);
        Assert.Equal((-20f, 3f), (KeyOf<PmmCameraKey>(before, Camera).Distance, before.CameraNow.Position.Z));

        var turned = SceneEdits.SetCamera(before, before.CameraNow with { Angle = Vector3.One }, 77);
        Assert.Equal(-20, KeyOf<PmmCameraKey>(Register(turned, Camera), Camera).Distance);

        var nearer = SceneEdits.SetCamera(before, before.CameraNow with { Position = new Vector3(1, 2, -12) }, 77);
        Assert.Equal(new Vector3(1, 2, -12), nearer.CameraNow.Eye);
        Assert.Equal(-12, Written(nearer).CameraNow.Position.Z);
        Assert.Equal((-12f, new Vector3(1, 2, -12)), KeyOf<PmmCameraKey>(Register(nearer, Camera), Camera) is var key ? (key.Distance, key.Position) : default);
    }

    [Fact]
    public void Camera_IsReset()
    {
        var after = SceneEdits.ResetCamera(At(10));

        Assert.Equal(ModelEdits.NewProject() is var fresh ? (fresh.CameraNow, fresh.View.ViewAngle) : default, (after.CameraNow, after.View.ViewAngle));
        Assert.Same(after, SceneEdits.ResetCamera(after));
        Assert.Equal(fresh.LightNow, SceneEdits.ResetLight(At(10)).LightNow);
    }

    /// <summary>Every number that the panel can show comes back as it was, and 7000 is what MMD wrote for it.</summary>
    [Fact]
    public void Shadow_RangeAsOnThePanel()
    {
        Assert.Equal(0.03f, SceneEdits.ShadowDistance(7000));
        Assert.Equal(8875, SceneEdits.ShadowRange(new PmmSettings().SelfShadowDistance));
        Assert.All(Enumerable.Range(0, SceneEdits.MostShadowRange + 1), range => Assert.Equal(range, SceneEdits.ShadowRange(SceneEdits.ShadowDistance(range))));
    }

    /// <summary>The mode that was chosen counts until it is registered or another frame is shown. The file does not have it, as MMD's has not.</summary>
    [Fact]
    public void Shadow_ModeOfNow()
    {
        var session = new EditSession(At(20));
        Assert.Equal(2, new NowValues(session.Document).SelfShadow(20).Mode);

        session.Do("影", d => SceneEdits.SetSelfShadow(d, 0, 0.03f));
        Assert.Equal((0, 0.03f), (session.Document.Settings.SelfShadowMode, session.Document.Settings.SelfShadowDistance));
        Assert.Null(Written(session.Document).Settings.SelfShadowMode);
        var key = KeyOf<PmmSelfShadowKey>(Register(session.Document, SelfShadow), SelfShadow);
        Assert.Equal((0, 0.03f), (key.Mode, key.Distance));
        Assert.Null(Register(session.Document, SelfShadow).Settings.SelfShadowMode);
        Assert.Equal(0, Register(session.Document, Light).Settings.SelfShadowMode);

        // The mode alone is something that can be lost, so undo brings it back.
        session = new EditSession(At(20));
        session.Do("影", d => SceneEdits.SetSelfShadow(d, 0, d.Settings.SelfShadowDistance));
        var own = session.Document;
        session.GoTo(21);
        Assert.Null(session.Document.Settings.SelfShadowMode);
        Assert.True(session.Undo());
        Assert.Same(own, session.Document);
        Assert.Null(SceneEdits.SetSelfShadow(own, 2, own.Settings.SelfShadowDistance).Settings.SelfShadowMode);
        Assert.Same(own, SceneEdits.SetSelfShadow(own, 0, own.Settings.SelfShadowDistance));

        // Registered elsewhere it stays the one of now.
        Assert.Equal(0, KeyEdits.Register(own, [SelfShadow], 30, Usual).Settings.SelfShadowMode);
    }

    /// <summary>It is seen at once, but not while the film plays.</summary>
    [Fact]
    public void Shadow_ModeOfNow_IsInThePicture()
    {
        var project = ProjectFiles.Load("sample1");
        var document = new NowValues(project.Document).At(100);
        document = document with { Settings = document.Settings with { ShowsSelfShadow = true } };
        foreach (var (mode, expected) in new[] { (0, ShadowMode.Off), (1, ShadowMode.Mode1), (2, ShadowMode.Mode2) })
        {
            var player = new ProjectPlayer(project.With(SceneEdits.SetSelfShadow(document, mode, 0.03f)), clock: () => 0);
            Assert.Equal((expected, 0.03f), player.Evaluate(100, playing: false, PoseSource.Now) is var now ? (now.ShadowMode, now.ShadowDistance) : default);
            Assert.Equal(project.SelfShadow.At(100).Mode, player.Evaluate(100, playing: false).ShadowMode);
        }
    }

    [Fact]
    public void LightAndGravity_AreSetAndRegistered()
    {
        var (light, gravity) = (new PmmLightNow(new Vector3(0.25f, 0.5f, 0.75f), new Vector3(0.2f, -0.7f, -0.4f)), new PmmGravityNow(5.5f, 12, new Vector3(0.3f, -0.8f, 0.1f), true));

        var after = SceneEdits.SetGravity(SceneEdits.SetLight(At(20), light), gravity);

        Assert.Equal((light, gravity), (after.LightNow, after.GravityNow));
        Assert.Same(after, SceneEdits.SetGravity(SceneEdits.SetLight(after, light with { }), gravity with { }));
        Assert.Equal((light.Color, light.Direction), KeyOf<PmmLightKey>(Register(after, Light), Light) is var l ? (l.Color, l.Direction) : default);
        Assert.Equal((5.5f, 12, gravity.Direction, true), KeyOf<PmmGravityKey>(Register(after, Gravity), Gravity) is var g ? (g.Strength, g.Noise, g.Direction, g.UsesNoise) : default);
        IsWhole(after);
    }

    /// <summary>Another parent changes no number: accessory_register. One that is not there is refused.</summary>
    [Fact]
    public void Accessory_ParentChanged()
    {
        var before = At(5);
        var now = before.Accessories[0].Now;

        var after = SceneEdits.SetAccessory(before, 0, now with { Parent = new PmmBoneRef(0, 1) });

        Assert.Equal(now with { Parent = new PmmBoneRef(0, 1) }, after.Accessories[0].Now);
        var key = KeyOf<PmmAccessoryKey>(Register(after, Hat), Hat);
        Assert.Equal((new PmmBoneRef(0, 1), now.Position, now.Turn, now.Size), (key.Parent, key.Position, key.Turn, key.Size));
        var session = new EditSession(before);
        Assert.Throws<EditException>(() => session.Do("親", d => SceneEdits.SetAccessory(d, 0, now with { Parent = new PmmBoneRef(0, 99) })));
        Assert.Same(before, session.Document);
        IsWhole(after);
    }

    /// <summary>MMD's Tr says how much is to be seen, the file how much is not, in percent.</summary>
    [Fact]
    public void Accessory_Transparency()
    {
        Assert.Equal([0, 35, 45, 100], new[] { 1, 0.65f, 0.55f, 0 }.Select(SceneEdits.TransparencyOf));
        Assert.All(Enumerable.Range(0, 101), percent => Assert.Equal(percent, SceneEdits.TransparencyOf(1 - (percent / 100f))));
        var after = SceneEdits.SetAccessory(At(5), 0, At(5).Accessories[0].Now with { Transparency = 35, IsVisible = true, HasShadow = true });
        Assert.Equal((35, true, true), KeyOf<PmmAccessoryKey>(Register(after, Hat), Hat) is var key ? (key.Transparency, key.IsVisible, key.HasShadow) : default);
        Assert.Same(after, SceneEdits.SetAccessory(after, 0, after.Accessories[0].Now with { }));

        // 加算 is one for all frames, and in no key.
        var additive = SceneEdits.SetAdditive(after, 0, true);
        Assert.True(additive.Accessories[0].IsAdditive);
        Assert.Same(additive, SceneEdits.SetAdditive(additive, 0, true));
    }

    /// <summary>On the way into カメラ編 a camera without a key goes back to the motion, as in MMD (mouse_far). Undo brings it back; nothing needs to be saved for it.</summary>
    [Fact]
    public void CameraMode_DropsWhatIsNotRegistered()
    {
        var session = new EditSession(At(40) with { View = At(40).View with { IsEditingCamera = false } });
        session.Do("カメラ", d => SceneEdits.SetCamera(SceneEdits.SetLight(d, d.LightNow with { Color = Vector3.One }), d.CameraNow with { Position = Vector3.One }, 88));
        session.MarkSaved();
        var (own, motion) = (session.Document, At(40));

        session.WorkOn(null);

        Assert.True(session.Document.View.IsEditingCamera);
        Assert.Equal((motion.CameraNow, motion.View.ViewAngle, Vector3.One), (session.Document.CameraNow, session.Document.View.ViewAngle, session.Document.LightNow.Color));
        Assert.False(session.IsChanged);
        Assert.True(session.Undo());
        Assert.Equal((own.CameraNow, 88f, true), (session.Document.CameraNow, session.Document.View.ViewAngle, session.Document.View.IsEditingCamera));
        Assert.True(session.Redo());
        Assert.Equal(motion.CameraNow, session.Document.CameraNow);

        // Who is there already loses nothing, and without an own camera it is no step.
        Assert.True(session.Undo());
        session.WorkOn(null);
        Assert.Equal(own.CameraNow, session.Document.CameraNow);
        session = new EditSession(At(40));
        session.WorkOn(1);
        Assert.Equal((false, 1), (session.Document.View.IsEditingCamera, session.Document.View.SelectedModel));
        session.WorkOn(null);
        Assert.Null(session.UndoName);
    }

    /// <summary>MMD writes any number for the model when a project is saved in カメラ編, and it stays as it is read. Nobody gets to モデル編 without a model by it.</summary>
    [Fact]
    public void WorkOn_AModelThatIsNotThere_IsRefused()
    {
        var document = At(40) with { View = At(40).View with { IsEditingCamera = true, SelectedModel = 9 } };
        var session = new EditSession(document);
        foreach (var place in new[] { 9, 2, -1 })
        {
            Assert.Throws<EditException>(() => session.WorkOn(place));
            Assert.Same(document, session.Document);
        }

        session.WorkOn(null);
        session.WorkOn(1);
        Assert.Equal((false, 1), (session.Document.View.IsEditingCamera, session.Document.View.SelectedModel));
    }

    /// <summary>A click chooses one row. With Shift or Ctrl it adds one, or takes it away again.</summary>
    [Fact]
    public void Rows_SeveralAreChosen()
    {
        var marks = TimelineMarks.None.Choose(Light, adds: false);
        Assert.Equal("照明", Names());
        marks = marks.Choose(Gravity, adds: true);
        Assert.Equal("照明,重力", Names());
        marks = marks.Choose(Camera, adds: true).Choose(Light, adds: true);
        Assert.Equal("カメラ,重力", Names());
        marks = marks.Choose(Camera, adds: true).Choose(Gravity, adds: true);
        Assert.Equal("", Names());
        marks = marks.Choose(Camera, adds: true).Choose(Gravity, adds: true).Choose(Gravity, adds: false);
        Assert.Equal("重力", Names());

        string Names() => string.Join(",", TimelineRows.Of(At(0), marks).Where(r => r.IsSelected).Select(r => r.Name));
    }
}
