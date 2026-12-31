using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>The curves of the selected keys. That the panel does it in the window stands in <see cref="PanelTests"/>.</summary>
public sealed class CurveTests
{
    private static readonly KeyCurve New = new(11, 22, 33, 44), Straight = new(20, 20, 107, 107);

    /// <summary>However far a point is pulled out, and whatever a file says.</summary>
    [Fact]
    public void Curve_StaysInside()
    {
        var after = CurveEdits.Set(Small().Select(Head, 10), CurveTarget.All, new KeyCurve(200, 128, 255, 127));

        Assert.Equal([new KeyCurve(127, 127, 127, 127)], CurveEdits.Of(after, CurveTarget.All));
        IsWhole(after);
    }

    /// <summary>All selected ones get it, of whatever bone, and only the curve that is meant. Expressions have none.</summary>
    [Theory]
    [InlineData(CurveTarget.X, 0)]
    [InlineData(CurveTarget.Y, 1)]
    [InlineData(CurveTarget.Z, 2)]
    [InlineData(CurveTarget.Rotation, 3)]
    [InlineData(CurveTarget.All, -1)]
    public void Curve_ManyKeys(CurveTarget target, int curve)
    {
        var anger = new TrackRef(TrackKind.Morph, 1, 1);
        var before = Small().Select(Head, 10, 40).Select(Centre, 0, 30).Select(anger, 10).Select(new TrackRef(TrackKind.Camera, 0, 0), 10);

        var after = CurveEdits.Set(before, target, New);

        foreach (var (track, frame) in new[] { (Head, 10), (Head, 40), (Centre, 0), (Centre, 30) })
        {
            var (old, now) = (KeyOf(before, track, frame), KeyOf(after, track, frame));
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal(curve == i || curve < 0 ? New : KeyCurves.Of(old, (BoneCurve)i), KeyCurves.Of(now, (BoneCurve)i));
            }

            Assert.Equal(old with { Interpolation = now.Interpolation }, now);
        }

        Assert.Same(KeyOf(before, Head, 20), KeyOf(after, Head, 20));
        Assert.True(before.Camera == after.Camera && before.Models[1].Morphs == after.Models[1].Morphs && before.Models[1].Bones[2] == after.Models[1].Bones[2]);
        Assert.Equal([New], CurveEdits.Of(after, target));
        Assert.Same(after, CurveEdits.Set(after, target, New));
        IsWhole(after);
    }

    /// <summary>A bone has no curve for the distance and the view angle, and what is not selected is not meant.</summary>
    [Fact]
    public void Curve_WhereThereIsNone_IsNoEdit()
    {
        var (before, none) = (Small().Select(Head, 10), Small());

        Assert.Same(before, CurveEdits.Set(before, CurveTarget.Distance, New));
        Assert.Empty(CurveEdits.Of(before, CurveTarget.ViewAngle));
        Assert.Same(none, CurveEdits.Set(none, CurveTarget.All, New));
        Assert.Empty(CurveEdits.Of(none, CurveTarget.All));
    }

    [Fact]
    public void Curve_OfTheCamera()
    {
        var before = Small().InCameraMode().Select(new TrackRef(TrackKind.Camera, 0, 0), 30).Select(Head, 10);

        var after = CurveEdits.Set(before, CurveTarget.Distance, New);

        Assert.Equal(New, KeyCurves.Of(after.Camera[2], CameraCurve.Distance));
        Assert.Equal(KeyCurves.Of(before.Camera[2], CameraCurve.ViewAngle), KeyCurves.Of(after.Camera[2], CameraCurve.ViewAngle));
        Assert.Same(before.Models[1], after.Models[1]);
        Assert.Equal([Straight], CurveEdits.Of(CurveEdits.Set(before, CurveTarget.All, Straight), CurveTarget.All));
        IsWhole(after);
    }

    /// <summary>What the panel shows follows: a value that is that of the motion stays so, and one without a key stays as it is.</summary>
    [Fact]
    public void Curve_ThePoseFollows()
    {
        var before = Small().Select(Head, 40).Select(Centre, 30);
        before = PoseEdits.SetBone(new NowValues(before).At(25), 1, 0, default, Turn(1));

        var after = CurveEdits.Set(before, CurveTarget.All, New);

        Assert.NotEqual(before.Models[1].Now.Bones[1].Turn, after.Models[1].Now.Bones[1].Turn);
        Assert.Equal(new NowValues(after).Bone(1, 1, 25).Turn, after.Models[1].Now.Bones[1].Turn);
        Assert.Equal(before.Models[1].Now.Bones[0], after.Models[1].Now.Bones[0]);
    }

    /// <summary>自動設定 as recorded: with it on the place goes smoothly through the keys around, with it off the new key alone is straight and no other changes.</summary>
    [Theory]
    [InlineData("register_auto_on", true)]
    [InlineData("register_auto_off", false)]
    public void Curve_AutomaticOnAndOff(string name, bool isOn)
    {
        var recording = EditRecordings.Get(name);
        var before = EditRuleTests.Opened(recording.Before);
        var bones = before.Models[0].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index).ToArray();

        var after = KeyEdits.Register(before, [.. bones.Select(b => new TrackRef(TrackKind.Bone, 0, b))], before.Settings.CurrentFrame, new RegisterOptions(isOn, WithPhysics: isOn));

        Assert.All(bones, bone => Assert.Equal(Curves(recording.After, bone), Curves(after, bone)));
        Assert.Equal(isOn, bones.Any(bone => Others(before, bone).Except(Others(after, bone)).Any()));

        static string[] Curves(PmmDocument document, int bone) => [.. document.Models[0].Bones[bone].Select(k => $"{k.Frame}: {string.Join(',', k.Interpolation)}")];

        static string[] Others(PmmDocument document, int bone) => [.. document.Models[0].Bones[bone].Where(k => k.Frame != 40).Select(k => $"{k.Frame}: {string.Join(',', k.Interpolation)}")];
    }

    private static PmmBoneKey KeyOf(PmmDocument document, TrackRef track, int frame) => (PmmBoneKey)document.Keys(track).Single(k => k.Frame == frame);
}
