using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Projects whose .emm gives effects to their objects, against the pictures that MMD with MME wrote of them.</summary>
[Collection(GpuCollection.Name)]
public sealed class EffectPictureTests(GpuFixture gpu)
{
    /// <summary>The features of MME that no scene of stage 1 uses. Limits as for the standard drawing, over the whole picture.</summary>
    [Fact]
    public void EffectsMisc_MatchMmd()
    {
        var scene = new ProjectScene(ProjectFiles.Load("effects_misc"), withEffects: true);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        List<string> bad = [];
        foreach (var frame in new[] { 0, 10, 20, 39, 57, 96, 156, 291 })
        {
            // Before its first picture MMD had not drawn for a while, and ELAPSEDTIME says so (its patch is saturated from 0.1 seconds on).
            var expected = Recorded("effects_misc", $"image_{frame:D6}.png");
            var actual = gpu.Gpu.ReadImage(RaySceneChecks.Draw(renderer, scene.At(frame, expected.Width, expected.Height, frame == 0 ? 0.1f : 1 / 30f)));
            Check($"effects_misc {frame}", expected, actual, [.. Enumerable.Repeat(true, expected.Width * expected.Height)], 2, bad);
            TestContext.Current.TestOutputHelper!.WriteLine(string.Join(", ", Patches.Select(patch => $"{patch.Name} {Difference(expected, actual, patch.X, patch.Y)}")));
            foreach (var (name, x, y) in Patches)
            {
                // By itself, as a wrong patch could hide in the mean of the picture.
                if (Difference(expected, actual, x, y) > 1)
                {
                    bad.Add($"{frame}, {name}: {Difference(expected, actual, x, y)}");
                }
            }
        }

        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
        Assert.Empty(bad);
    }

    /// <summary>The patches of effects_misc from left to right, first those at the bottom, and where they are in the picture from -1 to 1.</summary>
    private static readonly (string Name, float X, float Y)[] Patches =
    [
        .. new[] { "X", "XYZ", "Si", "Rxyz", "Tr", "TIME", "TIME, free", "ELAPSEDTIME", "GIF", "GIF, fast", "GIF, seek" }.Select((name, i) => (name, -0.9f + (0.18f * i), -0.82f)),
        .. new[] { "owner A", "owner B", "main_default", "marker" }.Select((name, i) => (name, -0.9f + (0.18f * i), 0.82f)),
    ];

    /// <summary>
    /// Stopped at frame 150: what asks for SyncInEditMode and the animated textures keep to the frame, the rest follows the clock. What that showed is read from
    /// the green patch (ten seconds are full) and the blue one (a tenth of a second is full). Only the patches are compared, on their left where MMD's handles for
    /// moving bones do not cover them; those stand in the picture while MMD is stopped.
    /// </summary>
    [Theory]
    [InlineData("image_000150.png", 195, 48)]
    [InlineData("image_000150_2.png", 100, 51)]
    public void EffectsMiscStopped_MatchMmd(string picture, int time, int elapsed)
    {
        var scene = new ProjectScene(ProjectFiles.Load("effects_misc"), withEffects: true);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var expected = Recorded("effects_misc_stopped", picture);
        var clock = new ClockTime(time / 25.5f, elapsed / 2550f);
        var actual = gpu.Gpu.ReadImage(RaySceneChecks.Draw(renderer, scene.At(150, expected.Width, expected.Height, 0, clock)));
        Assert.All(Patches, patch => Assert.True(Difference(expected, actual, patch.X - 0.07f, patch.Y) <= 2, $"{patch.Name}: {Difference(expected, actual, patch.X - 0.07f, patch.Y)}"));
        gpu.CheckDebugLayer();
    }

    /// <summary>ray-mmd's lights and fog, with the limits for ray-mmd. The sky is one colour and does not count.</summary>
    [Fact]
    public void EffectsRay_MatchMmd()
    {
        var scene = new ProjectScene(ProjectFiles.Load("effects_ray"), withEffects: true);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        List<string> bad = [];
        foreach (var frame in new[] { 0, 60 })
        {
            var expected = Recorded("effects_ray", $"image_{frame:D6}.png");
            var actual = gpu.Gpu.ReadImage(RaySceneChecks.Draw(renderer, scene.At(frame, expected.Width, expected.Height)));
            var sky = new Image(expected.Width, expected.Height, [.. Enumerable.Range(0, expected.Rgba.Length).Select(i => expected.Rgba[i % 4])]);
            var mask = ImageCompare.MaskFromPair(expected, sky).Zip(ImageCompare.MaskFromPair(actual, sky), (first, second) => first || second).ToArray();
            Check($"effects_ray {frame}", expected, actual, mask, 3, bad);
        }

        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
        Assert.Empty(bad);
    }

    private static Image Recorded(string name, string picture) => ImageLoader.Load(Path.Combine(TestPaths.Require("motion:"), name, "run", picture));

    /// <summary>The largest of the three colours at a place from -1 to 1.</summary>
    private static int Difference(Image expected, Image actual, float x, float y)
    {
        var at = (((int)((1 - y) / 2 * expected.Height) * expected.Width) + (int)((x + 1) / 2 * expected.Width)) * 4;
        return Enumerable.Range(at, 3).Max(i => Math.Abs(expected.Rgba[i] - actual.Rgba[i]));
    }

    private static void Check(string what, Image expected, Image actual, bool[] mask, double mean, List<string> bad)
    {
        var result = ImageCompare.Compare(expected, actual, mask);
        TestContext.Current.TestOutputHelper!.WriteLine($"{what}: {result}");
        if (!(result.MaskedMean <= mean && result.WorstBlock <= 12 && result.MaskPixels > 0))
        {
            bad.Add($"{what}: {result}");
        }
    }
}
