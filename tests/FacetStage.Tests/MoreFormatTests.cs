using System.Diagnostics;
using System.Numerics;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>More variants of accessories and models. The binary files are written here from the documented tokens.</summary>
public sealed class MoreFormatTests
{
    private const string Body = """
        Frame outer {
          FrameTransformMatrix { 1.0,0.0,0.0,0.0, 0.0,1.0,0.0,0.0, 0.0,0.0,1.0,0.0, 10.0,0.0,0.0,1.0;; }
          Mesh quad {
            4; 0.0;0.0;0.0;, 0.0;1.0;0.0;, 1.0;1.0;0.0;, 1.0;0.0;0.5;;
            2; 4;0,1,2,3;, 3;0,1,2;;
            MeshNormals { 2; 0.0;0.0;-1.0;, 0.0;0.0;1.0;; 2; 4;0,0,0,0;, 3;1,1,1;; }
            MeshTextureCoords { 4; 0.0;0.0;, 0.0;1.0;, 1.0;1.0;, 1.0;0.0;; }
            MeshVertexColors { 1; 2; 0.5;0.25;1.0;1.0;; }
            MeshMaterialList { 2; 2; 1, 0;; { second }
              Material first { 1.0;0.0;0.0;0.5;; 8.0; 0.1;0.2;0.3;; 0.4;0.5;0.6;; TextureFilename { "絵表\\肌.bmp*ball.sph"; } }
            }
          }
        }
        Material second { 0.0;1.0;0.0;1.0;; 1.0; 0.0;0.0;0.0;; 0.0;0.0;0.0;; }
        """;

    private const string Triangle = "3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;;";

    static MoreFormatTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static byte[] Text(string body) => Encoding.GetEncoding(932).GetBytes("xof 0303txt 0032\n" + body);

    private static ModelData Read(byte[] file) => XReader.Read(new MemoryStream(file));

    private static ModelData Read(string body) => Read(Text(body));

    /// <summary>The same as <see cref="Body"/>. Like D3DX it puts numbers of one kind into one list, also across members.</summary>
    private static byte[] Binary(bool isDouble) => new XBinary(isDouble)
        .Token(31).Name("Any").Token(10).Guid().Token(41).Name("count").Token(20)
        .Token(52).Token(42).Name("values").Token(14).Name("count").Token(15).Token(20).Token(14).Token(18).Token(18).Token(18).Token(15).Token(11)
        .Open("Frame", "outer")
        .Open("FrameTransformMatrix").Floats(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 10, 0, 0, 1).Close()
        .Open("Mesh", "quad").Guid()
        .Int(4).Token(20).Floats(0, 0, 0, 0, 1, 0, 1, 1, 0, 1, 0, 0.5f).Ints(2, 4, 0, 1, 2, 3, 3, 0, 1, 2)
        .Open("MeshNormals").Ints(2).Floats(0, 0, -1, 0, 0, 1).Ints(2, 4, 0, 0, 0, 0, 3, 1, 1, 1).Close()
        .Open("MeshTextureCoords").Ints(4).Floats(0, 0, 0, 1, 1, 1, 1, 0).Close()
        .Open("MeshVertexColors").Ints(1, 2).Floats(0.5f, 0.25f, 1, 1).Close()
        .Open("MeshMaterialList").Ints(2, 2, 1).Int(0)
        .Token(10).Name("second").Guid().Close()
        .Open("Material", "first").Floats(1, 0, 0, 0.5f, 8, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f)
        .Open("TextureFilename").Text(@"絵表\\肌.bmp*ball.sph").Close().Close()
        .Close().Close().Close()
        .Open("Material", "second").Floats(0, 1, 0, 1, 1, 0, 0, 0, 0, 0, 0).Close().File;

    private static void AssertSame(ModelData expected, ModelData actual, float tolerance = 0)
    {
        Assert.Equal(expected.Indices, actual.Indices);
        Assert.Equal(expected.Textures, actual.Textures);
        Assert.Equal(expected.VertexColors, actual.VertexColors);
        Assert.Equal(expected.Vertices.Length, actual.Vertices.Length);
        for (var i = 0; i < expected.Vertices.Length; i++)
        {
            var (a, b) = (expected.Vertices[i], actual.Vertices[i]);
            Assert.InRange(Vector3.Distance(a.Position, b.Position) + Vector3.Distance(a.Normal, b.Normal) + Vector2.Distance(a.Uv, b.Uv), 0, tolerance);
        }

        Assert.Equal(expected.Materials.Length, actual.Materials.Length);
        foreach (var (a, b) in expected.Materials.Zip(actual.Materials))
        {
            Assert.Equal((a.Name, a.Diffuse, a.Specular, a.SpecularPower, a.Ambient), (b.Name, b.Diffuse, b.Specular, b.SpecularPower, b.Ambient));
            Assert.Equal((a.TextureIndex, a.SphereIndex, a.SphereMode, a.IndexStart, a.IndexCount), (b.TextureIndex, b.SphereIndex, b.SphereMode, b.IndexStart, b.IndexCount));
        }

        Assert.Equal(expected.Warnings, actual.Warnings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void X_Binary_EqualsText(bool isDouble)
    {
        var text = Read(Body);
        Assert.Equal((7, 9, 2), (text.Vertices.Length, text.Indices.Length, text.Materials.Length));

        AssertSame(text, Read(Binary(isDouble)));
    }

    [Fact]
    public void X_Compressed_EqualsText()
    {
        var text = Read(Body);

        AssertSame(text, Read(XFiles.Compress(Text(Body))));
        AssertSame(text, Read(XFiles.Compress(Binary(false))));
        AssertSame(text, Read(XFiles.Compress(Text(Body), 100)));
        AssertSame(text, Read(XFiles.Compress(Text(Body + new string(' ', 100_000)))));
    }

    /// <summary>Files that d3dx9_43.dll wrote. In the long ones a block refers to what the blocks before it hold.</summary>
    [Fact]
    public void X_WrittenByD3dx_IsRead()
    {
        var quad = Read(Convert.FromBase64String(XFiles.QuadBinary));
        Assert.Equal([new(0, 0, 0.5f), new(0, 1, 0.5f), new(1, 1, 0.25f), new(1, 0, 0.125f)], quad.Vertices.Select(v => v.Position));
        Assert.Equal([0, 1, 2, 0, 2, 3], quad.Indices);
        Assert.All(quad.Vertices, v => Assert.Equal(-Vector3.UnitZ, v.Normal));
        Assert.Equal([Vector2.Zero, Vector2.UnitY, Vector2.One, Vector2.UnitX], quad.Vertices.Select(v => v.Uv));
        Assert.Equal(["a b.bmp"], quad.Textures);
        Assert.Equal([new(1, 0, 0, 0.5f), new Vector4(0, 1, 0, 1)], quad.Materials.Select(m => m.Diffuse));
        Assert.Equal((8, new Vector3(0.25f, 0.5f, 0.75f), new Vector3(0.125f, 0, 0)), (quad.Materials[0].SpecularPower, quad.Materials[0].Specular, quad.Materials[0].Ambient));
        Assert.Empty(quad.Warnings);
        AssertSame(quad, Read(Convert.FromBase64String(XFiles.QuadText)));

        var many = Read(Convert.FromBase64String(XFiles.LongBinary));
        Assert.Equal(Enumerable.Repeat<int[]>([0, 1, 2, 0, 2, 3], 1300).SelectMany(i => i), many.Indices);
        AssertSame(many, Read(Convert.FromBase64String(XFiles.LongText)));
    }

    /// <summary>What the file says about its size is not believed, neither to refuse a bomb nor to make room.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void X_Bomb_IsRefused(int declared)
    {
        var file = XFiles.Bomb(8193, declared);
        Assert.True(file.Length < 1_000_000);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();

        var error = Assert.Throws<FormatException>(() => Read(file));

        Assert.Contains("256 MB", error.Message);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 600_000_000);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void X_WrongDeclaredSize_IsAWarning(int declared)
    {
        var model = Read(XFiles.Declare(XFiles.Compress(Text(Body)), declared));

        Assert.Equal(9, model.Indices.Length);
        Assert.Contains("大きさ", Assert.Single(model.Warnings));
    }

    /// <summary>Unpacking a tiny block costs as much as a large one, so their number is bounded.</summary>
    [Fact]
    public void X_ManyTinyBlocks_EndSoon()
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("xof 0303tzip0032"u8);
        writer.Write(0);
        var space = XFiles.Deflate(" "u8);
        for (var i = 0; i < 2_000_000; i++)
        {
            XFiles.Block(writer, 1, space);
        }

        var watch = Stopwatch.StartNew();
        Assert.Throws<FormatException>(() => Read(stream.ToArray()));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
    }

    [Fact]
    public void X_DamagedFiles_AreRefused()
    {
        foreach (var original in new[] { Binary(false), XFiles.Compress(Text(Body)), Convert.FromBase64String(XFiles.LongBinary) })
        {
            // Cut after an object that is complete, a binary file is a smaller one, so only the reading must end.
            for (var length = 0; length < original.Length; length += 1)
            {
                ReadsOrRefuses(original[..length]);
            }

            var random = new Random(1);
            for (var i = 0; i < 3000; i++)
            {
                var file = (byte[])original.Clone();
                file[random.Next(16, file.Length)] = (byte)random.Next(256);
                if (i % 3 == 0)
                {
                    BitConverter.GetBytes(random.Next(2) == 0 ? int.MaxValue : -1).CopyTo(file, random.Next(16, file.Length - 4));
                }

                ReadsOrRefuses(file);
            }
        }

        static void ReadsOrRefuses(byte[] file)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                Read(file);
            }
            catch (FormatException)
            {
            }

            Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 20_000_000);
        }
    }

    [Fact]
    public void X_UnknownObjects_AreSkipped()
    {
        var expected = Read($"Mesh {{ {Triangle} }}");

        AssertSame(expected, Read($$"""
            template Odd { <3D82AB46-62DA-11cf-AB39-0020AF71E433> DWORD a; [...] }
            Odd { 1; some words; "}"; { ref } # a brace }
              Deeper x y { <3D82AB46-62DA-11cf-AB39-0020AF71E433> linear; Mesh { {{Triangle}} } { more of it } } }
            Mesh { {{Triangle}} Odd inner { TRUE, FALSE; -1.5; } }
            """));
        AssertSame(expected, Read(new XBinary()
            .Open("Odd").Int(1).Name("word").Token(44).Token(14).Text("}").Token(10).Name("ref").Close().Open("Deeper", "x").Guid().Floats(1).Close().Close()
            .Open("Mesh").Ints(3).Floats(0, 0, 0, 0, 1, 0, 1, 0, 0).Ints(1, 3, 0, 1, 2).Open("Odd").Token(48).Close().Close().File));
    }

    /// <summary>Such a name costs the texture and not the model, and is not copied for each use of the material.</summary>
    [Fact]
    public void X_LongTextureName_CostsOnlyTheTexture()
    {
        var uses = string.Concat(Enumerable.Repeat("{m}", 100_000));
        var file = Text($"Material m {{ 1;1;1;1;; 0; 0;0;0;; 0;0;0;; TextureFilename {{ \"{new string('a', 5_000_000)}\"; }} }}\nMesh {{ {Triangle} MeshMaterialList {{ 100000; 1; 0; {uses} }} }}");
        var watch = Stopwatch.StartNew();

        var model = Read(file);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
        Assert.Equal((100_000, 3), (model.Materials.Length, model.Indices.Length));
        Assert.All(model.Materials, material => Assert.Equal(-1, material.TextureIndex));
        Assert.Empty(model.Textures);
        var warning = Assert.Single(model.Warnings);
        Assert.Contains("長すぎ", warning);
        Assert.True(warning.Length < 300);

        // The longest that is taken.
        Assert.Equal([new string('a', 2048)], Read($"Mesh {{ {Triangle} MeshMaterialList {{ 1; 1; 0; Material {{ 1;1;1;1;; 0; 0;0;0;; 0;0;0;; TextureFilename {{ \"{new string('a', 2048)}\"; }} }} }} }}").Textures);
    }

    /// <summary>Uses of a material times what is in it: 240 KB must not be billions of steps.</summary>
    [Fact]
    public void X_ManyUsesOfAFullMaterial_EndSoon()
    {
        var many = string.Concat(Enumerable.Repeat("{m}", 40_000));
        var file = Text($"Material m {{ 1;0;0;1;; 0; 0;0;0;; 0;0;0;; {many} TextureFilename {{ \"a.bmp\"; }} }}\nMesh {{ {Triangle} MeshMaterialList {{ 40000; 1; 7; {many} }} }}");
        var watch = Stopwatch.StartNew();

        var model = Read(file);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed}");
        Assert.Equal(40_000, model.Materials.Length);
        Assert.All(model.Materials, material => Assert.Equal((0, "m"), (material.TextureIndex, material.Name)));

        // Every use is a material of its own.
        Assert.Equal([7], model.Materials.Index().Where(m => m.Item.IndexCount == 3).Select(m => m.Index));
    }

    [Theory]
    [InlineData("my mat")]
    [InlineData("my  mat 2")]
    [InlineData("絵の　具")]
    public void X_NameWithSpace(string name)
    {
        var body = $$"""
            Material my { 0;1;0;1;; 1; 0;0;0;; 0;0;0;; }
            Material {{name}} { 1;0;0;1;; 1; 0;0;0;; 0;0;0;; }
            Frame a frame { Mesh one mesh { {{Triangle}} MeshMaterialList { 1; 1; 0;; { {{name}} } } } }
            """;

        var model = Read(body);

        Assert.Equal((name, new Vector4(1, 0, 0, 1)), (model.Materials[0].Name, model.Materials[0].Diffuse));
        Assert.Equal(3, model.Indices.Length);
    }

    /// <summary>A second word in a reference was always left out when there is no material of the whole name.</summary>
    [Fact]
    public void X_ReferenceWithASecondWord_StillFindsTheFirst()
    {
        var model = Read($"Material red {{ 1;0;0;1;; 1; 0;0;0;; 0;0;0;; }}\nMesh {{ {Triangle} MeshMaterialList {{ 1; 1; 0;; {{ red <3D82AB46-62DA-11cf-AB39-0020AF71E433> thing }} }} }}");

        Assert.Equal("red", model.Materials[0].Name);
    }

    [Theory]
    [InlineData("Mesh a; b { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;; }")]
    [InlineData("Frame a\nMesh b { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;; }")]
    public void X_MissingBrace_IsNotAName(string body) => Assert.Throws<FormatException>(() => Read(body));

    /// <summary>A model of one triangle with two bones, the given IK bones and a rigid body.</summary>
    private static byte[] Pmd(int vertexBone, int parent, int tail, int[] ikBones, int ikTarget, int ikLink, int frameBone, int bodyBone)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("Pmd"u8);
        w.Write(1f);
        w.Write(new byte[276]);
        w.Write(3);
        for (var i = 0; i < 3; i++)
        {
            w.Write(new byte[32]);
            w.Write((ushort)vertexBone);
            w.Write((ushort)0);
            w.Write((byte)100);
            w.Write((byte)0);
        }

        w.Write(3);
        w.Write([0, 0, 1, 0, 2, 0]);
        w.Write(1);
        w.Write(new byte[44]);
        w.Write((byte)0xFF);
        w.Write((byte)0);
        w.Write(3);
        w.Write(new byte[20]);
        w.Write((ushort)2);
        foreach (var (name, up, end) in new[] { ("root", 0xFFFF, 1), ("arm", parent, tail) })
        {
            w.Write(Encoding.ASCII.GetBytes(name.PadRight(20, '\0')));
            w.Write((ushort)up);
            w.Write((ushort)end);
            w.Write((byte)1);
            w.Write((ushort)0);
            w.Write(new byte[12]);
        }

        w.Write((ushort)ikBones.Length);
        foreach (var bone in ikBones)
        {
            w.Write((ushort)bone);
            w.Write((ushort)ikTarget);
            w.Write((byte)1);
            w.Write((ushort)10);
            w.Write(1f);
            w.Write((ushort)ikLink);
        }

        w.Write((ushort)0);
        w.Write((byte)0);
        w.Write((byte)1);
        w.Write(new byte[50]);
        w.Write(1);
        w.Write((ushort)frameBone);
        w.Write((byte)1);
        w.Write((byte)0);
        w.Write(new byte[1000]);
        w.Write(1);
        w.Write(new byte[20]);
        w.Write((ushort)bodyBone);
        w.Write(new byte[61]);
        w.Write(0);
        return stream.ToArray();
    }

    [Theory]
    [InlineData(9, 0, 0, 1, 1, 0, 0, 0)]
    [InlineData(0, 9, 0, 1, 1, 0, 0, 0)]
    [InlineData(0, 0, 9, 1, 1, 0, 0, 0)]
    [InlineData(0, 0, 0, 9, 1, 0, 0, 0)]
    [InlineData(0, 0, 0, 0xFFFF, 1, 0, 0, 0)]
    [InlineData(0, 0, 0, 1, 9, 0, 0, 0)]
    [InlineData(0, 0, 0, 1, 1, 9, 0, 0)]
    [InlineData(0, 0, 0, 1, 1, 0, 9, 0)]
    [InlineData(0, 0, 0, 1, 1, 0, 0, 9)]
    public void Pmd_BadBone_IsRepaired(int vertex, int parent, int tail, int ik, int target, int link, int frame, int body)
    {
        var good = PmdReader.Read(new MemoryStream(Pmd(0, 0, 0, [0], 1, 0, 0, 0)));
        Assert.Empty(good.Warnings);

        // The good IK behind the bad one stays.
        var model = PmdReader.Read(new MemoryStream(Pmd(vertex, parent, tail, [ik, 0], target, link, frame, body)));

        ModelChecks.Check(model, "bad bone");
        Assert.Contains("範囲外", Assert.Single(model.Warnings));
        Assert.Equal((3, 2, 1), (model.Indices.Length, model.Bones.Length, model.RigidBodies.Length));
        if (ik > 1)
        {
            Assert.Equal([0], model.IkOrder);
            Assert.NotNull(model.Bones[0].Ik);
        }
    }

    /// <summary>One message for all of them: a file can hold a hundred million.</summary>
    [Fact]
    public void Pmd_BadDisplayFrames_GiveOneWarning()
    {
        byte[] file = Pmd(0, 0, 0, [0], 1, 0, 0, 0)[..^1095];
        BitConverter.GetBytes(1000).CopyTo(file, file.Length - 4);

        var model = PmdReader.Read(new MemoryStream([.. file, .. Enumerable.Repeat<byte[]>([0, 0, 7], 1000).SelectMany(b => b)]));

        Assert.Contains("1000", Assert.Single(model.Warnings));
    }
}
