using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// MMD's own look against what MMD drew, in scenes that each show what scene 1 does not: another camera and light, sphere maps
/// and half transparent materials (check_ia*), shared toons 05 and 06 (check_luka*), accessories (check_stage*), no self shadow
/// (*_ss0), its mode 2 (*_ss2), and a material with an opacity of 0 (check_opacity).
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class CheckSceneTests(GpuFixture gpu)
{
    /// <summary>
    /// The scenes have a white background, so the mask is everything that is not white in the recording or here: a missing piece
    /// counts, and one too many as well. More pixels off by more than 8 than now are not allowed either: a thin fault, such as in
    /// an outline, changes neither of the other two numbers much.
    /// </summary>
    [Theory]
    [InlineData("check_ia", 50_000, 100)]
    [InlineData("check_ia_near", 180_000, 200)]
    [InlineData("check_ia_ss0", 50_000, 100)]
    [InlineData("check_luka", 80_000, 50)]
    [InlineData("check_luka_ss0", 80_000, 1_000)] // 852: the blue of toon 06 where it changes, on her golden borders.
    [InlineData("check_stage", 800_000, 2_200)] // 1905: a pattern of dots finer than the pixels.
    [InlineData("check_stage_ss0", 800_000, 2_200)]
    [InlineData("check_stage_ss2", 800_000, 2_200)]
    [InlineData("check_opacity", 400_000, 10)]
    public void CheckScene_WithinLimits(string name, int leastPixels, int mostOff)
    {
        var (picture, renderer, _) = Draw(name);
        using (renderer)
        {
            var actual = gpu.Gpu.ReadImage(picture);
            var expected = ImageLoader.Load(Path.Combine(TestPaths.Require("reference:"), name, "image1.bmp"));
            var white = new Image(expected.Width, expected.Height, [.. Enumerable.Repeat((byte)255, expected.Rgba.Length)]);
            var mask = ImageCompare.MaskFromPair(expected, white).Zip(ImageCompare.MaskFromPair(actual, white), (first, second) => first || second).ToArray();

            var result = ImageCompare.Compare(expected, actual, mask);
            var off = ImageCompare.MaskFromPair(expected, actual).Count(isOff => isOff);

            TestContext.Current.TestOutputHelper!.WriteLine($"{result}, {off} off by more than 8");
            Assert.True(result is { MaskedMean: <= 2, WorstBlock: <= 12 } && result.MaskPixels >= leastPixels && off <= mostOff, $"{result}, {off}");
        }
    }

    /// <summary>States, targets, textures and the constants that MMD's shaders and ours have in common.</summary>
    [Theory]
    [InlineData("check_ia")]
    [InlineData("check_ia_near")]
    [InlineData("check_ia_ss0")]
    [InlineData("check_luka")]
    [InlineData("check_luka_ss0")]
    [InlineData("check_stage")]
    [InlineData("check_stage_ss0")]
    [InlineData("check_stage_ss2")]
    [InlineData("check_opacity")]
    public void CheckScene_DrawsAsRecorded(string name)
    {
        var (_, renderer, _) = Draw(name);
        using (renderer)
        {
            var frame = new RecordedFrame(File.ReadAllText(Path.Combine(RecordedTargets.FolderOf(name), "frame.json")), renderer.Log);
            Assert.DoesNotContain(frame.Compare(), found => frame.NameOf(found) is null);
        }
    }

    [Theory]
    [InlineData("check_ia")]
    [InlineData("check_ia_near")]
    [InlineData("check_ia_ss0")]
    [InlineData("check_luka")]
    [InlineData("check_luka_ss0", "共有トゥーン04")]
    [InlineData("check_stage", "screen.bmp")]
    [InlineData("check_stage_ss0", "screen.bmp")]
    [InlineData("check_stage_ss2", "screen.bmp")]
    [InlineData("check_opacity")]
    public void CheckScene_WarnsOnlyOfWhatIsSo(string name, params string[] expected)
    {
        var (_, renderer, state) = Draw(name);
        using (renderer)
        {
            Assert.Collection([.. state.Warnings, .. renderer.Warnings], [.. expected.Select(text => (Action<string>)(warning => Assert.Contains(text, warning)))]);
        }
    }

    private (GpuTexture Picture, FrameRenderer Renderer, FrameState State) Draw(string name)
    {
        TestPaths.RequireFor(name);
        var state = StillScene.Build(SceneFile.Load(Path.Combine(TestPaths.Scenes, name + ".json")), TestData.Find(TestPaths.Scenes));
        var renderer = new FrameRenderer(gpu.Gpu);
        var picture = renderer.Render(state);
        gpu.CheckDebugLayer();
        return (picture, renderer, state);
    }
}
