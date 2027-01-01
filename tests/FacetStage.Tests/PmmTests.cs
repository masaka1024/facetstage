using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json;
using System.Text;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Motions.Project;
using ProjectAccessory = FacetStage.Motions.ProjectAccessory;

namespace FacetStage.Tests;

public sealed class PmmTests
{
    private const string Kishimen = "サンプル（きしめん).pmm", AllStar = "サンプル（きしめんAllStar).pmm", Following = "サンプル（カメラ追従).pmm";

    private static IEnumerable<string> NewFiles()
    {
        var files = Directory.GetFiles(Path.Combine(PmmFiles.Recording, "UserFile"), "*.pmm").Concat(Directory.GetFiles(TestPaths.Require("check:動き"), "*.pmm"))
            .Where(f => File.ReadAllBytes(f).AsSpan().StartsWith("Polygon Movie maker 0002"u8)).ToList();
        Assert.SkipUnless(files.Count >= 24, $"PMMが {files.Count} 個しかありません。");
        return files;
    }

    [Fact]
    public void Pmm_RecordedScenes_ReadToTheEnd()
    {
        foreach (var file in NewFiles())
        {
            var document = PmmFiles.Read(File.ReadAllBytes(file));

            Assert.Equal(2, document.Version);
            // The model of this one ends in the middle of a display frame. The project itself is whole.
            var isBroken = Path.GetFileName(file) == "check_opacity.pmm";
            Assert.True(document.Warnings.Length == (isBroken ? 1 : 0), $"{file}: {string.Join('\n', document.Warnings)}");
            Assert.Empty(document.Notes);
            // Two flags and a matrix are not understood; nothing is left behind the end.
            Assert.Equal([64, 2], document.Unknown.Select(u => u.Bytes.Length));
        }

        var scene = PmmFiles.ReadUserFile("scene3.pmm");
        Assert.Equal((1280, 720, 30f), (scene.View.Width, scene.View.Height, scene.View.ViewAngle));
        Assert.Equal(4, scene.Models.Length);
        Assert.Equal("ray.x", Assert.Single(scene.Accessories).Name);
        var ia = scene.Models[0];
        Assert.Equal(("IA", 179, 45, 6, 9), (ia.Name.Text, ia.BoneNames.Length, ia.MorphNames.Length, ia.IkBones.Length, ia.ParentableBones.Length));
        Assert.Equal((179, 45), (ia.Bones.Length, ia.Morphs.Length));
        Assert.Equal(ia.Data!.Bones.Select(b => b.Name), ia.BoneNames.Select(n => n.Text));
        Assert.Equal(new Vector3(-8, 14, -8), scene.Models[2].Bones[0][0].Move);
        Assert.Equal((30, -45f, new Vector3(0, 10, 0)), (scene.Camera[0].ViewAngle, scene.Camera[0].Distance, scene.Camera[0].Position));
        Assert.Equal(new Vector3(0, 0, -45), scene.CameraNow.Eye);
        Assert.Equal((9.8f, 10, -Vector3.UnitY), (scene.GravityNow.Strength, scene.GravityNow.Noise, scene.GravityNow.Direction));
        Assert.Equal((1, 0.01125f), (scene.SelfShadow[0].Mode, scene.SelfShadow[0].Distance));
        Assert.Equal((0, 60f, true, true), (scene.Settings.PhysicsMode, scene.Settings.FrameRate, scene.Settings.HasPhysicsFloor, scene.Settings.IsGroundShadowTransparent));
    }

    /// <summary>Some versions of MMD before 9.32 wrote no frame ranges: the file ends where 9.32 says whether they follow.</summary>
    [Fact]
    public void Pmm_WithoutRanges_IsRead()
    {
        foreach (var path in NewFiles().Take(5))
        {
            var file = File.ReadAllBytes(path);
            var whole = PmmFiles.Read(file);
            var size = 1 + (whole.Settings.Ranges is { } ranges ? 5 * ranges.Length : 0);

            var older = PmmFiles.Read(file[..^size]);

            Assert.Contains("古い版のMMD", Assert.Single(older.Notes));
            Assert.Equal(whole.Warnings, older.Warnings);
            Assert.Equal(whole.Models.Select(m => (m.Number, 3)), older.Settings.Ranges!);
            Assert.Equal(whole.Settings with { Ranges = null }, older.Settings with { Ranges = null, TimelineState = whole.Settings.TimelineState });
            Assert.Equal(whole.CameraNow, older.CameraNow);
            Assert.Throws<FormatException>(() => PmmFiles.Read(file[..^(size + 1)]));
        }
    }

    private static (bool, bool, bool, int, int) PlayPanel(PmmDocument document)
    {
        var settings = document.Settings;
        return (settings.Repeats, settings.StartsAtShownFrame, settings.StaysWhereStopped, settings.PlayFrom, settings.PlayTo);
    }

    /// <summary>move_basic, saved by MMD 9.32 with 12 and 34 and one mark of the panel set, or none.</summary>
    [Theory]
    [InlineData("none", false, false, false)]
    [InlineData("loop", true, false, false)]
    [InlineData("start", false, true, false)]
    [InlineData("stop", false, false, true)]
    public void Pmm_PlayPanel_IsThatOfMmd(string mark, bool repeats, bool starts, bool stays)
    {
        var file = Path.Combine(TestPaths.Require("check:動き"), $"play_{mark}.pmm");
        Assert.SkipUnless(File.Exists(file), $"{file} がありません。");
        Assert.Equal((repeats, starts, stays, 12, 34), PlayPanel(PmmFiles.Read(File.ReadAllBytes(file))));
    }

    /// <summary>MMD 9.32 plays from 開始 to 終了 also without a mark, so the numbers are kept as they are.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Pmm_PlayNumbers_DoNotDependOnTheMarks(bool repeats, bool starts, bool stays)
    {
        var file = PmmFiles.WithPlayPanel(PmmWriter.Write(new Project()), repeats, starts, stays, 12, 3456);
        Assert.Equal((repeats, starts, stays, 12, 3456), PlayPanel(PmmFiles.Read(file)));
    }

    /// <summary>The start values of <see cref="PmmSettings"/> are what MMD saves for a new project.</summary>
    [Fact]
    public void Pmm_StartValues_AreThoseOfMmd()
    {
        var saved = PmmFiles.ReadUserFile("scene1.pmm").Settings;
        var start = new PmmSettings();

        Assert.Equal(start with { TimelineState = default, Ranges = default, PhysicsMode = 0, FirstAccessoryAfterModels = 1 }, saved with { TimelineState = default, Ranges = default });
    }

    [Fact]
    public void Pmm_Samples()
    {
        var small = PmmFiles.ReadUserFile(Kishimen);
        Assert.Equal((1, 3, 28), (small.Version, small.Models.Length, small.Accessories.Length));
        // The counts are those in the file, without the first key of each track.
        Assert.Equal((14, 18), (small.Camera.Length - 1, small.Light.Length - 1));
        var miku = small.Models[2];
        Assert.Equal("初音ミク(メタル服)", miku.Name);
        Assert.Equal((3533, 240, 732), (miku.Bones.Sum(b => b.Length - 1), miku.Morphs.Sum(m => m.Length - 1), miku.LastFrame));
        Assert.True(small.Accessories[1].IsAdditive && !small.Accessories[0].IsAdditive && small.Accessories[0].Now.HasShadow);
        Assert.Equal((2, 9.8f, 1f, true), (small.Settings.PhysicsMode, small.GravityNow.Strength, miku.EdgeSize, miku.HasSelfShadow));
        Assert.True(small.Camera.All(k => k.Follow.IsNone));

        var star = PmmFiles.ReadUserFile(AllStar);
        Assert.Equal((11, 29), (star.Models.Length, star.Accessories.Length));
        Assert.True(star.Camera.All(k => k.Follow.IsNone));

        var following = PmmFiles.ReadUserFile(Following);
        Assert.Equal((9, 29, 4), (following.Models.Length, following.Accessories.Length, following.Camera.Length - 1));
        Assert.Equal((false, false, true, 0, 733), PlayPanel(following));

        foreach (var document in new[] { small, star, following })
        {
            Assert.Empty(document.Warnings);
            Assert.DoesNotContain(document.Unknown, u => u.Where.Contains("末尾"));
            Assert.All(document.Models, m => Assert.NotNull(m.Data));
        }

        // Only the newest contains everything; the others say what they lack.
        Assert.Equal([1, 0, 1], new[] { small, star, following }.Select(d => d.Notes.Length));
    }

    /// <summary>
    /// MMD itself saved these. The leek has one key, so the values of now are those of the key: only place, turn and size stand in another order.
    /// </summary>
    [Fact]
    public void Pmm_SampleAccessory_IsNowWhereItsOnlyKeyPutsIt()
    {
        foreach (var file in new[] { AllStar, Following })
        {
            var leek = PmmFiles.ReadUserFile(file).Accessories.Single(a => a.File.Text.EndsWith("ネギ(右手).vac", StringComparison.Ordinal));
            foreach (var values in new[] { Assert.Single(leek.Keys), leek.Now })
            {
                Assert.Equal((new Vector3(-0.5f, -1, 0), Vector3.Zero, 1f), (values.Position, values.Turn, values.Size));
            }
        }
    }

    [Fact]
    public void Pmm_SampleCamera_FollowsBone()
    {
        var camera = PmmFiles.ReadUserFile(Following).Camera;

        // In the file these are the numbers 0, 2, 4, 1, 3.
        Assert.Equal([0, 129, 130, 294, 295], camera.Select(k => k.Frame));
        Assert.Equal([PmmBoneRef.None, PmmBoneRef.None, new(2, 1), new(2, 1), new(7, 3)], camera.Select(k => k.Follow));
    }

    /// <summary>Another reader, written before this one and for other files, finds the same frames in every track.</summary>
    [Fact]
    public void Pmm_Tracks_AreThoseOfTheOtherReader()
    {
        foreach (var file in NewFiles().Concat(new[] { Kishimen, AllStar, Following }.Select(PmmFiles.UserFile)))
        {
            var bytes = File.ReadAllBytes(file);
            var document = PmmFiles.Read(bytes);
            var expected = PmmTracks.Read(bytes, path => PmmFiles.Model(path) is { } m ? (m.Bones.Length, m.Morphs.Length, m.IkOrder.Length) : default);
            var actual = new Dictionary<string, int[]>();
            void Add(string name, IEnumerable<PmmKey> keys) => actual.Add(name, [.. keys.Select(k => k.Frame)]);
            for (var m = 0; m < document.Models.Length; m++)
            {
                var model = document.Models[m];
                for (var i = 0; i < model.Bones.Length; i++) Add($"{m} bone {i}", model.Bones[i]);
                for (var i = 0; i < model.Morphs.Length; i++) Add($"{m} morph {i}", model.Morphs[i]);
                Add($"{m} display 0", model.Display);
            }

            Add("camera 0", document.Camera);
            Add("light 0", document.Light);
            if (document.Version == 2)
            {
                for (var a = 0; a < document.Accessories.Length; a++) Add($"{a} accessory 0", document.Accessories[a].Keys);
                Add("gravity 0", document.Gravity);
                Add("shadow 0", document.SelfShadow);
            }

            Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
            Assert.All(expected, track => Assert.Equal(track.Value, actual[track.Key]));
        }
    }

    [Fact]
    public void Pmm_Values_AreThoseWritten()
    {
        var project = new Project { Width = 640, Height = 480, Floor = false, Physics = PhysicsNumber.Three };
        project.Models.Add(PmmFiles.DollAt(@"C:\a\one.pmx"));
        var model = PmmFiles.DollAt(@"C:\a\two.pmx", number: 5);
        project.Models.Add(model);
        var turn = Quaternion.CreateFromYawPitchRoll(1, 0.5f, 0.2f);
        model.Bone("子", new BoneKey(40, Vector3.One, Quaternion.Identity), new BoneKey(20, new Vector3(1, 2, 3), turn)
        {
            X = new Curve(1, 2, 3, 4), Y = new Curve(5, 6, 7, 8), Z = new Curve(9, 10, 11, 12), R = new Curve(13, 14, 15, 16), PhysicsOff = true,
        });
        model.Morph("怒り", new MorphKey(30, 0.25f));
        model.Display(50, visible: false, ikOff: ["足ＩＫ"], (null, new Parent(0, 1)), ("足ＩＫ", new Parent(0, 2)));
        project.Camera.Add(new CameraKey(10, -20, new Vector3(1, 2, 3), new Vector3(4, 5, 6))
        {
            Follow = new Parent(5, 1), Perspective = false, ViewAngle = 77, L = new Curve(21, 22, 23, 24), V = new Curve(31, 32, 33, 34),
        });
        project.Light.Add(new LightKey(11, new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX));
        project.Gravity.Add(new GravityKey(12, 3, Vector3.UnitZ));
        var accessory = new ProjectAccessory(@"C:\a\hat.x");
        accessory.Keys.Add(new AccessoryKey(0, new Vector3(1, 2, 3), new Vector3(4, 5, 6), 7) { Visible = false, Transparency = 33, Parent = new Parent(5, 2) });
        project.Accessories.Add(accessory);

        var document = PmmFiles.Read(PmmWriter.Write(project), _ => PmmFiles.Doll);

        Assert.Empty(document.Warnings);
        Assert.Equal((640, 480, 3, false), (document.View.Width, document.View.Height, document.Settings.PhysicsMode, document.Settings.HasPhysicsFloor));
        var read = document.Models[1];
        Assert.Equal((5, "人形", @"C:\a\two.pmx", 50, 2), (read.Number, read.Name.Text, read.File.Text, read.LastFrame, read.DrawOrder));
        Assert.Same(read, document.FindModel(5));
        Assert.Null(document.FindModel(1));
        Assert.Equal([0, 20, 40], read.Bones[1].Select(k => k.Frame));
        var key = read.Bones[1][1];
        Assert.Equal((new Vector3(1, 2, 3), turn, true), (key.Move, key.Turn, key.IsPhysicsOff));
        Assert.Equal(new KeyCurve(1, 2, 3, 4), KeyCurves.Of(key, BoneCurve.X));
        Assert.Equal(new KeyCurve(5, 6, 7, 8), KeyCurves.Of(key, BoneCurve.Y));
        Assert.Equal(new KeyCurve(9, 10, 11, 12), KeyCurves.Of(key, BoneCurve.Z));
        Assert.Equal(new KeyCurve(13, 14, 15, 16), KeyCurves.Of(key, BoneCurve.Rotation));
        Assert.Equal((30, 0.25f), (read.Morphs[1][1].Frame, read.Morphs[1][1].Weight));
        var display = read.Display[1];
        Assert.False(display.IsVisible || display.Ik[0]);
        Assert.Equal([-1, 0, 2], read.ParentableBones);
        Assert.Equal([new PmmBoneRef(0, 1), PmmBoneRef.None, new PmmBoneRef(0, 2)], display.Parents);
        var camera = document.Camera[1];
        Assert.Equal((10, -20f, new Vector3(1, 2, 3), new Vector3(4, 5, 6)), (camera.Frame, camera.Distance, camera.Position, camera.Angle));
        Assert.Equal((new PmmBoneRef(5, 1), true, 77), (camera.Follow, camera.IsPerspectiveOff, camera.ViewAngle));
        Assert.Equal(new KeyCurve(21, 22, 23, 24), KeyCurves.Of(camera, CameraCurve.Distance));
        Assert.Equal(new KeyCurve(31, 32, 33, 34), KeyCurves.Of(camera, CameraCurve.ViewAngle));
        Assert.Equal((11, new Vector3(0.1f, 0.2f, 0.3f), Vector3.UnitX), (document.Light[1].Frame, document.Light[1].Color, document.Light[1].Direction));
        Assert.Equal((12, 3f, Vector3.UnitZ), (document.Gravity[1].Frame, document.Gravity[1].Strength, document.Gravity[1].Direction));
        var hat = Assert.Single(document.Accessories);
        var first = Assert.Single(hat.Keys);
        Assert.Equal(("hat.x", @"C:\a\hat.x"), (hat.Name.Text, hat.File.Text));
        Assert.Equal((false, 33, new PmmBoneRef(5, 2), new Vector3(1, 2, 3), new Vector3(4, 5, 6), 7f), (first.IsVisible, first.Transparency, first.Parent, first.Position, first.Turn, first.Size));
        Assert.Equal(first, hat.Now);
    }

    /// <summary>Three keys of the bone 子 at 1111, 2222 and 3333, one of the bone 親 at 4444.</summary>
    private static byte[] WithKeys()
    {
        var project = new Project();
        var model = PmmFiles.DollAt(@"C:\doll.pmx");
        project.Models.Add(model);
        BoneKey Key(int frame) => new(frame, Vector3.Zero, Quaternion.Identity);
        model.Bone("子", Key(111111), Key(222222), Key(333333));
        model.Bone("親", Key(444444));
        return PmmWriter.Write(project);
    }

    /// <summary>
    /// Projects of tools/motions that MMD opened and saved again. It leaves old text behind the end of three empty paths, and changes nothing else.
    /// </summary>
    [Theory]
    [InlineData("move_basic")]
    [InlineData("camera")]
    [InlineData("physics_2")]
    public void Pmm_SavedAgainByMmd_SaysTheSame(string name)
    {
        var again = Path.GetFullPath(Path.Combine(TestPaths.Require("check:"), "..", "PMM調べ", $"mmd_resaved_{name}.pmm"));
        Assert.SkipUnless(File.Exists(again), $"{again} がありません。");
        var (ours, byMmd) = (File.ReadAllBytes(ProjectFiles.PathOf(name)), File.ReadAllBytes(again));
        Assert.Equal((ours.Length, false), (byMmd.Length, ours.AsSpan().SequenceEqual(byMmd)));

        // A model that nobody has changed is its own original, so JSON would never come to an end there. Everything else of a model is in it: that is counted.
        string[]? ofModel = null;
        var types = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                type =>
                {
                    if (type.Type == typeof(ModelData))
                    {
                        type.Properties.Remove(type.Properties.Single(p => p.Name == nameof(ModelData.Original)));
                        ofModel = [.. type.Properties.Select(p => p.Name)];
                    }
                },
            },
        };
        var options = new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, IncludeFields = true, TypeInfoResolver = types };
        byte[] Everything(byte[] file)
        {
            var document = PmmFiles.Read(file);
            Assert.NotEmpty(document.Models);
            Assert.All(document.Models, model => Assert.True(model.Data is null || ReferenceEquals(model.Data, model.Data.Original)));
            return JsonSerializer.SerializeToUtf8Bytes(document, options);
        }

        Assert.True(Everything(ours).AsSpan().SequenceEqual(Everything(byMmd)));
        Assert.Equal(typeof(ModelData).GetProperties().Select(p => p.Name).Where(p => p != nameof(ModelData.Original)).Order(), ofModel!.Order());
    }

    // The bones have the first keys 0 to 2; 親 goes on with 3, 子 with 4, 5 and 6.
    [Theory]
    [InlineData(4, "輪")]
    [InlineData(5, "輪")]
    [InlineData(3, null)]
    [InlineData(1, "範囲")]
    [InlineData(7, "範囲")]
    [InlineData(-1, "範囲")]
    [InlineData(int.MaxValue, "範囲")]
    [InlineData(int.MinValue, "範囲")]
    public void Pmm_LoopInKeys_Ends(int next, string? reason)
    {
        var file = WithKeys();
        PmmFiles.Put(file, PmmFiles.KeyAt(file, 222222) + 8, next);

        var document = PmmFiles.Read(file, _ => PmmFiles.Doll);

        // Number 3 belongs to 親 already.
        Assert.Equal([0, 111111, 222222], document.Models[0].Bones[1].Select(k => k.Frame));
        Assert.Equal([0, 444444], document.Models[0].Bones[0].Select(k => k.Frame));
        var warning = Assert.Single(document.Warnings);
        Assert.Contains("人形", warning);
        Assert.Contains("子", warning);
        Assert.Contains("222222", warning);
        Assert.Contains(reason ?? "ほかの", warning);
    }

    [Fact]
    public void Pmm_KeysGoingBack_AreCut()
    {
        var file = WithKeys();
        PmmFiles.Put(file, PmmFiles.KeyAt(file, 333333), 222222);

        var document = PmmFiles.Read(file, _ => PmmFiles.Doll);

        Assert.Equal([0, 111111, 222222], document.Models[0].Bones[1].Select(k => k.Frame));
        Assert.Contains("戻", Assert.Single(document.Warnings));
    }

    /// <summary>All bones lead into one long chain; following it for each of them would take minutes.</summary>
    [Fact]
    public void Pmm_ManyTracksIntoOneChain_IsLinear()
    {
        const int bones = 20000, keys = 100000;
        var data = new ModelData { Name = "多", Bones = [.. Enumerable.Range(0, bones).Select(i => new Bone { Name = $"b{i}" })] };
        var project = new Project();
        var model = new ProjectModel(new ModelInfo(data), @"C:\many.pmx");
        project.Models.Add(model);
        model.Bone("b0", [.. Enumerable.Range(1, keys).Select(i => new BoneKey(i, Vector3.Zero, Quaternion.Identity))]);
        var file = PmmWriter.Write(project);
        // The first keys stand one after the other; every bone gets the "next" of the first.
        byte[] head = [0, 0, 0, 0, 0, 0, 0, 0, .. BitConverter.GetBytes(bones), 20, 20];
        var first = file.AsSpan().IndexOf(head);
        Assert.True(first > 0);
        for (var i = 1; i < bones; i++)
        {
            PmmFiles.Put(file, first + (58 * i) + 8, bones);
        }

        var watch = Stopwatch.StartNew();
        var document = PmmFiles.Read(file, _ => data);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
        Assert.Equal(keys + 1, document.Models[0].Bones[0].Length);
        Assert.InRange(document.Warnings.Length, 2, 300);
    }

    private static void ReadsOrRefuses(byte[] file, Func<string, ModelData?> find, string what)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        try
        {
            PmmFiles.Read(file, find);
        }
        catch (FormatException)
        {
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{what}: {watch.Elapsed}");
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 1_000_000 + (40L * file.Length), $"{what}: {allocated} bytes");
    }

    [Theory]
    [InlineData("scene3.pmm")]
    [InlineData(Kishimen)]
    [InlineData(AllStar)]
    [InlineData(Following)]
    public void Pmm_Truncated_NeverHangs(string name)
    {
        var file = File.ReadAllBytes(PmmFiles.UserFile(name));
        PmmFiles.Read(file);    // loads the models
        for (var i = 0; i < 64; i++)
        {
            ReadsOrRefuses(file[..(int)((long)file.Length * i / 64)], PmmFiles.Model, $"{i}/64");
        }

        // The end of old files, byte by byte.
        for (var length = file.Length - 430; length < file.Length; length += name == "scene3.pmm" ? 1 : 7)
        {
            ReadsOrRefuses(file[..length], PmmFiles.Model, $"{length}");
        }
    }

    [Fact]
    public void Pmm_HugeCount_DoesNotAllocate()
    {
        // Every place in a small project, so also every count.
        var project = new Project();
        project.Models.Add(PmmFiles.DollAt(@"C:\doll.pmx"));
        project.Accessories.Add(new ProjectAccessory(@"C:\hat.x"));
        var original = PmmWriter.Write(project);
        foreach (var value in new[] { int.MaxValue, 0x0FFFFFFF, 100000, -1, int.MinValue })
        {
            for (var at = 24; at < original.Length - 4; at++)
            {
                var file = (byte[])original.Clone();
                PmmFiles.Put(file, at, value);
                ReadsOrRefuses(file, _ => PmmFiles.Doll, $"{value} at {at}");
            }
        }
    }

    [Fact]
    public void Pmm_OldFile_DamagedAnywhere_NeverHangs()
    {
        var original = File.ReadAllBytes(PmmFiles.UserFile(Kishimen));
        PmmFiles.Read(original);
        var random = new Random(1);
        var places = Enumerable.Range(0, 200).Select(_ => random.Next(30, original.Length - 4)).Concat(Enumerable.Range(original.Length - 81, 77));
        foreach (var at in places)
        {
            var file = (byte[])original.Clone();
            PmmFiles.Put(file, at, int.MaxValue);
            ReadsOrRefuses(file, PmmFiles.Model, $"{at}");
        }
    }

    [Fact]
    public void Pmm_OldTailInsideAField_TakesStartValues()
    {
        var file = File.ReadAllBytes(PmmFiles.UserFile(Kishimen));

        // In the middle of gravity: 21 bytes of it, two flags, the distance and three flags are the last 30.
        var document = PmmFiles.Read(file[..^20]);

        Assert.Equal((9.8f, 10, -Vector3.UnitY), (document.GravityNow.Strength, document.GravityNow.Noise, document.GravityNow.Direction));
        Assert.True(document.Models[0].HasSelfShadow);
        Assert.Equal(10, document.Unknown[^1].Bytes.Length);
        Assert.Contains("初期値", Assert.Single(document.Notes));
    }

    [Fact]
    public void Pmm_NumbersThatAreNone_BecomeZero()
    {
        var project = new Project();
        var model = PmmFiles.DollAt(@"C:\doll.pmx");
        project.Models.Add(model);
        model.Bone("子", new BoneKey(10, new Vector3(float.NaN, float.PositiveInfinity, 2), Quaternion.Identity));

        var document = PmmFiles.Read(PmmWriter.Write(project), _ => PmmFiles.Doll);

        Assert.Equal(new Vector3(0, 0, 2), document.Models[0].Bones[1][1].Move);
        Assert.Contains("2 個", Assert.Single(document.Warnings));
    }

    [Fact]
    public void Pmm_ForeignFile_IsRefused()
    {
        Assert.Contains("PMM", Assert.Throws<FormatException>(() => PmmFiles.Read(Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002" + new string(' ', 100)))).Message);
        Assert.Contains("0003", Assert.Throws<FormatException>(() => PmmFiles.Read(Encoding.ASCII.GetBytes("Polygon Movie maker 0003" + new string(' ', 100)))).Message);
        Assert.Throws<FormatException>(() => PmmFiles.Read([]));
    }

    [Fact]
    public void Pmm_OldFile_WithoutModel_NamesTheFile()
    {
        var file = File.ReadAllBytes(PmmFiles.UserFile(AllStar));

        var error = Assert.Throws<FormatException>(() => PmmFiles.Read(file, path => path.Contains("初音ミク") ? null : PmmFiles.Model(path)));

        Assert.Contains(@"G:\MikuMikuDance_v811x64\UserFile\Model\初音ミク.pmd", error.Message);
    }

    /// <summary>With another model of the same name the places of everything after it are wrong; that must be noticed.</summary>
    [Fact]
    public void Pmm_OldFile_WithAnotherModel_IsRefused()
    {
        var file = File.ReadAllBytes(PmmFiles.UserFile(AllStar));
        var other = PmmFiles.Model(@"C:\UserFile\Model\巡音ルカ.pmd");

        var error = Assert.Throws<FormatException>(() => PmmFiles.Read(file, path => path.Contains("初音ミク") ? other : PmmFiles.Model(path)));

        Assert.Contains("初音ミク", error.Message);
    }

    [Fact]
    public void MissingModel_PlaysTheRest()
    {
        var project = new Project();
        var last = PmmFiles.DollAt(@"D:\far\last.pmx");
        project.Models.AddRange([PmmFiles.DollAt(@"D:\far\first.pmx"), PmmFiles.DollAt(@"D:\far\gone.pmx"), last]);
        last.Display(0, true, null, (null, new Parent(1, 0)));
        last.Bone("子", new BoneKey(10, Vector3.One, Quaternion.Identity));
        project.Camera.Add(new CameraKey(0, -45, Vector3.Zero, Vector3.Zero) { Follow = new Parent(1, 2) });
        var hat = new ProjectAccessory(@"D:\far\hat.x");
        hat.Keys.Add(new AccessoryKey(0, Vector3.Zero, Vector3.Zero, 1) { Parent = new Parent(2, 1) });
        project.Accessories.Add(hat);
        var emm = EmmReader.Read(new MemoryStream(PmmWriter.Bytes("""
            [Object]
            Acs1 = D:\far\hat.x
            Pmd2 = D:\far\first.pmx
            Pmd3 = D:\far\gone.pmx
            Pmd4 = D:\far\last.pmx
            """)));

        var document = PmmFiles.Read(PmmWriter.Write(project), path => path.Contains("gone") ? null : PmmFiles.Doll);

        Assert.Equal([false, true, false], document.Models.Select(m => m.Data is null));
        Assert.Contains(@"D:\far\gone.pmx", Assert.Single(document.Warnings));
        Assert.Equal(10, document.Models[2].Bones[1][1].Frame);

        // What hung on the missing model finds the missing model, not its neighbour.
        Assert.Null(document.FindModel(document.Models[2].Display[0].Parents[0].Model)!.Data);
        Assert.Null(document.FindModel(document.Camera[0].Follow.Model)!.Data);
        Assert.Same(document.Models[2], document.FindModel(document.Accessories[0].Now.Parent.Model));
        var warnings = new List<string>();
        var objects = EmmObjects.Match(emm, document, warnings);
        Assert.Empty(warnings);
        Assert.Equal(new ProjectObject(true, 0), objects["Acs1"]);
        Assert.Equal([0, 1, 2], new[] { "Pmd2", "Pmd3", "Pmd4" }.Select(id => objects[id].Index));
    }

    [Fact]
    public void BrokenModel_IsLeftOutLikeAMissingOne()
    {
        var project = new Project();
        project.Models.AddRange([PmmFiles.DollAt(@"C:\a.pmx"), PmmFiles.DollAt(@"C:\b.pmx"), PmmFiles.DollAt(@"C:\a.pmx")]);
        var asked = new List<string>();

        var document = PmmFiles.Read(PmmWriter.Write(project), path =>
        {
            asked.Add(path);
            return path == @"C:\b.pmx" ? throw new FormatException("頂点が変です。") : PmmFiles.Doll;
        });

        Assert.Equal([@"C:\a.pmx", @"C:\b.pmx"], asked);    // each file once
        Assert.Equal([false, true, false], document.Models.Select(m => m.Data is null));
        Assert.Contains("頂点が変です。", Assert.Single(document.Warnings));
    }

    /// <summary>
    /// A hash table of these numbers would put all of them in one place: they differ by the size that .NET chooses for it. The file
    /// is valid, so all of it must be read, and in time.
    /// </summary>
    [Fact]
    public void Pmm_CollidingKeyNumbers_CostNoMore()
    {
        const int keys = 43000, step = 43627, models = 10, size = 4 + 17;
        var project = new Project();
        for (var m = 0; m < models; m++)
        {
            var model = PmmFiles.DollAt($@"C:\{m}.pmx");
            model.Morph("笑い", [.. Enumerable.Range(1, keys).Select(i => new MorphKey((1_000_000 * (m + 1)) + i, 0.5f))]);
            project.Models.Add(model);
        }

        // The first keys are 0 and 1, the others were 2, 3, 4…
        var file = PmmWriter.Write(project);
        static int Number(int key) => 2 + (step * key);
        for (var m = 0; m < models; m++)
        {
            // Only the last frame of a model is in the file a second time.
            var start = PmmFiles.KeyAt(file, (1_000_000 * (m + 1)) + 1) - 4;
            for (var i = 0; i < keys; i++)
            {
                PmmFiles.Put(file, start + (size * i), Number(i));
                PmmFiles.Put(file, start + (size * i) + 12, i == keys - 1 ? 0 : Number(i + 1));
            }
        }

        var watch = Stopwatch.StartNew();
        var document = PmmFiles.Read(file, _ => PmmFiles.Doll);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"{watch.Elapsed}");
        Assert.Empty(document.Warnings);
        Assert.All(document.Models, m => Assert.Equal(keys + 1, m.Morphs[0].Length));
    }

    [Fact]
    public void Pmm_OldFile_CollidingFollowNumbers_CostNoMore()
    {
        const int added = 55000;
        var file = File.ReadAllBytes(PmmFiles.UserFile(Following));
        PmmFiles.Read(file);    // loads the models
        var now = file.Length - 8;
        var count = now - (4 * 12) - 4;
        Assert.Equal(4, BitConverter.ToInt32(file, count));
        var more = new byte[12 * added];
        for (var i = 0; i < added; i++)
        {
            PmmFiles.Put(more, 12 * i, unchecked((int)(75431u * (uint)(i + 1))));
        }

        byte[] all = [.. file[..now], .. more, .. file[now..]];
        PmmFiles.Put(all, count, 4 + added);

        var watch = Stopwatch.StartNew();
        var document = PmmFiles.Read(all);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
        Assert.Equal([PmmBoneRef.None, PmmBoneRef.None, new(2, 1), new(2, 1), new(7, 3)], document.Camera.Select(k => k.Follow));
    }

    [Fact]
    public void Pmm_KeyNumberTwice_TheFirstIsUsed()
    {
        var file = WithKeys();
        PmmFiles.Put(file, PmmFiles.KeyAt(file, 333333) - 4, 5);    // now two keys are number 5, and none is 6

        var document = PmmFiles.Read(file, _ => PmmFiles.Doll);

        Assert.Equal([0, 111111, 222222], document.Models[0].Bones[1].Select(k => k.Frame));
        Assert.Contains(document.Warnings, w => w.Contains("番号 5"));
    }

    /// <summary>The numbers beside the names are places in the files, found with probe.py and v1.py and not with this reader.</summary>
    [Fact]
    public void Pmm_ValuesOfNow_AreTheBytesOfTheFile()
    {
        static Vector3 Vector(byte[] file, int at) => new(BitConverter.ToSingle(file, at), BitConverter.ToSingle(file, at + 4), BitConverter.ToSingle(file, at + 8));
        static void Bones(byte[] file, int at, int size, PmmModel model)
        {
            for (var i = 0; i < model.Now.Bones.Length; i++, at += size)
            {
                var bone = model.Now.Bones[i];
                var turn = Vector(file, at + 12);
                Assert.Equal((Vector(file, at), new Quaternion(turn, BitConverter.ToSingle(file, at + 24))), (bone.Move, bone.Turn));
                Assert.Equal(file[at + size - 1] == 1, bone.IsSelected);
            }
        }

        var sample = File.ReadAllBytes(PmmFiles.UserFile(Kishimen));
        var old = PmmFiles.Read(sample);
        Bones(sample, 20095, 34, old.Models[0]);
        Bones(sample, 24626, 34, old.Models[1]);
        Bones(sample, 255057, 34, old.Models[2]);
        Assert.NotEqual(Vector3.Zero, old.Models[0].Now.Bones[0].Move);
        Assert.Equal((new Vector3(0, 0.078125f, 0.25390625f), new Vector3(-0.5f, -1, 0.5f)), (old.LightNow.Color, old.LightNow.Direction));
        Assert.Equal((new Vector3(0, 12.250001f, 0), new Vector3(0, 0, -38), Vector3.Zero), (old.CameraNow.Position, old.CameraNow.Eye, old.CameraNow.Angle));

        // Someone moved this camera sideways.
        var following = PmmFiles.ReadUserFile(Following).CameraNow;
        Assert.Equal((new Vector3(0, 12.250001f, 0), new Vector3(0.14279999f, 0.37799984f, -48)), (following.Position, following.Eye));

        var saved = File.ReadAllBytes(PmmFiles.UserFile("check_ia.pmm"));
        var ia = PmmFiles.Read(saved);
        Bones(saved, 13599, 31, ia.Models[0]);
        Assert.Equal((new Vector3(0, 9, 2), new Vector3(0, 0, -60), PmmBoneRef.None), (ia.CameraNow.Position, ia.CameraNow.Eye, ia.CameraNow.Follow));
        Assert.Equal((-15.0, 30.0, 0f), (Math.Round(ia.CameraNow.Angle.X * 180 / Math.PI, 3), Math.Round(ia.CameraNow.Angle.Y * 180 / Math.PI, 3), ia.CameraNow.Angle.Z));
        Assert.Equal((new Vector3(0.7f, 0.6f, 0.5f), new Vector3(0.6f, -0.7f, -0.4f)), (ia.LightNow.Color, ia.LightNow.Direction));
        Assert.Equal([1, 2, 3, 4], PmmFiles.ReadUserFile("scene3.pmm").Models.Select(m => m.CalculationOrder));
    }

    /// <summary>All these projects were saved at frame 0 without a change that has no key.</summary>
    [Fact]
    public void Pmm_ValuesOfNow_AreThoseOfTheKeys()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(PmmFiles.Recording, "UserFile"), "*.pmm"))
        {
            var document = PmmFiles.Read(File.ReadAllBytes(file));
            Assert.Equal(0, document.Settings.CurrentFrame);
            Assert.Equal((document.Light[0].Color, document.Light[0].Direction), (document.LightNow.Color, document.LightNow.Direction));
            foreach (var model in document.Models)
            {
                Assert.Equal(model.Bones.Select(b => (b[0].Move, b[0].Turn)), model.Now.Bones.Select(b => (b.Move, b.Turn)));
                Assert.Equal(model.Morphs.Select(m => m[0].Weight), model.Now.Morphs);
                Assert.Equal(model.Display[0].Ik, model.Now.Ik);
                Assert.Equal(model.Panel.SelectedBone, Assert.Single(Enumerable.Range(0, model.Now.Bones.Length), i => model.Now.Bones[i].IsSelected));
            }
        }
    }

    [Fact]
    public void Pmm_OrdersAndFollow_AreNotMixedUp()
    {
        var project = new Project();
        project.Models.Add(new ProjectModel(new ModelInfo(PmmFiles.Doll), @"C:\doll.pmx") { CalculationOrder = 7 });
        project.Camera.Add(new CameraKey(0, -10, Vector3.One, Vector3.UnitX) { Follow = new Parent(0, 2) });

        var document = PmmFiles.Read(PmmWriter.Write(project), _ => PmmFiles.Doll);

        Assert.Equal((1, 7), (document.Models[0].DrawOrder, document.Models[0].CalculationOrder));
        Assert.Equal(new PmmCameraNow(Vector3.One, new Vector3(0, 0, -10), Vector3.UnitX, false, new PmmBoneRef(0, 2)), document.CameraNow);
    }
}
