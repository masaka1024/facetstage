using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;
using WrittenProject = FacetStage.Motions.Project;

namespace FacetStage.Tests;

/// <summary>Opening a project with all its files.</summary>
public sealed class ProjectTests
{
    /// <summary>A copy elsewhere is read as if it stood at the place of the project: its files are found there, and that is its name.</summary>
    [Fact]
    public void LoadCopy_HasTheFilesOfTheProject()
    {
        using var folder = new TempFolder();
        using var elsewhere = new TempFolder();
        var path = ProjectPlayTests.Write(folder, "a", effect: "");
        var expected = Project.Load(path, new AssetLocator(PmmFiles.Recording, path));
        var copy = elsewhere.Write("saved.pmm", File.ReadAllBytes(path));
        File.Delete(path);

        var project = Project.LoadCopy(path, copy, Path.ChangeExtension(copy, ".emm"), new AssetLocator(PmmFiles.Recording, path));

        Assert.Equal((path, expected.Models[0].File), (project.File, project.Models[0].File));
        Assert.Empty(project.Warnings);
        Assert.Empty(PmmCompare.Differences(expected.Document, project.Document));

        // A new one has neither files nor a place.
        var document = Edit.ModelEdits.NewProject();
        var created = Project.Create(path, document, new AssetLocator(PmmFiles.Recording, path));
        Assert.Same(document, created.Document);
        Assert.Equal((0, 0, null), (created.Models.Length, created.LastFrame, created.Effects));
    }

    /// <summary>They name files of another PC. All models and accessories are bundled with MMD.</summary>
    [Theory]
    [InlineData("sample1", 3, 28)]
    [InlineData("sample2", 9, 29)]
    [InlineData("sample3", 11, 29)]
    public void Load_Samples(string name, int models, int accessories)
    {
        var project = ProjectFiles.Load(name);

        Assert.Equal((models, accessories), (project.Models.Length, project.Accessories.Length));
        Assert.All(project.Models, m => Assert.True(File.Exists(m.File)));
        Assert.All(project.Accessories, a => Assert.True(a.Data.IsAccessory && File.Exists(a.File)));
        Assert.True(project.LastFrame > 700);
        Assert.DoesNotContain(project.Warnings, w => w.Contains("除きます"));
        TestContext.Current.TestOutputHelper?.WriteLine($"last frame {project.LastFrame}\n{string.Join('\n', project.Warnings)}");
    }

    private static string WriteProject(TempFolder folder, WrittenProject project, string? emm = null)
    {
        if (emm is not null)
        {
            folder.Write("x.emm", PmmWriter.Bytes(emm));
        }

        return folder.Write("x.pmm", PmmWriter.Write(project));
    }

    [Fact]
    public void Load_MissingFiles_AreListed_AndTheRestPlays()
    {
        using var folder = new TempFolder();
        var there = PmmFiles.Recording + @"\UserFile\Model\初音ミク.pmd";
        var miku = new ProjectModel(ModelInfo.Load(there), @"G:\old\UserFile\Model\初音ミク.pmd");
        miku.Bone("センター", new BoneKey(30, new Vector3(3, 0, 0), Quaternion.Identity));
        miku.Display(0);
        miku.Display(10, parents: ("センター", new Parent(0, 1)));
        var written = new WrittenProject { Models = { PmmFiles.DollAt(@"G:\old\doll.pmx"), miku } };
        written.Camera.Add(new CameraKey(0, -45, Vector3.One, Vector3.Zero) { Follow = new Parent(0, 1) });
        written.Accessories.AddRange(
        [
            new FacetStage.Motions.ProjectAccessory(@"G:\old\hat.x"),
            new FacetStage.Motions.ProjectAccessory(@"G:\old\UserFile\Accessory\negi.x") { Keys = { new AccessoryKey(0, Vector3.UnitX, Vector3.Zero, 1) { Parent = new Parent(0, 0) } } },
        ]);
        var path = WriteProject(folder, written, "[Info]\nVersion = 3\n[Object]\nAcs1 = G:\\old\\hat.x\nPmd4 = UserFile\\Model\\初音ミク.pmd\n[Effect]\nPmd4 = gone.fx\n");

        var project = ProjectFiles.Open(path);

        foreach (var missing in new[] { "doll.pmx", "hat.x", "gone.fx" })
        {
            Assert.Contains(project.Warnings, w => w.Contains(missing) && w.Contains("見つかりません"));
        }

        // Positions are those of the document, so that the numbers of the .emm still fit.
        var model = Assert.Single(project.Models);
        Assert.Equal((1, there), (model.Index, model.File));
        Assert.Equal(1, Assert.Single(project.Accessories).Index);
        Assert.Equal(new ProjectObject(false, 1), project.EffectObjects["Pmd4"]);
        Assert.Empty(project.EffectFiles);

        // What hangs on something that is missing stands where it stands without it; the user is told.
        project.Apply(15);
        Assert.Equal(new Vector3(1.5f, 0, 0), model.Model.Moves[Array.FindIndex(model.Model.Data.Bones, b => b.Name == "センター")]);
        Assert.All(model.Model.OutsideParents.ToArray(), p => Assert.True(p.IsNone));
        Assert.Equal(Vector3.One, project.Camera.At(0, BoneWorlds.AtRest).Target);
        Assert.Equal(Vector3.UnitX, project.Accessories[0].At(0, BoneWorlds.AtRest).World.Translation);
        Assert.Equal(3, project.Warnings.Count(w => w.Contains("親") || w.Contains("追従")));
    }

    [Fact]
    public void Load_SoundPictureAndEffects()
    {
        using var folder = new TempFolder();
        var path = WriteProject(folder, new WrittenProject { Accessories = { new FacetStage.Motions.ProjectAccessory(@"G:\old\UserFile\Accessory\negi.x") } },
            "[Info]\nVersion = 3\n[Object]\nAcs1 = UserFile\\Accessory\\negi.x\n[Effect]\nAcs1 = G:\\old\\a.fx\nDefault = none\n[Effect@Map]\nOwner = Acs1\nAcs1 = b.fx\nDefault = b.fx\n");
        folder.Write("a.fx", []);
        folder.Write("b.fx", []);
        var picture = folder.Write("back.bmp", [1]);
        var sound = new byte[44 + 400];
        "RIFF"u8.CopyTo(sound);
        "WAVEfmt "u8.CopyTo(sound.AsSpan(8));
        foreach (var (at, value) in new[] { (16, 16), (20, 0x10001), (24, 100), (28, 200), (32, 0x100002), (40, 400) })
        {
            BinaryPrimitives.WriteInt32LittleEndian(sound.AsSpan(at), value);
        }

        "data"u8.CopyTo(sound.AsSpan(36));
        folder.Write(@"Wave\song.wav", sound);
        folder.Write("noise.wav", [1, 2, 3]);
        Project With(string wav, bool plays, string film)
        {
            var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
            var document = loader.ReadDocument();
            return loader.Build(document with
            {
                Settings = document.Settings with
                {
                    SoundFile = wav, PlaysSound = plays,
                    Picture = new PmmBackground(@"C:\nowhere\back.bmp", 0, 0, 1, true),
                    Film = new PmmBackground(film, 0, 0, 1, film.StartsWith('H')),
                },
            });
        }

        var project = With(@"H:\music\song.wav", true, @"C:\not\shown.avi");
        Assert.Equal(2, project.Sound!.Seconds);
        Assert.Equal((picture, null), (project.Picture, project.Film));
        Assert.Equal(["a.fx", "b.fx"], project.EffectFiles.Values.Select(Path.GetFileName).Order());
        Assert.Equal(Path.Combine(folder.Path, "a.fx"), project.EffectFiles[@"G:\old\a.fx"]);
        Assert.Equal("Map", project.Effects!.Tabs[1].Name);
        Assert.Empty(project.Warnings);

        Assert.Null(With("song.wav", false, "").Sound);
        var broken = With("noise.wav", true, @"H:\dance.avi");
        Assert.Null(broken.Sound);
        Assert.Contains(broken.Warnings, w => w.Contains("noise.wav") && w.Contains("読めません"));
        Assert.Contains(broken.Warnings, w => w.Contains("dance.avi") && w.Contains("見つかりません"));
        Assert.Contains(With("none.wav", true, "").Warnings, w => w.Contains("none.wav") && w.Contains("見つかりません"));
    }

    /// <summary>The user is told of a background that is missing, but not of one that nobody would see. One that is there is known also when it is switched off, as it must not be written over.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Background_ThatIsMissing_IsSaid(bool isThere)
    {
        using var folder = new TempFolder();
        var path = WriteProject(folder, new WrittenProject());
        if (isThere)
        {
            folder.Write("back.bmp", [1]);
            folder.Write("dance.avi", [1]);
        }

        Project With(string picture, bool showsPicture, string film, bool showsFilm, int capture = 0)
        {
            var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
            var document = loader.ReadDocument();
            return loader.Build(document with
            {
                Settings = document.Settings with { Picture = new PmmBackground(picture, 0, 0, 1, showsPicture), Film = new PmmBackground(film, 0, 0, 1, showsFilm), ScreenCapture = capture },
            });
        }

        const string Picture = @"C:\nowhere\back.bmp", Film = @"C:\nowhere\dance.avi";
        string[] both = isThere ? [] : [$"背景の画像のファイル「{Picture}」が見つかりません。背景なしで再生します。", $"背景の動画のファイル「{Film}」が見つかりません。背景なしで再生します。"];
        Assert.Equal(both, With(Picture, true, Film, true).Warnings);
        Assert.Equal(both.Take(1), With(Picture, true, Film, false).Warnings);
        Assert.Equal(both.Skip(1), With(Picture, false, Film, true).Warnings);
        Assert.Empty(With("", true, "", true).Warnings);

        // An accessory may show the film all the same.
        Assert.Equal(both.Skip(1), With(Picture, false, Film, false, capture: 3).Warnings);

        var hidden = With(Picture, false, Film, false);
        Assert.Empty(hidden.Warnings);
        Assert.Equal(isThere ? (Path.Combine(folder.Path, "back.bmp"), Path.Combine(folder.Path, "dance.avi")) : (null, null), (hidden.Picture, hidden.Film));
    }

    /// <summary>Which file it is, what is wrong and what to do, and nothing in the English of .NET; the rest plays.</summary>
    [Theory]
    [InlineData("in use", "別のプログラムが使用中です。そのプログラムを閉じて")]
    [InlineData("no permission", "読む権限がありません。")]
    [InlineData("cut off", "終わって")]
    public void BadFiles_AreSaidInJapanese(string what, string expected)
    {
        using var folder = new TempFolder();
        var written = new WrittenProject { Models = { PmmFiles.DollAt(@"G:\old\doll.pmx") } };
        written.Accessories.AddRange([new FacetStage.Motions.ProjectAccessory(@"G:\old\hat.x"), new FacetStage.Motions.ProjectAccessory(@"G:\old\stick.vac")]);
        var path = WriteProject(folder, written, "[Info]\nVersion = 3\n");
        var files = new[]
        {
            folder.Write("doll.pmx", [.. "PMX "u8, 0, 0]), folder.Write("hat.x", "xof 0303bin 0032\u0001"u8.ToArray()), folder.Write("song.wav", "RIFF"u8.ToArray()), folder.Write("stick.vac", []),
            Path.Combine(folder.Path, "x.emm"),
        };
        var held = new List<IDisposable>();
        try
        {
            foreach (var file in files)
            {
                if (what == "in use")
                {
                    held.Add(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None));
                }
                else if (what == "no permission")
                {
                    held.Add(new Unreadable(file));
                }
            }

            var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
            var document = loader.ReadDocument();
            var warnings = loader.Build(document with { Settings = document.Settings with { SoundFile = "song.wav", PlaysSound = true } }).Warnings;

            TestContext.Current.TestOutputHelper?.WriteLine(string.Join('\n', warnings));
            foreach (var file in what == "cut off" ? files[..3] : files)
            {
                Assert.Contains(warnings, w => w.Contains(Path.GetFileName(file)) && w.Contains(expected));
            }

            Assert.All(warnings, w => Assert.DoesNotMatch("[A-Za-z]+ [a-z]+ [a-z]+", w));
        }
        finally
        {
            held.ForEach(h => h.Dispose());
        }
    }

    /// <summary>What changes the look of the whole picture and of single models gets as far as the renderer, and is no reason for a warning.</summary>
    [Fact]
    public void Settings_OfTheLook_GetToTheRenderer()
    {
        using var folder = new TempFolder();
        var path = WriteProject(folder, new WrittenProject { Models = { new ProjectModel(ModelInfo.Load(PmmFiles.Recording + @"\UserFile\Model\初音ミク.pmd"), @"G:\old\UserFile\Model\初音ミク.pmd") } });
        var loader = new ProjectLoader(path, new AssetLocator(PmmFiles.Recording, path));
        var document = loader.ReadDocument();
        var project = loader.Build(document with
        {
            Settings = document.Settings with { GroundShadowStrength = 0.5f, IsGroundShadowTransparent = false, EdgeColor = (255, 0, 51), ScreenCapture = 0 },
            Models = [document.Models[0] with { EdgeSize = 0.5f, HasSelfShadow = false, IsAdditive = true }],
        });
        var state = new ProjectPlayer(project).Evaluate(0, playing: true);

        Assert.Equal((0.5f, false, new Vector3(1, 0, 0.2f), ScreenCapture.Off), (state.GroundShadowStrength, state.IsGroundShadowTransparent, state.PmdEdgeColor, state.ScreenCapture));
        var model = Assert.Single(state.Objects);
        Assert.Equal((0.5f, false, true), (model.EdgeSize, model.HasSelfShadow, model.IsAdditive));
        Assert.DoesNotContain(project.Warnings, w => w.Contains("設定"));
        var turned = state.With(state.Camera, 1, 1, 0, 0);
        Assert.Equal((0.5f, false, new Vector3(1, 0, 0.2f)), (turned.GroundShadowStrength, turned.IsGroundShadowTransparent, turned.PmdEdgeColor));
    }

    /// <summary>A model file that has changed since the project was saved: the names count, not the positions.</summary>
    [Fact]
    public void Load_OtherModelFile_FindsBonesAndMorphsByName()
    {
        static ModelData Model(params string[] names) => new()
        {
            Bones = [.. names.Select(n => new Bone { Name = n })], Morphs = [new Morph { Name = "笑い" }, new Morph { Name = "怒り" }],
        };
        static PmmBoneKey Key(int frame, float x) => new(frame, new Vector3(x, 0, 0), Quaternion.Identity, [.. Enumerable.Repeat(new byte[] { 20, 20, 107, 107 }, 4).SelectMany(b => b)], false, false);
        var source = PmmFiles.Read(PmmWriter.Write(new WrittenProject { Models = { PmmFiles.DollAt("a.pmx") } }), _ => PmmFiles.Doll).Models[0] with
        {
            BoneNames = ["同じ", "消えた", "同じ", "頭", "?"],
            Bones = [[Key(0, 1)], [Key(0, 2)], [Key(0, 3)], [Key(0, 4)], [Key(0, 5)]],
            MorphNames = ["怒り", "無い"],
            Morphs = [[new PmmMorphKey(0, 0.5f, false)], [new PmmMorphKey(0, 0, false)]],
            IkBones = [3],
            ParentableBones = [],
            Display = [new PmmDisplayKey(0, true, [false], [], false)],
        };
        var warnings = new List<string>();
        // The last name has a letter that Shift_JIS lacks; MMD saves it as a question mark.
        var model = new SceneModel(Model("頭", "同じ", "新しい", "同じ", "\u2665"));

        new ModelMotion(source, model.Data, _ => OutsideParent.None, warnings).Apply(0, model);

        Assert.Equal([4, 1, 0, 3, 5], model.Moves.ToArray().Select(m => m.X));
        Assert.Equal([0, 0.5f], model.Morphs.ToArray());
        Assert.Equal([false, true, true, true, true], model.IkOn.ToArray());
        Assert.Equal(2, warnings.Count);
        Assert.Contains("消えた", warnings[0]);

        // Nobody can be sure that this one was the "?".
        Assert.Contains("「\u2665」は、作品の中の名前だけでは見分けられない", warnings[1]);
    }

    [Fact]
    public void Load_OddSizes_AndDamagedKeys_StillPlay()
    {
        using var folder = new TempFolder();
        var written = new WrittenProject { Width = 0, Height = -5, Models = { }, Camera = { new CameraKey(0, 0, Vector3.Zero, Vector3.Zero) { ViewAngle = 0 }, new CameraKey(9, 0, Vector3.Zero, Vector3.Zero) { ViewAngle = 999 } } };
        var project = ProjectFiles.Open(WriteProject(folder, written));

        Assert.Equal((1280, 720), (project.Width, project.Height));
        foreach (var frame in new[] { 0, 5, 9 })
        {
            var camera = project.Camera.At(frame, BoneWorlds.AtRest).ToCamera(1);
            Assert.InRange(camera.FieldOfView, 0.01f, 3.13f);
        }

        // No turn at all has no direction, and a long one must not enlarge the bone.
        static PmmBoneKey Key(int frame, Quaternion turn) => new(frame, default, turn, [.. new byte[16]], false, false);
        var source = PmmFiles.Read(PmmWriter.Write(new WrittenProject { Models = { PmmFiles.DollAt("a.pmx") } }), _ => PmmFiles.Doll).Models[0] with
        {
            Bones = [[Key(0, default), Key(10, new Quaternion(0, 5, 0, 0))], [], [Key(-5, default)]],
            Display = [],
        };
        var model = new SceneModel(PmmFiles.Doll);
        new ModelMotion(source, PmmFiles.Doll, _ => OutsideParent.None, []).Apply(5, model);
        Assert.All(model.Rotations.ToArray(), r => Assert.Equal(1, r.Length(), 0.00001f));
        Assert.True(model.Visible);
        Assert.Throws<ArgumentException>(() => new ModelMotion(source, PmmFiles.Doll, _ => OutsideParent.None, []).Apply(5, new SceneModel(new ModelData())));
    }

    /// <summary>
    /// The still pictures of stage 1 are recordings of frame 0 of projects that MMD saved: bones, morphs, accessories and the camera,
    /// also a turned one, are compared with them already.
    /// </summary>
    [Theory]
    [InlineData("scene1")]
    [InlineData("scene2")]
    [InlineData("scene2_nosky")]
    [InlineData("scene3")]
    [InlineData("check_ia_near")]
    [InlineData("check_luka")]
    [InlineData("check_stage")]
    [InlineData("check_ray_mat")]
    public void StillPictures_MatchMmd(string scene)
    {
        JsonElement Json(string file) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(TestPaths.Require("reference:"), scene, "run1", file))).RootElement;
        static Matrix4x4 Matrix(JsonElement e)
        {
            var m = new Matrix4x4();
            for (var i = 0; i < 16; i++) m[i / 4, i % 4] = e[i].GetSingle();
            return m;
        }

        static float Difference(Matrix4x4 a, Matrix4x4 b) => Enumerable.Range(0, 16).Max(i => Math.Abs(a[i / 4, i % 4] - b[i / 4, i % 4]));
        var frame = new ProjectMotionLog(ProjectFiles.Open(PmmFiles.UserFile(scene + ".pmm"))).Frame(0);

        var pose = Json("pose.json");
        var models = pose.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(models.Count, frame.Models.Length);
        foreach (var (expected, actual) in models.Zip(frame.Models))
        {
            Assert.Equal(expected.GetProperty("order").GetInt32(), actual.Order);
            Assert.Equal(Path.GetFileName(expected.GetProperty("file").GetString()), Path.GetFileName(actual.Model.File));
            Assert.Equal(expected.GetProperty("bones").EnumerateArray().Select(b => b.GetProperty("name").GetString()), actual.Model.Bones);
            var morphs = expected.GetProperty("morphs").EnumerateArray().ToList();
            Assert.Equal(morphs.Select(m => m.GetProperty("name").GetString()), actual.Model.Morphs);
            Assert.All(expected.GetProperty("bones").EnumerateArray().Zip(actual.Bones), b => Assert.InRange(Difference(Matrix(b.First.GetProperty("world")), b.Second), 0, 0.001f));
            Assert.All(morphs.Zip(actual.Morphs), m => Assert.Equal(m.First.GetProperty("value").GetSingle(), m.Second, 0.0001f));
        }

        var accessories = pose.GetProperty("accessories").EnumerateArray().ToList();
        Assert.Equal(accessories.Count, frame.Accessories.Length);
        foreach (var (expected, actual) in accessories.Zip(frame.Accessories))
        {
            Assert.Equal((expected.GetProperty("order").GetInt32(), true), (actual.Order, actual.Displayed));
            Assert.InRange(Difference(Matrix(expected.GetProperty("world")), actual.World), 0, 0.0001f);
            Assert.Equal(new[] { "x", "y", "z", "rx", "ry", "rz", "si", "tr" }.Select(n => expected.GetProperty(n).GetSingle()), actual.Values);
        }

        // MMD puts turning the camera into the world of what it draws; ours has the same division.
        var matrices = Json("matrices.json");
        var pair = matrices.GetProperty("pairs")[matrices.GetProperty("main").GetProperty("pair").GetInt32()];
        var draw = Json("frame.json").GetProperty("events").EnumerateArray().First(
            e => e.GetProperty("kind").GetString() == "Draw" && e.GetProperty("object").GetInt32() == frame.Models[0].Order
                && e.GetProperty("technic").GetInt32() is 1 or 2);
        Assert.InRange(Difference(Matrix(draw.GetProperty("world")), frame.Camera!.World), 0, 0.0001f);
        Assert.InRange(Difference(Matrix(pair.GetProperty("view")), frame.Camera.View), 0, 0.0001f);
        Assert.InRange(Difference(Matrix(pair.GetProperty("projection")), frame.Camera.Projection), 0, 0.0001f);
    }
}
