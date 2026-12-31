using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.DXGI;

namespace FacetStage.Tests;

/// <summary>The program's own drawing on the software renderer of Windows, which reads blocks exactly.</summary>
public sealed class WarpFixture : IDisposable
{
    private Gpu? _gpu;

    public Gpu Gpu => _gpu ??= Gpu.Create(false, true);

    public void Dispose() => _gpu?.Dispose();
}

/// <summary>
/// Compressed DDS files, from the file to what a shader reads, against what Windows makes of the same bytes. Everything runs
/// twice: on WARP, where hardly a difference is allowed, and on the graphics card with the tolerance that Direct3D gives cards.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class CompressedTextureTests(GpuFixture gpu, WarpFixture warp) : IClassFixture<WarpFixture>, IDisposable
{
    /// <summary>Of the tolerance of the functional specification, 1/255 and 3 % of the range between the two colours of the block.</summary>
    private const float CardSteps = 1.01f + (0.03f * 255);

    private Gpu _on = null!;
    private bool _isExact;

    private readonly TempFolder _folder = new();
    private readonly List<string> _warnings = [];

    public void Dispose() => _folder.Dispose();

    /// <summary>A fourCC, or a DXGI number for a file with a DX10 header.</summary>
    public static readonly Dictionary<string, (Format Format, int BlockBytes)> Kinds = new()
    {
        ["DXT1"] = (Format.BC1_UNorm, 8),
        ["DXT2"] = (Format.BC2_UNorm, 16),
        ["DXT3"] = (Format.BC2_UNorm, 16),
        ["DXT4"] = (Format.BC3_UNorm, 16),
        ["DXT5"] = (Format.BC3_UNorm, 16),
        ["ATI1"] = (Format.BC4_UNorm, 8),
        ["BC4U"] = (Format.BC4_UNorm, 8),
        ["BC4S"] = (Format.BC4_SNorm, 8),
        ["ATI2"] = (Format.BC5_UNorm, 16),
        ["BC5U"] = (Format.BC5_UNorm, 16),
        ["BC5S"] = (Format.BC5_SNorm, 16),
        ["71"] = (Format.BC1_UNorm, 8),
        ["72"] = (Format.BC1_UNorm_SRgb, 8),
        ["74"] = (Format.BC2_UNorm, 16),
        ["75"] = (Format.BC2_UNorm_SRgb, 16),
        ["77"] = (Format.BC3_UNorm, 16),
        ["78"] = (Format.BC3_UNorm_SRgb, 16),
        ["80"] = (Format.BC4_UNorm, 8),
        ["81"] = (Format.BC4_SNorm, 8),
        ["83"] = (Format.BC5_UNorm, 16),
        ["84"] = (Format.BC5_SNorm, 16),
        ["95"] = (Format.BC6H_Uf16, 16),
        ["96"] = (Format.BC6H_Sf16, 16),
        ["98"] = (Format.BC7_UNorm, 16),
        ["99"] = (Format.BC7_UNorm_SRgb, 16),
    };

    public static TheoryData<string> KindNames => new(Kinds.Keys);

    private static int Blocks(int size) => (size + 3) / 4;

    internal static byte[] Dds(string kind, int width, int height, int mips, byte[] data, uint caps2 = 0, int depth = 0, uint dimension = 3, uint misc = 0, uint slices = 1, uint alpha = 0)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        var isDx10 = char.IsAsciiDigit(kind[0]);
        w.Write("DDS "u8);
        foreach (var value in new[] { 124, 0x1007, height, width, 0, depth, mips })
        {
            w.Write(value);
        }

        w.Write(new byte[44]);
        w.Write(32);
        w.Write(4);
        w.Write(Encoding.ASCII.GetBytes(isDx10 ? "DX10" : kind));
        w.Write(new byte[20]);
        w.Write(0x1000);
        w.Write(caps2);
        w.Write(new byte[12]);
        if (isDx10)
        {
            foreach (var value in new[] { uint.Parse(kind), dimension, misc, slices, alpha })
            {
                w.Write(value);
            }
        }

        w.Write(data);
        return stream.ToArray();
    }

    /// <summary>Random blocks; those of BC7 in turn of all its eight modes, of which chance hardly ever makes the last.</summary>
    private static byte[] Noise(string kind, int width, int height, int seed = 1)
    {
        var size = Kinds[kind].BlockBytes;
        var blocks = new byte[Blocks(width) * Blocks(height) * size];
        new Random(seed).NextBytes(blocks);
        if (kind is "98" or "99")
        {
            for (var i = 0; i < blocks.Length / size; i++)
            {
                var mode = i % 8;
                blocks[i * size] = (byte)((blocks[i * size] & ~((1 << (mode + 1)) - 1)) | (1 << mode));
            }
        }

        return blocks;
    }

    private void OnBoth(Action check)
    {
        (_on, _isExact) = (warp.Gpu, true);
        check();
        _warnings.Clear();
        (_on, _isExact) = (gpu.Gpu, false);
        check();
        gpu.CheckDebugLayer();
    }

    private GpuTexture Load(byte[] file, SmallerLevels levels = SmallerLevels.None)
    {
        using var files = new TextureFiles(_on, _warnings.Add);
        var texture = files.Load(_folder.Write("a.dds", file), levels);
        Assert.True(texture is not null, string.Join('\n', _warnings));

        // It lives as long as its owner, so its pixels are read here.
        _levels = [.. Enumerable.Range(0, texture.Levels).Select(level => Pixels(texture, level, false))];
        _decoded = Pixels(texture, 0, true);
        _info = texture.Info;
        return texture;
    }

    private Vector4[][] _levels = [];
    private FormatInfo _info = null!;
    private Vector4[] _decoded = [];

    /// <summary>Every pixel of one level as a shader reads it.</summary>
    private Vector4[] Pixels(GpuTexture texture, int level, bool srgb)
    {
        const string read = """
            float4 Level : register(c0);
            sampler2D Image : register(s0);
            float4 ps(float4 position : SV_Position) : COLOR0 { return tex2Dlod(Image, float4((floor(position.xy) + 0.5) * Level.yz, 0, Level.x)); }
            """;
        var (width, height) = (texture.LevelWidth(level), texture.LevelHeight(level));
        using var target = _on.CreateTarget(width, height, D3D9Format.A32B32G32R32F);
        _on.Submit(context =>
        {
            context.SetTargets(null, target);
            gpu.Quad(context, read, GpuFixture.NoDepth, texture, new SamplerStates { MipFilter = D3D9Filter.Point, SrgbTexture = srgb }, color: new Vector4(level, 1f / width, 1f / height, 0));
        });
        return MemoryMarshal.Cast<byte, Vector4>(_on.ReadBack(target)).ToArray();
    }

    /// <summary>What a shader reads of a format without all four parts: 1 for the others, as for all formats of D3D9.</summary>
    private static Vector4 Parts(Format format, Vector4 pixel) => format switch
    {
        Format.BC4_UNorm or Format.BC4_SNorm => new(pixel.X, 1, 1, 1),
        Format.BC5_UNorm or Format.BC5_SNorm => new(pixel.X, pixel.Y, 1, 1),
        _ => pixel,
    };

    /// <summary>In steps of 255, for values beyond 1 in relation to them. Cards read BC6H and BC7 exactly as well.</summary>
    private void AssertClose(Vector4[] expected, Vector4[] actual, string what, Format format, float exact = 1.01f)
    {
        var isLoose = !_isExact && !format.ToString().StartsWith("BC6", StringComparison.Ordinal) && !format.ToString().StartsWith("BC7", StringComparison.Ordinal);
        var steps = isLoose ? CardSteps : exact;
        Assert.Equal(expected.Length, actual.Length);
        if (expected.Length >= 64)
        {
            // The tolerance is for single pixels. Something that is really wrong shows in all of them.
            var mean = expected.Zip(actual, (e, a) => Vector4.Dot(Vector4.Abs(e - a) / Vector4.Max(Vector4.One, Vector4.Abs(e)), Vector4.One) / 4).Average() * 255;
            Assert.True(mean < 1, $"{what}: {mean} steps on average");
        }

        for (var i = 0; i < expected.Length; i++)
        {
            for (var part = 0; part < 4; part++)
            {
                var (e, a) = (expected[i][part], actual[i][part]);
                Assert.True(Math.Abs(e - a) <= steps / 255 * Math.Max(1, Math.Abs(e)), $"{what}, pixel {i}: {expected[i]} but {actual[i]}");
            }
        }
    }

    private static Vector4[] Crop(Vector4[] pixels, int from, int width, int height) =>
        [.. Enumerable.Range(0, width * height).Select(i => pixels[(i / width * from) + (i % width)])];

    /// <summary>What WARP reads of a level of any size: that of the whole blocks, without what stands beyond the edge.</summary>
    private static Vector4[] Reference(Format format, int width, int height, byte[] blocks) =>
        [.. Crop(WarpDecoder.Decode(format, Blocks(width) * 4, Blocks(height) * 4, blocks), Blocks(width) * 4, width, height).Select(pixel => Parts(format, pixel))];

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Dds_Compressed_MatchesReference(string kind)
    {
        OnBoth(() =>
        {
            var format = Kinds[kind].Format;
            var isSrgb = format.ToString().EndsWith("SRgb", StringComparison.Ordinal);
            var plain = isSrgb ? Enum.Parse<Format>(format.ToString()[..^5]) : format;
            var blocks = Noise(kind, 32, 16);

            var texture = Load(Dds(kind, 32, 16, 1, blocks));

            Assert.True(texture.Info.IsCompressed);
            Assert.Equal(plain, texture.Info.View);
            AssertClose(Reference(plain, 32, 16, blocks), _levels[0], kind, format);

            // Whether to decode sRGB is up to the sampler, as in D3D9, and only where the format has such a twin.
            var twin = Enum.TryParse<Format>($"{plain}_SRgb", out var srgb) ? srgb : plain;
            AssertClose(Reference(twin, 32, 16, blocks), _decoded, kind + " sRGB", format);
            Assert.Empty(_warnings);
        });
    }

    /// <summary>The same with the codec of Windows, which reads the header too. It calculates in whole numbers: up to two steps off.</summary>
    [Theory]
    [InlineData("DXT1")]
    [InlineData("DXT2")]
    [InlineData("DXT3")]
    [InlineData("DXT4")]
    [InlineData("DXT5")]
    [InlineData("71")]
    [InlineData("74")]
    [InlineData("77")]
    public void Dds_Compressed_IsWhatWicReads(string kind)
    {
        OnBoth(() =>
        {
            var file = Dds(kind, 32, 16, 1, Noise(kind, 32, 16));
            var expected = WicDecoder.Load(_folder.Write("wic.dds", file), kind is "DXT2" or "DXT4");

            Load(file);

            Assert.Equal((32, 16), (expected.Width, expected.Height));
            // Of colours above alpha, which only noise has, it takes off the rest.
            var actual = kind is "DXT2" or "DXT4" ? [.. _levels[0].Select(pixel => Vector4.Min(pixel, new Vector4(pixel.W)))] : _levels[0];
            AssertClose([.. Enumerable.Range(0, 32 * 16).Select(i => new Vector4(expected.Rgba[i * 4], expected.Rgba[(i * 4) + 1], expected.Rgba[(i * 4) + 2], expected.Rgba[(i * 4) + 3]) / 255)], actual, kind, Kinds[kind].Format, 2.1f);
        });
    }

    /// <summary>All levels of the file are used as they are, also those smaller than a block.</summary>
    [Theory]
    [InlineData("DXT1", false)]
    [InlineData("DXT5", true)]
    [InlineData("98", false)]
    public void Dds_CompressedLevels_AreThoseOfTheFile(string kind, bool isOfEffect)
    {
        OnBoth(() =>
        {
            var parts = new[] { (16, 8), (8, 4), (4, 2), (2, 1), (1, 1) }.Select((size, i) => (size.Item1, size.Item2, Blocks: Noise(kind, size.Item1, size.Item2, i + 1))).ToArray();

            var texture = Load(Dds(kind, 16, 8, 5, [.. parts.SelectMany(part => part.Blocks)]), isOfEffect ? SmallerLevels.D3dx : SmallerLevels.Gpu);

            Assert.True(texture.Info.IsCompressed);
            Assert.Equal(5, texture.Levels);
            for (var i = 0; i < parts.Length; i++)
            {
                AssertClose(Reference(Kinds[kind].Format, parts[i].Item1, parts[i].Item2, parts[i].Blocks), _levels[i], $"level {i}", Kinds[kind].Format);
            }

            Assert.Empty(_warnings);
        });
    }

    /// <summary>D3DX always makes the levels a file lacks, from the last one it has. Without them far pictures would flicker.</summary>
    [Theory]
    [InlineData("DXT1", 1)]
    [InlineData("DXT5", 2)]
    [InlineData("80", 1)]
    [InlineData("84", 2)]
    [InlineData("95", 1)]
    [InlineData("98", 2)]
    public void Dds_MissingLevels_AreMade(string kind, int given)
    {
        OnBoth(() =>
        {
            var parts = new[] { Noise(kind, 16, 16), Noise(kind, 8, 8, 2) }[..given];

            var texture = Load(Dds(kind, 16, 16, given, [.. parts.SelectMany(part => part)]), SmallerLevels.Gpu);

            Assert.Equal(5, texture.Levels);
            for (var i = 0; i < given; i++)
            {
                AssertClose(Reference(Kinds[kind].Format, 16 >> i, 16 >> i, parts[i]), _levels[i], $"level {i}", Kinds[kind].Format);
            }

            var above = _levels[given - 1];
            var width = 16 >> (given - 1);
            AssertClose([.. Enumerable.Range(0, width * width / 4).Select(i =>
            {
                var at = (i / (width / 2) * 2 * width) + (i % (width / 2) * 2);
                return (above[at] + above[at + 1] + above[at + width] + above[at + width + 1]) / 4;
            })], _levels[given], "made level", Kinds[kind].Format);
        });
    }

    /// <summary>DX12 does not take these sizes in blocks. The picture must keep its place: nothing stretched, nothing of the rest of a block.</summary>
    [Theory]
    [InlineData("DXT1", 6, 6)]
    [InlineData("DXT3", 5, 9)]
    [InlineData("DXT5", 1, 1)]
    [InlineData("81", 3, 8)]
    [InlineData("83", 8, 7)]
    [InlineData("96", 13, 4)]
    [InlineData("98", 10, 10)]
    [InlineData("99", 10, 10)]
    public void Dds_SizeThatIsNoMultipleOfFour(string kind, int width, int height)
    {
        OnBoth(() =>
        {
            var format = Kinds[kind].Format == Format.BC7_UNorm_SRgb ? Format.BC7_UNorm : Kinds[kind].Format;
            var (first, second) = (Noise(kind, width, height), Noise(kind, Math.Max(width / 2, 1), Math.Max(height / 2, 1), 2));
            var mips = width > 1 ? 2 : 1;

            var texture = Load(Dds(kind, width, height, mips, [.. first, .. second]));

            Assert.Equal((width, height, mips), (texture.Width, texture.Height, texture.Levels));
            AssertClose(Reference(format, width, height, first), _levels[0], kind, format);
            if (mips > 1)
            {
                AssertClose(Reference(format, width / 2, height / 2, second), _levels[1], kind + " level 1", format);
            }
        });
    }

    /// <summary>
    /// Colours multiplied by alpha: MMD loads the textures of a model as A8R8G8B8 (recorded), and on the way there D3DX divides
    /// them again (measured). Effects get them as they are.
    /// </summary>
    [Theory]
    [InlineData("DXT2")]
    [InlineData("DXT4")]
    public void Dds_Premultiplied_IsDividedForModelsOnly(string kind)
    {
        OnBoth(() =>
        {
            var blocks = Noise(kind, 8, 8);
            var file = Dds(kind, 8, 8, 1, blocks);
            var stored = Reference(Kinds[kind].Format, 8, 8, blocks);

            // Multiplied again, because dividing makes the last step of a dark pixel a large one.
            Load(file, SmallerLevels.Gpu);
            AssertClose(
                [.. stored.Select(pixel => new Vector4(Vector3.Min(new(pixel.X, pixel.Y, pixel.Z), new(pixel.W)), pixel.W))],
                [.. _levels[0].Select(pixel => new Vector4(new Vector3(pixel.X, pixel.Y, pixel.Z) * pixel.W, pixel.W))],
                kind,
                Kinds[kind].Format);
            Assert.All(_levels[0].Where(pixel => pixel.W == 0), pixel => Assert.Equal(Vector4.Zero, pixel));

            Load(file, SmallerLevels.D3dx);
            AssertClose(stored, _levels[0], kind, Kinds[kind].Format);
        });
    }

    /// <summary>A DX10 header can say the same of its colours as DXT2 and DXT4 do.</summary>
    [Theory]
    [InlineData("74", "DXT2")]
    [InlineData("75", "DXT2")]
    [InlineData("77", "DXT4")]
    [InlineData("78", "DXT4")]
    public void Dds_PremultipliedDx10_IsLikeTheOldFormats(string kind, string old)
    {
        var blocks = Noise(kind, 8, 8);
        OnBoth(() =>
        {
            foreach (var levels in new[] { SmallerLevels.Gpu, SmallerLevels.None })
            {
                Load(Dds(old, 8, 8, 1, blocks), levels);
                var expected = _levels;
                Load(Dds(kind, 8, 8, 1, blocks, alpha: 2), levels);
                Assert.Equal(expected, _levels);
            }

            Assert.Empty(_warnings);
        });
    }

    /// <summary>For the other formats there is no such twin, so the user hears of it.</summary>
    [Theory]
    [InlineData("71")]
    [InlineData("98")]
    [InlineData("28")]
    public void Dds_PremultipliedOthers_AreAWarning(string kind) => OnBoth(() =>
    {
        Load(Dds(kind, 4, 4, 1, new byte[64], alpha: 2));
        Assert.Contains("不透明度", Assert.Single(_warnings));

        _warnings.Clear();
        Load(Dds(kind, 4, 4, 1, new byte[64], alpha: 1));
        Assert.Empty(_warnings);
    });

    /// <summary>Unpacked it is as large as a picture that never was compressed, and has the same limit.</summary>
    [Fact]
    public void Dds_UnpackedSize_IsLimited()
    {
        const int side = 16384;
        var data = new DdsData(side, side, DdsFormat.Bc6Unsigned, [new DdsMip(side, side, side * 4, new byte[side / 4 * side * 4])]);

        Assert.Contains("2GB", Assert.Throws<GpuException>(() => warp.Gpu.Upload(data)).Message);
    }

    /// <summary>No more than eight times the size of the blocks.</summary>
    [Theory]
    [InlineData("80", 2)]
    [InlineData("81", 2)]
    [InlineData("83", 4)]
    [InlineData("84", 4)]
    [InlineData("71", 4)]
    [InlineData("98", 4)]
    [InlineData("95", 8)]
    public void Dds_Unpacked_HasNoMorePartsThanTheBlocks(string kind, int bytes) => OnBoth(() =>
        Assert.Equal((1, bytes), (Load(Dds(kind, 8, 8, 1, Noise(kind, 8, 8)), SmallerLevels.Gpu).Info.BlockSize, _info.BlockBytes)));

    /// <summary>Where one picture is wanted D3DX takes the first side of a cube and the first layer of a volume (measured).</summary>
    [Theory]
    [InlineData("DXT1", 0xFE00u, 0, 3u, 0u)]
    [InlineData("98", 0u, 0, 3u, 4u)]
    [InlineData("DXT5", 0x200000u, 4, 3u, 0u)]
    [InlineData("77", 0u, 4, 4u, 0u)]
    public void Dds_CubeOrVolume_GivesItsFirstPicture(string kind, uint caps2, int depth, uint dimension, uint misc)
    {
        OnBoth(() =>
        {
            // The levels of one side stand together, those of a volume have half as many layers each.
            var sizes = depth == 0 ? new[] { 8, 4, 2, 1 } : [8, 8, 8, 8, 4, 4, 2, 1];
            var one = sizes.Select((size, i) => Noise(kind, size, size, i + 1)).ToArray();
            byte[] data = [.. one.SelectMany(b => b), .. depth == 0 ? Noise(kind, 8, 200, 99)[..(one.Sum(b => b.Length) * 5)] : []];

            var texture = Load(Dds(kind, 8, 8, 4, data, caps2, depth, dimension, misc), SmallerLevels.Gpu);

            Assert.Equal((8, 8, 4), (texture.Width, texture.Height, texture.Levels));
            AssertClose(Reference(Kinds[kind].Format, 8, 8, one[0]), _levels[0], kind, Kinds[kind].Format);
            AssertClose(Reference(Kinds[kind].Format, 4, 4, one[depth == 0 ? 1 : 4]), _levels[1], kind, Kinds[kind].Format);
            Assert.Contains("最初の", Assert.Single(_warnings));

            // Without the last of its bytes it is not whole.
            Assert.Throws<FormatException>(() => DdsLoader.Load(_folder.Write("cut.dds", Dds(kind, 8, 8, 4, data[..^1], caps2, depth, dimension, misc))));
        });
    }

    [Theory]
    [InlineData("DXT1", 0x0A00u, 0, 3u, 0u, 1u)]    // a cube with one side, which D3DX refuses as well
    [InlineData("DXT1", 0x200000u, 0, 3u, 0u, 1u)]    // a volume without layers
    [InlineData("DXT1", 0x200000u, int.MaxValue, 3u, 0u, 1u)]
    [InlineData("DXT1", 0x200000u, -1, 3u, 0u, 1u)]
    [InlineData("71", 0u, 0, 2u, 0u, 1u)]    // one dimension
    [InlineData("71", 0u, 0, 3u, 0u, 3u)]    // several pictures
    [InlineData("70", 0u, 0, 3u, 0u, 1u)]    // does not say how the numbers are meant
    [InlineData("97", 0u, 0, 3u, 0u, 1u)]
    [InlineData("RXGB", 0u, 0, 3u, 0u, 1u)]    // DXT5 with red in alpha
    public void Dds_OtherLayouts_AreRefused(string kind, uint caps2, int depth, uint dimension, uint misc, uint slices)
    {
        var path = _folder.Write("a.dds", Dds(kind, 4, 4, 1, new byte[4096], caps2, depth, dimension, misc, slices));

        var error = Assert.Throws<FormatException>(() => DdsLoader.Load(path));
        Assert.Contains("DDS", error.Message);
    }

    [Theory]
    [MemberData(nameof(KindNames))]
    public void Dds_CompressedCutShort_IsRefused(string kind)
    {
        var file = Dds(kind, 6, 5, 2, new byte[5 * Kinds[kind].BlockBytes]);
        Assert.Equal(2, DdsLoader.Load(_folder.Write("a.dds", file)).Mips.Length);
        for (var missing = 1; missing <= 5 * Kinds[kind].BlockBytes; missing++)
        {
            Assert.Throws<FormatException>(() => DdsLoader.Load(_folder.Write("a.dds", file[..^missing])));
        }

        // The largest size, in a small file.
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<FormatException>(() => DdsLoader.Load(_folder.Write("a.dds", Dds(kind, 16384, 16384, 1, new byte[64]))));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1_000_000);
    }

    /// <summary>An effect cannot ask for one of the formats that D3D9 does not have.</summary>
    [Theory]
    [InlineData("BC4")]
    [InlineData("BC5")]
    [InlineData("BC6H")]
    [InlineData("BC7")]
    public void LaterFormats_HaveNoD3D9Name(string name) => Assert.Throws<GpuException>(() => FormatTable.Get(name));
}
