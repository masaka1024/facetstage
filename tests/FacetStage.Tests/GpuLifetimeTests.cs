using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D12;

namespace FacetStage.Tests;

/// <summary>
/// Errors, resource states and releasing. Tests that break something on purpose use Windows' software renderer,
/// which is a device of its own.
/// </summary>
[Collection(GpuCollection.Name)]
public class GpuLifetimeTests(GpuFixture gpu)
{
    private Gpu Warp()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        return Gpu.Create(debug: true, warp: true);
    }

    [Fact]
    public void Dispose_LeavesNothingBehind()
    {
        var warp = Warp();
        var texture = warp.Upload(new Image(8, 8, new byte[256]));
        var target = warp.CreateTarget(8, 8, D3D9Format.X8R8G8B8, mips: 0);
        var depth = warp.CreateDepth(8, 8);
        warp.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, Vector4.One);
            gpu.Quad(context, GpuFixture.CopyPs, RenderStates.Default, texture);
            context.GenerateMips(target);
            texture.Dispose(); // still used by the commands above
        });
        warp.ReadBack(target);
        target.Dispose();
        depth.Dispose();
        warp.Dispose();
        warp.Dispose();
        Assert.Empty(warp.DebugErrors);
    }

    [Fact]
    public void Dispose_ReportsForgottenTexture()
    {
        var warp = Warp();
        var forgotten = warp.CreateTarget(8, 8, D3D9Format.A8);
        warp.Dispose();
        Assert.Contains(warp.DebugErrors, message => message.Contains("LiveResource"));
        forgotten.Dispose();
    }

    [Fact]
    public void DebugErrors_ReportMisuse()
    {
        using var warp = Warp();
        using var target = warp.CreateTarget(8, 8, D3D9Format.A8R8G8B8);
        Assert.Empty(warp.DebugErrors);

        // It is not a render target at this moment.
        warp.Submit(context => context.List.ResourceBarrierTransition(target.Resource, ResourceStates.RenderTarget, ResourceStates.CopySource));
        Assert.NotEmpty(warp.DebugErrors);
    }

    [Fact]
    public void FailedRecording_ChangesNothing()
    {
        using var target = gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8R8G8B8);
        gpu.Gpu.Submit(context => context.ClearTexture(target, Vector4.One));
        var error = Assert.Throws<InvalidDataException>(() => gpu.Gpu.Submit(context =>
        {
            context.ClearTexture(target, Vector4.Zero);
            context.Transition(target, ResourceStates.CopyDest);
            throw new InvalidDataException("stop");
        }));
        Assert.Equal("stop", error.Message);
        Assert.All(gpu.Gpu.ReadBack(target), value => Assert.Equal(255, value));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ManyTexturesInOneSubmission_GetTheirOwnDescriptors()
    {
        // One texture heap holds 1024 tables, one sampler heap 128, one upload page 4 MB. Every draw takes a
        // texture of its own (red and green), a constant of its own (blue) and more than 4 KB; 200 samplers take
        // turns. The second round uses returned memory.
        const string sum = """
            sampler2D Image : register(s0);
            float4 Color : register(c0);
            float4 ps(float4 position : SV_Position, float2 coord : TEXCOORD0) : COLOR0 { return tex2D(Image, coord) + Color; }
            """;
        const int width = 40, height = 30, count = width * height;
        var textures = new List<GpuTexture>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                textures.Add(gpu.Gpu.Upload(new Image(1, 1, [(byte)i, (byte)(i >> 8), 0, 0]), mips: false));
            }

            using var target = gpu.Gpu.CreateTarget(width, height, D3D9Format.A8B8G8R8);
            var unused = new byte[4096];
            for (var round = 0; round < 2; round++)
            {
                var shift = round * 7;
                gpu.Gpu.Submit(context =>
                {
                    context.SetTargets(null, target);
                    for (var i = 0; i < count; i++)
                    {
                        context.SetViewport(i % width, i / width, 1, 1);
                        context.SetConstants(ShaderStage.Pixel, 1, unused);
                        gpu.Quad(
                            context, sum, GpuFixture.NoDepth, textures[(i + shift) % count],
                            new SamplerStates { MipMapLodBias = i % 200 / 100f }, color: new Vector4(0, 0, Blue(i) / 255f, 1));
                    }
                });
                Assert.Equal(Enumerable.Range(0, count).SelectMany(i => Pixel((i + shift) % count, i)), gpu.Gpu.ReadBack(target));
            }
        }
        finally
        {
            textures.ForEach(texture => texture.Dispose());
        }

        gpu.CheckDebugLayer();

        static byte Blue(int draw) => (byte)(draw * 31);

        static byte[] Pixel(int texture, int draw) => [(byte)texture, (byte)(texture >> 8), Blue(draw), 255];
    }

    [Fact]
    public void Fixture_SkipsOnlyWithoutDebugLayerOrAdapter()
    {
        static GpuException Fails(GpuProblem problem) => new("reason") { Problem = problem };

        Assert.Equal((null, "reason"), GpuFixture.Open(_ => throw Fails(GpuProblem.NoAdapter)));
        Assert.Equal((null, "reason"), GpuFixture.Open(debug => throw Fails(debug ? GpuProblem.NoDebugLayer : GpuProblem.NoAdapter)));
        Assert.Throws<GpuException>(() => GpuFixture.Open(_ => throw Fails(GpuProblem.Other)));
        Assert.Throws<GpuException>(() => GpuFixture.Open(debug => throw Fails(debug ? GpuProblem.NoDebugLayer : GpuProblem.Other)));
    }

    [Fact]
    public void ReadingTheTarget_IsRefused()
    {
        using var target = gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8R8G8B8);
        Assert.Throws<GpuException>(() => gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth, target);
        }));

        // Merely left bound while the shader does not read it is fine, as in D3D9.
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, GpuFixture.ColorPs, GpuFixture.NoDepth, target, color: Vector4.One);
        });
        Assert.All(gpu.Gpu.ReadBack(target), value => Assert.Equal(255, value));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void LostDevice_IsExplained()
    {
        using var warp = Warp();
        using var target = warp.CreateTarget(4, 4, D3D9Format.A8R8G8B8);
        using (var device = warp.Device.QueryInterface<ID3D12Device5>())
        {
            device.RemoveDevice();
        }

        var error = Assert.Throws<GpuException>(() => warp.ReadBack(target));
        Assert.Contains("GPUが使えなくなりました", error.Message);
        Assert.Contains("0x887A", error.Message);
    }

    [Fact]
    public void ImpossibleTextures_AreRefused()
    {
        void Refused(string part, Func<GpuTexture> create) => Assert.Contains(part, Assert.Throws<GpuException>(create).Message);

        Refused("0x4", () => gpu.Gpu.CreateTarget(0, 4, D3D9Format.A8));
        Refused("16385", () => gpu.Gpu.CreateTarget(16385, 4, D3D9Format.A8));
        Refused("DXT1", () => gpu.Gpu.CreateTarget(4, 4, D3D9Format.DXT1));
        Refused("D24S8", () => gpu.Gpu.CreateTarget(4, 4, D3D9Format.D24S8));
        Refused("A8", () => gpu.Gpu.CreateDepth(4, 4, D3D9Format.A8));
        Refused("3 回", () => gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8R8G8B8, samples: 3));
        Refused("4 段", () => gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8, mips: 4));
        Refused("1段目", () => gpu.Gpu.Upload(new Image(4, 4, new byte[63])));
        Refused("4の倍数", () => gpu.Gpu.Upload(6, 4, D3D9Format.DXT1, [new DdsMip(6, 4, 16, new byte[16])]));
        gpu.CheckDebugLayer();
    }
}
