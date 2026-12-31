using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Readers against the real files of MMD and ray-mmd (read only).</summary>
public sealed class FormatTests
{
    private const string Miku = "mmd:UserFile/Model/初音ミク.pmd";
    private const string SkyWithBox = "ray:Skybox/Sky Hemisphere/Sky with box.pmx";

    private static ModelData LoadChecked(string path)
    {
        var model = ModelLoader.Load(path);
        ModelChecks.Check(model, Path.GetFileName(path));
        return model;
    }

    [Fact]
    public void Pmd_Miku()
    {
        var model = LoadChecked(TestPaths.Require(Miku));

        Assert.Equal(ModelFormat.Pmd, model.Format);
        Assert.Equal(9036, model.Vertices.Length);
        Assert.Equal(44991, model.Indices.Length);
        Assert.Equal(17, model.Materials.Length);
        Assert.Equal(122, model.Bones.Length);
        Assert.Equal(7, model.Bones.Count(b => b.Ik is not null));
        Assert.Equal(16, model.Morphs.Length);
        Assert.Equal("センター", model.Bones[0].Name);
        var position = model.Vertices[0].Position;
        Assert.Equal(1.1681f, position.X, 1e-4f);
        Assert.Equal(17.6378f, position.Y, 1e-4f);
        Assert.Equal(-0.3058f, position.Z, 1e-4f);

        Assert.Equal(144, model.Vertices.Count(v => v.EdgeScale == 0));
        Assert.Equal(45, model.RigidBodies.Length);
        Assert.Equal(27, model.Joints.Length);
        Assert.Equal("toon01.bmp", model.ToonFiles[0]);
        Assert.NotEqual("", model.NameEnglish);
        Assert.NotEqual("", model.Bones[0].NameEnglish);
        Assert.Empty(model.Warnings);
        Assert.All(model.Materials, m => Assert.Equal(m.PmdEdgeByte != 0, m.Flags.HasFlag(MaterialFlags.Edge)));

        // 両目 drives both eyes; the leg IK turns at most 4 x 0.5 radians a step.
        var leftEye = model.Bones.Single(b => b.Name == "左目");
        Assert.Equal("両目", model.Bones[leftEye.AppendParent].Name);
        Assert.Equal(1, leftEye.AppendRate);
        Assert.True(leftEye.Flags.HasFlag(BoneFlags.AppendRotation));
        var legIk = model.Bones.Single(b => b.Name == "左足ＩＫ").Ik!;
        Assert.Equal((40, 2f), (legIk.LoopCount, legIk.LimitAngle));
        Assert.Equal(["左ひざ", "左足"], legIk.Links.Select(l => model.Bones[l.Bone].Name));
    }

    [Fact]
    public void Pmd_AllBundled()
    {
        var folder = TestPaths.Require("mmd:UserFile/Model");
        var files = Directory.GetFiles(folder, "*.pmd");
        Assert.Equal(13, files.Length);

        Parallel.ForEach(files, file =>
        {
            var model = LoadChecked(file);
            Assert.True(model.Warnings.Count == 0, $"{file}: {string.Join(" / ", model.Warnings)}");
        });
    }

    [Theory]
    [InlineData("ray:ray_controller.pmx", 11, 14)]
    [InlineData("ray:Lighting/PointLight.pmx", 410, 816)]
    [InlineData(SkyWithBox, 1371, 2520)]
    public void Pmx_Counts(string path, int vertices, int faces)
    {
        var model = LoadChecked(TestPaths.Require(path));

        Assert.Equal(vertices, model.Vertices.Length);
        Assert.Equal(faces, model.Indices.Length / 3);
        Assert.Empty(model.Warnings);
    }

    [Fact]
    public void X_Bundled_All14()
    {
        var files = Directory.GetFiles(TestPaths.Require("mmd:UserFile/Accessory"), "*.x");
        Assert.Equal(14, files.Length);

        Parallel.ForEach(files, file =>
        {
            var model = LoadChecked(file);
            Assert.True(model.IsAccessory);
            Assert.NotEmpty(model.Indices);
            Assert.All(model.Vertices, v => Assert.Equal(1, v.Normal.Length(), 0.01f));
        });
    }

    [Fact]
    public void X_RayX()
    {
        var model = LoadChecked(TestPaths.Require("ray:ray.x"));

        Assert.Equal(3, model.Vertices.Length);
        Assert.Equal(1, model.Indices.Length / 3);
        Assert.Single(model.Materials);
        Assert.Empty(model.Warnings);

        var screen = LoadChecked(TestPaths.Require("ray:Extension/DummyScreen/DummyScreen.x"));
        Assert.Equal(["screen.bmp"], screen.Textures);
    }

    [Fact]
    public void Pmx_AllRayMmd163()
    {
        var files = Directory.GetFiles(TestPaths.Require("ray:"), "*.pmx", SearchOption.AllDirectories);
        Assert.Equal(163, files.Length);

        var warnings = new ConcurrentBag<string>();
        Parallel.ForEach(files, file =>
        {
            foreach (var warning in LoadChecked(file).Warnings)
            {
                warnings.Add($"{file}: {warning}");
            }
        });

        Assert.True(warnings.IsEmpty, string.Join('\n', warnings));
    }

    [Fact]
    public void Dds_AllRayMmd13()
    {
        var files = Directory.GetFiles(TestPaths.Require("ray:"), "*.dds", SearchOption.AllDirectories);
        Assert.Equal(13, files.Length);

        Parallel.ForEach(files, file =>
        {
            var dds = DdsLoader.Load(file);
            var bytes = dds.Mips.Sum(m => (long)m.Data.Length);
            Assert.True(bytes == new FileInfo(file).Length - 128, $"{file}: {bytes} bytes read");
            Assert.All(dds.Mips, m => Assert.Equal((long)m.RowPitch * m.Height, m.Data.Length));
        });

        var ltc = DdsLoader.Load(TestPaths.Require("ray:Shader/textures/ltc_1.dds"));
        Assert.Equal((64, 64, DdsFormat.Rgba16Float, 1), (ltc.Width, ltc.Height, ltc.Format, ltc.Mips.Length));

        var spec = DdsLoader.Load(TestPaths.Require("ray:Skybox/Helipad GoldenHour/texture/skyspec_hdr.dds"));
        Assert.Equal((1024, 512, DdsFormat.Bgra8, 7), (spec.Width, spec.Height, spec.Format, spec.Mips.Length));
        Assert.Equal((16, 8), (spec.Mips[6].Width, spec.Mips[6].Height));

        var area = DdsLoader.Load(TestPaths.Require("ray:Shader/textures/smaa_area.dds"));
        Assert.Equal((160, 560, DdsFormat.A8L8), (area.Width, area.Height, area.Format));
        var search = DdsLoader.Load(TestPaths.Require("ray:Shader/textures/smaa_search.dds"));
        Assert.Equal((64, 16, DdsFormat.L8), (search.Width, search.Height, search.Format));
    }

    [Fact]
    public void Hdr_RayMmd()
    {
        var files = Directory.GetFiles(TestPaths.Require("ray:"), "*.hdr", SearchOption.AllDirectories);
        Assert.Equal(5, files.Length);

        Parallel.ForEach(files, file =>
        {
            var image = ImageLoader.LoadHdr(file);
            Assert.Equal(image.Width * image.Height * 4, image.Rgba.Length);
            Assert.All(image.Rgba, v => Assert.True(float.IsFinite(v) && v >= 0));
        });
    }

    /// <summary>The checks for truncated images must not refuse any picture that MMD or ray-mmd ship.</summary>
    [Theory]
    [InlineData("mmd:", 10)]
    [InlineData("ray:", 10)]
    public void Images_AllRealFilesLoad(string root, int atLeast)
    {
        string[] extensions = [".bmp", ".jpg", ".jpeg", ".png", ".tga", ".gif", ".sph", ".spa", ".hdr"];
        var files = Directory.GetFiles(TestPaths.Require(root), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .ToArray();
        Assert.True(files.Length >= atLeast, $"only {files.Length} images");

        var errors = new ConcurrentBag<string>();
        Parallel.ForEach(files, file =>
        {
            try
            {
                if (Path.GetExtension(file).Equals(".hdr", StringComparison.OrdinalIgnoreCase))
                {
                    ImageLoader.LoadHdr(file);
                }
                else
                {
                    ImageLoader.Load(file);
                }
            }
            catch (FormatException error)
            {
                errors.Add(error.Message);
            }
        });

        Assert.True(errors.IsEmpty, string.Join('\n', errors));
    }

    [Theory]
    [InlineData(Miku)]
    [InlineData(SkyWithBox)]
    [InlineData("ray:ray_controller.pmx")]
    [InlineData("mmd:UserFile/Accessory/negi.x")]
    public void Truncated_NeverHangs(string path)
    {
        var bytes = File.ReadAllBytes(TestPaths.Require(path));
        Func<Stream, ModelData> read = Path.GetExtension(path) switch
        {
            ".pmd" => PmdReader.Read,
            ".pmx" => PmxReader.Read,
            _ => XReader.Read,
        };

        var failures = 0;
        for (var i = 0; i < 64; i++)
        {
            var length = (int)((long)bytes.Length * i / 64);
            var watch = Stopwatch.StartNew();
            try
            {
                ModelChecks.Check(read(new MemoryStream(bytes, 0, length)), $"{path} cut at {length}");
            }
            catch (FormatException)
            {
                failures++;
            }

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{path} cut at {length}: {watch.Elapsed}");
        }

        // A PMD may legitimately end after some sections, so not every cut has to fail.
        Assert.True(failures > 50, $"only {failures} cuts failed");
    }

    [Theory]
    [InlineData(Miku)]
    [InlineData(SkyWithBox)]
    public void HugeCount_DoesNotAllocate(string path)
    {
        var bytes = File.ReadAllBytes(TestPaths.Require(path));
        var isPmd = path.EndsWith(".pmd", StringComparison.Ordinal);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(isPmd ? 283 : PmxVertexCountOffset(bytes)), 0x7FFFFFFF);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<FormatException>(
            () => isPmd ? PmdReader.Read(new MemoryStream(bytes)) : PmxReader.Read(new MemoryStream(bytes)));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 100_000_000);
        Assert.Contains("頂点", error.Message);
    }

    private static int PmxVertexCountOffset(byte[] bytes)
    {
        var offset = 9 + bytes[8];
        for (var i = 0; i < 4; i++)
        {
            offset += 4 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));
        }

        return offset;
    }

    [Fact]
    public void TextureName_CaseAndJapanese()
    {
        using var folder = new TempFolder();
        var expected = folder.Write(Path.Combine("テクスチャ", "肌Ａ.PNG"), [0]);
        var model = ModelLoader.Load(folder.Write("モデル.pmx", new PmxBuilder().Textured("テクスチャ\\肌Ａ.png").Build()));

        Assert.Equal([expected], model.TexturePaths);
        Assert.Empty(model.Warnings);
    }

    [Fact]
    public void MissingTexture_IsWarning()
    {
        using var folder = new TempFolder();
        var model = ModelLoader.Load(
            folder.Write("model.pmx", new PmxBuilder().Textured("無い/画像.png", @"\\server\share\a.png", "a\0b").Build()));

        Assert.Equal(new string?[] { null, null, null }, model.TexturePaths);
        Assert.Equal(3, model.Warnings.Count);
        Assert.Contains("無い/画像.png", model.Warnings[0]);
    }

    [Fact]
    public void PmdCustomToon_InModelFolder_IsATexture()
    {
        var bytes = File.ReadAllBytes(TestPaths.Require(Miku));
        using var folder = new TempFolder();
        var toon = folder.Write("toon01.bmp", [0]);
        folder.Write("eye2.bmp", [0]);

        var model = ModelLoader.Load(folder.Write("ミク.pmd", bytes));

        var custom = model.Materials.First(m => !m.SharedToon && m.ToonIndex >= 0);
        Assert.Equal(toon, model.TexturePaths[custom.ToonIndex]);
        Assert.Contains(model.Materials, m => m.SharedToon && m.ToonIndex == 1);
        Assert.Empty(model.Warnings);
    }

    [Fact]
    public void UnknownFile_IsNamedInTheError()
    {
        using var folder = new TempFolder();
        var path = folder.Write("壊れた.pmx", Encoding.ASCII.GetBytes("nothing"));

        var error = Assert.Throws<FormatException>(() => ModelLoader.Load(path));

        Assert.Contains("壊れた.pmx", error.Message);
    }
}
