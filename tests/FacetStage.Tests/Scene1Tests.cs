using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>MMD's own look against what MMD drew: scene 1, without antialiasing and with it.</summary>
[Collection(GpuCollection.Name)]
public sealed class Scene1Tests(GpuFixture gpu)
{
    [Fact]
    public void Scene1_WithinLimits() => CheckPicture("scene1");

    [Fact]
    public void Scene1Aa_WithinLimits() => CheckPicture("scene1_aa");

    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    public void Scene1_DrawOrderMatchesMmd(string name)
    {
        var reference = Recording(name);
        using var renderer = Draw(name, out _);

        // MMD draws its own handles last; they belong to no object.
        var log = System.Text.Json.Nodes.JsonNode.Parse(reference)!;
        var events = log["events"]!.AsArray();
        Assert.Equal(-1, events[^1]!["material"]!.GetValue<int>());
        events.RemoveAt(events.Count - 1);

        var difference = FrameLogCompare.Compare(
            log.ToJsonString(), renderer.Log.ToJson(), ["object", "material", "technic", "primitiveCount", "startIndex", "states.CULLMODE"], out _);
        Assert.True(difference is null, $"{difference}");
        Assert.Equal(56, renderer.Log.Draws.Count());
    }

    /// <summary>States, targets, textures and the constants that MMD's shaders and ours have in common.</summary>
    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    public void Scene1_DrawsAsRecorded(string name)
    {
        var reference = Recording(name);
        using var renderer = Draw(name, out _);
        var frame = new RecordedFrame(reference, renderer.Log);
        Assert.DoesNotContain(frame.Compare(), found => frame.NameOf(found) is null);
    }

    private static string Recording(string name)
    {
        TestPaths.Require("mmd:");
        return File.ReadAllText(Path.Combine(TestPaths.Require("reference:"), name, "run1", "frame.json"));
    }

    private FrameRenderer Draw(string name, out GpuTexture picture)
    {
        var folder = TestPaths.Scenes;
        var renderer = new FrameRenderer(gpu.Gpu);
        picture = renderer.Render(StillScene.Build(SceneFile.Load(Path.Combine(folder, name + ".json")), TestData.Find(folder)));
        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
        return renderer;
    }

    private void CheckPicture(string name)
    {
        TestPaths.Require("mmd:");
        var folder = TestPaths.Require("reference:");
        using var renderer = Draw(name, out var picture);
        var actual = gpu.Gpu.ReadImage(picture);
        var mask = ImageCompare.MaskFromPair(ImageLoader.Load(Path.Combine(folder, "mask", "with.bmp")), ImageLoader.Load(Path.Combine(folder, "mask", "without.bmp")));

        var result = ImageCompare.Compare(ImageLoader.Load(Path.Combine(folder, name, "image1.bmp")), actual, mask);

        TestContext.Current.TestOutputHelper!.WriteLine($"{result}");
        Assert.True(result is { MaskPixels: > 100_000, MaskedMean: <= 2, WorstBlock: <= 12 }, $"{result}");
    }
}
