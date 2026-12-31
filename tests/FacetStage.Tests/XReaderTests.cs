using System.Numerics;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

public sealed class XReaderTests
{
    static XReaderTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static ModelData Read(string text) => XReader.Read(new MemoryStream(Encoding.GetEncoding(932).GetBytes(text)));

    private const string Scene = """
        xof 0303txt 0032
        template Frame { <3D82AB46-62DA-11cf-AB39-0020AF71E433> [...] }
        // a comment
        # another { comment
        Frame outer {
          FrameTransformMatrix { 1,0,0,0, 0,1,0,0, 0,0,1,0, 10,0,0,1;; }
          Frame inner {
            FrameTransformMatrix { 2,0,0,0, 0,2,0,0, 0,0,2,0, 0,5,0,1;; }
            Mesh quad {
              4;
              0;0;0;, 0;1;0;, 1;1;0;, 1;0;0;;
              2;
              4;0,1,2,3;,
              3;0,1,2;;
              MeshNormals {
                2;
                0;0;-1;, 0;0;1;;
                2;
                4;0,0,0,0;,
                3;1,1,1;;
              }
              MeshTextureCoords { 4; 0;0;, 0;1;, 1;1;, 1;0;; }
              MeshMaterialList {
                2;
                2;
                1,
                0;;
                { second }
                Material first {
                  1;0;0;0.5;; 8; 0.1;0.2;0.3;; 0.4;0.5;0.6;;
                  TextureFilename { "絵表\\肌.bmp*sphere.sph"; }
                }
              }
            }
          }
        }
        Material second { 0;1;0;1;; 1; 0;0;0;; 0;0;0;; TextureFilename { "only.spa"; } }
        """;

    [Fact]
    public void FramesMaterialsAndPolygons()
    {
        var model = Read(Scene);

        ModelChecks.Check(model, "synthetic");
        Assert.Empty(model.Warnings);
        Assert.True(model.IsAccessory);

        // The quad (material "first") becomes two triangles; the triangle uses "second" and comes first.
        Assert.Equal(2, model.Materials.Length);
        Assert.Equal((3, 6), (model.Materials[0].IndexCount, model.Materials[1].IndexCount));
        var second = model.Materials[0];
        Assert.Equal(new Vector4(0, 1, 0, 1), second.Diffuse);
        Assert.Equal((-1, SphereMode.Add), (second.TextureIndex, second.SphereMode));
        Assert.Equal("only.spa", model.Textures[second.SphereIndex]);
        var first = model.Materials[1];
        Assert.Equal((8f, new Vector3(0.1f, 0.2f, 0.3f), new Vector3(0.4f, 0.5f, 0.6f)), (first.SpecularPower, first.Specular, first.Ambient));
        Assert.Equal(@"絵表\肌.bmp", model.Textures[first.TextureIndex]);
        Assert.Equal(("sphere.sph", SphereMode.Multiply), (model.Textures[first.SphereIndex], first.SphereMode));

        // Positions 0-2 are used with two normals each.
        Assert.Equal(7, model.Vertices.Length);
        Assert.Equal(new Vector3(10, 5, 0), model.Vertices[0].Position);
        Assert.Equal(new Vector3(12, 7, 0), model.Vertices[2].Position);
        Assert.Equal(new Vector2(1, 1), model.Vertices[2].Uv);
        var fan = model.Indices[3..].Select(i => model.Vertices[i]).ToArray();
        Assert.Equal(
            [new Vector3(10, 5, 0), new Vector3(10, 7, 0), new Vector3(12, 7, 0), new Vector3(10, 5, 0), new Vector3(12, 7, 0), new Vector3(12, 5, 0)],
            fan.Select(v => v.Position));
        Assert.All(fan, v => Assert.Equal(-Vector3.UnitZ, v.Normal));
        Assert.All(model.Indices[..3], i => Assert.Equal(Vector3.UnitZ, model.Vertices[i].Normal));
    }

    /// <summary>As in the bundled samples: what has the opacity 0.98 throws no self shadow, also other half transparent things do.</summary>
    [Theory]
    [InlineData("1", true)]
    [InlineData("0.98", false)]
    [InlineData("0.980000", false)]
    [InlineData("0.97", true)]
    [InlineData("0.5", true)]
    public void Opacity098_ThrowsNoShadow(string opacity, bool isThrown)
    {
        var material = Read(Scene.Replace("1;0;0;0.5;;", $"1;0;0;{opacity};;", StringComparison.Ordinal)).Materials[1];
        Assert.Equal(isThrown ? MaterialFlags.SelfShadow | MaterialFlags.GroundShadow | MaterialFlags.SelfShadowMap : MaterialFlags.SelfShadow | MaterialFlags.GroundShadow, material.Flags);
    }

    [Fact]
    public void TypeNames_IgnoreCase()
    {
        var model = Read("""
            xof 0303txt 0032
            TEMPLATE Anything { <3D82AB46-62DA-11cf-AB39-0020AF71E433> [...] }
            frame f { frametransformmatrix { 1,0,0,0, 0,1,0,0, 0,0,1,0, 5,0,0,1;; }
              mesh m { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;;
                meshmateriallist { 1; 1; 0;; MATERIAL a { 1;1;1;1;; 1; 0;0;0;; 0;0;0;; TextureFileName { "t.bmp"; } } } } }
            """);

        Assert.Equal(["t.bmp"], model.Textures);
        Assert.Equal(new Vector3(5, 0, 0), model.Vertices[0].Position);
    }

    [Fact]
    public void ObjectNames_MayStartWithADigit()
    {
        var model = Read("""
            xof 0303txt 0032
            Material 1mat { 0;1;0;1;; 1; 0;0;0;; 0;0;0;; }
            Frame 2 {
              Mesh 3mesh { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;;
                MeshMaterialList 4 { 1; 1; 0;; {1mat} } } }
            """);

        Assert.Equal(("1mat", new Vector4(0, 1, 0, 1)), (model.Materials[0].Name, model.Materials[0].Diffuse));
        Assert.Equal(3, model.Indices.Length);
    }

    [Fact]
    public void WithoutNormals_TheyAreComputed()
    {
        // Clockwise seen from -Z, which is the front face in a left handed system.
        var model = Read("xof 0302txt 0064\nMesh { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;; }");

        Assert.All(model.Vertices, v => Assert.Equal(-Vector3.UnitZ, v.Normal));
        Assert.Single(model.Materials);
    }

    /// <summary>
    /// A ridge of a square, cut into two triangles, and one more triangle. At the corner where all three meet each side
    /// counts with its angle of 90 degrees; the number of triangles and their size do not matter.
    /// </summary>
    [Fact]
    public void ComputedNormals_CountEachTriangleByItsAngle()
    {
        var model = Read("xof 0302txt 0064\nMesh { 6; 0;0;0;, 0;1;0;, 1;1;0;, 1;0;0;, 0;9;0;, 0;0;9;; 2; 4;0,1,2,3;, 3;0,5,1;; }");

        // The square looks to -Z, the triangle to -X.
        var corner = model.Vertices.First(vertex => vertex.Position == Vector3.Zero && vertex.Normal.X != 0).Normal;
        Assert.InRange(Vector3.Distance(corner, Vector3.Normalize(new Vector3(-1, 0, -1))), 0, 1e-5f);
    }

    /// <summary>In the same place but listed twice: as in a recorded stage the edge between them stays sharp.</summary>
    [Fact]
    public void ComputedNormals_DoNotJoinVertices()
    {
        var model = Read("xof 0302txt 0064\nMesh { 6; 0;0;0;, 0;1;0;, 1;0;0;, 0;0;0;, 0;0;1;, 0;1;0;; 2; 3;0,1,2;, 3;3,4,5;; }");

        Assert.Equal([-Vector3.UnitX, -Vector3.UnitZ], model.Vertices.Select(vertex => vertex.Normal).Distinct().OrderBy(normal => normal.X));
    }

    [Fact]
    public void EmptyTemplate_EndsAtItsOwnBrace()
    {
        var model = Read("xof 0303txt 0032\ntemplate Empty {}\nMesh { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;; }");

        Assert.Equal(3, model.Indices.Length);
    }

    [Theory]
    [InlineData("xof 0303bin 0032", "終わって")] // the line break is half a token
    [InlineData("xof 0303bin 0016", "形式")]
    [InlineData("xof 0303com 0032", "形式")]
    [InlineData("xof 0303tzip0032", "圧縮")]
    [InlineData("xof 0303bzip0032", "圧縮")]
    [InlineData("not an x file at all", "x")]
    public void OtherOrEmptyForms_AreRefused(string header, string reason)
    {
        var error = Assert.Throws<FormatException>(() => Read(header + "\n"));

        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("Mesh { 2000000000; 0;0;0;; }")]
    [InlineData("Mesh { -1; }")]
    [InlineData("Mesh { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,3;; }")]
    [InlineData("Mesh { 3; 0;0;0;, 0;1;0;, abc;0;0;; 1; 3;0,1,2;; }")]
    [InlineData("Mesh { 3; 0;0;0;, 0;1;0;, 1;0;0;; 1; 3;0,1,2;; ")]
    [InlineData("Mesh { TextureFilename { \"unterminated }")]
    [InlineData("template Empty {")]
    public void BrokenText_IsAFormatException(string body) =>
        Assert.Throws<FormatException>(() => Read("xof 0303txt 0032\n" + body));

    [Fact]
    public void DeepNesting_IsRefused()
    {
        var body = string.Concat(Enumerable.Repeat("Frame { ", 100_000));

        Assert.Throws<FormatException>(() => Read("xof 0303txt 0032\n" + body));
    }
}
