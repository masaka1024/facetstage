using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

namespace FacetStage.Tests;

/// <summary>Drawing: that D3D9 states mean the same as in D3D9.</summary>
[Collection(GpuCollection.Name)]
public class GpuStateTests(GpuFixture gpu)
{
    /// <summary>Clears a 4x4 target (and a depth buffer to 1, stencil 0), draws, and returns the first pixel as 0xAARRGGBB.</summary>
    private uint Draw(Vector4 clear, Action<CommandContext> draw, D3D9Format format = D3D9Format.A8R8G8B8)
    {
        using var target = gpu.Gpu.CreateTarget(4, 4, format);
        using var depth = gpu.Gpu.CreateDepth(4, 4);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, clear);
            draw(context);
        });
        return BitConverter.ToUInt32(gpu.Gpu.ReadBack(target));
    }

    [Theory]
    [InlineData(D3D9Cull.None, true, true)]
    [InlineData(D3D9Cull.Cw, false, true)]
    [InlineData(D3D9Cull.Ccw, true, false)]
    public void Cull_FollowsTheWindingOnScreen(D3D9Cull cull, bool clockwise, bool counterClockwise)
    {
        bool Visible(params float[] vertices) => Draw(Vector4.Zero, context =>
        {
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), new RenderStates { CullMode = cull });
            context.SetVertices<float>(vertices);
            context.SetConstants(ShaderStage.Pixel, 0, GpuFixture.Bytes(Vector4.One));
            context.Draw(PrimitiveTopology.TriangleList, 3);
        }) != 0;

        // Top left, top right, bottom left is clockwise on the screen.
        Assert.Equal(clockwise, Visible(-1, 1, 0, 0, 0, 1, 1, 0, 0, 0, -1, -1, 0, 0, 0));
        Assert.Equal(counterClockwise, Visible(-1, 1, 0, 0, 0, -1, -1, 0, 0, 0, 1, 1, 0, 0, 0));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Viewport_ClipsAndScissorIsNotShifted()
    {
        using var target = gpu.Gpu.CreateTarget(8, 8, D3D9Format.L8);
        int[] Filled()
        {
            var pixels = gpu.Gpu.ReadBack(target);
            return Enumerable.Range(0, 64).Where(i => pixels[i] == 255).ToArray();
        }

        int[] Area(int left, int top, int right, int bottom) =>
            Enumerable.Range(0, 64).Where(i => i % 8 >= left && i % 8 < right && i / 8 >= top && i / 8 < bottom).ToArray();

        void Fill(bool scissor) => gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.Clear(ClearParts.Target, Vector4.Zero);
            context.SetViewport(2, 1, 4, 5);
            context.SetScissor(3, 0, 5, 4);
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), GpuFixture.NoDepth with { ScissorTestEnable = scissor });

            // Far larger than the viewport.
            context.SetVertices<float>([-9, 9, 0, 0, 0, 9, 9, 0, 0, 0, -9, -9, 0, 0, 0, 9, -9, 0, 0, 0]);
            context.SetConstants(ShaderStage.Pixel, 0, GpuFixture.Bytes(Vector4.One));
            context.Draw(PrimitiveTopology.TriangleStrip, 4);
        });

        Fill(scissor: false);
        Assert.Equal(Area(2, 1, 6, 6), Filled());
        Fill(scissor: true);
        Assert.Equal(Area(3, 1, 5, 4), Filled());

        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.Clear(ClearParts.Target, Vector4.Zero);
            context.SetViewport(5, 6, 9, 9);
            context.Clear(ClearParts.Target, Vector4.One);
        });
        Assert.Equal(Area(5, 6, 8, 8), Filled());
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Clear_StaysInsideTheScissor()
    {
        // Measured with D3D9: viewport and scissor rectangle both limit Clear while the scissor test is on.
        using var target = gpu.Gpu.CreateTarget(8, 8, D3D9Format.L8);
        using var depth = gpu.Gpu.CreateDepth(8, 8);
        int[] Cleared(RenderStates states)
        {
            gpu.Gpu.Submit(context =>
            {
                context.SetTargets(depth, target);
                context.Clear(ClearParts.All, Vector4.Zero, 0);
                context.SetViewport(2, 2, 4, 4);
                context.SetScissor(4, 4, 8, 8);
                context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), states);
                context.Clear(ClearParts.All, Vector4.One, 1, 9);
            });
            var pixels = gpu.Gpu.ReadBack(target);
            var depths = MemoryMarshal.Cast<byte, uint>(gpu.Gpu.ReadBack(depth)).ToArray();
            Assert.All(pixels.Zip(depths), pair => Assert.Equal(pair.First == 255 ? 0xFFFFFF09u : 0u, pair.Second));
            return Enumerable.Range(0, 64).Where(i => pixels[i] == 255).ToArray();
        }

        Assert.Equal([36, 37, 44, 45], Cleared(new RenderStates { ScissorTestEnable = true }));
        Assert.Equal(16, Cleared(new RenderStates()).Length);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Clear_EncodesSrgbLikeADraw()
    {
        // Measured with D3D9: 0x80808080 is stored as 0x80BCBCBC while SRGBWRITEENABLE is on.
        var grey = new Vector4(128 / 255f);
        var encode = new RenderStates { SrgbWriteEnable = true };
        Assert.Equal(0x80BCBCBCu, Draw(Vector4.Zero, context => context.Clear(ClearParts.Target, grey, states: encode)));
        Assert.Equal(0x80BCBCBCu, Draw(Vector4.Zero, context =>
        {
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), encode);
            context.Clear(ClearParts.Target, grey);
        }));
        Assert.Equal(0x80808080u, Draw(Vector4.Zero, context =>
        {
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), encode);
            context.Clear(ClearParts.Target, grey, states: RenderStates.Default);
        }));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(1, 0u, 255)]
    [InlineData(1, 2u, 255)]
    [InlineData(4, 0u, 0)]
    [InlineData(4, 2u, 64)]
    public void MultisampleMask_OnlyCountsWithSeveralSamples(int samples, uint mask, int expected)
    {
        // The values are what D3D9 gave.
        using var target = gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8R8G8B8, samples: samples);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.Clear(ClearParts.Target, Vector4.Zero);
            gpu.Quad(context, GpuFixture.ColorPs, GpuFixture.NoDepth with { MultisampleMask = mask }, color: Vector4.One);
        });
        Assert.Equal(expected, gpu.Gpu.ReadBack(target)[2 * 16 + 2 * 4]);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Blend_UsesD3D9Factors()
    {
        var clear = new Vector4(0, 0, 1, 1);
        var color = new Vector4(1, 0, 0, 0.2f);
        uint Blend(RenderStates states, D3D9Format format = D3D9Format.A8R8G8B8, Vector4? background = null) =>
            Draw(background ?? clear, context => gpu.Quad(context, GpuFixture.ColorPs, states with { ZEnable = false, AlphaBlendEnable = true }, color: color), format);

        // The states of MMD's own drawing: colour by alpha, alpha by maximum.
        Assert.Equal(0xFF3300CC, Blend(new RenderStates
        {
            SrcBlend = D3D9Blend.SrcAlpha, DestBlend = D3D9Blend.InvSrcAlpha,
            SeparateAlphaBlendEnable = true, SrcBlendAlpha = D3D9Blend.One, DestBlendAlpha = D3D9Blend.One, BlendOpAlpha = D3D9BlendOp.Max,
        }));

        // Colour factors without separate alpha: in the alpha channel they mean alpha.
        Assert.Equal(0x33000000u, Blend(new RenderStates { SrcBlend = D3D9Blend.DestColor, DestBlend = D3D9Blend.Zero }));
        Assert.Equal(0x1A800000u, Blend(new RenderStates { SrcBlend = D3D9Blend.BlendFactor, BlendFactor = 0x80808080 }));

        // X8 has no alpha: the destination alpha is 1 whatever was cleared or drawn.
        var byDestAlpha = new RenderStates { SrcBlend = D3D9Blend.DestAlpha, DestBlend = D3D9Blend.InvDestAlpha };
        Assert.Equal(0xFFFF0000, Blend(byDestAlpha, D3D9Format.X8R8G8B8, Vector4.Zero));
        Assert.Equal(0x00000000u, Blend(byDestAlpha, D3D9Format.A8R8G8B8, Vector4.Zero));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ColorWriteEnable_IsPerTarget()
    {
        const string twoColors = """
            void ps(float4 position : SV_Position, out float4 a : COLOR0, out float4 b : COLOR1, out float4 d : COLOR3) { a = b = d = 1; }
            """;
        using var first = gpu.Gpu.CreateTarget(2, 2, D3D9Format.A8R8G8B8);
        using var second = gpu.Gpu.CreateTarget(2, 2, D3D9Format.A8R8G8B8);
        using var third = gpu.Gpu.CreateTarget(2, 2, D3D9Format.A16B16G16R16F);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, first, second, third);
            context.Clear(ClearParts.Target, Vector4.Zero);

            // Target 2 gets no colour from the shader and keeps its contents; colour 3 has no target.
            gpu.Quad(context, twoColors, GpuFixture.NoDepth with { ColorWriteEnable = 1, ColorWriteEnable1 = 8 | 2 });
        });
        Assert.Equal(0x00FF0000u, BitConverter.ToUInt32(gpu.Gpu.ReadBack(first)));
        Assert.Equal(0xFF00FF00u, BitConverter.ToUInt32(gpu.Gpu.ReadBack(second)));
        Assert.All(gpu.Gpu.ReadBack(third), value => Assert.Equal(0, value));

        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, null, second); // a gap at target 0
            gpu.Quad(context, twoColors, GpuFixture.NoDepth);
        });
        Assert.Equal(0xFFFFFFFF, BitConverter.ToUInt32(gpu.Gpu.ReadBack(second)));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-0.0004f, false)] // the gap is 0.0005
    [InlineData(-0.001f, true)]
    [InlineData(0.001f, false)]
    public void DepthBias_IsInUnitsOfDepth(float bias, bool visible)
    {
        var color = Draw(Vector4.Zero, context =>
        {
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates(), z: 0.5f);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates { ZFunc = D3D9Compare.LessEqual, DepthBias = bias }, z: 0.5005f, color: Vector4.One);
        });
        Assert.Equal(visible, color != 0);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ZEnableOff_DoesNotWriteDepth()
    {
        var color = Draw(Vector4.Zero, context =>
        {
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates { ZEnable = false }, z: 0.1f);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates(), z: 0.5f, color: Vector4.One);
        });
        Assert.Equal(0xFFFFFFFF, color);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(16, 9)]
    [InlineData(4, 3)]
    public void DepthBufferOfAnotherSize_Works(int width, int height)
    {
        // ray-mmd draws to small targets with the screen's depth buffer still set.
        using var target = gpu.Gpu.CreateTarget(4, 3, D3D9Format.A8R8G8B8);
        using var depth = gpu.Gpu.CreateDepth(width, height);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, Vector4.Zero, 0.6f);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates(), z: 0.5f, color: Vector4.One);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates(), z: 0.55f, color: Vector4.UnitW);
        });
        Assert.All(gpu.Gpu.ReadBack(target), value => Assert.Equal(255, value));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void DepthBufferWithOtherSampleCount_IsLeftOut()
    {
        // What MME does for its last pass: the multisampled screen with an ordinary, smaller depth buffer.
        using var target = gpu.Gpu.CreateTarget(8, 8, D3D9Format.A8R8G8B8, samples: 8);
        using var depth = gpu.Gpu.CreateDepth(6, 4);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.SetViewport(1, 1, 7, 7);
            context.Clear(ClearParts.All, Vector4.Zero, 0.5f);
            context.SetViewport(-1, -1, 10, 10);
            gpu.Quad(context, GpuFixture.ColorPs, new RenderStates { StencilEnable = true }, z: 0.9f, color: Vector4.One);
        });
        Assert.All(gpu.Gpu.ReadBack(target), value => Assert.Equal(255, value));

        // Only the part inside the viewport is cleared.
        var values = MemoryMarshal.Cast<byte, uint>(gpu.Gpu.ReadBack(depth)).ToArray();
        Assert.Equal(0u, values[0]);
        Assert.Equal(0u, values[6]);
        Assert.InRange(values[7] >> 8, 0x7FFFFFu, 0x800001u);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void TriangleFan_IsDrawn()
    {
        // MME draws its screen quads as fans, which DX12 does not have.
        var color = Draw(Vector4.Zero, context =>
        {
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), new RenderStates());
            context.SetVertices<float>([9, 9, 9, 9, 9, -1, 1, 0, 0, 0, 1, 1, 0, 0, 0, 1, -1, 0, 0, 0, -1, -1, 0, 0, 0]);
            context.SetConstants(ShaderStage.Pixel, 0, GpuFixture.Bytes(Vector4.One));
            context.Draw(PrimitiveTopology.TriangleFan, 4, 1);
        });
        Assert.Equal(0xFFFFFFFF, color);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 1)]
    public void Stencil_TwoSidedUsesCcwStates(bool twoSided, byte expected)
    {
        using var depth = gpu.Gpu.CreateDepth(4, 4);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth);
            context.Clear(ClearParts.All, default);
            context.SetPipeline(gpu.Shaders(""), new RenderStates
            {
                CullMode = D3D9Cull.None, StencilEnable = true, StencilRef = 7, StencilPass = D3D9StencilOp.Replace,
                TwoSidedStencilMode = twoSided, CcwStencilPass = D3D9StencilOp.Incr,
            });
            context.SetVertices<float>([-1, 1, 0, 0, 0, -1, -3, 0, 0, 0, 3, 1, 0, 0, 0]); // counter-clockwise
            context.Draw(PrimitiveTopology.TriangleList, 3);
        });
        Assert.Equal(expected, gpu.Gpu.ReadBack(depth)[0]);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Filter.None, 255)]
    [InlineData(D3D9Filter.Point, 85)]
    public void MipFilter_ChoosesTheLevel(D3D9Filter mip, int expected)
    {
        // Three levels: columns of 0 and 255, then 85, then 170. Drawn at half size, so level 1 fits.
        var top = Enumerable.Range(0, 16).Select(i => (byte)(i % 2 * 255)).ToArray();
        using var texture = gpu.Gpu.Upload(4, 4, D3D9Format.L8,
            [new(4, 4, 4, top), new(2, 2, 2, [85, 85, 85, 85]), new(1, 1, 1, [170])]);
        Assert.Equal(expected, Halve(texture, new SamplerStates { MipFilter = mip }, 0.375f));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void MipFilterNone_StillUsesTheMinFilter()
    {
        // DX12 would take the magnifying filter if the level were limited to exactly 0.
        var columns = Enumerable.Range(0, 16).Select(i => (byte)(i % 2 * 255)).ToArray();
        using var texture = gpu.Gpu.Upload(4, 4, D3D9Format.L8, [new(4, 4, 4, columns)], mips: false);
        var linear = new SamplerStates { MinFilter = D3D9Filter.Linear, MagFilter = D3D9Filter.Point };
        Assert.InRange(Halve(texture, linear, 0.25f), 126, 129);
        gpu.CheckDebugLayer();
    }

    /// <summary>Draws a 4x4 texture into 2x2 pixels with the given offset added to the coordinates; returns the first pixel.</summary>
    private int Halve(GpuTexture texture, SamplerStates sampler, float offset)
    {
        using var target = gpu.Gpu.CreateTarget(2, 2, D3D9Format.L8);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.SetPipeline(gpu.Shaders(GpuFixture.CopyPs), GpuFixture.NoDepth);
            context.SetVertices<float>([-1, 1, 0, 0, 0, 1, 1, 0, 1, 0, -1, -1, 0, 0, 1, 1, -1, 0, 1, 1]);
            context.SetConstants(ShaderStage.Vertex, 0, GpuFixture.Bytes(new Vector4(offset, offset, 0, 0)));
            context.SetTexture(ShaderStage.Pixel, 0, texture);
            context.SetSampler(ShaderStage.Pixel, 0, sampler);
            context.Draw(PrimitiveTopology.TriangleStrip, 4);
        });
        return gpu.Gpu.ReadBack(target)[0];
    }

    [Fact]
    public void MissingVertexInput_ReadsZeroAndAlphaOne()
    {
        const string vs = """
            void vs(float3 p : POSITION, float4 extra : TEXCOORD5, float4 c : COLOR0, uint id : SV_VertexID, out float4 position : SV_Position, out float4 color : TEXCOORD0)
            {
                position = float4(p, 1);
                color = extra * 0.2 + c;
            }
            """;
        const string ps = "float4 ps(float4 position : SV_Position, float4 color : TEXCOORD0) : COLOR0 { return color; }";
        var layout = new VertexLayout(16, new VertexElement("position", 0, VertexType.Float3, 0), new VertexElement("COLOR", 0, VertexType.Color, 12));
        var red = BitConverter.UInt32BitsToSingle(0x40FF0000);
        var color = Draw(Vector4.One, context =>
        {
            context.SetPipeline(gpu.Shaders(ps, vs), GpuFixture.NoDepth, layout);
            context.SetVertices<float>([-1, 1, 0, red, 1, 1, 0, red, -1, -1, 0, red, 1, -1, 0, red]);
            context.SetIndices((ushort[])[0, 1, 2, 2, 1, 3]);
            context.DrawIndexed(PrimitiveTopology.TriangleList, 6);
        });
        // 0x40 from the vertex colour and a fifth of 255 from the alpha 1 of the missing input.
        Assert.Equal(0x73FF0000u, color);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void PipelineCache_ReusesEqualCombinations()
    {
        var shaders = gpu.Shaders(GpuFixture.ColorPs);
        var targets = new TargetFormats(D3D9Format.A8R8G8B8, Depth: D3D9Format.D24S8);
        var cache = gpu.Gpu.Pipelines;
        var pipeline = cache.Get(shaders, new RenderStates { ZWriteEnable = false }, targets);
        var count = cache.Count;
        Assert.Same(pipeline, cache.Get(new ShaderPair([.. shaders.Vs], [.. shaders.Ps]), new RenderStates { ZWriteEnable = false, StencilRef = 3, AlphaTestEnable = true, ScissorTestEnable = true }, targets with { }));
        Assert.Equal(count, cache.Count);
        Assert.NotSame(pipeline, cache.Get(shaders, new RenderStates { ZWriteEnable = false }, targets with { Samples = 8 }));
        gpu.CheckDebugLayer();
    }
}
