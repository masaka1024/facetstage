using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using FacetStage.Formats;
using VmdWriter = FacetStage.Formats.VmdWriter;

namespace FacetStage.Tests;

/// <summary>The writer of the program for motions.</summary>
public sealed class VmdSaveTests
{
    private static VmdData Read(byte[] file) => VmdReader.Read(new MemoryStream(file));

    private static byte[] Written(VmdData data)
    {
        var stream = new MemoryStream();
        VmdWriter.Write(stream, data);
        return stream.ToArray();
    }

    private static string Refused(VmdData data)
    {
        var stream = new MemoryStream();
        var error = Assert.Throws<WriteException>(() => VmdWriter.Write(stream, data));
        Assert.Equal(0, stream.Length);
        return error.Message;
    }

    /// <summary>All values. The bones of a file that is not in the order of the frames can come in another order; their keys cannot.</summary>
    private static string Meaning(VmdData data) => JsonSerializer.Serialize(
        data with
        {
            Bones = [.. data.Bones.OrderBy(b => b.Name.Key, StringComparer.Ordinal)], Morphs = [.. data.Morphs.OrderBy(m => m.Name.Key, StringComparer.Ordinal)],
        }, new JsonSerializerOptions { IncludeFields = true });

    private static VmdData Motion(params VmdTrack<VmdBoneKey>[] bones) => new()
    {
        ModelName = "人形", Bones = [.. bones], Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [],
    };

    [Fact]
    public void Vmd_ReadAndWritten_IsTheSame()
    {
        // Without bones there is only one order, and the tool for test motions leaves nothing undefined: every byte is the same.
        foreach (var name in new[] { "動き/camera_カメラ", "作品/alicia_カメラ" })
        {
            var file = TestPaths.Require($"check:{name}.vmd");
            Assert.SkipUnless(File.Exists(file), $"{file} がありません。");
            var original = File.ReadAllBytes(file);
            Assert.Equal(original, Written(Read(original)));
        }

        // Bones with keys on one frame can stand in another order, which means nothing. Files of other programs lack the last parts,
        // have rubbish in the curves, or mix the frames.
        string[] others = [.. new[] { "動き/move_basic", "動き/move_pmx", "動き/camera", "camera_b", "camera_near", "pointlight" }.Select(n => TestPaths.Require($"check:{n}.vmd")), TestPaths.Require(@"alicia:MMD Motion\2分ループステップ1.vmd")];
        foreach (var file in others)
        {
            var motion = Read(File.ReadAllBytes(file));
            var written = Written(motion);
            var again = Read(written);
            Assert.Empty(again.Warnings);
            Assert.True(motion.Bones.Length + motion.Camera.Length > 0);
            Assert.True(Meaning(motion with { Warnings = [] }) == Meaning(again), file);
        }
    }

    [Fact]
    public void Vmd_PhysicsOff_IsKept()
    {
        KeyCurve[] curves = [new(1, 2, 3, 4), new(5, 6, 7, 8), new(9, 10, 11, 12), new(13, 14, 15, 16)];
        VmdBoneKey Key(int frame, bool isOff) => new(frame, Vector3.One, Quaternion.Identity, KeyCurves.ToVmdBone(curves, isOff));
        var motion = Motion(new VmdTrack<VmdBoneKey>(VmdName.ToWrite("右髪", VmdName.TrackSize), [Key(3, true), Key(8, false)]));

        var again = Read(Written(motion));

        Assert.Empty(again.Warnings);
        var keys = Assert.Single(again.Bones).Keys;
        Assert.Equal([(3, true), (8, false)], keys.Select(k => (k.Frame, k.IsPhysicsOff)));
        Assert.All(keys, key => Assert.Equal(curves, Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(key, c))));
    }

    [Fact]
    public void Curves_ReadBack()
    {
        KeyCurve[] curves = [.. Enumerable.Range(0, 6).Select(i => new KeyCurve((byte)(4 * i), (byte)((4 * i) + 1), (byte)((4 * i) + 2), (byte)((4 * i) + 3)))];
        var bone = new PmmBoneKey(0, default, default, KeyCurves.ToPmm(curves.AsSpan(0, 4)), false, false);
        var camera = new PmmCameraKey(0, 0, default, default, PmmBoneRef.None, KeyCurves.ToPmm(curves), false, 0, false);
        var vmd = new VmdCameraKey(0, 0, default, default, KeyCurves.ToVmdCamera(curves), 0, false);
        Assert.Equal(curves[..4], Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(bone, c)));
        Assert.Equal(curves, Enum.GetValues<CameraCurve>().Select(c => KeyCurves.Of(camera, c)));
        Assert.Equal(curves, Enum.GetValues<CameraCurve>().Select(c => KeyCurves.Of(vmd, c)));
    }

    [Fact]
    public void Vmd_Names_AreCutOrRefused()
    {
        const string name = "左スカート前の飾り１";    // 15 bytes end within a character
        VmdBoneKey[] key = [new(0, default, Quaternion.Identity, KeyCurves.ToVmdBone(new KeyCurve[4], false))];
        var motion = Motion(new VmdTrack<VmdBoneKey>(VmdName.ToWrite(name, VmdName.TrackSize), [.. key]));

        Assert.True(Read(Written(motion)).Bones[0].Name.Matches(name));
        Assert.Contains("♥", Assert.Throws<WriteException>(() => VmdName.ToWrite("♥", VmdName.TrackSize)).Message);
        Assert.Contains("♥", Refused(motion with { ModelName = "♥" }));
        Refused(motion with { Morphs = [new(VmdName.ToWrite("a", VmdName.TrackSize), [new VmdMorphKey(0, float.NaN)])] });
        Refused(motion with { Light = [new VmdLightKey(-1, default, default)] });
    }

    /// <summary>
    /// No name stops a motion from being saved. It ends with its last whole character, and the index finds it all the same; also a name
    /// that another program cut within a character.
    /// </summary>
    [Fact]
    public void Vmd_LongNames_AreCutAtAWholeCharacter()
    {
        const string bone = "左スカート前の飾り１", ik = "とても長い名前の左足ＩＫ２";    // 15 and 20 bytes end within a character, 20 not
        VmdBoneKey[] key = [new(0, default, Quaternion.Identity, KeyCurves.ToVmdBone(new KeyCurve[4], false))];
        var motion = Motion(new VmdTrack<VmdBoneKey>(VmdName.ToWrite(bone, VmdName.TrackSize), [.. key])) with
        {
            ModelName = "a" + new string('あ', 11),
            Morphs = [new(VmdName.ToWrite("a" + bone, VmdName.TrackSize), [new VmdMorphKey(0, 1)])],
            Display = [new VmdDisplayKey(0, true, [new VmdIk(VmdName.ToWrite("a" + ik, VmdName.IkSize), true)])],
        };

        var file = Written(motion);
        var again = Read(file);

        Assert.Equal("a" + new string('あ', 9), again.ModelName);
        Assert.Equal(0, file[30 + 19]);
        Assert.Equal(("左スカート前の", 14), (again.Bones[0].Name.Text, again.Bones[0].Name.Key.Length));
        Assert.Equal(("a左スカート前の", 15), (again.Morphs[0].Name.Text, again.Morphs[0].Name.Key.Length));
        Assert.Equal(("a" + ik[..9], 19), (again.Display[0].Ik[0].Bone.Text, again.Display[0].Ik[0].Bone.Key.Length));
        Assert.True(again.Bones[0].Name.Matches(bone));
        Assert.Equal(1, new VmdNameIndex(["頭", bone], VmdName.TrackSize).Find(again.Bones[0].Name));
        Assert.Equal(1, new VmdNameIndex(["頭", "a" + ik], VmdName.IkSize).Find(again.Display[0].Ik[0].Bone));

        // Cut by the byte, as in a file of another program: found, and written as it is.
        var half = VmdName.Of(Cp932.Encoding.GetBytes(bone), VmdName.TrackSize);
        Assert.Equal(15, half.Key.Length);
        Assert.Equal(1, new VmdNameIndex(["頭", bone], VmdName.TrackSize).Find(half));
        Assert.Equal(half, Read(Written(motion with { Bones = [new(half, [.. key])] })).Bones[0].Name);
        // A bone that has just the short name goes before one that begins so, when the file says the short one.
        Assert.Equal(1, new VmdNameIndex([bone, "左スカート前の"], VmdName.TrackSize).Find(again.Bones[0].Name));
        Assert.Equal(0, new VmdNameIndex([bone, "左スカート前の"], VmdName.TrackSize).Find(half));

        // A name that was put together by hand can be longer than its field.
        var longer = new VmdName(bone, string.Concat(Cp932.Encoding.GetBytes(bone).Select(b => (char)b)), VmdName.TrackSize);
        Assert.Equal("左スカート前の", Read(Written(motion with { Bones = [new(longer, [.. key])] })).Bones[0].Name.Text);
    }

    /// <summary>As the file cannot tell them apart: the keys of both come together, on one frame the later bone wins, and the first bone of the model gets them.</summary>
    [Fact]
    public void Vmd_BonesAlikeAfterTheCut_BecomeOne()
    {
        string[] bones = ["左スカート前の飾り１", "左スカート前の飾り２"];
        VmdBoneKey Key(int frame, float x) => new(frame, new Vector3(x, 0, 0), Quaternion.Identity, KeyCurves.ToVmdBone(new KeyCurve[4], false));
        VmdName Name(string name) => VmdName.ToWrite(name, VmdName.TrackSize);

        var again = Read(Written(Motion(new(Name(bones[0]), [Key(0, 1), Key(5, 1)]), new(Name(bones[1]), [Key(0, 2), Key(8, 2)]))));

        var track = Assert.Single(again.Bones);
        Assert.Equal([(0, 2f), (5, 1f), (8, 2f)], track.Keys.Select(k => (k.Frame, k.Move.X)));
        Assert.Equal(0, new VmdNameIndex(bones, VmdName.TrackSize).Find(track.Name));
        Assert.Empty(again.Warnings);
    }

    [Fact]
    public void Vmd_UnsetArray_IsRefused()
    {
        var name = VmdName.ToWrite("頭", VmdName.TrackSize);
        var motion = Motion();
        Refused(motion with { Bones = default });
        Refused(motion with { Bones = [new(name, default)] });
        Assert.Contains("頭", Refused(motion with { Bones = [new(name, [new VmdBoneKey(3, default, Quaternion.Identity, default)])] }));
        Assert.Contains("補間曲線", Refused(motion with { Bones = [new(name, [new VmdBoneKey(3, default, Quaternion.Identity, [1])])] }));
        Refused(motion with { Morphs = default });
        Refused(motion with { Camera = default });
        Refused(motion with { Camera = [new VmdCameraKey(0, 0, default, default, default, 30, false)] });
        Refused(motion with { Light = default });
        Refused(motion with { SelfShadow = default });
        Refused(motion with { Display = default });
        Refused(motion with { Display = [new VmdDisplayKey(0, true, default)] });
    }
}
