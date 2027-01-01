using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;

namespace FacetStage.Tests;

/// <summary>Textures: the half pixel, what formats read as, mip levels, uploading and reading back.</summary>
[Collection(GpuCollection.Name)]
public class GpuTests(GpuFixture gpu)
{
    private static byte[] Noise(int bytes)
    {
        var data = new byte[bytes];
        new Random(5).NextBytes(data);
        return data;
    }

    private static DdsMip Level(int width, int height, byte[] data) => new(width, height, data.Length / height, data);

    private static byte[] Floats(params float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    private static byte[] Halves(params float[] values) =>
        MemoryMarshal.AsBytes(Array.ConvertAll(values, value => (Half)value).AsSpan()).ToArray();

    [Theory]
    [InlineData(256, 256)]
    [InlineData(40, 22)]
    [InlineData(5, 3)]
    public void HalfPixel_CopyIsExact(int width, int height)
    {
        var pixels = Noise(width * height * 4);
        using var source = gpu.Gpu.Upload(new Image(width, height, pixels));
        using var target = gpu.Gpu.CreateTarget(width, height, D3D9Format.A8B8G8R8);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth, source);
        });
        Assert.Equal(pixels, gpu.Gpu.ReadBack(target));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void HalfPixel_FillsEdges(int samples)
    {
        using var target = gpu.Gpu.CreateTarget(16, 9, D3D9Format.A8R8G8B8, samples: samples);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.Clear(ClearParts.Target, Vector4.Zero);
            gpu.Quad(context, GpuFixture.ColorPs, GpuFixture.NoDepth, color: Vector4.One);
        });
        var pixels = MemoryMarshal.Cast<byte, uint>(gpu.Gpu.ReadBack(target)).ToArray();
        if (samples == 1)
        {
            Assert.All(pixels, pixel => Assert.Equal(0xFFFFFFFF, pixel));
        }
        else
        {
            // As in D3D9, the samples left of and above the centre of an edge pixel are outside the quad.
            foreach (var corner in (int[])[0, 15, 16 * 8, 16 * 8 + 15])
            {
                Assert.NotEqual(0u, pixels[corner]);
            }

            Assert.Equal(0xFFFFFFFF, pixels[16 + 1]);
        }

        gpu.CheckDebugLayer();
    }

    [Fact]
    public void MissingChannels_ReadAsOne()
    {
        void Reads(D3D9Format format, byte[] pixel, Vector4 expected)
        {
            using var texture = gpu.Gpu.Upload(1, 1, format, [Level(1, 1, pixel)]);
            var actual = gpu.Sample(texture);
            Assert.True(Vector4.Distance(expected, actual) < 1e-6f, $"{format}: {actual}");
        }

        Reads(D3D9Format.R16F, Halves(0.25f), new(0.25f, 1, 1, 1));
        Reads(D3D9Format.R32F, Floats(0.3f), new(0.3f, 1, 1, 1));
        Reads(D3D9Format.G16R16F, Halves(0.25f, -2), new(0.25f, -2, 1, 1));
        Reads(D3D9Format.G32R32F, Floats(0.3f, 7), new(0.3f, 7, 1, 1));
        Reads(D3D9Format.L8, [51], new(0.2f, 0.2f, 0.2f, 1));
        Reads(D3D9Format.A8L8, [51, 102], new(0.2f, 0.2f, 0.2f, 0.4f));
        Reads(D3D9Format.A8, [51], new(0, 0, 0, 0.2f));
        Reads(D3D9Format.X8R8G8B8, [51, 102, 153, 0], new(0.6f, 0.4f, 0.2f, 1));
        Reads(D3D9Format.A8R8G8B8, [51, 102, 153, 0], new(0.6f, 0.4f, 0.2f, 0));
        Reads(D3D9Format.A8B8G8R8, [51, 102, 153, 0], new(0.2f, 0.4f, 0.6f, 0));
        Reads(D3D9Format.A2B10G10R10, BitConverter.GetBytes(1023u | (2u << 30)), new(1, 0, 0, 2 / 3f));
        Reads(D3D9Format.G16R16, [0x33, 0x33, 0xFF, 0xFF], new(0.2f, 1, 1, 1));
        Reads(D3D9Format.A16B16G16R16, [0x33, 0x33, 0x66, 0x66, 0x99, 0x99, 0, 0], new(0.2f, 0.4f, 0.6f, 0));
        Reads(D3D9Format.A16B16G16R16F, Halves(1, 2, 3, 4), new(1, 2, 3, 4));
        Reads(D3D9Format.A32B32G32R32F, Floats(1, 2, 3, 4), new(1, 2, 3, 4));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void NoTexture_ReadsBlack()
    {
        using var target = gpu.Gpu.CreateTarget(1, 1, D3D9Format.A8R8G8B8);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth);
        });
        Assert.Equal([0, 0, 0, 255], gpu.Gpu.ReadBack(target));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.DXT1)]
    [InlineData(D3D9Format.DXT5)]
    public void CompressedImage_IsReadable(D3D9Format format)
    {
        // Both end colours pure red and all indices 0; for DXT5 an alpha block with 255 at index 0.
        byte[] color = [0x00, 0xF8, 0x00, 0xF8, 0, 0, 0, 0];
        byte[] block = format == D3D9Format.DXT1 ? color : [255, 255, 0, 0, 0, 0, 0, 0, .. color];
        byte[] pixels = [.. block, .. block];
        using var texture = gpu.Gpu.Upload(8, 4, format, [new DdsMip(8, 4, pixels.Length, pixels)]);
        Assert.Equal(new Vector4(1, 0, 0, 1), gpu.Sample(texture));
        Assert.Equal(pixels, gpu.Gpu.ReadBack(texture));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.A8R8G8B8, 4)]
    [InlineData(D3D9Format.A8B8G8R8, 4)]
    [InlineData(D3D9Format.L8, 1)]
    [InlineData(D3D9Format.A8L8, 2)]
    [InlineData(D3D9Format.A8, 1)]
    [InlineData(D3D9Format.A2B10G10R10, 4)]
    public void ReadBack_ReturnsWhatWasUploaded(D3D9Format format, int bytes)
    {
        const int width = 37, height = 5; // rows that DX12 has to pad
        var pixels = Noise(width * height * bytes);
        using var texture = gpu.Gpu.Upload(width, height, format, [Level(width, height, pixels)]);
        Assert.Equal(pixels, gpu.Gpu.ReadBack(texture));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.R16F, 1)]
    [InlineData(D3D9Format.G16R16F, 2)]
    [InlineData(D3D9Format.A16B16G16R16F, 4)]
    [InlineData(D3D9Format.R32F, 1)]
    [InlineData(D3D9Format.G32R32F, 2)]
    [InlineData(D3D9Format.A32B32G32R32F, 4)]
    public void ReadBack_ReturnsFloats(D3D9Format format, int channels)
    {
        var values = Enumerable.Range(0, 7 * 3 * channels).Select(i => i * 0.5f - 3).ToArray();
        var pixels = format is D3D9Format.R16F or D3D9Format.G16R16F or D3D9Format.A16B16G16R16F ? Halves(values) : Floats(values);
        using var texture = gpu.Gpu.Upload(7, 3, format, [Level(7, 3, pixels)]);
        Assert.Equal(pixels, gpu.Gpu.ReadBack(texture));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.D24S8, 0x40000033u)]
    [InlineData(D3D9Format.D24X8, 0x40000000u)]
    public void ReadBack_ReturnsDepthAndStencil(D3D9Format format, uint expected)
    {
        using var depth = gpu.Gpu.CreateDepth(33, 2, format);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth);
            context.Clear(ClearParts.All, default, 0.25f, 0x33);
        });
        Assert.All(MemoryMarshal.Cast<byte, uint>(gpu.Gpu.ReadBack(depth)).ToArray(), value => Assert.InRange(value, expected - 256, expected + 256));
        Assert.Equal((byte)expected, gpu.Gpu.ReadBack(depth)[0]);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.A8R8G8B8)]
    [InlineData(D3D9Format.X8R8G8B8)]
    [InlineData(D3D9Format.L8)]
    [InlineData(D3D9Format.A8)]
    [InlineData(D3D9Format.R16F)]
    [InlineData(D3D9Format.R32F)]
    [InlineData(D3D9Format.A16B16G16R16F)]
    [InlineData(D3D9Format.G16R16)]
    public void Mips_AreGenerated(D3D9Format format)
    {
        // A checkerboard of 0 and 1, drawn into a render target.
        const string checker = """
            float4 ps(float4 position : SV_Position) : COLOR0 { return fmod(floor(position.x) + floor(position.y), 2); }
            """;
        using var target = gpu.Gpu.CreateTarget(64, 32, format, mips: 0);
        Assert.Equal(7, target.Levels);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, checker, GpuFixture.NoDepth);
            context.GenerateMips(target);
        });
        var last = gpu.Gpu.ReadBack(target, 6);
        switch (format)
        {
            case D3D9Format.R16F or D3D9Format.A16B16G16R16F:
                Assert.All(MemoryMarshal.Cast<byte, Half>(last).ToArray(), value => Assert.Equal(0.5f, (float)value));
                break;
            case D3D9Format.G16R16:
                Assert.All(MemoryMarshal.Cast<byte, ushort>(last).ToArray(), value => Assert.InRange(value, 32766, 32769));
                break;
            case D3D9Format.R32F:
                Assert.Equal(0.5f, BitConverter.ToSingle(last));
                break;
            default:
                Assert.All(last[..Math.Min(last.Length, 3)], value => Assert.InRange(value, 126.5, 128.5));
                break;
        }

        if (format == D3D9Format.X8R8G8B8)
        {
            Assert.Equal(255, last[3]);
        }

        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Mips_OddSizes_AverageWhatEachPixelCovers()
    {
        // 7x5 -> 3x2 -> 1x1: every level keeps the average of the whole picture.
        var values = Enumerable.Range(0, 35).Select(i => (float)(i * i % 17)).ToArray();
        using var texture = gpu.Gpu.Upload(7, 5, D3D9Format.R32F, [Level(7, 5, Floats(values))]);
        Assert.Equal(3, texture.Levels);

        var expected = new float[6];
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 7; x++)
            {
                for (var i = 0; i < 6; i++)
                {
                    double Overlap(double size, double target, int source, int pixel) => Math.Max(
                        0, Math.Min(source + 1, (pixel + 1) * size / target) - Math.Max(source, pixel * size / target)) / (size / target);
                    expected[i] += (float)(values[y * 7 + x] * Overlap(7, 3, x, i % 3) * Overlap(5, 2, y, i / 3));
                }
            }
        }

        var middle = MemoryMarshal.Cast<byte, float>(gpu.Gpu.ReadBack(texture, 1)).ToArray();
        Assert.All(middle.Zip(expected), pair => Assert.Equal(pair.Second, pair.First, 1e-4f));
        Assert.Equal(values.Average(), BitConverter.ToSingle(gpu.Gpu.ReadBack(texture, 2)), 1e-4f);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Mips_StartBelowTheGivenLevels()
    {
        // The file has two levels that do not fit together; the third is made from the second.
        var data = new DdsData(4, 4, DdsFormat.L8, [Level(4, 4, new byte[16]), Level(2, 2, [100, 100, 200, 200])]);
        using var texture = gpu.Gpu.Upload(data);
        Assert.Equal(3, texture.Levels);
        Assert.Equal(new byte[16], gpu.Gpu.ReadBack(texture, 0));
        Assert.Equal([100, 100, 200, 200], gpu.Gpu.ReadBack(texture, 1));
        Assert.Equal([150], gpu.Gpu.ReadBack(texture, 2));

        using var partial = gpu.Gpu.CreateTarget(40, 22, D3D9Format.R16F, mips: 3);
        gpu.Gpu.Submit(context =>
        {
            context.ClearTexture(partial, new Vector4(0.75f));
            context.GenerateMips(partial);
        });
        Assert.All(MemoryMarshal.Cast<byte, Half>(gpu.Gpu.ReadBack(partial, 2)).ToArray(), value => Assert.Equal(0.75f, (float)value));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Srgb_RoundTripKeepsEveryValue()
    {
        var pixels = new byte[256 * 4];
        for (var i = 0; i < 256; i++)
        {
            pixels.AsSpan(i * 4, 4).Fill((byte)i);
        }

        var decode = new SamplerStates { SrgbTexture = true };
        using var source = gpu.Gpu.Upload(256, 1, D3D9Format.A8R8G8B8, [Level(256, 1, pixels)], mips: false);
        using var both = gpu.Gpu.CreateTarget(256, 1, D3D9Format.A8R8G8B8);
        using var readOnly = gpu.Gpu.CreateTarget(256, 1, D3D9Format.A8R8G8B8);
        using var writeOnly = gpu.Gpu.CreateTarget(256, 1, D3D9Format.A8R8G8B8);
        gpu.Gpu.Submit(context =>
        {
            // The same target first without and then with encoding: the view has to change in between.
            context.SetTargets(null, both);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth, source, decode);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth with { SrgbWriteEnable = true }, source, decode);
            context.SetTargets(null, readOnly);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth, source, decode);
            context.SetTargets(null, writeOnly);
            gpu.Quad(context, GpuFixture.CopyPs, GpuFixture.NoDepth with { SrgbWriteEnable = true }, source);
        });
        Assert.Equal(pixels, gpu.Gpu.ReadBack(both));
        Assert.Equal([55, 55, 55, 128], gpu.Gpu.ReadBack(readOnly)[(128 * 4)..(129 * 4)]);
        Assert.Equal([188, 188, 188, 128], gpu.Gpu.ReadBack(writeOnly)[(128 * 4)..(129 * 4)]);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(D3D9Format.A8, new byte[] { 204 })]
    [InlineData(D3D9Format.L8, new byte[] { 51 })]
    [InlineData(D3D9Format.X8R8G8B8, new byte[] { 153, 102, 51, 255 })]
    [InlineData(D3D9Format.A8R8G8B8, new byte[] { 153, 102, 51, 204 })]
    public void Targets_TakeTheRightChannel(D3D9Format format, byte[] expected)
    {
        using var target = gpu.Gpu.CreateTarget(3, 2, format);
        var color = new Vector4(0.2f, 0.4f, 0.6f, 0.8f);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, GpuFixture.ColorPs, GpuFixture.NoDepth, color: color);
        });
        Assert.Equal(expected, gpu.Gpu.ReadBack(target)[^expected.Length..]);

        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.Clear(ClearParts.Target, color);
        });
        Assert.Equal(expected, gpu.Gpu.ReadBack(target)[..expected.Length]);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void A8L8Target_KeepsRedAndGreenApart()
    {
        // D3D9 drivers cannot draw to A8L8 and D3DX takes A8R8G8B8 instead; ray-mmd's SMAA needs that.
        using var target = gpu.Gpu.CreateTarget(1, 1, D3D9Format.A8L8);
        Assert.Equal(D3D9Format.A8R8G8B8, target.Format);
        gpu.Gpu.Submit(context => context.ClearTexture(target, new Vector4(0, 1, 0, 0)));
        Assert.Equal(new Vector4(0, 1, 0, 0), gpu.Sample(target));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ResolveIntoX8_KeepsAlphaOne()
    {
        using var source = gpu.Gpu.CreateTarget(4, 4, D3D9Format.A8R8G8B8, samples: 4);
        using var target = gpu.Gpu.CreateTarget(4, 4, D3D9Format.X8R8G8B8);
        var byDestAlpha = new RenderStates
        {
            ZEnable = false, AlphaBlendEnable = true, SrcBlend = D3D9Blend.DestAlpha, DestBlend = D3D9Blend.InvDestAlpha,
        };
        gpu.Gpu.Submit(context =>
        {
            context.ClearTexture(source, new Vector4(0.2f, 0.4f, 0.6f, 0));
            context.Resolve(source, target);
        });
        Assert.Equal([153, 102, 51, 255], gpu.Gpu.ReadBack(target)[..4]);
        Assert.Equal([153, 102, 51, 255], gpu.Gpu.ReadBack(target)[^4..]);

        // In one submission and with everything set before the resolve: its extra draw must not disturb that.
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, target);
            context.SetViewport(1, 0, 3, 4);
            gpu.Quad(context, GpuFixture.ColorPs, byDestAlpha, color: new Vector4(0, 0, 0, 1));
            context.Resolve(source, target);
            context.SetConstants(ShaderStage.Pixel, 0, GpuFixture.Bytes(new Vector4(1, 1, 1, 0)));
            context.Draw(Vortice.Direct3D.PrimitiveTopology.TriangleStrip, 4);
        });
        var pixels = gpu.Gpu.ReadBack(target);
        Assert.Equal([153, 102, 51, 255], pixels[..4]);
        Assert.All(pixels[4..16], value => Assert.Equal(255, value));
        gpu.CheckDebugLayer();
    }

    /// <summary>Where a texture is missing, a black one is read. The usual debug layer does not see it when that is still in the state it was filled in; only validation on the graphics card did.</summary>
    [Fact]
    public void WhatIsReadWithoutATexture_CanBeRead() =>
        Assert.All(gpu.Gpu.Nothing.States, state => Assert.Equal(Vortice.Direct3D12.ResourceStates.AllShaderResource, state));

    /// <summary>What <see cref="WholeFilmTests"/> relies on to say that no picture hangs on what new memory holds: everything new is really filled, and without it nothing is.</summary>
    [Fact]
    public void Garbage_FillsWhatIsNew()
    {
        Assert.All(Targets(), bytes => Assert.DoesNotContain(bytes, b => b != 0));
        gpu.Gpu.Garbage = () => 0.4f;
        try
        {
            Assert.All(Targets(), bytes => Assert.DoesNotContain(bytes.Chunk(4), pixel => pixel.All(b => b == 0)));
            using var buffer = gpu.Gpu.CreateBuffer(64);
            Assert.All(gpu.Gpu.ReadBack(buffer), b => Assert.Equal(102, b));
            gpu.Gpu.Submit(context => Assert.False(context.Upload(1024, 16).Bytes.ContainsAnyExcept((byte)102)));
            gpu.Gpu.Submit(context => context.Upload(1024, 16).Bytes.Clear());
            gpu.Gpu.Flush();
            gpu.Gpu.Submit(context => Assert.False(context.Upload(1024, 16).Bytes.ContainsAnyExcept((byte)102)));

            // Whose opacity is always 1 stays so, and what is uploaded is what was given.
            using var opaque = gpu.Gpu.CreateTarget(4, 4, D3D9Format.X8R8G8B8);
            Assert.All(gpu.Gpu.ReadBack(opaque).Chunk(4), pixel => Assert.Equal([0, 0, 0, 255], pixel));
            byte[] given = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];
            using var image = gpu.Gpu.Upload(new Image(4, 4, given));
            Assert.Equal(given, gpu.Gpu.ReadBack(image));
        }
        finally
        {
            gpu.Gpu.Garbage = null;
        }

        gpu.CheckDebugLayer();

        List<byte[]> Targets()
        {
            using var color = gpu.Gpu.CreateTarget(8, 8, D3D9Format.A8R8G8B8, 0);
            using var light = gpu.Gpu.CreateTarget(8, 8, D3D9Format.A16B16G16R16F);
            using var smooth = gpu.Gpu.CreateTarget(8, 8, D3D9Format.A8R8G8B8, 1, 4);
            using var depth = gpu.Gpu.CreateDepth(8, 8);
            return [gpu.Gpu.ReadBack(color), gpu.Gpu.ReadBack(color, 3), gpu.Gpu.ReadBack(light), gpu.Gpu.ReadBack(smooth), gpu.Gpu.ReadBack(depth)];
        }
    }

    [Fact]
    public void Upload_OfTwoGigabytes_IsRefused()
    {
        // The size is looked at before the pixels, so there need not be any.
        Assert.Contains("2GB", Assert.Throws<GpuException>(() => gpu.Gpu.Upload(new FloatImage(16384, 8192, []))).Message);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ReadBack_OfTwoGigabytes_IsRefused()
    {
        GpuTexture target;
        try
        {
            target = gpu.Gpu.CreateTarget(16384, 8192, D3D9Format.A32B32G32R32F);
        }
        catch (GpuException error) when (error.Message.Contains("メモリー"))
        {
            Assert.Skip("GPUのメモリーが足りないため、確認できません。");
            throw;
        }

        using (target)
        {
            Assert.Contains("2GB", Assert.Throws<GpuException>(() => gpu.Gpu.ReadBack(target)).Message);
        }

        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public void MultisampledTarget_IsAveraged(int samples)
    {
        using var target = gpu.Gpu.CreateTarget(16, 16, D3D9Format.X8R8G8B8, samples: samples);
        using var depth = gpu.Gpu.CreateDepth(16, 16, samples: samples);
        using var resolved = gpu.Gpu.CreateTarget(16, 16, D3D9Format.X8R8G8B8);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, new Vector4(0, 0, 0, 1));

            // A triangle whose long edge crosses pixels, over black.
            context.SetPipeline(gpu.Shaders(GpuFixture.ColorPs), RenderStates.Default with { CullMode = D3D9Cull.None });
            context.SetVertices<float>([-1, 1, 0.5f, 0, 0, 0.9f, 1, 0.5f, 0, 0, -1, -0.7f, 0.5f, 0, 0]);
            context.SetConstants(ShaderStage.Pixel, 0, GpuFixture.Bytes(Vector4.One));
            context.Draw(Vortice.Direct3D.PrimitiveTopology.TriangleList, 3);
            context.Resolve(target, resolved);
        });
        var pixels = gpu.Gpu.ReadBack(resolved);
        Assert.Equal(pixels, gpu.Gpu.ReadBack(target));
        var blues = pixels.Where((_, i) => i % 4 == 0).ToHashSet();
        Assert.Contains((byte)0, blues);
        Assert.Contains((byte)255, blues);
        Assert.Contains(blues, blue => blue is > 0 and < 255);
        gpu.CheckDebugLayer();
    }
}
