using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>PMD features that the bundled models do not use.</summary>
public sealed class PmdReaderTests
{
    private static void Name(BinaryWriter w, string name, int size = 20)
    {
        var bytes = new byte[size];
        System.Text.Encoding.ASCII.GetBytes(name, bytes);
        w.Write(bytes);
    }

    /// <summary>A file that ends after the bone display records, as old PMD files do.</summary>
    private static ModelData Read(byte edge, params (ushort Parent, ushort Tail, byte Type, ushort IkParent)[] bones)
    {
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("Pmd"u8);
        w.Write(1f);
        Name(w, "model");
        Name(w, "comment", 256);
        w.Write(0); // vertices
        w.Write(0); // indices
        w.Write(1); // materials
        w.Write(new byte[44]);
        w.Write((byte)0xFF);
        w.Write(edge);
        w.Write(0);
        Name(w, "");
        w.Write((ushort)bones.Length);
        foreach (var bone in bones)
        {
            Name(w, "bone");
            w.Write(bone.Parent);
            w.Write(bone.Tail);
            w.Write(bone.Type);
            w.Write(bone.IkParent);
            w.Write(new byte[12]);
        }

        w.Write((ushort)0); // IK
        w.Write((ushort)0); // skins
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write(0);
        stream.Position = 0;
        return PmdReader.Read(stream);
    }

    [Fact]
    public void RotationLinkBone_TakesSourceAndPercent()
    {
        // Type 9: the tail field names the source, the IK parent field is the rate in percent.
        var model = Read(0, (0xFFFF, 0, 0, 0), (0, 0, 9, 50), (0, 0, 9, unchecked((ushort)-100)));

        Assert.Empty(model.Warnings);
        var half = model.Bones[1];
        Assert.Equal((0, 0.5f, -1), (half.AppendParent, half.AppendRate, half.TailBone));
        Assert.True(half.Flags.HasFlag(BoneFlags.AppendRotation));
        Assert.False(half.Flags.HasFlag(BoneFlags.Visible));
        Assert.Equal(-1f, model.Bones[2].AppendRate);
    }

    [Fact]
    public void LoopsOfBoneParents_AreBroken()
    {
        var model = Read(0, (1, 0, 0, 0), (0, 0, 0, 0));

        Assert.Equal(1, model.Bones.Count(b => b.Parent < 0));
        Assert.Contains("循環", Assert.Single(model.Warnings));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void RawEdgeByte_IsKept(byte edge, bool hasEdge)
    {
        var material = Read(edge).Materials[0];

        Assert.Equal((edge, hasEdge), (material.PmdEdgeByte, material.Flags.HasFlag(MaterialFlags.Edge)));
    }
}
