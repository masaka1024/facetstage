using System.Runtime.InteropServices;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// ray-mmd as it is against what MMD drew with it. The recordings come from MMD on DXVK. ray-mmd adds a random pattern of about
/// one step of 255 in HDRTonemapping, and other ones to shadows and occlusion; they hang on the last bits of the
/// calculation, which DXVK and Microsoft's Direct3D 9 do not have in common. Ours are those of Direct3D 9 (see
/// ParityTests), so a difference of one step to the recording in two of five pixels is no fault.
/// </summary>
internal sealed class RaySceneChecks(GpuFixture gpu)
{
    /// <summary>As the render command does it.</summary>
    public const int Frames = 4;

    public static FrameState Load(string scene)
    {
        TestPaths.RequireFor(scene);
        return StillScene.Build(SceneFile.Load(Path.Combine(TestPaths.Scenes, scene + ".json")), TestData.Find(TestPaths.Scenes));
    }

    /// <summary>The last of so many frames.</summary>
    public static GpuTexture Draw(FrameRenderer renderer, FrameState state, int frames = Frames)
    {
        for (var frame = 1; frame < frames; frame++)
        {
            renderer.Render(state);
        }

        return renderer.Render(state);
    }

    /// <summary>
    /// The pixels where a picture without the model differs. Taken with ミク in the camera of scene 2, the only one there is
    /// a picture without the model of.
    /// </summary>
    public static bool[] MaskOfMiku()
    {
        var folder = Path.Combine(TestPaths.Require("reference:"), "mask");
        return ImageCompare.MaskFromPair(ImageLoader.Load(Path.Combine(folder, "with.bmp")), ImageLoader.Load(Path.Combine(folder, "without.bmp")));
    }

    /// <summary>
    /// For a scene without a picture without the model: where something stands nearer than the sky, in MMD or here. Read from the last
    /// target of ray-mmd's materials, the fourth, which has the depth in its first component. As both sides count, a piece that is
    /// missing and one too many are in the mask.
    /// </summary>
    public bool[] MaskOfModels(string scene)
    {
        const float sky = 500;
        var state = Load(scene);
        using var renderer = new FrameRenderer(gpu.Gpu);
        var dumps = new List<TargetDump>();
        renderer.Render(state, dumps);
        var number = dumps.FindLastIndex(dump => RecordedTargets.LastDraw(dump, renderer.Log) is { Pass: "DrawAlphaObject" } draw && draw.Targets[3] == dump.Target);
        var recorded = Depth(File.ReadAllBytes(Path.Combine(RecordedTargets.FolderOf(scene), TargetDump.FileName(number))).AsSpan(20));
        var actual = Depth(dumps[number].Pixels);
        GC.Collect();
        return [.. recorded.Zip(actual, (first, second) => first < sky || second < sky)];

        static float[] Depth(ReadOnlySpan<byte> pixels)
        {
            var halves = MemoryMarshal.Cast<byte, Half>(pixels);
            var result = new float[halves.Length / 4];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = (float)halves[i * 4];
            }

            return result;
        }
    }

    /// <summary>Draws the scene and compares it with the recorded picture; also checks that the limits notice something.</summary>
    /// <param name="leastPixels">Of the mask.</param>
    public CompareResult CheckPicture(string scene, bool[] mask, int leastPixels)
    {
        var state = Load(scene);
        using var renderer = new FrameRenderer(gpu.Gpu);
        var actual = gpu.Gpu.ReadImage(Draw(renderer, state));
        gpu.CheckDebugLayer();
        var expected = ImageLoader.Load(Path.Combine(TestPaths.Require("reference:"), scene, "image1.bmp"));

        var result = ImageCompare.Compare(expected, actual, mask);

        TestContext.Current.TestOutputHelper!.WriteLine($"{result}");
        Assert.True(IsWithinLimits(result), $"{result}");

        // The limits do notice: a black patch of the size of an eye, and a picture that is a little too bright.
        var patched = Changed((x, y, value) => x is >= 632 and < 648 && y is >= 232 and < 248 ? 0 : value);
        Assert.False(IsWithinLimits(patched), $"{patched}");
        var brighter = Changed((_, _, value) => value + (value < 128 ? 8 : -8));
        Assert.False(IsWithinLimits(brighter), $"{brighter}");
        return result;

        bool IsWithinLimits(CompareResult found) => found is { MaskedMean: <= 3, WorstBlock: <= 12 } && found.MaskPixels > leastPixels;

        CompareResult Changed(Func<int, int, int, int> change)
        {
            var rgba = actual.Rgba.Select((value, i) => i % 4 == 3 ? value : (byte)change(i / 4 % actual.Width, i / 4 / actual.Width, value)).ToArray();
            return ImageCompare.Compare(expected, new Image(actual.Width, actual.Height, rgba), mask);
        }
    }

    /// <summary>
    /// Every target each time the drawing goes on to another one, so also what is overwritten later. The picture alone would
    /// hide a fault that spreads in a scene with more light.
    /// </summary>
    public void CheckNumbers(string scene)
    {
        var state = Load(scene);
        using var renderer = new FrameRenderer(gpu.Gpu);
        for (var frame = 1; frame <= Frames; frame++)
        {
            Check(frame);

            // The copies of one frame are 850 MB.
            GC.Collect();
        }

        gpu.CheckDebugLayer();

        void Check(int frame)
        {
            var dumps = new List<TargetDump>();
            renderer.Render(state, dumps);

            // As many as in the recording: none was left out.
            Assert.Equal(Directory.GetFiles(RecordedTargets.FolderOf(scene), "rt_*.bin").Length, dumps.Count);
            Assert.Contains(dumps, dump => dump.Target.Format == D3D9Format.A16B16G16R16F);
            Assert.Contains(dumps, dump => dump.Target.Format == D3D9Format.R32F);
            Assert.All(
                dumps.AsParallel().AsOrdered().Select((dump, i) => (Frame: frame, Dump: i, NotFinite: RecordedTargets.NotFinite(dump.Target.Format, dump.Pixels))),
                found => Assert.Equal(0, found.NotFinite));
        }
    }

    public void CheckNoWarnings(string scene)
    {
        var state = Load(scene);
        using var renderer = new FrameRenderer(gpu.Gpu);
        Draw(renderer, state);
        Assert.Empty(state.Warnings);
        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>Target by target, because a fault in one of them can vanish in the picture.</summary>
    /// <param name="ownWindows">How many of them MMD drew to its window. They are left out here.</param>
    /// <param name="limit">The share of the pixels that may be off, by scene and pass.</param>
    public void CheckTargets(string scene, int ownWindows, Func<string, double> limit)
    {
        var found = Compare();
        GC.Collect();
        gpu.CheckDebugLayer();
        foreach (var pass in found.Where(target => target.Share > 0).GroupBy(target => target.Pass))
        {
            TestContext.Current.TestOutputHelper!.WriteLine($"{pass.Key}: {pass.Max(target => target.Share):P4} of {limit(pass.Key):P4}");
        }

        Assert.Equal(ownWindows, found.Count(target => target.Share is null));
        Assert.DoesNotContain(found, target => target.Share > limit(target.Pass));

        RecordedTargets.Found[] Compare()
        {
            var state = Load(scene);
            using var renderer = new FrameRenderer(gpu.Gpu);
            Draw(renderer, state, Frames - 1);
            var dumps = new List<TargetDump>();
            renderer.Render(state, dumps);
            return RecordedTargets.Compare(scene, dumps, renderer.Log, state);
        }
    }

    /// <summary>
    /// The limits for the passes that have a reason to be off; all others get <paramref name="rest"/>. The shadows and
    /// reflections start with a random pattern that hangs on the last bits; each blur leaves less of it.
    /// </summary>
    public static double LimitOf(string pass, double rest) => pass switch
    {
        // Measured: 1.45 % in the scenes 2, 1.02 % in scene 3, 2.08 % in check_ray_mat.
        "ray.fx/ShadowMapGen" => 0.022,
        "ray.fx/SSRGaussionBlurX1" => 0.014, // 1.27 %
        "ray.fx/ShadowBlurX" => 0.009, // 0.78 %
        "ray.fx/SSRGaussionBlurY1" => 0.007, // 0.62 %
        "ray.fx/SSRConeTracing" => 0.004, // 0.33 %
        "ray.fx/SSRGaussionBlurX2" => 0.0025, // 0.18 %
        "ray.fx/ShadowBlurY" => 0.001, // 0.066 %
        "ray.fx/SSRGaussionBlurY2" => 0.0004, // 0.025 %
        _ => rest,
    };
}
