using System.Numerics;
using FacetStage.Motions;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What lies between two keys, and finding them.</summary>
public sealed class KeyTrackTests
{
    private static readonly int[] Frames = [3, 10, 10, 11, 40, 90];

    private static KeyTrack<(int Frame, string Name)> Track(params int[] frames) =>
        new([.. frames.Select((f, i) => (f, $"{f}#{i}"))], k => k.Frame, (0, "none"));

    private static (string Before, string Next, float T) At(KeyTrack<(int Frame, string Name)> track, float frame)
    {
        var before = track.Before(frame, out var next, out var t);
        return (before.Name, next.Name, t);
    }

    private const double Bone = MmdAssumptions.BoneCurveUnit, Camera = MmdAssumptions.CameraCurveUnit;

    /// <summary>The curves that MMD's own straight one has pass the time on as it is.</summary>
    [Fact]
    public void Bezier_Straight()
    {
        for (var i = 0; i <= 1000; i++)
        {
            Assert.Equal(i / 1000f, Interpolation.Bezier(20, 20, 107, 107, i / 1000f, Bone));
        }
    }

    [Theory]
    [InlineData(127, 0, 127, 0)]
    [InlineData(0, 127, 0, 127)]
    [InlineData(127, 0, 0, 127)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(255, 255, 200, 3)]
    public void Bezier_Ends(byte x1, byte y1, byte x2, byte y2)
    {
        Assert.Equal([0, 0, 0, 0], new[] { 0, -5, float.NegativeInfinity, float.NaN }.Select(t => Interpolation.Bezier(x1, y1, x2, y2, t, Bone)));
        Assert.Equal([1, 1, 1], new[] { 1, 7, float.PositiveInfinity }.Select(t => Interpolation.Bezier(x1, y1, x2, y2, t, Bone)));
    }

    /// <summary>
    /// What the real MMD made of these curves at a third, a half and two thirds of the way in time: the way of the bone 右髪ＩＫ in the
    /// recording of move_basic, frames 10, 15, 20 and 40, 45, 50. It is up to 0.0002 beside the curve, and 0.0086 where that is vertical.
    /// </summary>
    [Theory]
    [InlineData(127, 0, 127, 0, 0.002017f, 0.008796f, 0.028799f)]
    [InlineData(0, 127, 0, 127, 0.971200f, 0.991203f, 0.997983f)]
    [InlineData(127, 0, 0, 127, 0.063218f, 0.508605f, 0.936781f)]
    [InlineData(0, 60, 127, 67, 0.409444f, 0.500096f, 0.590756f)]
    [InlineData(10, 50, 90, 60, 0.391613f, 0.502884f, 0.622720f)]
    [InlineData(40, 5, 60, 120, 0.348481f, 0.619569f, 0.827261f)]
    [InlineData(64, 0, 127, 64, 0.070691f, 0.159847f, 0.292099f)]
    [InlineData(0, 64, 64, 127, 0.707794f, 0.839909f, 0.928921f)]
    public void Bezier_IsThatOfMmd(byte x1, byte y1, byte x2, byte y2, float third, float half, float twoThirds)
    {
        Assert.Equal(third, Interpolation.Bezier(x1, y1, x2, y2, 10 / 30f, Bone), 0.000003f);
        Assert.Equal(half, Interpolation.Bezier(x1, y1, x2, y2, 15 / 30f, Bone), 0.000003f);
        Assert.Equal(twoThirds, Interpolation.Bezier(x1, y1, x2, y2, 20 / 30f, Bone), 0.000003f);
    }

    /// <summary>The camera meets the middle exactly: in the recording of camera Z is 15 at frame 185 and the view angle 45 at 215.</summary>
    [Fact]
    public void Bezier_OfTheCamera_MeetsTheMiddle()
    {
        Assert.Equal(0.5f, Interpolation.Bezier(127, 0, 0, 127, 0.5f, Camera));
        Assert.Equal(0.063218f, Interpolation.Bezier(127, 0, 0, 127, 10 / 30f, Camera), 0.000003f);
    }

    /// <summary>
    /// Never further from the curve than twelve halvings leave: tools/motions goes on for 60, and finds the same at a time that is less
    /// than 3/8192 away.
    /// </summary>
    [Fact]
    public void Bezier_StaysAtTheCurve()
    {
        const double near = (3 / 8192.0) + 0.000004;
        var random = new Random(4);
        for (var i = 0; i < 200_000; i++)
        {
            var (x1, y1, x2, y2) = ((byte)random.Next(128), (byte)random.Next(128), (byte)random.Next(128), (byte)random.Next(128));
            var t = random.NextSingle();
            var exact = new Curve(x1, y1, x2, y2);
            foreach (var unit in new[] { Bone, Camera })
            {
                Assert.InRange(
                    Interpolation.Bezier(x1, y1, x2, y2, t, unit), exact.At(Math.Max(t - near, 0)) - 0.000004, exact.At(Math.Min(t + near, 1)) + 0.000004);
            }
        }
    }

    [Fact]
    public void Rotation_TakesShortWay()
    {
        static Quaternion Around(float degrees) => new(0, 0, MathF.Sin(degrees * MathF.PI / 360), MathF.Cos(degrees * MathF.PI / 360));

        // 200 degrees are 160 the other way round, so half of it is 80 backwards.
        var half = Interpolation.Turn(Around(0), Around(200), 0.5f);

        var up = Vector3.Transform(Vector3.UnitX, half);
        Assert.Equal(MathF.Cos(80 * MathF.PI / 180), up.X, 0.00001f);
        Assert.Equal(-MathF.Sin(80 * MathF.PI / 180), up.Y, 0.00001f);

        // A quarter of 80 degrees at a constant speed; mixing the four numbers would give 29.4.
        var quarter = Vector3.Transform(Vector3.UnitX, Interpolation.Turn(Around(10), Around(90), 0.25f));
        Assert.Equal(30, MathF.Atan2(quarter.Y, quarter.X) * 180 / MathF.PI, 0.001f);
    }

    [Fact]
    public void BeforeFirstAndAfterLast()
    {
        var track = Track(Frames);

        Assert.Equal(("3#0", "3#0", 0f), At(track, 0));
        Assert.Equal(("3#0", "10#1", 0f), At(track, 3));
        Assert.Equal(("90#5", "90#5", 0f), At(track, 90));
        Assert.Equal(("90#5", "90#5", 0f), At(track, 1e9f));
        Assert.Equal(90, track.LastFrame);
    }

    [Fact]
    public void Track_BetweenKeys()
    {
        var track = Track(Frames);

        Assert.Equal(("11#3", "40#4", 0.5f), At(track, 25.5f));
        Assert.Equal(("10#2", "11#3", 0.25f), At(track, 10.25f));
        Assert.Equal(("40#4", "90#5", 0.02f), At(track, 41));
    }

    /// <summary>Up to them the first counts, from them on the last.</summary>
    [Fact]
    public void Track_TwoKeysOnOneFrame()
    {
        var track = Track(Frames);

        Assert.Equal(("3#0", "10#1", 6 / 7f), At(track, 9));
        Assert.Equal(("10#2", "11#3", 0f), At(track, 10));
        Assert.Equal(("5#1", "5#1", 0f), At(Track(5, 5), 5));
        Assert.Equal(("5#0", "5#0", 0f), At(Track(5, 5), 4));
    }

    [Fact]
    public void Track_OddKeysAndTimes_AreSafe()
    {
        float[] times = [float.NaN, float.NegativeInfinity, float.MinValue, -1, 0, 4.5f, float.MaxValue, float.PositiveInfinity];
        foreach (var track in new[] { Track(), Track(7), Track(int.MinValue, 0, int.MaxValue), Track(Frames), Track(9, 2, 5) })
        {
            foreach (var time in times.Concat(times.Reverse()))
            {
                Assert.InRange(At(track, time).T, 0, 1);
            }
        }

        Assert.Equal(("none", "none", 0f), At(Track(), 12));
        Assert.Equal(("7#0", "7#0", 0f), At(Track(7), 12));
        Assert.Equal("3#0", At(Track(Frames), float.NaN).Before);
        Assert.Equal(("2#1", "5#2", 1 / 3f), At(Track(9, 2, 5), 3));
        Assert.Equal(0, Track().LastFrame);
    }

    /// <summary>The remembered place is only a shortcut: a track that has just been made finds the same.</summary>
    [Fact]
    public void Track_AnyOrderOfTimes_GivesTheSame()
    {
        var random = new Random(1);
        var frames = Enumerable.Range(0, 300).Select(_ => random.Next(1000)).Order().ToArray();
        var used = Track(frames);
        for (var i = 0; i < 20_000; i++)
        {
            var frame = i < 4000 ? i / 4f : i < 8000 ? (8000 - i) / 4f : random.Next(-10, 4100) / 4f;
            var at = Array.FindLastIndex(frames, f => f <= frame);
            var found = At(used, frame);

            Assert.Equal(at < 0 ? $"{frames[0]}#0" : $"{frames[at]}#{at}", found.Before);
            Assert.Equal(At(Track(frames), frame), found);
        }
    }

    /// <summary>Beyond 2^24 not every frame number is a float; only damaged files have such keys.</summary>
    [Fact]
    public void Track_HugeFrames_StayWithinTheirKeys()
    {
        var track = new KeyTrack<int>([16777217, 16777220], k => k, 0);

        Assert.Equal(16777217, track.Before(16777216f, out var next, out var t));
        Assert.Equal((16777217, 0f), (next, t));
        Assert.Equal(16777217, track.Before(16777218f, out next, out t));
        Assert.Equal((16777220, 1 / 3f), (next, t));
    }

    [Fact]
    public void Track_AllocatesNothing()
    {
        var track = Track(Frames);
        var sum = 0f;
        void Run()
        {
            for (var i = 0; i < 5000; i++)
            {
                track.Before(i * 37 % 100, out _, out var t);
                sum += t + Interpolation.Bezier(10, 50, 90, 60, t, Bone);
            }
        }

        Run();

        // The least of several rounds: collections caused by other threads disturb the count, see MotionTests.
        var allocated = long.MaxValue;
        for (var i = 0; i < 20; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Run();
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, allocated);
        Assert.True(sum > 0);
    }
}
