using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>ミク with ray-mmd: with its sky, with all options, and without a sky.</summary>
[Collection(GpuCollection.Name)]
public sealed class Scene2Tests(GpuFixture gpu)
{
    private readonly RaySceneChecks _checks = new(gpu);

    [Fact]
    public void Scene2_WithinLimits() => _checks.CheckPicture("scene2", RaySceneChecks.MaskOfMiku(), 100_000);

    [Fact]
    public void Scene2Full_WithinLimits() => _checks.CheckPicture("scene2_full", RaySceneChecks.MaskOfMiku(), 100_000);

    [Fact]
    public void Scene2NoSky_WithinLimits() => _checks.CheckPicture("scene2_nosky", RaySceneChecks.MaskOfMiku(), 100_000);

    [Theory]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene2_nosky")]
    public void Scene2_NoNaNInAnyTarget(string name) => _checks.CheckNumbers(name);

    /// <summary>The search itself: one bad number anywhere is found, and the largest numbers are not taken for one.</summary>
    [Fact]
    public void NotFinite_FindsEveryKind()
    {
        foreach (var bad in new[] { float.NaN, -float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            for (var i = 0; i < 8; i++)
            {
                var halves = Enumerable.Repeat(Half.MaxValue, 8).ToArray();
                var floats = Enumerable.Repeat(float.MinValue, 8).ToArray();
                Assert.Equal(0, RecordedTargets.NotFinite(D3D9Format.A16B16G16R16F, MemoryMarshal.AsBytes(halves.AsSpan())));
                Assert.Equal(0, RecordedTargets.NotFinite(D3D9Format.R32F, MemoryMarshal.AsBytes(floats.AsSpan())));
                (halves[i], floats[i]) = ((Half)bad, bad);
                Assert.Equal(1, RecordedTargets.NotFinite(D3D9Format.A16B16G16R16F, MemoryMarshal.AsBytes(halves.AsSpan())));
                Assert.Equal(1, RecordedTargets.NotFinite(D3D9Format.R32F, MemoryMarshal.AsBytes(floats.AsSpan())));
            }
        }

        Assert.Throws<ArgumentException>(() => RecordedTargets.NotFinite(D3D9Format.R16F, new byte[2]));
    }

    [Theory]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene2_nosky")]
    public void Scene2_NoWarnings(string name) => _checks.CheckNoWarnings(name);

    [Theory]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene2_nosky")]
    public void Scene2_TwiceIsIdentical(string name)
    {
        // Nothing in common but the device: the scene is read again, too.
        Assert.Equal(Once(), Once());
        gpu.CheckDebugLayer();

        string[] Once()
        {
            using var renderer = new FrameRenderer(gpu.Gpu);
            var state = RaySceneChecks.Load(name);
            RaySceneChecks.Draw(renderer, state, RaySceneChecks.Frames - 1);
            return Contents(renderer, state);
        }
    }

    [Theory]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene2_nosky")]
    public void Scene2_FrameCountDoesNotMatter(string name)
    {
        var state = RaySceneChecks.Load(name);
        using var renderer = new FrameRenderer(gpu.Gpu);
        RaySceneChecks.Draw(renderer, state, RaySceneChecks.Frames - 1);
        Assert.Equal(Contents(renderer, state), Contents(renderer, state));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The windows are the picture and, before it, what the skin is marked in; without that sky it also is cleared once on its own.
    /// The largest share outside the random patterns is 0.006 %, in HDRTonemapping.
    /// </summary>
    [Theory]
    [InlineData("scene2", 2)]
    [InlineData("scene2_full", 2)]
    [InlineData("scene2_nosky", 3)]
    public void Scene2_TargetsAreThoseOfMmd(string name, int ownWindows) =>
        _checks.CheckTargets(name, ownWindows, pass => RaySceneChecks.LimitOf(pass, 0.0001));

    /// <summary>One more frame: a number for all bytes of each target and of the picture, which would take 850 MB themselves.</summary>
    private string[] Contents(FrameRenderer renderer, FrameState state)
    {
        var result = Read();
        GC.Collect();
        return result;

        string[] Read()
        {
            var dumps = new List<TargetDump>();
            var picture = gpu.Gpu.ReadBack(renderer.Render(state, dumps));
            Assert.NotEmpty(dumps);
            return [.. dumps.Select(dump => dump.Pixels).Append(picture).AsParallel().AsOrdered().Select(pixels => Convert.ToHexString(SHA256.HashData(pixels)))];
        }
    }
}
