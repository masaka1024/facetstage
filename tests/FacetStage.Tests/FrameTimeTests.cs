using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Seconds as MMD gives them, and as the player counts them, into frames.</summary>
public sealed class FrameTimeTests
{
    /// <summary>Almost two hours. A frame that comes out a little too small would still have the values of the key before.</summary>
    [Fact]
    public void WholeAndHalfFrames_AreExact()
    {
        for (var half = 0; half <= 400_000; half++)
        {
            var frame = half / 2f;
            Assert.Equal(frame, FrameTime.ToFrames(half / 60f));
            Assert.Equal(frame, FrameTime.ToFrames(frame / 30f));
            Assert.Equal(frame, FrameTime.ToFrames(half / 60.0));
        }
    }

    [Fact]
    public void OtherTimes_StayWhereTheyAre()
    {
        foreach (var frame in new[] { 0.1, 10.01, 10.24, 10.49, 700.51, 1234.75, 99999.9 })
        {
            Assert.Equal(frame, FrameTime.ToFrames(frame / 30), 0.0001 * Math.Max(1, frame / 100));
            Assert.NotEqual(Math.Round(frame * 2) / 2, FrameTime.ToFrames(frame / 30));
        }

        Assert.Equal(-2, FrameTime.ToFrames(-2 / 30f));
        Assert.True(float.IsNaN(FrameTime.ToFrames(float.NaN)));
    }

    [Fact]
    public void ThereAndBack_IsTheSame() => Assert.All(Enumerable.Range(0, 10_000), i => Assert.Equal(i / 2f, FrameTime.ToFrames(FrameTime.ToSeconds(i / 2f))));
}
