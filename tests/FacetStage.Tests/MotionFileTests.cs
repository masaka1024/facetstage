using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>Motions and poses go into a project and out of it: against the recordings of MMD, and what no recording has.</summary>
public sealed class MotionFileTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static PmmDocument Load(PmmDocument document, VmdData motion, int frame, out string[] notes)
    {
        var said = new List<string>();
        var after = MotionFiles.LoadMotion(document, document.View.SelectedModel, motion, frame, said);
        notes = [.. said];
        IsWhole(after);
        return after;
    }

    private static VmdTrack<VmdBoneKey> Moves(VmdName name, params (int Frame, float X)[] keys) =>
        new(name, [.. keys.Select(k => new VmdBoneKey(k.Frame, new Vector3(k.X, 0, 0), Quaternion.Identity, KeyCurves.ToVmdBone([new(20, 20, 107, 107), new(20, 20, 107, 107), new(20, 20, 107, 107), new(20, 20, 107, 107)], false)))]);

    private static VmdName Name(string name) => VmdName.ToWrite(name, VmdName.TrackSize);

    private static VmdData Motion(string model, params VmdTrack<VmdBoneKey>[] bones) =>
        new() { ModelName = model, Bones = [.. bones], Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [] };

    private static PmmDocument AllSelected(PmmDocument document) => AllTracks(document).Aggregate(document, (now, track) => now.Select(track, k => k.Frame < 1000));

    /// <summary>The keys, wherever they were counted from.</summary>
    private static string Shown(PmmKey key) => key switch
    {
        PmmBoneKey k => $"{k.Move} {k.Turn} {string.Join(",", k.Interpolation)} {k.IsPhysicsOff}",
        PmmMorphKey k => $"{k.Weight}",
        PmmDisplayKey k => $"{k.IsVisible} {string.Join(",", k.Ik)}",
        PmmCameraKey k => $"{k.Distance} {k.Position} {k.Angle} {string.Join(",", k.Interpolation)} {k.IsPerspectiveOff} {k.ViewAngle}",
        PmmLightKey k => $"{k.Color} {k.Direction}",
        PmmSelfShadowKey k => $"{k.Mode} {k.Distance}",
        _ => "",
    };

    [Fact]
    public void Files_MatchMmd_Motion()
    {
        var recording = EditRecordings.Get("vmd_load");
        var after = Load(recording.Before, recording.Motion("別のモデルの動き.vmd"), 10, out var notes);
        EditRuleTests.Same(recording.After, Snapped(recording.After, after));
        var said = string.Join("\n", notes);
        Assert.Contains("上半身2", said);
        Assert.Contains("青ざめ", said);
        Assert.Contains("無いＩＫ", said);
    }

    [Fact]
    public void Files_MatchMmd_SavedMotion()
    {
        var recording = EditRecordings.Get("vmd_save_part");
        var expected = recording.Motion("保存した物.vmd");
        
        // 範囲選択 from 10 to 20 for all rows, as the user did it.
        var before = AllTracks(recording.Before).Aggregate(recording.Before, (now, track) => now.Select(track, k => k.Frame is >= 10 and <= 20));
        Same(expected, Again(MotionFiles.SaveMotion(before, before.View.SelectedModel)));
    }

    /// <summary>Also with names that have no place in the file: MMD cuts them within a character, and so do we. Those with a letter that Shift_JIS lacks it spoils, we do not.</summary>
    [Fact]
    public void Files_MatchMmd_Names()
    {
        var recording = EditRecordings.Get("vmd_names");
        var before = recording.Project("before_2");
        var expected = recording.Motion("保存した物.vmd");
        var own = Again(MotionFiles.SaveMotion(before, 0));
        foreach (var track in expected.Bones.Where(b => b.Name.Key.Length > 0))
        {
            Assert.Contains(own.Bones, b => b.Name.Key == track.Name.Key && b.Keys.Length == track.Keys.Length);
        }

        // MMD finds only the short ones again. Here all come back, but for those that are alike in the file.
        var after = Load(before, own, 100, out var notes);
        var arrived = after.Models[0].Bones.Index().Where(b => b.Item.Any(k => k.Frame == 100)).Select(b => b.Index).ToArray();
        Assert.Equal([0, 1, 3, 4, 5, 6, 7, 9, 10, 12, 13, 14, 15], arrived);
        Assert.Empty(notes);

        // What was selected before is not any more: this recording alone shows it. More has come here than in MMD, but on the old frames all is alike.
        Assert.Contains(before.Models[0].Bones[0], k => k is { Frame: 20, IsSelected: true });
        foreach (var track in AllTracks(recording.After).Where(t => t.Kind <= TrackKind.Display && t.Owner == 0))
        {
            Assert.Equal(Chosen(recording.After, track, 99), Chosen(after, track, 99));
            if (recording.After.Keys(track).Any(k => k.Frame == 100))
            {
                Assert.Equal(Chosen(recording.After, track, int.MaxValue), Chosen(after, track, int.MaxValue));
            }
        }

        var lost = string.Join("\n", MotionFiles.LostWhenSaved(before, 0, isPose: false));
        Assert.Contains("十六バイトちょこ", lost);
        Assert.Contains("ascii_name_longer_B", lost);

        // Cut at the last whole character, as other programs do.
        after = Load(before, recording.Motion("自作の切り方.vmd") with { ModelName = own.ModelName }, 200, out _);
        foreach (var bone in new[] { 0, 6, 7, 9, 10, 12, 13, 14, 15 })
        {
            Assert.Contains(after.Models[0].Bones[bone], k => k.Frame == 200 && k.Move.X == 50 + bone);
        }

        static string Chosen(PmmDocument document, TrackRef track, int last) => string.Join(" ", document.Keys(track).Where(k => k.Frame <= last).Select(k => $"{k.Frame}{(k.IsSelected ? "*" : "")}"));
    }

    [Fact]
    public void Files_MatchMmd_Camera()
    {
        var recording = EditRecordings.Get("camera_vmd");
        var expected = recording.Motion("保存した物.vmd");

        // The keys at 10 and 12, as the user chose them.
        var before = AllTracks(recording.Before).Where(t => t.Kind >= TrackKind.Camera).Aggregate(recording.Before, (now, track) => now.Select(track, 10, 12));
        Same(expected, Again(MotionFiles.SaveCamera(before)));
        EditRuleTests.Same(recording.After, MotionFiles.LoadCamera(At(before, 100), expected, 100));
    }

    [Fact]
    public void Files_MatchMmd_Pose()
    {
        var recording = EditRecordings.Get("vpd");
        var model = recording.Before.View.SelectedModel;
        var stream = new MemoryStream();
        VpdWriter.Write(stream, MotionFiles.SavePose(recording.Before, model));
        Assert.Equal(File.ReadAllBytes(recording.PathOf("保存した物.vpd")), stream.ToArray());

        var notes = new List<string>();
        var after = MotionFiles.LoadPose(recording.Before, model, recording.Pose("試しのポーズ.vpd"), notes);
        EditRuleTests.Same(recording.After, Snapped(recording.After, after));
        Assert.Contains("表情", string.Join("\n", notes));
    }

    /// <summary>In MMD the last frame is then -2107079921, and nothing of the display comes.</summary>
    [Fact]
    public void Vmd_DisplayInFront_SpoilsNothing()
    {
        var recording = EditRecordings.Get("vmd_load");
        var after = Load(recording.Project("after_undo"), recording.Motion("表示が先の動き.vmd"), 100, out _);
        var model = after.Models[after.View.SelectedModel];
        Assert.Equal(108, model.LastFrame);
        Assert.Contains(model.Display, k => k.Frame == 100 && k.Ik.Count(isOn => !isOn) == 2);
    }

    /// <summary>Keys that name one IK of seven, in a project where others are off; and turns exactly across the axis of 左腕捩, to either side.</summary>
    [Theory]
    [InlineData("vmd_ik", 10)]
    [InlineData("vmd_across", 0)]
    public void Files_MatchMmd_MadeForAQuestion(string name, int frame)
    {
        var recording = EditRecordings.More(name);
        var after = Load(recording.Before, recording.Motion(name + ".vmd"), frame, out var notes);
        EditRuleTests.Same(recording.After, Snapped(recording.After, after));
        Assert.Empty(notes);
    }

    /// <summary>An IK that a key does not name is on, whatever was there before (vmd_ik). ASSUMED: so also in a key that names none.</summary>
    [Fact]
    public void Vmd_IkWithoutAWord_IsOn()
    {
        var track = new TrackRef(TrackKind.Display, 1, 0);
        var foot = VmdName.ToWrite("足ＩＫ", VmdName.IkSize);
        var before = Small();
        var motion = Motion("人形") with { Display = [new(0, true, []), new(5, true, [new VmdIk(foot, false)]), new(9, true, []), new(12, true, [new VmdIk(foot, true)]), new(15, true, [])] };
        var after = Load(before, motion, 100, out _);
        Assert.Equal([true, false, true, true, true], after.Keys(track).Cast<PmmDisplayKey>().Where(k => k.Frame is >= 100 and <= 115).Select(k => k.Ik[0]));
    }

    /// <summary>Each name is looked up once, however many there are. Searching through those before took most of a minute here, so the bound has room for a PC that does other things too.</summary>
    [Fact]
    public void Vmd_ManyUnknownNames_EndSoon()
    {
        const int count = 150_000;
        var names = Enumerable.Range(0, count).Select(i => $"x{i}").ToArray();
        var motion = Motion("人形", [Moves(Name("頭"), (0, 1)), .. names.Select(name => Moves(Name(name), (0, 1)))]) with
        {
            Morphs = [.. names.Select(name => new VmdTrack<VmdMorphKey>(Name(name), [new(0, 1)]))],
            Display = [new(0, true, [.. names.Select(name => new VmdIk(VmdName.ToWrite(name, VmdName.IkSize), true))]), new(1, true, [.. names.Select(name => new VmdIk(VmdName.ToWrite(name, VmdName.IkSize), true))])],
        };
        var watch = Stopwatch.StartNew();
        Load(Small(), motion, 100, out var notes);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
        Assert.Equal(3, notes.Length);
        Assert.All(notes, note => Assert.Contains($"{count}個", note));
    }

    /// <summary>What this program would refuse as too large is not written: the user would only find out when he needs it.</summary>
    [Fact]
    public void Save_MoreThanCanBeRead_IsRefused()
    {
        var key = Assert.IsType<PmmBoneKey>(Small().Keys(Head)[0]);
        var document = WithModel(Small(), 1, m => m with { Bones = [.. m.Bones.Select(_ => Enumerable.Range(0, 400_000).Select(frame => key with { Frame = frame, IsSelected = true }).ToImmutableArray())] });
        var refused = Assert.Throws<EditException>(() => MotionFiles.SaveMotion(document, 1)).Message;
        Assert.Contains("128 MB", refused);
        Assert.Contains("分けて", refused);

        // A quarter is fine.
        Assert.Equal(400_000, MotionFiles.SaveMotion(WithModel(document, 1, m => m with { Bones = [m.Bones[0], [key], [key], [key]] }).Select(new(TrackKind.Bone, 1, 0), k => true), 1).Bones[0].Keys.Length);

        var camera = document.Camera[0];
        document = document with { View = document.View with { IsEditingCamera = true }, Camera = [.. Enumerable.Range(0, 2_300_000).Select(frame => camera with { Frame = frame, IsSelected = true })] };
        Assert.Contains("128 MB", Assert.Throws<EditException>(() => MotionFiles.SaveCamera(document)).Message);
    }

    /// <summary>The size that the refusal goes by is that of the file.</summary>
    [Fact]
    public void Vmd_SizeOf_IsThatOfTheFile()
    {
        var all = AllSelected(Small());
        foreach (var motion in new[] { MotionFiles.SaveMotion(all, 1), MotionFiles.SaveCamera(all with { View = all.View with { IsEditingCamera = true } }) })
        {
            var stream = new MemoryStream();
            VmdWriter.Write(stream, motion);
            Assert.Equal(stream.Length, VmdWriter.SizeOf(motion.Bones.Sum(b => b.Keys.Length), motion.Morphs.Sum(m => m.Keys.Length), motion.Camera.Length, motion.Light.Length, motion.SelfShadow.Length,
                motion.Display.Length, motion.Display.Sum(k => k.Ik.Length)));
        }
    }

    [Fact]
    public void Vmd_SaveAndLoad_IsTheSame()
    {
        var before = AllSelected(Small());
        var file = Path.Combine(_folder.Path, "a.vmd");
        MotionFiles.Save(file, MotionFiles.SaveMotion(before, 1));
        using var stream = File.OpenRead(file);
        var after = Load(before, VmdReader.Read(stream), 1000, out var notes);
        Assert.Empty(notes);
        foreach (var track in AllTracks(before).Where(t => t.Kind <= TrackKind.Display && t.Owner == 1))
        {
            var (old, loaded) = (before.Keys(track).Where(k => k.Frame < 1000).ToArray(), after.Keys(track).Where(k => k.Frame is >= 1000 and < 600_000).ToArray());
            Assert.Equal(old.Select(k => k.Frame + 1000), loaded.Select(k => k.Frame));
            Assert.Equal(old.Select(Shown), loaded.Select(Shown));
            Assert.All(loaded, k => Assert.True(k.IsSelected));
        }

        // The first model has nothing of it.
        Assert.Same(before.Models[0], after.Models[0]);
    }

    [Fact]
    public void Camera_SaveAndLoad_IsTheSame()
    {
        var before = AllSelected(Small()) with { View = Small().View with { IsEditingCamera = true } };
        var after = MotionFiles.LoadCamera(before, Again(MotionFiles.SaveCamera(before)), 1000);
        IsWhole(after);
        foreach (var track in new TrackRef[] { new(TrackKind.Camera, 0, 0), new(TrackKind.Light, 0, 0), new(TrackKind.SelfShadow, 0, 0) })
        {
            Assert.Equal(before.Keys(track).Select(Shown), after.Keys(track).Where(k => k.Frame >= 1000).Select(Shown));
        }

        Assert.Equal(before.Gravity, after.Gravity.Select(k => k with { IsSelected = true }));
    }

    [Fact]
    public void Vmd_ToAnotherModel_TellsWhatIsMissing()
    {
        var before = Small();
        var after = Load(before, Motion("誰か", Moves(Name("頭"), (0, 1)), Moves(Name("尻尾"), (0, 1)), Moves(Name("羽"), (0, 1))), 100, out var notes);
        Assert.Contains(after.Keys(Head), k => k.Frame == 100);
        var note = Assert.Single(notes);
        Assert.Contains("2個", note);
        Assert.Contains("尻尾", note);
        Assert.Contains("羽", note);
        Assert.False(MotionFiles.IsMadeFor(before.Models[1], Motion("誰か")));
        Assert.True(MotionFiles.IsMadeFor(before.Models[1], Motion("人形")));

        // With none of them nothing is changed, and that is no edit.
        var refused = Assert.Throws<EditException>(() => Load(before, Motion("誰か", Moves(Name("尻尾"), (0, 1))), 100, out _));
        Assert.Contains("尻尾", refused.Message);
    }

    /// <summary>N2: "左スカート前の" fits; it is not a longer name that was cut, unless the motion was made for this model.</summary>
    [Fact]
    public void Vmd_ShortName_MovesNoLongerOne()
    {
        const string fits = "左スカート前の", longer = "左スカート前の飾り１";
        var before = Named("センター", longer);
        var motion = Motion("誰か", Moves(Name(fits), (0, 7)), Moves(Name("センター"), (0, 1)));
        var after = Load(before, motion, 100, out var notes);
        Assert.DoesNotContain(after.Keys(Head), k => k.Frame == 100);
        Assert.Contains(fits, Assert.Single(notes));

        Assert.Contains(Load(before, motion with { ModelName = "人形" }, 100, out _).Keys(Head), k => k.Frame == 100);

        // What this program writes says it without a doubt, whoever loads it.
        var own = MotionFiles.SaveMotion(before.Select(Head, 10), 1);
        Assert.Equal(15, Assert.Single(own.Bones).Name.Key.Length);
        Assert.Contains(Load(before, Again(own) with { ModelName = "誰か" }, 100, out _).Keys(Head), k => k.Frame == 100);
    }

    /// <summary>N3: Shift_JIS has some letters twice, and MMD finds a bone by its bytes.</summary>
    [Fact]
    public void Vmd_OddBytes_Stay()
    {
        byte[] odd = [0x87, 0x9B, (byte)'a'];
        var name = Cp932Text.Of(odd);
        Assert.True(name.HasOddBytes);
        Assert.Equal("\u0087\u009Ba", VmdName.ToWrite(name, VmdName.TrackSize).Key);
        var before = WithModel(Small(), 1, m => m with { BoneNames = m.BoneNames.SetItem(1, name) }).Select(Head, 10);
        Assert.Equal("\u0087\u009Ba", Assert.Single(MotionFiles.SaveMotion(before, 1).Bones).Name.Key);
        Assert.Contains(Load(before, Again(MotionFiles.SaveMotion(before, 1)), 100, out _).Keys(Head), k => k.Frame == 100);
    }

    [Fact]
    public void Saving_TellsWhatIsLost()
    {
        var before = AllSelected(Named("左スカート前の飾り１", "左スカート前の飾り２", "头", "髪"));
        var said = string.Join("\n", MotionFiles.LostWhenSaved(before, 1, isPose: false));
        Assert.Contains("左スカート前の飾り２", said);
        Assert.Contains("头", said);
        Assert.DoesNotContain("髪", said);

        // Not when no key of them is saved.
        Assert.Empty(MotionFiles.LostWhenSaved(Named("左スカート前の飾り１", "左スカート前の飾り２").Select(Head, 10), 1, isPose: false));
        Assert.Empty(MotionFiles.LostWhenSaved(AllSelected(Small()), 1, isPose: false));
    }

    [Fact]
    public void Vmd_CameraToModel_IsRefused()
    {
        var before = Small();
        var camera = MotionFiles.SaveCamera(AllSelected(before) with { View = before.View with { IsEditingCamera = true } });
        Assert.Contains("カメラ", Assert.Throws<EditException>(() => Load(before, camera, 0, out _)).Message);
        Assert.Contains("モデル", Assert.Throws<EditException>(() => MotionFiles.LoadCamera(before, Motion("人形", Moves(Name("頭"), (0, 1))), 0)).Message);
        Assert.Contains("キーがありません", Assert.Throws<EditException>(() => Load(before, Motion("人形"), 0, out _)).Message);
        Assert.Contains("選んで", Assert.Throws<EditException>(() => MotionFiles.SaveMotion(before, 1)).Message);
        Assert.Contains("選んで", Assert.Throws<EditException>(() => MotionFiles.SaveCamera(before)).Message);
    }

    [Fact]
    public void Vmd_BehindTheLastFrame_IsRefused()
    {
        var motion = Motion("人形", Moves(Name("頭"), (0, 1), (10, 1)));
        Assert.Contains("600,000", Assert.Throws<EditException>(() => Load(Small(), motion, 599_995, out _)).Message);
        Assert.Equal(600_000, Load(Small(), motion, 599_990, out _).Keys(Head)[^1].Frame);
        Assert.Throws<EditException>(() => Load(Small(), Motion("人形", Moves(Name("頭"), (int.MaxValue, 1))), 10, out _));
        Assert.Contains("600,005", Assert.Throws<EditException>(() => Load(Small(), Motion("人形") with { Display = [new(0, true, []), new(10, true, [])] }, 599_995, out _)).Message);
    }

    /// <summary>The file of the model has other bones by now: what is there goes by the name, and the keys of what is gone stay.</summary>
    [Fact]
    public void Vmd_ChangedModelFile_KeepsTheKeys()
    {
        var before = WithModel(Small(), 1, m => m with { Data = FileOf(new Bone { Name = "頭" }, new Bone { Name = "新しい" }) });
        var after = Load(before, Motion("人形", Moves(Name("頭"), (0, 1)), Moves(Name("センター"), (0, 2))), 100, out _);
        Assert.Equal([.. before.Frames(Head), 100], after.Frames(Head));
        Assert.Equal([.. before.Frames(Centre), 100], after.Frames(Centre));
        Assert.Equal(before.Frames(Hair), after.Frames(Hair));
    }

    [Fact]
    public void Vpd_Bundled_ChangesThePose()
    {
        var before = EditRecordings.Get("vpd").Before;
        using var stream = File.OpenRead(PmmFiles.UserFile(@"Pose\右手グー.vpd"));
        var pose = VpdReader.Read(stream);
        var place = before.View.SelectedModel;
        var after = MotionFiles.LoadPose(before, place, pose);
        var model = after.Models[place];
        foreach (var bone in pose.Bones)
        {
            var now = model.Now.Bones[model.BoneNames.Select(n => n.Text).ToList().IndexOf(bone.Name)];
            Assert.True(now is { IsEdited: true, IsSelected: true });
            Assert.True((now.Turn - bone.Turn).Length() < 1e-4f);
        }

        // No key comes of it.
        Assert.Equal(before.Models[place].Bones, model.Bones);
    }

    [Fact]
    public void Vpd_TwistBones()
    {
        var before = WithModel(Small(), 1, m => m with { Data = FileOf(Doll.Bones[0], new Bone { Name = "頭", Flags = BoneFlags.FixedAxis, FixedAxis = new Vector3(0, 3, 0) }, Doll.Bones[2], Doll.Bones[3]) });
        var turn = Quaternion.Normalize(new Quaternion(0.1f, 0.3f, 0.2f, 0.9f));
        var now = MotionFiles.LoadPose(before, 1, new("", [new("頭", default, turn)], [])).Models[1].Now.Bones[1].Turn;
        Assert.Equal((0, 0), (now.X, now.Z));
        Assert.Equal(turn.W, now.W, 5);
        Assert.Equal(1, now.Length(), 5);
        Assert.True(now.Y > 0);
    }

    [Fact]
    public void Vpd_SaveAndLoad_TellsWhatIsMissing()
    {
        var before = PoseEdits.SetBone(PoseEdits.SetBone(Small(), 1, 0, new Vector3(1, 2, 3), Turn(0.25f)), 1, 3, default, Turn(0.75f));
        before = KeySelection.Bones(before, 1, [0, 3], SelectMode.Only);
        var file = Path.Combine(_folder.Path, "a.vpd");
        MotionFiles.Save(file, MotionFiles.SavePose(before, 1));
        using var stream = File.OpenRead(file);
        var pose = VpdReader.Read(stream);
        Assert.Equal(("人形.osm", 2), (pose.ModelFile, pose.Bones.Length));
        var after = MotionFiles.LoadPose(Small(), 1, pose);
        Assert.True((after.Models[1].Now.Bones[0].Move - new Vector3(1, 2, 3)).Length() < 1e-5f);
        Assert.True((after.Models[1].Now.Bones[3].Turn - Turn(0.75f)).Length() < 1e-5f);

        var notes = new List<string>();
        MotionFiles.LoadPose(Small(), 1, pose with { Bones = pose.Bones.Add(new("尻尾", default, Quaternion.Identity)) }, notes);
        Assert.Contains("尻尾", Assert.Single(notes));
        Assert.Contains("尻尾", Assert.Throws<EditException>(() => MotionFiles.LoadPose(Small(), 1, new("", [new("尻尾", default, Quaternion.Identity)], []))).Message);
        Assert.Contains("選んで", Assert.Throws<EditException>(() => MotionFiles.SavePose(KeySelection.Bones(Small(), 1, [0, 1, 2, 3], SelectMode.Remove), 1)).Message);
    }

    /// <summary>What stands there stays when the new one cannot be written, and nothing is left beside it.</summary>
    [Fact]
    public void Save_ThatFails_KeepsTheOldFile()
    {
        var file = _folder.Write("a.vmd", [1, 2, 3]);
        var motion = Motion("人形", Moves(Name("頭"), (0, 1)));
        Assert.Contains("a.vmd", Assert.Throws<EditException>(() => MotionFiles.Save(file, motion with { Bones = [Moves(Name("頭"), (0, float.NaN))] })).Message);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("前のファイルは", Assert.Throws<EditException>(() => MotionFiles.Save(file, motion)).Message);
        }

        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(_folder.Path));
        Assert.Throws<EditException>(() => MotionFiles.Save(Path.Combine(_folder.Path, "ない", "a.vmd"), motion));
        MotionFiles.Save(file, motion);
        Assert.Single(Directory.GetFiles(_folder.Path));
        Assert.Single(VmdReader.Read(new MemoryStream(File.ReadAllBytes(file))).Bones);
    }

    /// <summary>A second, with room for a PC that does other things too.</summary>
    [Fact]
    public void Endless_EndsSoon()
    {
        var watch = Stopwatch.StartNew();
        Assert.Contains("大きすぎ", Assert.Throws<FormatException>(() => VmdReader.Read(new Endless(System.Text.Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002")))).Message);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
        watch.Restart();
        Assert.Throws<FormatException>(() => VpdReader.Read(new Endless("Vocaloid Pose Data file\r\n"u8.ToArray())));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
        watch.Restart();
        Assert.Throws<FormatException>(() => WavReader.Read(new Endless("RIFF"u8.ToArray())));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
    }

    private static ModelData FileOf(params Bone[] bones) => new() { Name = Doll.Name, Bones = bones, Morphs = Doll.Morphs };

    /// <summary>The bones of the model that is worked on have these names, in its file and in the project.</summary>
    private static PmmDocument Named(params string[] names)
    {
        var data = FileOf([.. Doll.Bones.Select((bone, i) => i < names.Length ? new Bone { Name = names[i], Flags = bone.Flags } : bone)]);
        return WithModel(Small(), 1, m => m with { Data = data, BoneNames = ProjectNames.Of(data).Bones });
    }

    private static PmmDocument At(PmmDocument document, int frame)
    {
        var session = new EditSession(document);
        session.GoTo(frame);
        return session.Document;
    }

    /// <summary>With the turns of the first where they are the same but for the last bits.</summary>
    private static PmmDocument Snapped(PmmDocument expected, PmmDocument actual)
    {
        return actual with
        {
            Models = [.. actual.Models.Zip(expected.Models, (model, other) => model with
            {
                Bones = [.. model.Bones.Zip(other.Bones, (keys, its) => keys.Length != its.Length ? keys : [.. keys.Zip(its, (key, one) => key with { Turn = Same(key.Turn, one.Turn) })])],
                Now = model.Now with { Bones = [.. model.Now.Bones.Zip(other.Now.Bones, (bone, one) => bone with { Turn = Same(bone.Turn, one.Turn) })] },
            })],
        };

        static Quaternion Same(Quaternion turn, Quaternion other) => (turn - other).Length() < 1e-6f ? other : turn;
    }

    /// <summary>As it comes back from its file.</summary>
    private static VmdData Again(VmdData motion)
    {
        var stream = new MemoryStream();
        VmdWriter.Write(stream, motion);
        stream.Position = 0;
        return VmdReader.Read(stream);
    }

    /// <summary>Not compared is the rubbish that MMD leaves at the ends of the curves.</summary>
    private static void Same(VmdData expected, VmdData actual)
    {
        Assert.Equal(expected.ModelName, actual.ModelName);
        Assert.Equal(Tracks(expected.Bones, Bone), Tracks(actual.Bones, Bone));
        Assert.Equal(Tracks(expected.Morphs, k => $"{k}"), Tracks(actual.Morphs, k => $"{k}"));
        Assert.Equal(expected.Camera.Select(k => $"{k with { Interpolation = [] }} {string.Join(",", k.Interpolation)}"), actual.Camera.Select(k => $"{k with { Interpolation = [] }} {string.Join(",", k.Interpolation)}"));
        Assert.Equal(expected.Light, actual.Light);
        Assert.Equal(expected.SelfShadow, actual.SelfShadow);
        Assert.Equal(expected.Display.Select(Display), actual.Display.Select(Display));

        static string[] Tracks<T>(IEnumerable<VmdTrack<T>> tracks, Func<T, string> shown) where T : VmdKey => [.. tracks.Select(t => $"{t.Name.Key}: {string.Join(" ", t.Keys.Select(shown))}").Order(StringComparer.Ordinal)];
        static string Bone(VmdBoneKey k) => $"{k.Frame} {k.Move} {k.Turn} {k.IsPhysicsOff} {string.Join(" ", Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(k, c)))}";
        static string Display(VmdDisplayKey k) => $"{k.Frame} {k.IsVisible} {string.Join(" ", k.Ik.Select(i => $"{i.Bone.Key}={i.IsOn}"))}";
    }

    /// <summary>Begins as a file of its kind and never ends.</summary>
    private sealed class Endless(byte[] start) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            buffer.AsSpan(offset, count).Fill((byte)'1');
            for (var i = 0; i < count && _position + i < start.Length; i++)
            {
                buffer[offset + i] = start[_position + i];
            }

            _position += count;
            return count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
