using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Motions;
using PmmWriter = FacetStage.Motions.PmmWriter;
using VmdWriter = FacetStage.Motions.VmdWriter;

namespace FacetStage.Tests;

/// <summary>tools/motions: what it writes beyond the files that MMD saved (see <see cref="PmmWriterTests"/> for those).</summary>
public sealed class MotionsToolTests
{
    private static ModelInfo Info { get; } = new(new ModelData
    {
        Name = "人形",
        Bones = [new Bone { Name = "親", Flags = BoneFlags.Movable }, new Bone { Name = "子" }],
        Morphs = [new Morph { Name = "笑い", Panel = 3 }],
    });

    private static readonly Lazy<(Folders Folders, List<TestProject> Projects)?> Written = new(() =>
    {
        var data = FacetStage.Scene.TestData.Find(AppContext.BaseDirectory);
        if (data.Check is null || data.Ia is null || !Directory.Exists(data.Check) || !Directory.Exists(data.Ia))
        {
            return null;
        }

        var output = TempFolder.UntilTheEnd("motions");
        var folders = new Folders(Path.GetFullPath(Path.Combine(data.Check, "..", "MMD_記録用")), data.Ia, output) { Recordings = @"C:\記録\reference_motion" };
        return (folders, FacetStage.Motions.Program.WriteAll(folders));
    });

    private static (Folders Folders, List<TestProject> Projects) All()
    {
        Assert.SkipUnless(Written.Value is not null, "確認用のフォルダーか、IAがありません。");
        return Written.Value!.Value;
    }

    private static Project Of(string name) => All().Projects.Single(p => p.Name == name).Project;

    private static (int, int, int) Counts(string path)
    {
        // The samples name folders of the computer on which they were made.
        var info = ModelInfo.Load(Path.Combine(All().Folders.Mmd, @"UserFile\Model", path[(path.LastIndexOf('\\') + 1)..]));
        return (info.Bones.Length, info.Morphs.Length, info.IkBones.Length);
    }

    /// <summary>The reader first: on what MMD saved itself, every key is reached and knows the one before it.</summary>
    [Theory]
    [InlineData("サンプル（きしめん).pmm", 14)]
    [InlineData("サンプル（カメラ追従).pmm", 4)]
    [InlineData("サンプル（きしめんAllStar).pmm", 14)]
    public void TracksOfMmdsOwnFiles_AreRead(string name, int cameraKeys)
    {
        var tracks = PmmTracks.Read(File.ReadAllBytes(Path.Combine(All().Folders.Mmd, "UserFile", name)), Counts);

        Assert.Equal(cameraKeys + 1, tracks["camera 0"].Length);
        Assert.True(tracks.Where(t => t.Key.Contains("bone")).Sum(t => t.Value.Length) > 3000);
    }

    /// <summary>Then the same reader finds in the written files exactly the keys of the projects.</summary>
    [Fact]
    public void WrittenKeys_AreFoundByTheReader()
    {
        foreach (var (name, project, _, _, _, _) in All().Projects)
        {
            var tracks = PmmTracks.Read(File.ReadAllBytes(Path.Combine(All().Folders.Out, name + ".pmm")), Counts);
            for (var m = 0; m < project.Models.Count; m++)
            {
                var model = project.Models[m];
                Assert.All(model.Info.Bones.Index(), b => Same(model.Bones.GetValueOrDefault(b.Item), $"{m} bone {b.Index}"));
                Assert.All(model.Info.Morphs.Index(), b => Same(model.Morphs.GetValueOrDefault(b.Item), $"{m} morph {b.Index}"));
                Same(model.Displays, $"{m} display 0");
            }

            Same(project.Camera, "camera 0");
            Same(project.Light, "light 0");
            Same(project.Gravity, "gravity 0");
            Same(project.SelfShadow, "shadow 0");
            Assert.All(project.Accessories.Index(), a => Same(a.Item.Keys, $"{a.Index} accessory 0"));

            void Same(IEnumerable<Key>? keys, string track) =>
                Assert.Equal((keys ?? []).Select(k => k.Frame).Append(0).Distinct().Order(), tracks[track]);
        }
    }

    /// <summary>
    /// Question 19: the pictures show whether the range of the self shadow changes between its keys, and when the mode does. Each is
    /// between or on the keys that it is for, one at the end repeats the first range, and nothing else moves any more.
    /// </summary>
    [Fact]
    public void Shadow_ChangesWhileAllElseStandsStill()
    {
        var test = All().Projects.Single(p => p.Name == "move_basic");
        var keys = test.Project.SelfShadow;
        Assert.Equal([(310, 1), (330, 1), (340, 1), (360, 2), (380, 0)], keys.Select(k => (k.Frame, (int)k.Mode)));
        Assert.Equal([keys[0].Distance, keys[0].Distance, keys[0].Distance], new[] { keys[2], keys[3], keys[4] }.Select(k => k.Distance));
        Assert.Superset(new HashSet<int> { 310, 315, 320, 330, 340, 350, 360, 370, 380 }, test.Images.ToHashSet());
        Assert.Equal(300, test.Project.Models[0].LastFrame);
        Assert.Empty(test.Project.Camera);
        Assert.Empty(test.Project.Light);

        var read = PmmFiles.Read(File.ReadAllBytes(Path.Combine(All().Folders.Out, "move_basic.pmm"))).SelfShadow;
        Assert.Equal([(0, 1, 0.01125f), .. keys.Select(k => (k.Frame, (int)k.Mode, k.Distance))], read.Select(k => (k.Frame, k.Mode, k.Distance)));
    }

    private static Vector3 Value(ProjectModel model, string bone, int frame) => model.Bones[bone].Single(k => k.Frame == frame).Move;

    /// <summary>Question 13: "bone", "bone + position" and "bone + position along the bone's axes" must give different centres.</summary>
    [Fact]
    public void Camera_FollowsWithAPlaceOfItsOwn()
    {
        var project = Of("camera");
        var keys = project.Camera.Where(k => k.Follow != Parent.None).ToList();

        Assert.True(keys.Count >= 2);
        Assert.All(keys, k => Assert.True(k.Position.Length() > 2 && k.Angle.Length() > 0.3f));
        Assert.True((keys[0].Position - keys[1].Position).Length() > 2);
        var wrist = project.Models[0].Info.Bones[keys[0].Follow.Bone];
        Assert.Equal("右手首", wrist);
        Assert.All(keys, k =>
        {
            var turn = project.Models[0].Bones["右腕"].Single(b => b.Frame == k.Frame).Turn;
            Assert.True((Vector3.Transform(k.Position, turn) - k.Position).Length() > 1);
        });
    }

    /// <summary>Local append differs from the usual one only while the parent of the source is moved or turned.</summary>
    [Fact]
    public void Rig_MovesTheParentOfTheSource_ForAPartOfTheTime()
    {
        var model = Of("move_rig").Models[0];
        var bones = RigModel.Bones();
        var source = bones.Single(b => b.Name == RigModel.Source);
        Assert.Contains(bones, b => b.Flags.HasFlag(BoneFlags.AppendLocal) && b.AppendParent == bones.IndexOf(source));
        var parent = bones[source.Parent].Name;

        Assert.True(model.Bones.TryGetValue(parent, out var keys), $"「{parent}」は動きません。");
        Assert.Contains(keys, k => Math.Abs(k.Turn.W) < 0.95f && k.Move.Length() > 1);
        var still = keys.TakeWhile(k => k.Move == Vector3.Zero && k.Turn.IsIdentity).Last().Frame;
        Assert.Contains(model.Bones[RigModel.Source], k => k.Frame < still && Math.Abs(k.Turn.W) < 0.95f);
        Assert.Contains(model.Bones[RigModel.Source], k => k.Frame > still && Math.Abs(k.Turn.W) < 0.95f);
    }

    /// <summary>The pictures of the animated textures lie away from the switches, and tell apart how Offset and Speed work.</summary>
    [Fact]
    public void EffectPictures_DecideTheTimesOfAnimatedTextures()
    {
        var times = All().Projects.Single(p => p.Name == "effects_misc").Images.Where(f => f > 0).Select(f => f / 30.0).ToArray();
        const double each = 0.5, margin = 0.05;

        Assert.All(times, t => Assert.True(Distance(t) >= margin, $"フレーム {t * 30} は切り替わりの上です。"));
        Assert.Equal(4, times.Select(Picture).Distinct().Count());
        Func<double, double>[] readings = [t => (t - 0.25) * 2, t => (t * 2) - 0.25, t => (t * 2) + 0.25, t => (t + 0.25) * 2];
        for (var a = 0; a < readings.Length; a++)
        {
            for (var b = a + 1; b < readings.Length; b++)
            {
                Assert.Contains(times, t => readings[a](t) > 0 && Picture(readings[a](t)) != Picture(readings[b](t))
                    && Distance(readings[a](t)) >= margin && Distance(readings[b](t)) >= margin);
            }
        }

        // The texture that a panel value picks.
        var seek = Of("effects_misc").Accessories.Single(a => a.Path.EndsWith("gif_seek.x", StringComparison.Ordinal)).Keys;
        Assert.All(times, t =>
        {
            var x = seek[0].Position.X + ((seek[1].Position.X - seek[0].Position.X) * t * 30 / seek[1].Frame);
            Assert.True(Distance(x) >= 0.01, $"フレーム {t * 30}: X = {x}");
        });

        static int Picture(double seconds) => (int)Math.Floor(seconds / each) & 3;
        static double Distance(double seconds) => Math.Abs(seconds - (Math.Round(seconds / each) * each));
    }

    /// <summary>The on/off mode is about these keys: hair with physics whose keys switch it off and on again.</summary>
    [Fact]
    public void Physics_IsSwitchedOffAndOnByKeys_InAllModes()
    {
        foreach (var name in new[] { "physics_0", "physics_1", "physics_2", "physics_3", "physics_1_nofloor" })
        {
            var model = Of(name).Models[0];
            var data = ModelLoader.Load(model.Path);
            var switched = model.Bones.Where(b => b.Value.Exists(k => k.PhysicsOff)).ToList();
            Assert.True(switched.Count > 2);
            Assert.All(switched, b =>
            {
                Assert.Contains(data.RigidBodies, r => r.Bone == model.Info.Bone(b.Key) && r.Mode != 0);
                Assert.False(b.Value[0].PhysicsOff);
                Assert.False(b.Value[^1].PhysicsOff);
                Assert.Contains(b.Value, k => k.PhysicsOff && !k.Turn.IsIdentity);
            });
        }
    }

    [Fact]
    public void PhysicsOff_IsWritten()
    {
        byte[] Pmm(bool off) => PmmWriter.Write(With(off));
        byte[] Vmd(bool off) => VmdWriter.Write(With(off).Models[0]);

        // One byte in the PMM, behind the rotation (w = 1) and "selected".
        var (on, changed) = (Pmm(false), Pmm(true));
        var at = Assert.Single(Enumerable.Range(0, on.Length), i => on[i] != changed[i]);
        Assert.Equal<byte>([0, 0, 0x80, 0x3F, 0, 1], changed[(at - 5)..(at + 1)]);
        Assert.Equal<byte>([0, 0], Vmd(false)[(54 + 47 + 2)..(54 + 47 + 4)]);
        Assert.Equal<byte>([0x63, 0x0F], Vmd(true)[(54 + 47 + 2)..(54 + 47 + 4)]);

        static Project With(bool off)
        {
            var model = new ProjectModel(Info, "a.pmx");
            model.Bone("親", new BoneKey(7, Vector3.Zero, Quaternion.Identity) { PhysicsOff = off });
            return new Project { Models = { model } };
        }
    }

    /// <summary>One whole record.ini for each recording, which only has to be copied.</summary>
    [Fact]
    public void Inis_AreThereForEveryRecording()
    {
        var (folders, projects) = All();
        var folder = Path.Combine(folders.Out, "ini");
        var inis = Directory.GetFiles(folder).Select(Path.GetFileNameWithoutExtension).ToHashSet();
        Assert.Superset(projects.Select(p => p.Name).Concat(
            ["move_basic_60", "camera_60", "effects_misc_stopped", "sample1", "sample2", "sample3", "sample1_physics", "sample2_physics", "sample3_physics"]).ToHashSet(), inis!);
        Assert.All(projects, p =>
        {
            var lines = File.ReadAllLines(Path.Combine(folder, p.Name + ".ini"));
            Assert.Equal(["arm=1", "mode=motion", "images=" + string.Join(",", p.Images)], lines[..3]);
            Assert.EndsWith($@"\reference_motion\{p.Name}\run", lines[3]);
            Assert.StartsWith("out=" + Path.GetPathRoot(lines[3][4..]), lines[3]);
            Assert.All(p.Images, f => Assert.InRange(f, 0, p.Project.LastFrame));
        });
    }

    [Fact]
    public void WrongMotions_AreRefused()
    {
        var model = new ProjectModel(Info, "a.pmx");
        Assert.Throws<ArgumentException>(() => model.Bone("無い", new BoneKey(0, Vector3.Zero, Quaternion.Identity)));
        Assert.Throws<ArgumentException>(() => model.Display(0, parents: ("子", new Parent(1, 0))));
        model.Morph("笑い", new MorphKey(3, 0), new MorphKey(3, 1));
        Assert.Throws<ArgumentException>(() => PmmWriter.Write(new Project { Models = { model } }));
    }

    [Fact]
    public void Curves_AreBezier()
    {
        Assert.Equal(0.3, Curve.Straight.At(0.3), 6);
        Assert.Equal(0.5, new Curve(127, 0, 0, 127).At(0.5), 4);

        // Both points at (1, 0): x = 3t - 3t² + t³, y = t³; x = 0.875 at t = 0.5.
        Assert.Equal(0.125, new Curve(127, 0, 127, 0).At(0.875), 6);
    }

    /// <summary>The place of each byte as in a VMD that MMD loaded, see <see cref="PmmWriterTests"/>.</summary>
    [Fact]
    public void Vmd_KeepsEachAxisInItsRow()
    {
        var model = new ProjectModel(Info, "a.pmx");
        model.Bone("親", new BoneKey(7, new Vector3(1, 2, 3), Quaternion.Identity)
        {
            X = new Curve(1, 2, 3, 4), Y = new Curve(5, 6, 7, 8), Z = new Curve(9, 10, 11, 12), R = new Curve(13, 14, 15, 16),
        });

        var bytes = VmdWriter.Write(model);

        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(50)));
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(54 + 15)));
        var curves = bytes[(54 + 47)..(54 + 111)];
        Assert.Equal<byte>([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16],
            [.. from axis in Enumerable.Range(0, 4) from i in Enumerable.Range(0, 4) select curves[(axis * 16) + (i * 4)]]);
        Assert.Equal(54 + 111 + (5 * 4), bytes.Length);
    }

    [Fact]
    public void Rig_IsReadAsItWasMeant()
    {
        using var folder = new TempFolder();
        var model = ModelLoader.Load(folder.Write("rig.pmx", RigModel.Write()));

        Assert.Empty(model.Warnings);
        foreach (var (expected, actual) in RigModel.Bones().Zip(model.Bones))
        {
            Assert.Equal((expected.Name, expected.Position, expected.Parent, expected.Layer, expected.Flags), (actual.Name, actual.Position, actual.Parent, actual.Layer, actual.Flags));
            Assert.Equal((expected.AppendParent, expected.AppendRate, expected.FixedAxis), (actual.AppendParent, actual.AppendRate, actual.FixedAxis));
            Assert.Equal(expected.Ik?.Target, actual.Ik?.Target);
            Assert.Equal(expected.Ik?.Links ?? [], actual.Ik?.Links ?? []);
        }

        Assert.Equal(RigModel.Bones().Count, model.Bones.Length);
        Assert.Equal([MorphType.Bone, MorphType.Group, MorphType.Bone], model.Morphs.Select(m => m.Type));
        Assert.Equal((RigModel.EdgeColor, 3), (Assert.Single(model.Materials).EdgeColor, model.DisplayFrames.Length));

        // The blocks face outwards.
        var middle = model.Bones[0].Position;
        for (var i = 0; i < 36; i += 3)
        {
            Vector3 P(int at) => model.Vertices[model.Indices[i + at]].Position;
            Assert.True(Vector3.Dot(Vector3.Cross(P(1) - P(0), P(2) - P(0)), P(0) - middle) > 0);
        }
    }

    /// <summary>What was asked before frame 300 is asked in the same way still: those bones keep their numbers, and the later ones rest until then.</summary>
    [Fact]
    public void Rig_LaterQuestions_DoNotDisturbTheOthers()
    {
        var names = RigModel.Bones().Select(b => b.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        var first = names.IndexOf(RigModel.ChainSource);
        Assert.Equal((33, "IKの付与"), (first, names[first - 1]));
        Assert.All(RigModel.Bones().Take(first), b => Assert.True(b.Parent < first && b.AppendParent < first));

        var model = Of("move_rig").Models[0];
        Assert.Equal(400, model.LastFrame);
        Assert.All(model.Bones, b => Assert.All(b.Value, k => Assert.Equal(names.IndexOf(b.Key) >= first, k.Frame >= 300)));
    }

    /// <summary>MMD shows and keys only what is in a frame of the panel; and nothing rare is in a file that it has never opened.</summary>
    [Fact]
    public void Rig_IsAnOrdinaryPmx()
    {
        var bytes = RigModel.Write();
        Assert.Equal(2f, BitConverter.ToSingle(bytes, 4));
        using var folder = new TempFolder();
        var model = ModelLoader.Load(folder.Write("rig.pmx", bytes));
        var items = model.DisplayFrames.SelectMany(f => f.Elements).ToList();
        Assert.Equal(Enumerable.Range(0, model.Bones.Length), items.Where(i => !i.IsMorph).Select(i => i.Index).Order());
        Assert.Equal(Enumerable.Range(0, model.Morphs.Length), items.Where(i => i.IsMorph).Select(i => i.Index).Order());
        Assert.All(model.Bones, b => Assert.Equal(BoneFlags.None, b.Flags & (BoneFlags.ExternalParent | BoneFlags.LocalAxis)));
        Assert.Empty(model.RigidBodies);
    }

    [Fact]
    public void Gif_HoldsPlainPictures()
    {
        using var stream = new MemoryStream(Gif.Write(50, [0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00]));
        using var image = System.Drawing.Image.FromStream(stream);
        var dimension = new System.Drawing.Imaging.FrameDimension(image.FrameDimensionsList[0]);
        Assert.Equal(4, image.GetFrameCount(dimension));
        foreach (var (index, color) in new[] { 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00 }.Index())
        {
            image.SelectActiveFrame(dimension, index);
            using var bitmap = new System.Drawing.Bitmap(image);
            Assert.All(Enumerable.Range(0, 64), i => Assert.Equal(color, bitmap.GetPixel(i % 8, i / 8).ToArgb() & 0xFFFFFF));
        }
    }

    [Fact]
    public void Emm_NamesAccessoriesThenModels()
    {
        var project = new Project { Accessories = { new ProjectAccessory(@"C:\mmd\a.x") }, Models = { new ProjectModel(Info, @"D:\b.pmx") } };
        var emm = new Emm(@"C:\mmd", project);
        emm.Main(@"D:\b.pmx", @"C:\mmd\fx\b.fx");
        emm.Offscreen("Map", @"C:\mmd\a.x");

        Assert.Equal("""
            [Info]
            Version = 3

            [Object]
            Acs1 = a.x
            Pmd2 = D:\b.pmx

            [Effect]
            Default = none
            Pmd2 = fx\b.fx

            [Effect@Map]
            Owner = Acs1
            Acs1.show = false
            Pmd2 = none
            Pmd2.show = false


            """.ReplaceLineEndings("\r\n"), emm.ToString());
    }

    /// <summary>A mistake in an effect would only show in MMD, during the recording.</summary>
    [Fact]
    public void Effects_CompileAndTheirFilesAreThere()
    {
        using var files = new FxFiles();
        EffectScenes.WriteFiles(files.Folder);
        var folder = Path.Combine(files.Folder, EffectScenes.Folder);
        var effects = Directory.GetFiles(folder, "*.fx");
        Assert.All(EffectScenes.Patches, name => Assert.Contains(Path.Combine(folder, name + ".fx"), effects));
        foreach (var file in effects)
        {
            var effect = FxEffect.Load(file);
            Assert.Empty(effect.Warnings);
            foreach (var pass in effect.Techniques.SelectMany(t => t.Passes))
            {
                PassBridge.Compile(effect, pass, files.Cache, EffectCompiler.Default, TestContext.Current.CancellationToken);
            }
        }

        var rectangle = ModelLoader.Load(Path.Combine(folder, "marker.x"));
        Assert.Equal((4, 6), (rectangle.Vertices.Length, rectangle.Indices.Length));
    }

    /// <summary>Everything is written, and no model lacks a bone or morph that a scene names.</summary>
    [Fact]
    public void AllProjects_AreWritten()
    {
        var (folders, projects) = All();
        Assert.All(projects, p => Assert.True(File.Exists(Path.Combine(folders.Out, p.Name + ".pmm"))));
        Assert.Equal(380, projects.Single(p => p.Name == "move_basic").Project.LastFrame);
        Assert.All(projects.Where(p => p.Emm is not null), p =>
        {
            // Every file an assignment names is there; relative ones are below MMD's folder.
            var named = p.Emm!.Split("\r\n").Where(l => l.EndsWith(".fx", StringComparison.Ordinal)).Select(l => l[(l.IndexOf(" = ", StringComparison.Ordinal) + 3)..]);
            Assert.All(named, f => Assert.True(File.Exists(Path.Combine(folders.Mmd, f)), f));
        });
    }
}
