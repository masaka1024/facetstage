using System.Buffers.Binary;
using System.Numerics;
using FacetStage.Compare;

namespace FacetStage.Tests;

public sealed class MotionCompareTests
{
    private static readonly MotionModel Doll = new(@"C:\a\人形.pmx", ["全ての親", "頭", "手"], ["あ", "笑い"]);
    private static readonly MotionModel Cat = new(@"C:\a\猫.pmd", ["胴"], []);

    /// <summary>Everything in it moves a little with every frame.</summary>
    private static MotionFrame Frame(int number, params MotionModel[] models)
    {
        var bone = Matrix4x4.CreateFromYawPitchRoll(number * 0.01f, 0.2f, 0) * Matrix4x4.CreateTranslation(number * 0.1f, 10, 0);
        var camera = new MotionCamera(Matrix4x4.CreateRotationY(number * 0.01f), Matrix4x4.CreateTranslation(0, 0, 45), Matrix4x4.CreateScale(2, 3, 1));
        var light = new MotionLight(new Vector4(0.6f), new Vector4(0.6f), new Vector4(0.6f), new Vector3(-0.5f, -1, number * 0.001f));
        return new MotionFrame(
            number / 30f, (number + 1) / 30f, camera, light,
            [.. (models.Length == 0 ? [Doll] : models).Select((m, i) => new MotionModelState(
                m, 100 + i, i + 1, true, [.. m.Bones.Select((_, k) => bone * Matrix4x4.CreateTranslation(0, k, 0))], [.. m.Morphs.Select(_ => number * 0.002f)]))],
            [new MotionAccessoryState(@"C:\a\negi.x", 7, -1, true, Matrix4x4.CreateScale(10) * Matrix4x4.CreateTranslation(number, 0, 0), [number, 0, 0, 0, 0, 0, 10, 1])]);
    }

    private static MotionLog Log(params IEnumerable<MotionFrame> frames) => new() { Frames = [.. frames] };

    private static MotionLog Frames(int first, int last) => Log(Enumerable.Range(first, last - first + 1).Select(i => Frame(i)));

    /// <summary>Frames 0 to 40 with one of them changed.</summary>
    private static MotionLog Changed(int number, Func<MotionFrame, MotionFrame> change) =>
        Log(Enumerable.Range(0, 41).Select(i => i == number ? change(Frame(i)) : Frame(i)));

    private static Func<MotionFrame, MotionFrame> Model(Func<MotionModelState, MotionModelState> change) =>
        f => f with { Models = [change(f.Models[0]), .. f.Models[1..]] };

    private static T[] With<T>(T[] values, int index, T value) => [.. values.Select((v, i) => i == index ? value : v)];

    private static byte[] Bytes(params IEnumerable<MotionFrame> frames)
    {
        var stream = new MemoryStream();
        var writer = new MotionLogWriter(stream);
        foreach (var frame in frames)
        {
            writer.Write(frame);
        }

        return stream.ToArray();
    }

    private static MotionLog Read(byte[] bytes) => MotionLog.Read(new MemoryStream(bytes));

    private static void AssertNeverPasses(MotionResult result, string problem)
    {
        Assert.False(result.Passed);
        Assert.Contains(result.Problems, p => p.Contains(problem));
        Assert.All([result.WorstBone, result.WorstMorph, result.WorstCamera], value => Assert.Equal(double.PositiveInfinity, value));
    }

    [Fact]
    public void SameLog_IsZero()
    {
        var result = MotionCompare.Compare(Frames(0, 40), Frames(0, 40));

        Assert.Equal((0, 0, 0), (result.WorstBone, result.WorstMorph, result.WorstCamera));
        Assert.Equal((0, 0, 0), (result.WorstTurned, result.WorstLight, result.WorstAccessory));
        Assert.Equal(41, result.ComparedFrames);
        Assert.Empty(result.Problems);
        Assert.True(result.Passed);
    }

    [Fact]
    public void OneBoneOff_IsNamed()
    {
        var actual = Changed(17, Model(m => m with { Bones = With(m.Bones, 1, m.Bones[1] * Matrix4x4.CreateTranslation(0, 0, 0.002f)) }));

        var result = MotionCompare.Compare(Frames(0, 40), actual);

        Assert.Equal(("頭", 17), (result.BoneName, result.BoneFrame));
        Assert.Equal(0.002, result.WorstBone, 1e-5);
        Assert.Equal(new BoneDifference("人形.pmx", "頭", 17, result.WorstBone, result.WorstTurned, true), Assert.Single(result.WorstBones));
        Assert.False(result.Passed);
    }

    [Fact]
    public void OnlyTurnedBone_IsFound()
    {
        var turned = Matrix4x4.CreateRotationX(0.01f);    // about X, so the point on the X axis stays
        var result = MotionCompare.Compare(Frames(0, 40), Changed(5, Model(m => m with { Bones = With(m.Bones, 2, turned * m.Bones[2]) })));

        Assert.Equal(0, result.WorstBone);
        Assert.Equal(0.01, result.WorstTurned, 1e-4);
        Assert.Equal(("手", 5), (result.WorstBones[0].Bone, result.WorstBones[0].Frame));
        Assert.False(result.Passed);
    }

    [Fact]
    public void ShiftedByOneFrame_Fails()
    {
        var shifted = Log(Enumerable.Range(0, 41).Select(i => Frame(i + 1) with { Time = i / 30f }));

        var result = MotionCompare.Compare(Frames(0, 40), shifted);

        Assert.Equal(0.1, result.WorstBone, 1e-4);
        Assert.False(result.Passed);
    }

    [Fact]
    public void MissingFrames_IsNotAPass()
    {
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), Frames(0, 30)), "31");
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 30), Frames(0, 40)), "基準");
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), Log(Frames(0, 40).Frames.Where(f => f.Number != 20))), "20");
    }

    /// <summary>What both lack would otherwise stay unseen.</summary>
    [Fact]
    public void SameGapInBoth_IsNotAPass()
    {
        var gap = Log(Frames(0, 40).Frames.Where(f => f.Number is < 10 or > 12));

        AssertNeverPasses(MotionCompare.Compare(gap, gap), "10");
    }

    [Fact]
    public void EmptyLog_IsNotAPass()
    {
        AssertNeverPasses(MotionCompare.Compare(Log(), Log()), "ありません");
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), Log()), "ありません");
        AssertNeverPasses(MotionCompare.Compare(Log(), Frames(0, 40)), "ありません");
    }

    [Fact]
    public void NoModelAnywhere_IsNotAPass()
    {
        var empty = Log(Frames(0, 3).Frames.Select(f => f with { Models = [], Accessories = [], Camera = null }));

        AssertNeverPasses(MotionCompare.Compare(empty, empty), "モデル");
    }

    [Fact]
    public void MissingModelOrBone_IsNotAPass()
    {
        var one = Log(Enumerable.Range(0, 5).Select(i => Frame(i, Doll)));
        var two = Log(Enumerable.Range(0, 5).Select(i => Frame(i, Doll, Cat)));
        var fewer = Log(Enumerable.Range(0, 5).Select(i => Frame(i, Doll with { Bones = ["全ての親", "頭"] })));
        var renamed = Log(Enumerable.Range(0, 5).Select(i => Frame(i, Doll with { Bones = ["全ての親", "首", "手"] })));

        AssertNeverPasses(MotionCompare.Compare(two, one), "モデルの数");
        AssertNeverPasses(MotionCompare.Compare(one, two), "モデルの数");
        AssertNeverPasses(MotionCompare.Compare(one, fewer), "ボーン");
        AssertNeverPasses(MotionCompare.Compare(one, renamed), "首");
        AssertNeverPasses(MotionCompare.Compare(one, Log(Enumerable.Range(0, 5).Select(i => Frame(i, Cat)))), "猫.pmd");
    }

    [Fact]
    public void SameModelInAnotherFolder_IsCompared()
    {
        var moved = Doll with { File = @"D:\b\人形.pmx" };

        Assert.True(MotionCompare.Compare(Frames(0, 4), Log(Enumerable.Range(0, 5).Select(i => Frame(i, moved)))).Passed);
    }

    [Fact]
    public void UnknownNumbers_AreNotAPass()
    {
        var bone = new Matrix4x4 { M11 = float.NaN };
        var bones = MotionCompare.Compare(Frames(0, 40), Changed(3, Model(m => m with { Bones = With(m.Bones, 0, bone) })));
        var both = Changed(3, Model(m => m with { Morphs = [float.NaN, 0] }));

        Assert.Equal(double.PositiveInfinity, bones.WorstTurned);
        Assert.False(bones.Passed);
        Assert.False(MotionCompare.Compare(both, both).Passed);
    }

    /// <summary>A bone without numbers is named, never looks like a pass, and does not hide how far the others are off.</summary>
    [Fact]
    public void UnknownBones_AreNamed_AndTheOthersStillJudged()
    {
        var nowhere = new Matrix4x4 { M42 = float.NaN };
        var log = Frames(0, 40);
        var other = Changed(4, Model(m => m with { Bones = With(m.Bones, 0, m.Bones[0] * Matrix4x4.CreateTranslation(0, 0.5f, 0)) }));
        var actual = Log(other.Frames.Select(f => f.Number is 3 or 7 ? Model(m => m with { Bones = With(m.Bones, 1, nowhere) })(f) : f));

        var result = MotionCompare.Compare(log, actual);

        var unknown = Assert.Single(result.UnknownBones);
        Assert.Equal((log.Frames[0].Models[0].Model.Bones[1], false, 3, 2), (unknown.Bone, unknown.IsInReference, unknown.Frame, unknown.Frames));
        var worst = Assert.Single(result.WorstBones);
        Assert.Equal((log.Frames[0].Models[0].Model.Bones[0], 4), (worst.Bone, worst.Frame));
        Assert.Equal(0.5, worst.Position, 1e-6);
        Assert.Equal((false, double.PositiveInfinity, 0, 0), (result.Passed, result.WorstBone, result.Problems.Count, result.WorstMorph));

        // Nobody knows it on either side.
        var both = MotionCompare.Compare(actual, actual);
        Assert.Equal([true, false], both.UnknownBones.Select(b => b.IsInReference).OrderDescending());
        Assert.False(both.Passed);
        Assert.Empty(MotionCompare.Compare(log, log).UnknownBones);
    }

    [Fact]
    public void MorphOff_IsNamed()
    {
        var result = MotionCompare.Compare(Frames(0, 40), Changed(9, Model(m => m with { Morphs = [m.Morphs[0], m.Morphs[1] + 0.0002f] })));

        Assert.Equal(("笑い", 9), (result.MorphName, result.MorphFrame));
        Assert.Equal(0.0002, result.WorstMorph, 1e-6);
        Assert.False(result.Passed);
    }

    [Fact]
    public void HiddenInOnlyOne_IsNotAPass() =>
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), Changed(8, Model(m => m with { Displayed = false }))), "表示");

    [Fact]
    public void Camera_IsComparedAsAWhole()
    {
        // The same view, whichever of the two matrices holds it.
        var other = Log(Frames(0, 40).Frames.Select(f => f with { Camera = new MotionCamera(f.Camera!.World * f.Camera.View, Matrix4x4.Identity, f.Camera.Projection) }));
        var wider = Changed(4, f => f with { Camera = f.Camera! with { Projection = Matrix4x4.CreateScale(2, 3.01f, 1) } });
        var unknown = Changed(4, f => f with { Camera = null });

        Assert.True(MotionCompare.Compare(Frames(0, 40), other).Passed);
        var result = MotionCompare.Compare(Frames(0, 40), wider);
        Assert.Equal(0.01, result.WorstCamera, 1e-5);
        Assert.False(result.Passed);
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), unknown), "カメラ");
        AssertNeverPasses(MotionCompare.Compare(unknown, Frames(0, 40)), "基準のカメラが分からないフレームが 1 ");
    }

    /// <summary>A recording that knows no camera or no light proves nothing about them.</summary>
    [Fact]
    public void NoCameraOrLightInBoth_IsNotAPass()
    {
        var blind = Log(Frames(0, 40).Frames.Select(f => f with { Camera = null }));
        var dark = Log(Frames(0, 40).Frames.Select(f => f with { Light = null }));

        AssertNeverPasses(MotionCompare.Compare(blind, blind), "基準のカメラが分からないフレームが 41 ");
        AssertNeverPasses(MotionCompare.Compare(dark, dark), "基準の照明が分からないフレームが 41 ");
    }

    [Fact]
    public void NoCameraWhileAllModelsAreHidden_IsAllowedAndCounted()
    {
        var hide = Model(m => m with { Displayed = false });
        MotionLog Hidden(int first, int last) => Log(Frames(0, 40).Frames.Select(f => f.Number >= first && f.Number <= last ? hide(f) with { Camera = null, Light = null } : f));

        var result = MotionCompare.Compare(Hidden(10, 20), Hidden(10, 20));
        Assert.True(result.Passed);
        Assert.Equal(11, result.FramesWithoutCamera);
        AssertNeverPasses(MotionCompare.Compare(Hidden(0, 40), Hidden(0, 40)), "カメラ");
    }

    [Fact]
    public void FramesWithoutTime_AreNotAPass()
    {
        var unknown = Log([.. Frames(0, 40).Frames, Frame(41) with { Time = float.NaN }]);

        AssertNeverPasses(MotionCompare.Compare(unknown, Frames(0, 40)), "時刻が分からない");
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), unknown), "時刻が分からない");
    }

    [Fact]
    public void AccessoryOrLightOff_Fails()
    {
        var size = MotionCompare.Compare(Frames(0, 40), Changed(6, f => f with { Accessories = [f.Accessories[0] with { Values = [6, 0, 0, 0, 0, 0, 11, 1] }] }));
        var place = MotionCompare.Compare(Frames(0, 40), Changed(6, f => f with { Accessories = [f.Accessories[0] with { World = Matrix4x4.Identity }] }));
        var light = MotionCompare.Compare(Frames(0, 40), Changed(6, f => f with { Light = f.Light! with { Direction = Vector3.UnitX } }));

        Assert.Equal((1, "negi.x", 6), (size.WorstAccessory, size.AccessoryName, size.AccessoryFrame));
        Assert.True(place.WorstAccessory > 9);
        Assert.True(light.WorstLight > 1);
        Assert.All([size, place, light], r => Assert.False(r.Passed));
        AssertNeverPasses(MotionCompare.Compare(Frames(0, 40), Changed(6, f => f with { Accessories = [] })), "アクセサリ");
    }

    [Fact]
    public void WorstBones_AreTenDifferentOnes()
    {
        var model = new MotionModel("多.pmx", [.. Enumerable.Range(0, 30).Select(i => $"b{i}")], []);
        var off = Log(Enumerable.Range(0, 5).Select(n => Model(m => m with
        {
            Bones = [.. m.Bones.Select((b, i) => b * Matrix4x4.CreateTranslation(0, 0, n * i))],
        })(Frame(n, model))));

        var result = MotionCompare.Compare(Log(Enumerable.Range(0, 5).Select(n => Frame(n, model))), off);

        Assert.Equal(Enumerable.Range(20, 10).Reverse().Select(i => $"b{i}"), result.WorstBones.Select(b => b.Bone));
        Assert.All(result.WorstBones, b => Assert.Equal(4, b.Frame));
    }

    [Fact]
    public void StandingStill_CountsOnlyWhatBelongsToTheMotion()
    {
        // MMD: an empty start, the project at frame 0, then the motion, more drawings of its end, and back to frame 0.
        var settling = Model(m => m with { Bones = [.. m.Bones.Select(b => b * Matrix4x4.CreateTranslation(9, 0, 0))] });
        var recorded = Log([Frame(0) with { Models = [], Accessories = [] }, settling(Frame(0)), .. Frames(0, 40).Frames, settling(Frame(40)), settling(Frame(0))]);

        Assert.Equal(2, recorded.Runs().Count);
        Assert.Equal(41, recorded.LongestRun().Count);
        Assert.True(MotionCompare.Compare(recorded, Frames(0, 40)).Passed);
    }

    [Fact]
    public void Log_SurvivesTheRoundTrip()
    {
        var frames = new[] { Frame(0), Frame(1) with { Camera = null, Light = null }, Frame(2, Doll, Cat), Frame(3, Cat) };

        var log = Read(Bytes(frames));

        Assert.False(log.IsCut);
        Assert.Equal(frames.Length, log.Frames.Count);
        foreach (var (expected, actual) in frames.Zip(log.Frames))
        {
            Assert.Equal(expected with { Models = [], Accessories = [] }, actual with { Models = [], Accessories = [] }, new FrameWithoutArrays());
            Assert.Equal(expected.Models.Select(m => m.Model.File), actual.Models.Select(m => m.Model.File));
            Assert.Equal(expected.Models.SelectMany(m => m.Model.Bones), actual.Models.SelectMany(m => m.Model.Bones));
            Assert.Equal(expected.Models.SelectMany(m => m.Bones), actual.Models.SelectMany(m => m.Bones));
            Assert.Equal(expected.Models.SelectMany(m => m.Morphs), actual.Models.SelectMany(m => m.Morphs));
            Assert.Equal(expected.Models.Select(m => (m.Id, m.Order, m.Displayed)), actual.Models.Select(m => (m.Id, m.Order, m.Displayed)));
            Assert.Equal(expected.Accessories[0].World, actual.Accessories[0].World);
            Assert.Equal(expected.Accessories[0].Values, actual.Accessories[0].Values);
        }
    }

    private sealed class FrameWithoutArrays : IEqualityComparer<MotionFrame>
    {
        public bool Equals(MotionFrame? x, MotionFrame? y) => (x!.Time, x.PresentTime, x.Camera, x.Light) == (y!.Time, y.PresentTime, y.Camera, y.Light);
        public int GetHashCode(MotionFrame frame) => 0;
    }

    [Fact]
    public void ModelAddedInTheMiddle_IsReadFromThere()
    {
        var log = Read(Bytes(Frame(0), Frame(1, Doll, Cat), Frame(2, Doll, Cat)));

        Assert.Equal([1, 2, 2], log.Frames.Select(f => f.Models.Length));
        Assert.Equal("胴", log.Frames[1].Models[1].Model.Bones[0]);
    }

    /// <summary>MMD was closed while recording: whatever the length, the whole frames before the cut can be read.</summary>
    [Fact]
    public void TruncatedLog_IsReadableUpToTheCut()
    {
        var bytes = Bytes(Frame(0), Frame(1, Doll, Cat), Frame(2, Doll, Cat));
        var (one, two) = (Bytes(Frame(0)).Length, Bytes(Frame(0), Frame(1, Doll, Cat)).Length);

        for (var length = 8; length < bytes.Length; length++)
        {
            var log = Read(bytes[..length]);
            Assert.Equal(length >= two ? 2 : length >= one ? 1 : 0, log.Frames.Count);
        }

        Assert.True(Read(bytes[..^1]).IsCut);
        Assert.False(Read(bytes[..two]).IsCut);
    }

    /// <summary>Each four bytes of the file in turn claim a huge or negative number.</summary>
    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(0x0FFFFFFF)]
    [InlineData(-1)]
    public void BrokenCounts_DoNotAllocate(int value)
    {
        var bytes = Bytes(Frame(0, Doll, Cat));
        for (var at = 8; at + 4 <= bytes.Length; at++)
        {
            var broken = bytes.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(broken.AsSpan(at), value);
            var before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                Read(broken);
            }
            catch (FormatException)
            {
            }

            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("MMDMOT")]
    [InlineData("{\"events\":[]}")]
    public void AnotherFile_IsRefused(string text) =>
        Assert.Throws<FormatException>(() => Read(System.Text.Encoding.UTF8.GetBytes(text)));
}
