using System.Collections.Concurrent;
using System.Drawing;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The whole work once from the beginning to the end, in real time and in silence: takes two minutes.</summary>
[Collection(GpuCollection.Name)]
public sealed class WorkSoundTests(GpuFixture gpu)
{
    /// <summary>Compares each picture, when it is finished, with what the device has played by then.</summary>
    private sealed class Screen(Func<ProjectPlayTests.Mute> sound) : IPlayerScreen
    {
        public ConcurrentQueue<(double Film, double Sound)> Pictures { get; } = [];

        /// <summary>Set when a picture has been drawn in the size of this screen, for which the targets are made anew.</summary>
        public ManualResetEventSlim HasShown { get; } = new();

        public Size? WaitForTurn()
        {
            Thread.Sleep(10);
            return new Size(320, 180);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            renderer.Render(state);
            HasShown.Set();
            if (sound() is { IsPlaying: true, Played: { } played })
            {
                Pictures.Enqueue((state.Time, (double)played.Count / Motions.Ticks.Rate));
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// The limit is 50 ms, from the first picture to the last, with physics. The device counts by the clock of the PC, as the real one does by its own; what the loudspeaker needs
    /// afterwards is not in it.
    /// </summary>
    [Fact]
    public async Task WholeWork_SoundAndPictureStayTogether()
    {
        var path = Path.Combine(TestPaths.Require("check:" + Motions.Folders.WorkName), "alicia.pmm");
        Assert.SkipUnless(File.Exists(path), "alicia.pmm がありません（dotnet run --project tools\\motions -- work）。");
        var stop = TestContext.Current.CancellationToken;
        ProjectPlayTests.Mute sound = new();
        var screen = new Screen(() => sound);
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => sound);
        var opened = await session.Open(path, PmmFiles.Recording).WaitAsync(TimeSpan.FromMinutes(1), stop);
        Assert.Equal(new OpeningResult(Opening.Done), opened);
        Assert.Empty(session.Project!.Warnings);
        var seconds = session.Project.LastFrame / 30.0;
        Assert.InRange(seconds, 120, 121);
        Assert.True(session.Project.Sound!.Seconds > seconds);

        // A user cannot press the button before there is a picture either.
        Assert.True(screen.HasShown.Wait(TimeSpan.FromSeconds(30), stop));
        session.Playback!.Play();
        for (var i = 0; i < 1500 && session.Playback.IsPlaying; i++)
        {
            await Task.Delay(100, stop);
        }

        Assert.False(session.Playback.IsPlaying);
        Assert.Null(session.Failure);
        var pictures = screen.Pictures.ToArray();
        var differences = pictures.Select(p => p.Sound - p.Film).ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{pictures.Length} pictures, the sound is ahead by {differences.Min() * 1000:F1} to {differences.Max() * 1000:F1} ms, "
            + $"first minute {differences[..(pictures.Length / 2)].Average() * 1000:F2}, second {differences[(pictures.Length / 2)..].Average() * 1000:F2} on average");
        Assert.True(pictures.Length > 1500 && pictures[^1].Film > seconds - 0.2, $"{pictures.Length} pictures, the last at {pictures[^1].Film}");
        Assert.All(pictures, p => Assert.InRange(p.Sound - p.Film, -0.05, 0.05));
        gpu.CheckDebugLayer();
    }
}
