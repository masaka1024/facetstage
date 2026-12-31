using System.Numerics;
using System.Text;
using FacetStage.Formats;
using Tool = FacetStage.Motions.PmmWriter;

namespace FacetStage.Tests;

public sealed class VpdTests
{
    private static readonly string[] Bundled = ["右手グー", "右手半開き", "左手グー", "左手半開き"];

    private static VpdData Read(byte[] file) => VpdReader.Read(new MemoryStream(file));

    private static VpdData Read(string text) => Read(Tool.Bytes(text));

    private static byte[] Written(VpdData data)
    {
        var stream = new MemoryStream();
        VpdWriter.Write(stream, data);
        return stream.ToArray();
    }

    [Fact]
    public void Vpd_Bundled_Reads()
    {
        foreach (var name in Bundled)
        {
            var pose = Read(File.ReadAllBytes(PmmFiles.UserFile($@"Pose\{name}.vpd")));

            Assert.Equal(("miku.osm", 14, 0), (pose.ModelFile, pose.Bones.Length, pose.Morphs.Length));
            Assert.All(pose.Bones, b => Assert.StartsWith(name[..1], b.Name));
            Assert.All(pose.Bones, b => Assert.InRange(b.Turn.Length(), 0.9999f, 1.0001f));
        }

        var fist = Read(File.ReadAllBytes(PmmFiles.UserFile(@"Pose\右手グー.vpd"))).Bones;
        Assert.Equal(new VpdBone("右親指１", Vector3.Zero, new Quaternion(0.071834f, 0.539167f, 0.266196f, 0.795784f)), fist[0]);
        Assert.Equal("右小指３", fist[13].Name);
    }

    [Fact]
    public void Vpd_ReadAndWritten_IsTheSame()
    {
        foreach (var name in Bundled)
        {
            var file = File.ReadAllBytes(PmmFiles.UserFile($@"Pose\{name}.vpd"));

            // MMD 9.32 has corrected a word in the comments since these were made.
            Assert.Equal(Encoding.Latin1.GetString(file).Replace("Quatanion", "Quaternion"), Encoding.Latin1.GetString(Written(Read(file))));
        }

        var pose = new VpdData("人形; 新.pmx", [new("頭{1}", new Vector3(-12.5f, 0.25f, 1000), new Quaternion(0.5f, -0.5f, 0.5f, 0.5f))], [new("あ", 0.75f), new("笑い", 0)]);
        var again = Read(Written(pose));
        Assert.Equal(pose.ModelFile, again.ModelFile);
        Assert.Equal(pose.Bones, again.Bones);
        Assert.Equal(pose.Morphs, again.Morphs);
    }

    [Fact]
    public void Vpd_OfOtherPrograms_Reads()
    {
        var pose = Read("Vocaloid Pose Data file\n\n  a.pmd ;\n99;\n\nBone0{頭\n 1, 2 ,3;\n0,0,0,1\n}\nBone1{首\n1e-3,0,0;// x\n0,0,0,1; // y\n}\nMorph0{あ\n  0.5;\n}\n");

        Assert.Equal("  a.pmd ", pose.ModelFile);
        Assert.Equal([new("頭", new Vector3(1, 2, 3), Quaternion.Identity), new("首", new Vector3(0.001f, 0, 0), Quaternion.Identity)], pose.Bones);
        Assert.Equal([new("あ", 0.5f)], pose.Morphs);
    }

    [Fact]
    public void Vpd_Damaged_IsRefused()
    {
        const string head = "Vocaloid Pose Data file\r\n\r\na.osm;\r\n1;\r\n\r\n";
        Assert.Contains("VPD", Assert.Throws<FormatException>(() => Read("Vocaloid Motion Data 0002")).Message);
        Assert.Throws<FormatException>(() => Read(""));
        Assert.Contains("途中", Assert.Throws<FormatException>(() => Read(head + "Bone0{頭\r\n  1,2,3;\r\n")).Message);
        Assert.Contains("1,2;", Assert.Throws<FormatException>(() => Read(head + "Bone0{頭\r\n  1,2;\r\n0,0,0,1;\r\n}")).Message);
        Assert.Throws<FormatException>(() => Read(head + "Bone0{頭\r\n  1,2,NaN;\r\n0,0,0,1;\r\n}"));
    }

    [Theory]
    [InlineData("♥", 0f)]
    [InlineData("頭\r\nBone7{首", 0f)]
    [InlineData("頭", float.NaN)]
    public void Vpd_NotWritable_Throws(string name, float x)
    {
        var stream = new MemoryStream();
        var error = Assert.Throws<WriteException>(() => VpdWriter.Write(stream, new VpdData("a.pmx", [new(name, new Vector3(x, 0, 0), Quaternion.Identity)], [])));
        Assert.Contains(name, error.Message);
        Assert.Equal(0, stream.Length);
    }

    /// <summary>Also a space of either width at an end, and what looks like the grammar of the file.</summary>
    [Theory]
    [InlineData("　飾り", "a.pmx")]
    [InlineData("飾り　", " a.pmx ")]
    [InlineData(" ", "　")]
    [InlineData(" a ", "Bone1{x.pmx")]
    [InlineData("　", "Morph1{x.pmx")]
    [InlineData("a//b;", "a//b.pmx")]
    [InlineData("}", "a;.pmx")]
    [InlineData("", "")]
    [InlineData("Bone1{", "a.pmx;")]
    public void Vpd_Names_StayAsTheyStand(string name, string file)
    {
        foreach (var pose in new VpdData[]
        {
            new(file, [new(name, Vector3.One, Quaternion.Identity), new("頭", Vector3.Zero, Quaternion.Identity)], [new(name, 0.5f)]),
            new(file, [], [new(name, 0.5f)]), new(file, [new(name, Vector3.One, Quaternion.Identity)], []), new(file, [], []),
        })
        {
            var again = Read(Written(pose));
            Assert.Equal(pose.ModelFile, again.ModelFile);
            Assert.Equal(pose.Bones, again.Bones);
            Assert.Equal(pose.Morphs, again.Morphs);
        }
    }

    [Fact]
    public void Vpd_WithoutAFileName_Reads()
    {
        const string head = "Vocaloid Pose Data file\r\n\r\n";
        Assert.Equal(("", "頭"), (Read(head + "Bone0{頭\r\n1,2,3;\r\n0,0,0,1;\r\n}").ModelFile, Read(head + "Bone0{頭\r\n1,2,3;\r\n0,0,0,1;\r\n}").Bones[0].Name));
        Assert.Equal(1, Read(head + "Morph0{あ\r\n1;\r\n}").Morphs[0].Weight);
        Assert.Throws<FormatException>(() => Read(head + "Bone0{頭\r\n1,2;\r\n0,0,0,1;\r\n}"));
    }

    [Fact]
    public void Vpd_WhatCannotBeRead_IsRefused()
    {
        foreach (var pose in new VpdData[] { new("a;//b.pmx", [], []), new("a.pmx", default, []), new("a.pmx", [], default) })
        {
            var stream = new MemoryStream();
            Assert.Throws<WriteException>(() => VpdWriter.Write(stream, pose));
            Assert.Equal(0, stream.Length);
        }
    }
}
