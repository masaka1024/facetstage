using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Render;

namespace FacetStage.Tests;

/// <summary>
/// Frames of projects against the pictures that MMD wrote of them: the whole way from the keys to the picture. Without physics, as recorded.
/// Frame 330 of move_basic has another range of the self shadow, and frame 90 of move_parent and move_parent_swapped an accessory that is half transparent. The samples that
/// come with MMD are in <see cref="SampleTests"/>.
/// In frame 220 of move_basic all models are hidden and the picture is white, so there is nothing to compare.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ProjectPictureTests(GpuFixture gpu)
{
    [Theory]
    [InlineData("move_basic", 0, 15, 60, 310, 315, 320, 330, 340, 350, 360, 370, 380)]
    [InlineData("move_pmx", 0, 110, 140)]
    [InlineData("move_rig", 0, 60, 90, 120, 240, 320, 340, 360)]
    [InlineData("move_parent", 0, 40, 90, 240)]
    [InlineData("move_parent_swapped", 0, 40, 90, 240)]
    [InlineData("size_480", 0, 30)]
    [InlineData("size_1080", 0, 30)]
    [InlineData("size_4x3", 0, 30)]
    [InlineData("size_tall", 0, 30)]
    public void ProjectFrame_WithinLimits(string name, params int[] frames)
    {
        var project = ProjectFiles.Load(name);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var scene = new ProjectScene(project, withEffects: false);
        List<string> bad = [];
        foreach (var frame in frames)
        {
            var expected = ImageLoader.Load(Path.Combine(TestPaths.Require("motion:"), name, "run", $"image_{frame:D6}.png"));
            var actual = gpu.Gpu.ReadImage(renderer.Render(scene.At(frame, expected.Width, expected.Height)));
            var result = ImageCompare.Compare(expected, actual, Mask(expected, actual));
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

    /// <summary>What is not white in one of the two pictures.</summary>
    internal static bool[] Mask(Image expected, Image actual)
    {
        var white = new Image(expected.Width, expected.Height, [.. Enumerable.Repeat((byte)255, expected.Rgba.Length)]);
        return [.. ImageCompare.MaskFromPair(expected, white).Zip(ImageCompare.MaskFromPair(actual, white), (first, second) => first || second)];
    }
}
