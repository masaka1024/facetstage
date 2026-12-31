using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>What setting, deleting and moving keys makes of a project. Whether MMD does the same is asked by the recordings, see EditRules.</summary>
public sealed class KeyEditTests
{
    private static readonly KeyCurve Linear = new(20, 20, 107, 107), Steep = new(5, 6, 7, 8);

    /// <summary>The project at a frame, with all values of the motion there.</summary>
    private static PmmDocument At(int frame, PmmDocument? document = null)
    {
        var session = new EditSession(document ?? Small());
        session.GoTo(frame);
        return session.Document;
    }

    private static PmmBoneKey HeadKey(PmmDocument document, int frame) => document.Models[1].Bones[1].Single(k => k.Frame == frame);

    [Fact]
    public void Register_Between_KeepsOrder()
    {
        var document = PoseEdits.SetBone(At(15), 1, 1, new Vector3(1, 2, 3), Turn(1));

        var after = KeyEdits.Register(document, [Head], 15, Usual);

        Assert.Equal([0, 10, 15, 20, 40], after.Frames(Head));
        var key = HeadKey(after, 15);
        Assert.Equal((new Vector3(1, 2, 3), Turn(1)), (key.Move, key.Turn));
        // It is the last that was set, whatever its frame is.
        Assert.Equal([0, 10, 20, 40, 15], after.Keys(Head).OrderBy(k => k.Place).Select(k => k.Frame));
        Assert.Equal([0, 10, 20, 40, 15], Written(after).Keys(Head).OrderBy(k => k.Place).Select(k => k.Frame));
        IsWhole(after);
        // What was not touched is the same object, so that the picture need not make it anew.
        Assert.Same(document.Models[0], after.Models[0]);
        Assert.True(document.Models[1].Bones[0] == after.Models[1].Bones[0]);
        Assert.True(document.Models[1].Morphs == after.Models[1].Morphs);
        Assert.True(document.Camera == after.Camera && document.Accessories == after.Accessories);
    }

    /// <summary>Two edits, the second at an earlier frame and an earlier bone: the numbers tell that it was the second.</summary>
    [Fact]
    public void Register_NumbersInTheOrderOfSetting()
    {
        var after = KeyEdits.Register(KeyEdits.Register(Small(), [Foot], 35, Usual), [Centre, Head], 5, Usual);

        var keys = Written(after).Models[1].Bones.SelectMany((b, i) => b.Select(k => (i, k.Frame, k.Place))).Where(k => k.Place > 0).OrderBy(k => k.Place).Select(k => (k.i, k.Frame));

        Assert.Equal([(2, 35), (0, 5), (1, 5)], keys.TakeLast(3));
    }

    /// <summary>Each kind takes its values from what the panels show.</summary>
    [Fact]
    public void Register_TakesTheValuesOfNow()
    {
        var parent = new PmmBoneRef(0, 2);
        var document = At(20);
        document = WithModel(document, 1, m => m with
        {
            IsVisible = false,
            Now = m.Now with { Ik = [true], Morphs = [0.7f, 0.8f], Parents = m.Now.Parents.SetItem(0, m.Now.Parents[0] with { Parent = parent }) },
        });
        document = document with
        {
            View = document.View with { ViewAngle = 41 },
            CameraNow = new PmmCameraNow(Vector3.One, new Vector3(0, 0, -33), new Vector3(0.5f), true, PmmBoneRef.None),
            LightNow = new PmmLightNow(new Vector3(0.25f), -Vector3.UnitY),
            GravityNow = new PmmGravityNow(5, 7, Vector3.UnitX, true),
            Settings = document.Settings with { SelfShadowDistance = 0.07f },
            Accessories = [document.Accessories[0] with { Now = document.Accessories[0].Now with { Transparency = 12, Parent = parent, Size = 9, Turn = Vector3.One, Position = Vector3.UnitZ, HasShadow = true, IsVisible = true } }],
        };

        var after = KeyEdits.Register(document, [.. AllTracks(document)], 20, Usual);

        foreach (var track in AllTracks(document))
        {
            Assert.Contains(20, after.Frames(track));
        }

        var model = after.Models[1];
        Assert.Equal([0.7f, 0.8f], model.Morphs.Select(m => m.Single(k => k.Frame == 20).Weight));
        var display = model.Display.Single(k => k.Frame == 20);
        Assert.Equal((false, true, parent), (display.IsVisible, display.Ik[0], display.Parents[0]));
        var camera = after.Camera.Single(k => k.Frame == 20);
        Assert.Equal((-33, Vector3.One, new Vector3(0.5f), PmmBoneRef.None, true, 41), (camera.Distance, camera.Position, camera.Angle, camera.Follow, camera.IsPerspectiveOff, camera.ViewAngle));
        var light = after.Light.Single(k => k.Frame == 20);
        Assert.Equal((new Vector3(0.25f), -Vector3.UnitY), (light.Color, light.Direction));
        var gravity = after.Gravity.Single(k => k.Frame == 20);
        Assert.Equal((5, 7, Vector3.UnitX, true), (gravity.Strength, gravity.Noise, gravity.Direction, gravity.UsesNoise));
        var shadow = after.SelfShadow.Single(k => k.Frame == 20);
        Assert.Equal((2, 0.07f), (shadow.Mode, shadow.Distance));
        var hat = after.Accessories[0].Keys.Single(k => k.Frame == 20);
        Assert.Equal(document.Accessories[0].Now with { Frame = 20, IsSelected = true, Place = hat.Place }, hat);
        IsWhole(after);
    }

    [Fact]
    public void Register_OverAKey_KeepsItsNumber()
    {
        // readme.txt, version 7.10, for the setting off, and the recording register_auto_on, 左腕, for it on.
        foreach (var (setsCurves, curve) in new[] { (false, Steep), (true, Linear) })
        {
            var document = PoseEdits.SetBone(At(20), 1, 1, default, Turn(1));

            var after = KeyEdits.Register(document, [Head], 20, new RegisterOptions(setsCurves, true));

            Assert.Equal([0, 10, 20, 40], after.Frames(Head));
            Assert.Equal((Turn(1), curve, HeadKey(document, 20).Place), (HeadKey(after, 20).Turn, KeyCurves.Of(HeadKey(after, 20), BoneCurve.Rotation), HeadKey(after, 20).Place));
        }
    }

    [Fact]
    public void Register_WithoutSettingCurves_IsLinear()
    {
        var document = Small();
        var camera = new TrackRef(TrackKind.Camera, 0, 0);

        var after = KeyEdits.Register(document, [Centre, Head, camera], 15, new RegisterOptions(false, true));

        var curves = after.Models[1].Bones.Take(2).SelectMany(b => Curves(b.Single(k => k.Frame == 15)));
        Assert.All(curves.Concat(Enum.GetValues<CameraCurve>().Select(c => KeyCurves.Of(after.Camera.Single(k => k.Frame == 15), c))), c => Assert.Equal(Linear, c));
        foreach (var track in new[] { Centre, Head, camera })
        {
            Assert.Equal(document.Keys(track), after.Keys(track).Where(k => k.Frame != 15));
        }
    }

    private static KeyCurve[] Curves(PmmBoneKey key) => [.. Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(key, c))];

    /// <summary>The places and curves of two bones in the recording register_auto_on, before and after MMD registered them at frame 40.</summary>
    [Fact]
    public void Register_SetsTheCurvesOfMmd()
    {
        // センター: behind the last key. Going on in X, turning back in Y and Z.
        Same(
            [
                Key(0, 0.55f, 0.33f, -0.42f, "12,14,33,14 43,31,56,55 74,48,79,96 5,65,102,27"), Key(10, 0.6f, 0.36f, -0.44f, "19,25,46,19 50,42,69,60 81,59,92,101 12,76,115,32"),
                Key(30, 0.65f, 0.39f, -0.46f, "26,36,59,24 57,53,82,65 88,70,105,106 19,87,28,37"),
            ],
            new Vector3(1.5f, -0.75f, 2.25f),
            "12,14,33,14 43,31,56,55 74,48,79,96 5,65,102,27", "19,25,46,19 50,42,69,60 81,59,92,101 12,76,115,32",
            "26,36,87,87 57,53,64,127 88,70,64,127 19,87,28,37", "40,40,64,127 64,0,64,127 64,0,64,127 20,20,107,107");
        // 左足ＩＫ: between two keys. Z goes on at 10 and turns back at 40.
        Same(
            [
                Key(0, 3.25f, 1.95f, -1.5f, "90,58,35,64 21,75,58,105 52,92,81,36 83,109,104,77"), Key(10, 3.3f, 1.98f, -1.52f, "97,69,48,69 28,86,71,110 59,103,94,41 90,10,117,82"),
                Key(60, 3.35f, 2.01f, -1.54f, "104,80,61,74 35,97,84,115 66,4,107,46 97,21,30,87"),
            ],
            new Vector3(0.4f, 1.2f, -1.6f),
            "90,58,35,64 21,75,58,105 52,92,81,36 83,109,104,77", "97,69,64,127 28,86,64,127 59,103,87,87 90,10,117,82",
            "64,0,64,127 64,0,64,127 40,40,64,127 20,20,107,107", "64,0,61,74 64,0,84,115 64,0,107,46 97,21,30,87");

        static PmmBoneKey Key(int frame, float x, float y, float z, string curves) =>
            new(frame, new Vector3(x, y, z), Quaternion.Identity, [.. curves.Split(' ', ',').Select(byte.Parse)], false, false) { Place = frame };

        static void Same(ImmutableArray<PmmBoneKey> keys, Vector3 move, params string[] expected)
        {
            var document = WithModel(At(40), 1, m => m with { Bones = m.Bones.SetItem(0, keys) });

            var after = KeyEdits.Register(PoseEdits.SetBone(document, 1, 0, move, Turn(1)), [Centre], 40, Usual);

            Assert.Equal(expected, after.Models[1].Bones[0].Select(k => string.Join(' ', Curves(k).Select(c => $"{c.X1},{c.Y1},{c.X2},{c.Y2}"))));
            IsWhole(after);
        }
    }

    /// <summary>首 and 頭 of the recording register_auto_on: a bone that only turns gets linear curves, and those of the keys beside it stay.</summary>
    [Fact]
    public void Register_WithoutMovement_LeavesTheOthers()
    {
        var document = At(15);

        var after = KeyEdits.Register(document, [Head], 15, Usual);

        Assert.All(Curves(HeadKey(after, 15)), c => Assert.Equal(Linear, c));
        Assert.Equal(document.Keys(Head), after.Keys(Head).Where(k => k.Frame != 15));
    }

    /// <summary>readme.txt, version 9.00: the button counts for bones that physics moves. Others never get the flag, as the recording register_auto_off shows.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Register_Physics(bool withPhysics)
    {
        var after = KeyEdits.Register(Small(), [Head, Hair], 15, new RegisterOptions(true, withPhysics));

        Assert.False(HeadKey(after, 15).IsPhysicsOff);
        Assert.Equal(!withPhysics, after.Models[1].Bones[3].Single(k => k.Frame == 15).IsPhysicsOff);
    }

    /// <summary>The recording register_auto_off for the first half. Only bones that are registered show another flag.</summary>
    [Fact]
    public void Register_ShowsThePhysicsOfTheKey()
    {
        var off = KeyEdits.Register(At(15), [Head, Hair], 15, new RegisterOptions(true, WithPhysics: false));
        Assert.Equal([false, false, false, true], off.Models[1].Now.Bones.Select(b => b.IsPhysicsOff));

        Assert.True(KeyEdits.Register(off, [Head], 15, Usual).Models[1].Now.Bones[3].IsPhysicsOff);
        Assert.False(KeyEdits.Register(off, [Hair], 15, Usual).Models[1].Now.Bones[3].IsPhysicsOff);

        // A later key without physics is not the one that was registered.
        var later = KeyEdits.Register(At(15), [Hair], 40, new RegisterOptions(true, WithPhysics: false));
        Assert.False(KeyEdits.Register(later, [Hair], 15, Usual).Models[1].Now.Bones[3].IsPhysicsOff);
    }

    /// <summary>Where the motion follows the same bone the project has no other place for the distance. No recording registers there: ASSUMED.</summary>
    [Fact]
    public void Register_WhileTheCameraFollows_KeepsTheDistance()
    {
        var document = At(20);
        var (track, distance) = (new TrackRef(TrackKind.Camera, 0, 0), new Scene.NowValues(document).Camera(20).Distance);
        Assert.True(document.CameraNow.Follow.IsBone);
        Assert.NotEqual(distance, document.CameraNow.Eye.Z);

        Assert.Equal(distance, KeyEdits.Register(document, [track], 20, Usual).Camera.Single(k => k.Frame == 20).Distance);
    }

    /// <summary>What is registered is what is shown, at 40, and not what the motion does at the other frame: it follows nothing there, or has another distance.</summary>
    [Theory]
    [InlineData(45)]
    [InlineData(55)]
    [InlineData(90)]
    public void Register_ElsewhereWhileTheCameraFollows_KeepsTheShownDistance(int frame)
    {
        var small = Small();
        var first = small.Camera[0];
        var key = first with { Frame = 40, Distance = -33, Position = new Vector3(1, 2, 3), Follow = new PmmBoneRef(5, 1) };
        var document = new Scene.NowValues(small with { Camera = [first, key, first with { Frame = 50, Distance = -80 }] }).At(40);
        Assert.Equal((key.Follow, 3f), (document.CameraNow.Follow, document.CameraNow.Eye.Z));

        Assert.Equal(-33, KeyEdits.Register(document, [new TrackRef(TrackKind.Camera, 0, 0)], frame, Usual).Camera.Single(k => k.Frame == frame).Distance);
    }

    /// <summary>A stage has no morphs, or no bones that can be listed.</summary>
    [Theory]
    [InlineData(TrackKind.Bone)]
    [InlineData(TrackKind.Display)]
    public void Register_Elsewhere_InAModelWithoutMorphs(TrackKind kind)
    {
        var document = WithModel(At(15), 1, m => m with { MorphNames = [], Morphs = [], Now = m.Now with { Morphs = [] } });

        var after = KeyEdits.Register(document, [new TrackRef(kind, 1, 0)], 60, Usual);

        Assert.Contains(60, after.Frames(new TrackRef(kind, 1, 0)));
        Assert.Empty(after.Models[1].Now.Morphs);
    }

    [Fact]
    public void Register_SelectsOnlyTheNewKeys()
    {
        var document = At(15).Select(Head, 10).Select(Centre, 0, 30).Select(new TrackRef(TrackKind.Bone, 0, 0), 0);

        var after = KeyEdits.Register(document, [Head], 15, Usual);

        Assert.Equal([15], after.SelectedFrames(Head));
        Assert.Empty(after.SelectedFrames(Centre));
        // Another model is not in the timeline, so nobody sees what happens there.
        Assert.Equal([0], after.SelectedFrames(new TrackRef(TrackKind.Bone, 0, 0)));
    }

    [Fact]
    public void Register_ClearsTheMark()
    {
        var document = PoseEdits.SetBone(PoseEdits.SetBone(At(15), 1, 1, default, Turn(1)), 1, 0, Vector3.One, Turn(1));
        Assert.Equal([true, true, false, false], document.Models[1].Now.Bones.Select(b => b.IsEdited));

        var after = KeyEdits.Register(document, [Head], 15, Usual);

        Assert.Equal([true, false, false, false], after.Models[1].Now.Bones.Select(b => b.IsEdited));
        Assert.Equal(document.Models[1].Now.Bones[1].Turn, after.Models[1].Now.Bones[1].Turn);
    }

    [Fact]
    public void LastFrame_GrowsWithTheKeys()
    {
        var document = WithModel(Small(), 1, m => m with { LastFrame = 40 });

        Assert.Equal(40, KeyEdits.Register(document, [Hair], 15, Usual).Models[1].LastFrame);
        var longer = KeyEdits.Register(document, [Hair], 77, Usual);
        Assert.Equal(77, longer.Models[1].LastFrame);
        Assert.Equal(82, KeyEdits.Move(longer, 5).Models[1].LastFrame);
        Assert.Equal(77, KeyEdits.Delete(longer).Models[1].LastFrame);
    }

    /// <summary>A key goes up to the next one that is not selected, never over it. The numbers of the recording move_onto are in EditRuleTests.</summary>
    [Fact]
    public void Move_OntoAnotherKey_StopsBesideIt()
    {
        var document = Small().Select(Head, 10);

        var after = KeyEdits.Move(document, 10);

        Assert.Equal([0, 19, 20, 40], after.Frames(Head));
        Assert.Equal(HeadKey(document, 10) with { Frame = 19 }, HeadKey(after, 19));
        Assert.Equal([19], after.SelectedFrames(Head));
        Assert.Equal([0, 19, 20, 40], KeyEdits.Move(document, 25).Frames(Head));
        Assert.Equal([0, 10, 11, 40], KeyEdits.Move(Small().Select(Head, 20), -15).Frames(Head));
        IsWhole(after);
        // It stands there already.
        Assert.Same(after, KeyEdits.Move(after, 1));
        // Another key of the selection does not wait for it.
        Assert.Equal([0, 19, 20, 50], KeyEdits.Move(document.Select(Head, 10, 40), 10).Frames(Head));
    }

    /// <summary>No recording shows two that are stopped by the same one: ASSUMED.</summary>
    [Fact]
    public void Move_SeveralAgainstOne_KeepTheirOrder()
    {
        var document = Small().Select(Head, 10, 20);

        Assert.Equal([0, 20, 30, 40], KeyEdits.Move(document, 10).Frames(Head));
        Assert.Equal([0, 35, 39, 40], KeyEdits.Move(document, 25).Frames(Head));
        var right = KeyEdits.Move(document, 200);
        Assert.Equal([0, 38, 39, 40], right.Frames(Head));
        Assert.Equal([38, 39], right.SelectedFrames(Head));
        Assert.Equal(document.Keys(Head).Skip(1).Take(2).Select(k => k.Place), right.Keys(Head).Skip(1).Take(2).Select(k => k.Place));
        Assert.Equal([0, 1, 2, 40], KeyEdits.Move(document, -200).Frames(Head));
        Assert.Equal([0, 5, 15, 40], KeyEdits.Move(document, -5).Frames(Head));
        IsWhole(right);
    }

    /// <summary>Of expressions, the display and the camera no recording shows it: ASSUMED.</summary>
    [Fact]
    public void Move_StopsInEveryKindOfTrack()
    {
        var (morph, display, camera) = (new TrackRef(TrackKind.Morph, 1, 1), new TrackRef(TrackKind.Display, 1, 0), new TrackRef(TrackKind.Camera, 0, 0));
        var document = Small().Select(morph, 10).Select(display, 15).Select(camera, 10);

        var model = KeyEdits.Move(document, 100);

        Assert.Equal([0, 29, 30], model.Frames(morph));
        Assert.Equal([0, 49, 50], model.Frames(display));
        Assert.Equal([0, 29, 30], KeyEdits.Move(document.InCameraMode(), 100).Frames(camera));
    }

    /// <summary>The first key is an obstacle like the others, so the one behind it comes to 1 at most, as in the recording move_left.</summary>
    [Fact]
    public void Move_BeforeTheBeginning_StopsBesideTheFirst()
    {
        var document = Small().Select(Head, 10, 20);

        var after = KeyEdits.Move(document, -15);

        Assert.Equal([0, 1, 5, 40], after.Frames(Head));
        Assert.Equal(HeadKey(document, 10) with { Frame = 1 }, HeadKey(after, 1));
        Assert.Equal(after.Frames(Head), KeyEdits.Move(document.Select(Head, 0, 10, 20), -15).Frames(Head));
        IsWhole(after);
    }

    [Fact]
    public void Move_FrameZeroStays()
    {
        var document = Small().Select(Head, 0, 10);

        var after = KeyEdits.Move(document, 5);

        Assert.Equal([0, 15, 20, 40], after.Frames(Head));
        Assert.Same(document.Keys(Head)[0], after.Keys(Head)[0]);
        Assert.Same(document, KeyEdits.Move(document, 0));
        var onlyZero = document.Select(Head, 0);
        Assert.Same(onlyZero, KeyEdits.Move(onlyZero, 7));
    }

    [Fact]
    public void Delete_KeepsFrameZero()
    {
        var document = Small();
        foreach (var track in AllTracks(document))
        {
            document = document.Select(track, _ => true);
        }

        var model = KeyEdits.Delete(document);
        var both = KeyEdits.Delete(model.InCameraMode());

        foreach (var track in AllTracks(document).Where(t => t.Owner == 1 || t.Kind >= TrackKind.Camera))
        {
            Assert.Equal([0], both.Frames(track));
            Assert.Empty(both.SelectedFrames(track));
            Assert.Equal(track.Kind >= TrackKind.Camera ? document.Frames(track) : [0], model.Frames(track));
        }

        IsWhole(both);
        Assert.Same(both, KeyEdits.Delete(both));

        // Of bones and expressions nothing is left there.
        Assert.All(both.Models[1].Bones, b => Assert.Equal((Vector3.Zero, Quaternion.Identity), (b[0].Move, b[0].Turn)));
        Assert.All(both.Models[1].Morphs, m => Assert.Equal(0, m[0].Weight));
        // In camera mode each has the values of a new project; the recording scene_delete has them all.
        Assert.Equal((-45, new Vector3(0, 10, 0), document.Camera[0].ViewAngle), (both.Camera[0].Distance, both.Camera[0].Position, both.Camera[0].ViewAngle));
    }

    /// <summary>With 自動設定 the key behind gets a new curve, or the last one when there is none. Without it the others stay as they are.</summary>
    [Fact]
    public void Delete_SetsTheNextCurve()
    {
        var document = Small().Select(Head, 10);

        Assert.Equal(document.Keys(Head).Where(k => k.Frame != 10), KeyEdits.Delete(document, setsCurves: false).Keys(Head));
        var after = KeyEdits.Delete(document, setsCurves: true);
        Assert.All(Curves(HeadKey(after, 20)), c => Assert.Equal(Linear, c));
        Assert.Same(HeadKey(document, 40), HeadKey(after, 40));
        Assert.All(Curves(HeadKey(KeyEdits.Delete(Small().Select(Head, 40)), 20)), c => Assert.Equal(Linear, c));
    }

    [Fact]
    public void Delete_InTheMiddle_KeepsTheOthers()
    {
        var document = Small().Select(Head, 20);

        var after = KeyEdits.Delete(document, setsCurves: false);

        Assert.Equal(document.Keys(Head).Where(k => k.Frame != 20), after.Keys(Head));
    }

    /// <summary>Selected keys that the timeline does not show stay: those of the other model, and those of the camera or of the model.</summary>
    [Fact]
    public void DeleteAndMove_OnlyWhatIsShown()
    {
        var (camera, other) = (new TrackRef(TrackKind.Camera, 0, 0), new TrackRef(TrackKind.Bone, 0, 1));
        var document = KeyEdits.Register(Small(), [other], 15, Usual).Select(other, 15).Select(Head, 10).Select(camera, 10);

        foreach (var change in new Func<PmmDocument, PmmDocument>[] { KeyEdits.Delete, d => KeyEdits.Move(d, 1) })
        {
            var model = change(document);
            Assert.Equal((false, true, true), (Has(model, Head, 10), Has(model, camera, 10), Has(model, other, 15)));
            var stage = change(document.InCameraMode());
            Assert.Equal((true, false, true), (Has(stage, Head, 10), Has(stage, camera, 10), Has(stage, other, 15)));
        }

        static bool Has(PmmDocument d, TrackRef track, int frame) => d.Frames(track).Contains(frame);
    }

    [Fact]
    public void Frame_Beyond600000_IsRefused()
    {
        var document = Small().Select(Foot, 600_000).Select(Head, 40);
        Assert.Equal([0, 600_000], KeyEdits.Register(document, [Hair], 600_000, Usual).Frames(Hair));

        Assert.Contains("600,001", Assert.Throws<EditException>(() => KeyEdits.Register(document, [Head], 600_001, Usual)).Message);
        Assert.Throws<EditException>(() => KeyEdits.Register(document, [Head], -1, Usual));
        Assert.Contains("600,000", Assert.Throws<EditException>(() => KeyEdits.Move(document, 1)).Message);
        Assert.Throws<EditException>(() => KeyEdits.Move(document, int.MaxValue));
        Assert.Equal([0, 25, 599_999], KeyEdits.Move(document, -1).Frames(Foot));
        var farLeft = KeyEdits.Move(document, int.MinValue);
        Assert.Equal([0, 10, 20, 21], farLeft.Frames(Head));
        Assert.Equal([0, 25, 26], farLeft.Frames(Foot));
        // One that is stopped before the end is no reason to refuse, but nothing moves when another would go behind it.
        Assert.Equal([0, 599_999, 600_000], KeyEdits.Move(Small().Select(Foot, 25), int.MaxValue).Frames(Foot));

        var session = new EditSession(document);
        Assert.Contains("600,001", Assert.Throws<EditException>(() => session.GoTo(600_001)).Message);
        Assert.Throws<EditException>(() => session.GoTo(-1));
        Assert.Same(document, session.Document);
        session.GoTo(600_000);
        Assert.Equal(600_000, session.Frame);
    }

    /// <summary>For the picture while the user drags: the check refuses just what the move refuses, and the tracks that are moved alone come to where they come with all.</summary>
    [Fact]
    public void MoveOnly_AndCheckMove_AgreeWithMove()
    {
        const int last = KeyEdits.LastFrame;
        foreach (var document in new[] { Small().Select(Head, 10, 20), Small().Select(Head, 0, 10), Small().Select(Head), WithModel(Small(), 1, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1], m.Bones[1][0] with { Frame = last - 3, IsSelected = true }]) }) })
        {
            foreach (var frames in new[] { -last, -11, -1, 0, 1, 3, 4, 25, last - 20, last - 19, last })
            {
                var moved = Record.Exception(() => KeyEdits.Move(document, frames));
                Assert.Equal((frames, moved?.Message), (frames, Record.Exception(() => KeyEdits.CheckMove(document, frames))?.Message));
                if (moved is null)
                {
                    var (all, some) = (KeyEdits.Move(document, frames), KeyEdits.MoveOnly(document, frames, [Head, Foot, Head]));
                    Assert.Equal((IEnumerable<int>[])[all.Frames(Head), all.Frames(Foot), document.Frames(Hair)], (IEnumerable<int>[])[some.Frames(Head), some.Frames(Foot), some.Frames(Hair)]);
                }
            }
        }
    }

    /// <summary>A project can come with keys that are too far behind. They can be brought back, and others with them, but nothing goes further.</summary>
    [Fact]
    public void Move_OfAKeyBeyondTheEnd()
    {
        var document = WithModel(Small(), 1, m => m with { Bones = m.Bones.SetItem(1, m.Bones[1].SetItem(3, m.Bones[1][3] with { Frame = 700_000 })) }).Select(Head, 10, 700_000);

        Assert.Equal([0, 5, 20, 699_995], KeyEdits.Move(document, -5).Frames(Head));
        Assert.Throws<EditException>(() => KeyEdits.Move(document, 1));
    }

    [Fact]
    public void Tracks_ThatAreNot_AreRefused()
    {
        Assert.ThrowsAny<ArgumentException>(() => KeyEdits.Register(Small(), [new TrackRef(TrackKind.Bone, -1, 0)], 5, Usual));
        Assert.ThrowsAny<Exception>(() => KeyEdits.Register(Small(), [new TrackRef(TrackKind.Bone, 2, 0)], 5, Usual));
    }

    /// <summary>When the keys around the shown frame change, the model shows the motion, and what was changed without a key is gone, as the recording delete has it.</summary>
    [Fact]
    public void Delete_ShowsTheMotion()
    {
        var document = PoseEdits.SetBone(At(20), 1, 0, new Vector3(7, 7, 7), Turn(1)).Select(Head, 20).Select(Centre, 30).Select(new TrackRef(TrackKind.Morph, 1, 1), 30, 10);

        var after = KeyEdits.Delete(document);

        var expected = At(20, after with { Settings = after.Settings with { CurrentFrame = 0 } }).Models[1].Now;
        Assert.NotEqual(document.Models[1].Now.Bones[1], after.Models[1].Now.Bones[1]);
        Assert.Equal(expected.Bones[1], after.Models[1].Now.Bones[1]);
        Assert.Equal(expected.Morphs, after.Models[1].Now.Morphs);
        // Also that of a bone whose keys are the same. MMD leaves the mark.
        Assert.Equal(document.Models[1].Now.Bones[0] with { Move = expected.Bones[0].Move, Turn = expected.Bones[0].Turn }, after.Models[1].Now.Bones[0]);
        var session = new EditSession(after);
        session.GoTo(21);
        Assert.Null(session.UndoName);
    }

    [Fact]
    public void Pose_SetsAndMarks()
    {
        var document = Small();

        var after = PoseEdits.SetMorph(PoseEdits.SetBone(document, 1, 1, Vector3.One, Turn(0.3f)), 1, 0, 0.4f);

        var old = document.Models[1].Now.Bones[1];
        Assert.Equal(old with { Move = Vector3.One, Turn = Turn(0.3f), IsEdited = true }, after.Models[1].Now.Bones[1]);
        Assert.Equal([0.4f, 0], after.Models[1].Now.Morphs);
        Assert.Same(after, PoseEdits.SetBone(PoseEdits.SetMorph(after, 1, 0, 0.4f), 1, 1, Vector3.One, Turn(0.3f)));
        Assert.True(document.Models[1].Bones == after.Models[1].Bones);
        IsWhole(after);
    }

    /// <summary>What no file can hold never gets into a project. A turn is always one.</summary>
    [Fact]
    public void Pose_NoNumber_IsRefused()
    {
        var document = Small();
        Assert.Throws<EditException>(() => PoseEdits.SetBone(document, 1, 1, new Vector3(0, float.NaN, 0), Quaternion.Identity));
        Assert.Throws<EditException>(() => PoseEdits.SetBone(document, 1, 1, default, new Quaternion(0, 0, 0, float.PositiveInfinity)));
        Assert.Throws<EditException>(() => PoseEdits.SetBone(document, 1, 1, default, default));
        Assert.Throws<EditException>(() => PoseEdits.SetMorph(document, 1, 1, float.NaN));

        // A damaged file can have a turn of zeros; the bone can still be moved.
        var damaged = WithModel(document, 1, m => m with { Now = m.Now with { Bones = m.Now.Bones.SetItem(1, m.Now.Bones[1] with { Turn = default }) } });
        Assert.Equal((Vector3.One, Quaternion.Identity), PoseEdits.SetBone(damaged, 1, 1, Vector3.One, default).Models[1].Now.Bones[1] is var bone ? (bone.Move, bone.Turn) : default);

        var turn = PoseEdits.SetBone(document, 1, 1, default, new Quaternion(0, 0, 3, 4)).Models[1].Now.Bones[1].Turn;
        Assert.Equal(new Quaternion(0, 0, 0.6f, 0.8f), turn);
    }

    /// <summary>A model whose file is missing can still be worked on, by its names in the project.</summary>
    [Fact]
    public void MissingModel_CanBeEdited()
    {
        var document = At(15, WithModel(Small(), 1, m => m with { Data = null }));
        document = PoseEdits.SetBone(document, 1, 1, default, Turn(1));

        var after = KeyEdits.Register(document, [Head, Hair], 15, Usual);

        Assert.Equal(Turn(1), HeadKey(after, 15).Turn);
        IsWhole(after);
    }
}
