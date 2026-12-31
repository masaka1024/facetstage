using System.Numerics;
using FacetStage.Formats;
using static FacetStage.Tests.PmxBuilder;

namespace FacetStage.Tests;

/// <summary>PMX features that ray-mmd's models do not use.</summary>
public sealed class PmxReaderTests
{
    private static ModelData Read(byte[] bytes) => PmxReader.Read(new MemoryStream(bytes));

    private static void Vertex(PmxBuilder b, BinaryWriter w, byte type, Action weights)
    {
        Floats(w, 1, 2, 3, 0, 1, 0, 0.25f, 0.5f);
        Floats(w, 11, 12, 13, 14);
        w.Write(type);
        weights();
        Floats(w, 0.5f);
    }

    private static PmxBuilder Full(byte vertexSize = 1, byte otherSize = 1, bool utf8 = false)
    {
        var b = new PmxBuilder(2.1f, utf8, addUv: 1, vertexSize, otherSize);
        b.Vertices.Add((b, w) => Vertex(b, w, 0, () => b.Index(w, 1)));
        b.Vertices.Add((b, w) => Vertex(b, w, 1, () => { b.Index(w, 0); b.Index(w, 1); Floats(w, 0.75f); }));
        b.Vertices.Add((b, w) => Vertex(b, w, 3, () =>
        {
            b.Index(w, 0);
            b.Index(w, 1);
            Floats(w, 0.25f, 1, 2, 3, 4, 5, 6, 7, 8, 9);
        }));
        b.Vertices.Add((b, w) => Vertex(b, w, 4, () =>
        {
            b.Index(w, 0);
            b.Index(w, 1);
            b.Index(w, -1);
            b.Index(w, -1);
            Floats(w, 0.5f, 0.5f, 0, 0);
        }));
        b.Indices.AddRange([0, 1, 2, 1, 2, 3]);
        b.Textures.AddRange(["a.png", "s.spa"]);
        b.Materials.Add((b, w) =>
        {
            b.Text(w, "材質");
            b.Text(w, "material");
            Floats(w, 0.1f, 0.2f, 0.3f, 0.98f, 0.4f, 0.5f, 0.6f, 7, 0.7f, 0.8f, 0.9f);
            w.Write((byte)0x1F);
            Floats(w, 1, 0, 0, 1, 2);
            b.Index(w, 0);
            b.Index(w, 1);
            w.Write((byte)2);
            w.Write((byte)1);
            w.Write((byte)4);
            b.Text(w, "memo");
            w.Write(6);
        });
        b.Bones.Add((b, w) =>
        {
            b.Text(w, "親");
            b.Text(w, "root");
            Floats(w, 0, 1, 0);
            b.Index(w, -1);
            w.Write(2);

            // Offset tail, append, fixed and local axes, external parent.
            w.Write((ushort)(0x0002 | 0x0100 | 0x0200 | 0x0400 | 0x0800 | 0x1000 | 0x2000));
            Floats(w, 0, 2, 0);
            b.Index(w, 1);
            w.Write(0.5f);
            Floats(w, 1, 0, 0);
            Floats(w, 1, 0, 0, 0, 0, 1);
            w.Write(42);
        });
        b.Bones.Add((b, w) =>
        {
            b.Text(w, "IK");
            b.Text(w, "ik");
            Floats(w, 0, 0, 0);
            b.Index(w, 0);
            w.Write(0);
            w.Write((ushort)(0x0001 | 0x0020));
            b.Index(w, 0);
            b.Index(w, 0);
            w.Write(40);
            w.Write(2f);
            w.Write(2);
            b.Index(w, 0);
            w.Write((byte)1);
            Floats(w, -3, 0, 0, -0.5f, 0, 0);
            b.Index(w, 0);
            w.Write((byte)0);
        });

        void Morph(byte type, Action<PmxBuilder, BinaryWriter> offset) => b.Morphs.Add((b, w) =>
        {
            b.Text(w, "morph" + type);
            b.Text(w, "");
            w.Write((byte)3);
            w.Write(type);
            w.Write(1);
            offset(b, w);
        });
        Morph(0, (b, w) => { b.Index(w, 1); Floats(w, 0.5f); });
        Morph(1, (b, w) => { b.VertexIndex(w, 3); Floats(w, 1, 2, 3); });
        Morph(2, (b, w) => { b.Index(w, 1); Floats(w, 1, 2, 3, 0, 0, 0, 1); });
        Morph(3, (b, w) => { b.VertexIndex(w, 2); Floats(w, 1, 2, 3, 4); });
        Morph(7, (b, w) => { b.VertexIndex(w, 2); Floats(w, 1, 2, 3, 4); });
        Morph(8, (b, w) =>
        {
            b.Index(w, -1);
            w.Write((byte)1);
            Floats(w, [.. Enumerable.Range(1, 28).Select(i => (float)i)]);
        });
        Morph(9, (b, w) => { b.Index(w, 0); Floats(w, 1); });
        Morph(10, (b, w) => { b.Index(w, 0); w.Write((byte)1); Floats(w, 1, 2, 3, 4, 5, 6); });

        b.Frames.Add((b, w) =>
        {
            b.Text(w, "表情");
            b.Text(w, "Exp");
            w.Write((byte)1);
            w.Write(2);
            w.Write((byte)0);
            b.Index(w, 1);
            w.Write((byte)1);
            b.Index(w, 7);
        });
        b.RigidBodies.Add((b, w) =>
        {
            b.Text(w, "剛体");
            b.Text(w, "rigid");
            b.Index(w, 1);
            w.Write((byte)2);
            w.Write((ushort)0xFFFE);
            w.Write((byte)1);
            Floats(w, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14);
            w.Write((byte)2);
        });
        b.Joints.Add((b, w) =>
        {
            b.Text(w, "ジョイント");
            b.Text(w, "joint");
            w.Write((byte)0);
            b.Index(w, 0);
            b.Index(w, -1);
            Floats(w, [.. Enumerable.Range(1, 24).Select(i => (float)i)]);
        });
        return b;
    }

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, true)]
    [InlineData(4, 4, false)]
    public void ReadsEveryFeature(byte vertexSize, byte otherSize, bool utf8)
    {
        var model = Read(Full(vertexSize, otherSize, utf8).Build());

        Assert.Empty(model.Warnings);
        ModelChecks.Check(model, "synthetic");
        Assert.Equal(("試験", "test", "説明", "comment"), (model.Name, model.NameEnglish, model.Comment, model.CommentEnglish));

        var v = model.Vertices;
        Assert.Equal(new Vector3(1, 2, 3), v[0].Position);
        Assert.Equal(new Vector2(0.25f, 0.5f), v[0].Uv);
        Assert.Equal(new Vector4(11, 12, 13, 14), v[0].AddUv1);
        Assert.Equal((WeightType.Bdef1, 1, -1, 1f), (v[0].WeightType, v[0].Bone0, v[0].Bone1, v[0].Weight0));
        Assert.Equal((WeightType.Bdef2, 0.75f, 0.25f), (v[1].WeightType, v[1].Weight0, v[1].Weight1));
        Assert.Equal(
            (WeightType.Sdef, new Vector3(1, 2, 3), new Vector3(4, 5, 6), new Vector3(7, 8, 9)),
            (v[2].WeightType, v[2].SdefC, v[2].SdefR0, v[2].SdefR1));
        Assert.Equal((WeightType.Qdef, 0.5f, -1), (v[3].WeightType, v[3].Weight1, v[3].Bone3));
        Assert.Equal(0.5f, v[3].EdgeScale);
        Assert.Equal([0, 1, 2, 1, 2, 3], model.Indices);

        var material = model.Materials[0];
        Assert.Equal(new Vector4(0.1f, 0.2f, 0.3f, 0.98f), material.Diffuse);
        Assert.Equal((new Vector3(0.4f, 0.5f, 0.6f), 7f), (material.Specular, material.SpecularPower));
        Assert.Equal(new Vector3(0.7f, 0.8f, 0.9f), material.Ambient);
        Assert.Equal((MaterialFlags)0x1F, material.Flags);
        Assert.Equal((new Vector4(1, 0, 0, 1), 2f), (material.EdgeColor, material.EdgeSize));
        Assert.Equal((0, 1, SphereMode.Add), (material.TextureIndex, material.SphereIndex, material.SphereMode));
        Assert.Equal((true, 4, "memo", 6), (material.SharedToon, material.ToonIndex, material.Memo, material.IndexCount));

        var root = model.Bones[0];
        Assert.Equal((2, -1, 1, 0.5f, 42), (root.Layer, root.Parent, root.AppendParent, root.AppendRate, root.ExternalParentKey));
        Assert.Equal(new Vector3(0, 2, 0), root.TailOffset);
        Assert.Equal((Vector3.UnitX, Vector3.UnitX, Vector3.UnitZ), (root.FixedAxis, root.LocalAxisX, root.LocalAxisZ));
        Assert.True(root.Flags.HasFlag(BoneFlags.AfterPhysics));
        var ik = model.Bones[1].Ik!;
        Assert.Equal((0, 40, 2f, 2), (ik.Target, ik.LoopCount, ik.LimitAngle, ik.Links.Length));
        Assert.Equal(new IkLink(0, true, new Vector3(-3, 0, 0), new Vector3(-0.5f, 0, 0)), ik.Links[0]);
        Assert.False(ik.Links[1].HasLimit);
        Assert.Equal([1], model.IkOrder);

        var m = model.Morphs;
        Assert.Equal(
            [MorphType.Group, MorphType.Vertex, MorphType.Bone, MorphType.Uv, MorphType.Uv4, MorphType.Material, MorphType.Flip, MorphType.Impulse],
            m.Select(x => x.Type));
        Assert.Equal(new GroupOffset(1, 0.5f), m[0].Groups[0]);
        Assert.Equal(new VertexOffset(3, new Vector3(1, 2, 3)), m[1].Vertices[0]);
        Assert.Equal(new BoneOffset(1, new Vector3(1, 2, 3), Quaternion.Identity), m[2].Bones[0]);
        Assert.Equal(new UvOffset(2, new Vector4(1, 2, 3, 4)), m[4].Uvs[0]);
        var change = m[5].Materials[0];
        Assert.Equal((-1, (byte)1, new Vector4(1, 2, 3, 4), 8f, 16f), (change.Material, change.Operation, change.Diffuse, change.SpecularPower, change.EdgeSize));
        Assert.Equal(new Vector4(25, 26, 27, 28), change.Toon);
        Assert.Equal(new GroupOffset(0, 1), m[6].Groups[0]);
        Assert.Equal(new ImpulseOffset(0, true, new Vector3(1, 2, 3), new Vector3(4, 5, 6)), m[7].Impulses[0]);
        Assert.Equal((byte)3, m[0].Panel);

        Assert.True(model.DisplayFrames[0].Special);
        Assert.Equal([new DisplayElement(false, 1), new DisplayElement(true, 7)], model.DisplayFrames[0].Elements);
        var rigid = model.RigidBodies[0];
        Assert.Equal((1, (byte)2, (ushort)0xFFFE, (byte)1, (byte)2), (rigid.Bone, rigid.Group, rigid.Mask, rigid.Shape, rigid.Mode));
        Assert.Equal((10f, 14f), (rigid.Mass, rigid.Friction));
        var joint = model.Joints[0];
        Assert.Equal((0, -1, new Vector3(22, 23, 24)), (joint.RigidBodyA, joint.RigidBodyB, joint.RotationSpring));
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(2, 40000)]
    public void SmallVertexIndices_AreUnsigned(byte size, int count)
    {
        var b = new PmxBuilder(vertexSize: size);
        for (var i = 0; i < count; i++)
        {
            b.Vertices.Add((b, w) =>
            {
                Floats(w, 0, 0, 0, 0, 1, 0, 0, 0);
                w.Write((byte)0);
                b.Index(w, -1);
                Floats(w, 1);
            });
        }

        b.Indices.AddRange([count - 1, count - 2, count - 3]);
        b.Materials.Add((b, w) => Material(b, w, 3));

        var model = Read(b.Build());

        Assert.Equal([count - 1, count - 2, count - 3], model.Indices);
        Assert.Equal(-1, model.Vertices[0].Bone0);
    }

    private static void Material(PmxBuilder b, BinaryWriter w, int indexCount)
    {
        b.Text(w, "m");
        b.Text(w, "");
        Floats(w, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0);
        w.Write((byte)0);
        Floats(w, 0, 0, 0, 1, 1);
        b.Index(w, -1);
        b.Index(w, -1);
        w.Write((byte)0);
        w.Write((byte)0);
        b.Index(w, -1);
        b.Text(w, "");
        w.Write(indexCount);
    }

    [Fact]
    public void SoftBodies_AreSkippedWithAWarning()
    {
        var b = new PmxBuilder(2.1f);
        b.SoftBodies.Add((b, w) => w.Write(new byte[64]));

        var model = Read(b.Build());

        Assert.Contains("軟体", Assert.Single(model.Warnings));
    }

    [Fact]
    public void BadReferences_AreReportedNotKept()
    {
        var b = new PmxBuilder();
        b.Bones.Add((b, w) =>
        {
            b.Text(w, "a");
            b.Text(w, "");
            Floats(w, 0, 0, 0);
            b.Index(w, 9);
            w.Write(0);
            w.Write((ushort)1);
            b.Index(w, -1);
        });

        var model = Read(b.Build());

        Assert.Equal(-1, model.Bones[0].Parent);
        Assert.Single(model.Warnings);
    }

    [Fact]
    public void VertexIndexOutOfRange_IsAnError()
    {
        var b = new PmxBuilder();
        b.Indices.AddRange([0, 0, 0]);
        b.Materials.Add((b, w) => Material(b, w, 3));

        var error = Assert.Throws<FormatException>(() => Read(b.Build()));

        Assert.Contains("番号", error.Message);
    }

    [Fact]
    public void EveryTruncation_IsAFormatException()
    {
        var bytes = Full().Build();

        // Without soft bodies the file ends with their count, so every shorter file is incomplete.
        for (var length = 0; length < bytes.Length; length++)
        {
            Assert.Throws<FormatException>(() => Read(bytes[..length]));
        }
    }
}
