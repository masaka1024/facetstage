using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>
/// The three samples that come with MMD against the pictures that MMD wrote of them, without physics, as recorded. They have what the other projects do not: eleven models, accessories
/// before and after them, light that is added, a leek and lights held by bones, a camera that follows a model, a wide self shadow that falls on accessories, and a stage whose
/// screen shows the picture before.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class SampleTests(GpuFixture gpu)
{
    /// <summary>So many frames are played before the one that is compared, as the stage shows them in its screen, one in the other.</summary>
    private const int Before = 5;

    /// <summary>
    /// The film begins from the stopped project, and there MMD looks at sample 2 from a little aside: the recording (motion.bin) has this in the view matrix of the pictures before
    /// the film and 0 in it as soon as it plays. The first picture of the film shows that one in its screen. This program has the camera of the film also while it is stopped, so
    /// only the test moves it. <see cref="Sample2_Frame0_AsItIsDrawn_IsAKnownDifference"/> has what users get.
    /// </summary>
    internal static readonly Vector3 AsideWhileStopped = new(-0.1428f, -0.3780f, 0);

    [Theory]
    [InlineData("sample1")]
    [InlineData("sample2")]
    [InlineData("sample3")]
    public void Sample_WithinLimits(string name)
    {
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var scene = new ProjectScene(ProjectFiles.Load(name), withEffects: false);
        List<string> bad = [];
        foreach (var frame in new[] { 0, 100, 300, 500, 700 })
        {
            var expected = ImageLoader.Load(Path.Combine(TestPaths.Require("motion:"), name, "run", $"image_{frame:D6}.png"));
            for (var i = Before; i > 0; i--)
            {
                var state = scene.At(Math.Max(frame - i, 0), expected.Width, expected.Height);
                renderer.Render(name == "sample2" && frame == 0 ? Stopped(state) : state);
            }

            var actual = gpu.Gpu.ReadImage(renderer.Render(scene.At(frame, expected.Width, expected.Height)));
            var result = ImageCompare.Compare(expected, actual, ProjectPictureTests.Mask(expected, actual));
            var line = $"{name} {frame}: {result}";
            TestContext.Current.TestOutputHelper!.WriteLine(line);
            if (result is not { MaskedMean: <= 2, WorstBlock: <= 12, MaskPixels: > 0 })
            {
                bad.Add(line);
            }
        }

        gpu.CheckDebugLayer();
        Assert.Empty(bad);
    }

    /// <summary>
    /// KNOWN DIFFERENCE, outside the limits of 2 and 12: without MMD's camera of the stopped project the first picture of sample 2 has another picture in the stage's screen.
    /// The numbers are held here so that a change in either direction is noticed; when the program gets that camera, this test goes.
    /// </summary>
    [Fact]
    public void Sample2_Frame0_AsItIsDrawn_IsAKnownDifference()
    {
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var expected = ImageLoader.Load(Path.Combine(TestPaths.Require("motion:"), "sample2", "run", "image_000000.png"));
        var actual = Draw(renderer, new ProjectScene(ProjectFiles.Load("sample2"), withEffects: false).At(0, expected.Width, expected.Height));
        var result = ImageCompare.Compare(expected, actual, ProjectPictureTests.Mask(expected, actual));
        TestContext.Current.TestOutputHelper!.WriteLine($"{result}");
        Assert.InRange(result.MaskedMean, 1.55, 1.62);
        Assert.InRange(result.WorstBlock, 35.5, 36.7);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Jumps: the slider dragged while the project is stopped, the turn of a repeated film, and a jump while it plays. The very first picture is that which stays when the frame
    /// is drawn again and again, to within what nobody sees: the stage's screen is not white for a moment. And it is the same whatever was drawn before.
    /// </summary>
    [Fact]
    public void Jump_ShowsTheScreenAtOnce()
    {
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var project = ProjectFiles.Load("sample2");
        var player = Player(project);
        List<string> bad = [];
        foreach (var (frame, isPlaying, isJump) in new[]
        {
            (100, false, true), (101, false, true), (102, false, true), (103, false, true),
            (300, true, true), (301, true, false), (302, true, false), (300, true, true), (301, true, false), (500, true, true),
        })
        {
            var actual = Draw(renderer, player.Evaluate(frame, isPlaying));
            if (!isJump)
            {
                continue;
            }

            using var other = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
            var state = Player(project).Evaluate(frame, isPlaying);
            var first = Draw(other, state);
            for (var i = 0; i < 10; i++)
            {
                other.Render(state);
            }

            var result = ImageCompare.Compare(Draw(other, state), actual, [.. Enumerable.Repeat(true, 640 * 360)]);
            var line = $"{frame}: {result}, same {first.Rgba.SequenceEqual(actual.Rgba)}";
            TestContext.Current.TestOutputHelper!.WriteLine(line);
            if (result is not { MaskedMean: <= 0.1, WorstBlock: <= 12 } || !first.Rgba.SequenceEqual(actual.Rgba))
            {
                bad.Add(line);
            }
        }

        gpu.CheckDebugLayer();
        Assert.Empty(bad);
    }

    /// <summary>A film played up to a frame gives the same picture each time, whatever the renderer drew before.</summary>
    [Fact]
    public void SameFilm_SamePicture_InTwoRuns()
    {
        var project = ProjectFiles.Load("sample1");
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var first = Run();
        Draw(renderer, Player(project).Evaluate(500, true));
        Assert.Equal(first, Run());
        using var other = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        renderer.Render(Player(project).Evaluate(0, true));
        Assert.Equal(first, Run(other));
        gpu.CheckDebugLayer();

        byte[] Run(FrameRenderer? with = null)
        {
            var player = Player(project);
            for (var frame = 290; frame < 300; frame++)
            {
                (with ?? renderer).Render(player.Evaluate(frame, true));
            }

            return Draw(with ?? renderer, player.Evaluate(300, true)).Rgba;
        }
    }

    private static ProjectPlayer Player(Project project) => new(project, PhysicsMode.Off, () => 0) { Size = (640, 360) };

    private Image Draw(FrameRenderer renderer, FrameState state) => gpu.Gpu.ReadImage(renderer.Render(state));

    /// <summary>What the screen of the stage shows does not depend on what was looked at before a jump.</summary>
    [Fact]
    public void SameFrame_SamePicture_AlsoAfterOthers()
    {
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var scene = new ProjectScene(ProjectFiles.Load("sample1"), withEffects: false);
        var first = Draw(300);
        Assert.NotEqual(first, Draw(100));
        Assert.Equal(first, Draw(300));
        gpu.CheckDebugLayer();

        byte[] Draw(int frame)
        {
            renderer.Render(scene.At(frame, 640, 360));
            return gpu.Gpu.ReadImage(renderer.Render(scene.At(frame, 640, 360))).Rgba;
        }
    }

    private static FrameState Stopped(FrameState state)
    {
        var camera = state.Camera;
        return state.With(
            new Camera(camera.Target - AsideWhileStopped, camera.Distance, camera.Rotation, camera.FieldOfView, (float)state.Width / state.Height, camera.IsPerspective),
            state.Width, state.Height, state.Time, state.Elapsed);
    }
}
