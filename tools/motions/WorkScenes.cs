using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>
/// The whole work that ends stage 2: アリシア・ソリッド, a dance of two minutes, stage, camera and sound, once drawn by MMD and once by ray-mmd. And small projects for what the older
/// recordings left open. Models and motions are only named by their places.
/// </summary>
internal static class WorkScenes
{
    public const string Work = "alicia", RayWork = "alicia_ray", TickFile = "ticks.wav", FloorFile = "floor.x", BonesFile = "ik_bones.pmd", MaterialsFile = "materials.pmd", Hair = "v4x_hair";

    /// <summary>One in each of five shots of the camera, away from cuts. These are judged.</summary>
    public static readonly int[] WorkImages = [300, 800, 1700, 2430, 3200];

    /// <summary>
    /// In a shot without perspective, recorded as well. ray-mmd keeps the depth as the w of the place, which is 1 everywhere there, so with it nearly everything but the models
    /// is black and the models of the pictures before stay. MMD shows the same.
    /// </summary>
    public const int FlatImage = 990;

    /// <summary>A plain floor, 120 units wide in MMD, which takes ten for each unit of a .x. Not the stage of MMD, whose screen would ask for pictures of the pictures before.</summary>
    private const string Floor = """
        xof 0303txt 0032
        Mesh {
          4;
          -6.0;0.0;-6.0;, -6.0;0.0;6.0;, 6.0;0.0;6.0;, 6.0;0.0;-6.0;;
          2;
          3;0,1,2;, 3;0,2,3;;
          MeshNormals {
            1; 0.0;1.0;0.0;;
            2; 3;0,0,0;, 3;0,0,0;;
          }
          MeshMaterialList {
            1; 2; 0, 0;;
            Material { 0.55;0.5;0.6;1.0;; 5.0; 0.0;0.0;0.0;; 0.25;0.22;0.3;; }
          }
        }
        """;

    /// <summary>Frames of one shot: six seconds.</summary>
    private const int Shot = 180;

    /// <summary>Each shot goes from the first view to the second; the next one begins with a cut on the frame after.</summary>
    private static readonly (View From, View To)[] Shots =
    [
        (new(48, 0, 11, 0, 0, 30), new(38, 1, 11, -5, 10, 30)),
        (new(30, 1, 13, -8, -35, 30), new(30, 1, 13, -8, 35, 30)),
        (new(16, 0, 17, 0, 20, 30), new(12, 2, 17.5f, 5, -15, 30)),
        (new(40, 2, 10, 10, -20, 45), new(28, 1, 12, 5, 20, 45)),
        (new(9, 1, 18, 0, 10, 60), new(20, 1, 13, -10, -10, 25)),
        (new(35, 2, 10, 0, 0, 30, false), new(24, 1, 12, 0, 25, 30, false)),
        (new(26, 1, 5, 15, 30, 40), new(26, 2, 16, -15, -30, 40)),
        (new(60, 0, 12, -25, 0, 20), new(45, 1, 11, -10, 60, 20)),
        (new(22, 1, 11, 0, 160, 35), new(22, 1, 11, 0, 200, 35)),
        (new(34, 1, 10, -5, 0, 50) { Roll = -10 }, new(26, 2, 12, -5, 0, 28) { Roll = 10 }),
    ];

    private static readonly Curve[] Curves = [Curve.Straight, E, F, H];

    /// <param name="Angles">Degrees: up and down, sideways, and to roll.</param>
    private readonly record struct View(float Distance, float X, float Y, float Up, float Side, int Angle, bool Perspective = true)
    {
        public float Roll { get; init; }

        public CameraKey At(int frame, Curve curve) => new(frame, -Distance, new Vector3(X, Y, 0), new Vector3(Radians(Up), Radians(Side), Radians(Roll)))
        {
            X = curve, Y = curve, Z = curve, R = curve, L = curve, V = curve, ViewAngle = Angle, Perspective = Perspective,
        };
    }

    public static (List<TestProject> Projects, List<WorkRecording> Recordings) Create(Folders folders)
    {
        File.WriteAllBytes(Out(TickFile), []);
        File.WriteAllText(Out(FloorFile), Floor.ReplaceLineEndings("\r\n"), System.Text.Encoding.ASCII);
        File.WriteAllBytes(Out(BonesFile), SmallPmd.WriteBones());
        File.WriteAllBytes(Out(MaterialsFile), SmallPmd.WriteMaterials());
        File.WriteAllBytes(Out("rig.pmx"), RigModel.Write());
        List<TestProject> projects = [];
        List<WorkRecording> recordings = [];

        var work = CreateWork(folders, withRay: false);
        File.WriteAllBytes(Out(TickFile), Ticks.Write((work.Project.LastFrame / 30) + 2));
        projects.Add(work);
        projects.Add(CreateWork(folders, withRay: true));
        var (whole, last) = (Out(Work + ".pmm"), work.Project.LastFrame);
        int[][] everything = [[0, last + 1]], pictures = [.. WorkImages.Append(FlatImage).Select(f => new[] { f - 10, f + 1 })];
        recordings.AddRange(
        [
            new(Work, "2分の踊り全体で、ボーン、モーフ、カメラ、照明がMMDと合うか（物理なし）", whole, 2) { ScreenCapture = 0, Ranges = everything, Width = 480, Height = 270, IsTrial = true },
            new(Work + "_pictures", "同じ作品の5枚の絵（エフェクトなし）。ほかに、パースなしの1枚", whole, 1) { ScreenCapture = 0, Ranges = pictures, Images = [.. WorkImages, FlatImage], IsTrial = true },
            new(RayWork, "同じ5枚とパースなしの1枚を、ray-mmdの肌・髪・布の材質で", Out(RayWork + ".pmm"), 1.5) { ScreenCapture = 0, Ranges = pictures, Images = [.. WorkImages, FlatImage], Effects = true },
            new(Work + "_physics", "髪、袖、スカートの揺れ幅（物理あり、2回）", whole, 4) { ScreenCapture = 0, Ranges = everything, Width = 480, Height = 270, Physics = true, Runs = 2 },
            // From frame 0: MMD's readme says that it writes the sound only then. A film from 45 on had none, without a word.
            new(Work + "_sound", "MMDが書き出す動画で、音の始まりが絵の何フレーム目と重なるか", whole, 0.5) { ScreenCapture = 0, Ranges = [[0, 150]], Width = 480, Height = 270, KeepsSound = true },
        ]);

        foreach (var (test, decides) in Looks(folders))
        {
            projects.Add(test);
            recordings.Add(new(test.Name, decides, Out(test.Name + ".pmm"), 0.5) { ScreenCapture = 0, Ranges = [[0, test.Project.LastFrame + 1]], Images = test.Images });
        }

        var bones = CreateBones(folders);
        projects.Add(bones);
        var sample = Path.Combine(folders.Mmd, "UserFile", "サンプル（きしめん).pmm");
        const int capture = 1;    // as in the file
        recordings.InsertRange(recordings.FindIndex(r => r.Name == "look_edge") + 1,
        [
            new(bones.Name, "PMDで、IKの下に付くボーンがどれもIK前の場所に残るか。隠れたボーンだけか、番号の順によるか", Out(bones.Name + ".pmm"), 0.5)
                { ScreenCapture = 0, Ranges = [[0, bones.Project.LastFrame + 1]], Physics = true },
        ]);
        if (folders.V4x is not null)
        {
            var hair = CreateHair(folders);
            projects.Add(hair);
            recordings.Insert(recordings.FindIndex(r => r.Name == bones.Name) + 1,
                new(hair.Name, "髪の8本つなぎのIKで、7本だけが物理で揺れるとき、IKが残りの1本を回すか", Out(hair.Name + ".pmm"), 0.5)
                    { ScreenCapture = 0, Ranges = [[0, hair.Project.LastFrame + 1]], Images = hair.Images, Physics = true });
        }

        recordings.AddRange(
        [
            new("sample1_noaa", "舞台のスクリーンの絵の縮め方（アンチエイリアスなし）", sample, 0.5) { Ranges = [[0, 101]], Images = [20, 100], Antialiasing = false, ScreenCapture = capture },
            new("sample1_framelog", "同じ縮め方を、1枚分の描く命令で", sample, 0.5) { Ranges = [], Antialiasing = false, ScreenCapture = 1, IsFrameLog = true },
            new("sample1_tall", "縦長の画面で、スクリーンに写る「まん中」がどこか", sample, 0.5) { Ranges = [[80, 101]], Images = [100], Width = 720, Height = 1280, ScreenCapture = 2 },
        ]);
        return (projects, recordings);

        string Out(string name) => Path.Combine(folders.Out, name);
    }

    private static TestProject CreateWork(Folders folders, bool withRay)
    {
        var alicia = Folders.Load(folders.AliciaModel);
        AddMotion(alicia, folders.AliciaMotion, int.MaxValue);
        var stage = new ProjectAccessory(Path.Combine(folders.Out, FloorFile)) { Keys = { Project.FirstAccessory with { Shadow = true } } };

        // As in the samples of MMD: with the self shadow, and without shadows on the ground, which would lie in the floor.
        var project = new Project
        {
            Models = { alicia }, Accessories = { stage }, Physics = PhysicsNumber.One, GroundShadow = false, Sound = Path.Combine(folders.Out, TickFile),
        };
        project.Camera.AddRange(Views(alicia.LastFrame));
        project.Light.Add(new LightKey(0, new Vector3(0.6f), Project.FirstLight.Direction));
        var emm = withRay ? AddRay(folders, project, alicia, stage) : null;
        return new TestProject(withRay ? RayWork : Work, project, $"""
            段階2の仕上げの作品{(withRay ? "（ray-mmdの版）" : "")}。フレーム 0～{alicia.LastFrame}（約2分）。
            アリシア・ソリッド（ニコニ立体ちゃん、©dwango）と「2分ループステップ1」、自作の床（{FloorFile}）、自作のカメラ、1秒ごとに鳴る自作の音（{TickFile}）。

            カメラ: 6秒（{Shot}フレーム）ごとに場面が切り替わる。切り替えは隣り合うフレームのキー。6番目と16番目の場面はパースなし。
            音: フレーム 0、30、60…で「ピッ」。10秒ごとは高い音。
            """ + (withRay ? $"""


            MMEffectとray-mmd（記録用の写し）。割り当ては {RayWork}.emm。肌・髪・布の材質は、アリシアの材質ごとに割り当ててある。
            """ : ""), emm, false, [.. WorkImages, FlatImage]);
    }

    private static IEnumerable<CameraKey> Views(int last)
    {
        for (var (start, i) = (0, 0); start <= last; start += Shot, i++)
        {
            var (from, to) = Shots[i % Shots.Length];
            var curve = Curves[i % Curves.Length];
            yield return from.At(start, Curve.Straight);
            if (start < last)
            {
                yield return to.At(Math.Min(start + Shot - 1, last), curve);
            }
        }
    }

    /// <summary>As MMD does when the motion is loaded: every key as it stands in the VMD.</summary>
    /// <param name="last">Later keys are left out.</param>
    /// <param name="skipsOthers">Leaves out what this model does not have or physics moves; else that is an error, as the motion would not be whole.</param>
    internal static void AddMotion(ProjectModel model, string file, int last, bool skipsOthers = false)
    {
        using var stream = File.OpenRead(file);
        var motion = VmdReader.Read(stream);
        if (motion.Warnings.Length > 0)
        {
            throw new FormatException($"「{Path.GetFileName(file)}」: {motion.Warnings[0]}");
        }

        // Keys on bones that physics moves would hide what physics does.
        var swinging = ModelLoader.Load(model.Path).RigidBodies.Where(b => b.Mode != 0 && b.Bone >= 0).Select(b => b.Bone).ToHashSet();
        foreach (var track in motion.Bones)
        {
            var bone = Array.FindIndex(model.Info.Bones, track.Name.Matches);
            if (bone < 0 || swinging.Contains(bone))
            {
                if (skipsOthers)
                {
                    continue;
                }

                throw new FormatException($"「{track.Name.Text}」のキーは使えません（{(bone < 0 ? "モデルにありません" : "物理で動くボーンです")}）。");
            }

            model.Bone(model.Info.Bones[bone], [.. track.Keys.Where(k => k.Frame <= last).Select(k => new BoneKey(k.Frame, k.Move, k.Turn)
            {
                X = Of(KeyCurves.Of(k, BoneCurve.X)), Y = Of(KeyCurves.Of(k, BoneCurve.Y)), Z = Of(KeyCurves.Of(k, BoneCurve.Z)), R = Of(KeyCurves.Of(k, BoneCurve.Rotation)),
                PhysicsOff = k.IsPhysicsOff,
            })]);
        }

        foreach (var track in motion.Morphs.Where(track => !skipsOthers || model.Info.Morphs.Any(track.Name.Matches)))
        {
            model.Morph(model.Info.Morphs.First(track.Name.Matches), [.. track.Keys.Where(k => k.Frame <= last).Select(k => new MorphKey(k.Frame, k.Weight))]);
        }

        static Curve Of(KeyCurve curve) => new(curve.X1, curve.Y1, curve.X2, curve.Y2);
    }

    private static ProjectAccessory Stage(Folders folders) => new(folders.Stage) { Keys = { Project.FirstAccessory with { Shadow = true } } };

    private static string AddRay(Folders folders, Project project, ProjectModel alicia, ProjectAccessory stage)
    {
        var ray = new ProjectAccessory(folders.Ray("ray.x"));
        var sky = Folders.Load(folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.pmx"));
        var controller = Folders.Load(folders.Ray("ray_controller.pmx"));
        project.Accessories.Add(ray);
        project.Models.AddRange([sky, controller]);

        var emm = new Emm(folders.Mmd, project);
        var main = folders.Ray(@"Main\main.fx");
        emm.Main(stage.Path, main);
        emm.Main(alicia.Path, main);
        emm.Main(sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.fx"));
        emm.Main(controller.Path, null);
        emm.Offscreen("EnvLightMap", ray.Path, (sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with lighting.fx")));
        emm.Offscreen("FogMap", ray.Path);
        emm.Offscreen("LightMap", ray.Path);
        var plain = folders.Ray(@"materials\material_2.0.fx");
        emm.Offscreen(
            "MaterialMap", ray.Path, [(stage.Path, plain), (alicia.Path, plain), (sky.Path, folders.Ray(@"materials\material_skybox.fx"))],
            [.. ModelLoader.Load(alicia.Path).Materials.Select((m, i) => (alicia.Path, i, folders.Ray(Substance(m.Name)))).Where(p => p.Item3 != folders.Ray(""))]);
        foreach (var (map, effect) in new[] { ("PSSM1", "PSSM1"), ("PSSM2", "PSSM2"), ("PSSM3", "PSSM3"), ("PSSM4", "PSSM4"), ("SSAOMap", "SSAO visibility 1.0") })
        {
            var file = folders.Ray($@"shadow\{effect}.fx");
            emm.Offscreen(map, ray.Path, (stage.Path, file), (alicia.Path, file), (sky.Path, file));
        }

        return emm.ToString();

        static string Substance(string material) => material switch
        {
            "body" or "hand" or "face" => @"materials\Skin\material_skin.fx",
            "hair" or "maegami" => @"materials\Hair\material_hair.fx",
            "ribbon" or "pants" or "wear" or "scarf" => @"materials\Cloth\material_cloth.fx",
            _ => "",
        };
    }

    /// <summary>One question each about how MMD draws, in the order of worth.</summary>
    private static IEnumerable<(TestProject Test, string Decides)> Looks(Folders folders)
    {
        const string Look = "付属のモデルと舞台。フレーム 0～30（腕が上がり、カメラが寄る）。\n見る点: ";
        var (miku, luka) = (Dancer(folders.Miku, 0), Dancer(folders.Luka, 0));
        var leek = new ProjectAccessory(folders.Negi) { Keys = { new AccessoryKey(0, new Vector3(8, 6, 0), Vector3.Zero, 1) { Shadow = true } } };
        yield return Made("look_shadow", new Project { Models = { miku }, Accessories = { Stage(folders), leek } },
            "「影」を入れたアクセサリ（舞台とネギ）が、地面影も出すか、地面影を受けるか");

        miku = Dancer(folders.Miku, 0);
        yield return Made("look_ground_half", new Project { Models = { miku }, Accessories = { Stage(folders) }, GroundShadowStrength = 0.5f }, "地面影の濃さ 0.5 の計算");

        miku = Dancer(folders.Miku, 0);
        yield return Made("look_ground_solid", new Project { Models = { miku }, Accessories = { Stage(folders) }, GroundShadowTransparent = false }, "地面影の「透明化」を切ったときの色と重なり");

        // From the right front to the left back, as the light goes, so that each throws its shadow on the next one: on, off, on.
        (miku, luka) = (Dancer(folders.Miku, 0, hasSelfShadow: false), Dancer(folders.Luka, 5));
        var neru = Dancer(Path.Combine(folders.Mmd, @"UserFile\Model\亞北ネル.pmd"), -5);
        Step(luka, -5);
        Step(neru, 5);
        yield return Made("look_noself", new Project { Models = { miku, luka, neru }, Accessories = { Stage(folders) }, GroundShadow = false },
            "モデルの「セルフシャドウ」を切ると、影を落とさないのか、受けないのか、両方か（まん中のミクだけ切）", side: -45);

        (miku, luka) = (Dancer(folders.Miku, -8, edge: 0.5f), Dancer(folders.Luka, 0, edge: 2));
        var rig = new ProjectModel(ModelInfo.Load(Path.Combine(folders.Out, "rig.pmx")), Path.Combine(folders.Out, "rig.pmx")) { EdgeSize = 2 };
        rig.Bone("全ての親", Move(0, 17, 0, 0));
        yield return Made("look_edge", new Project { Models = { miku, luka, rig }, EdgeColor = (255, 128, 0) },
            "輪郭線の太さ（ミク0.5、ルカ2、PMXの骨組み2）と、輪郭線の色（255,128,0）がPMDとPMXにどう効くか。3つの数の順");

        (miku, luka) = (Dancer(folders.Miku, 0, isAdditive: true), Dancer(folders.Luka, 3));
        Step(luka, 4);
        yield return Made("look_additive", new Project { Models = { luka, miku }, Accessories = { Stage(folders) }, GroundShadow = false }, "モデルの「加算合成」で、体、輪郭線、影がどう混ざるか（ミクだけ加算）");

        var path = Path.Combine(folders.Out, MaterialsFile);
        var blocks = new Project { Models = { Folders.Load(path) } };
        blocks.Camera.AddRange([new CameraKey(0, -40, new Vector3(0, 4, 0), new Vector3(Radians(-15), 0, 0)), new CameraKey(30, -28, new Vector3(0, 4, 0), new Vector3(Radians(-15), Radians(30), 0))]);
        blocks.Light.Add(new LightKey(0, new Vector3(0.6f), Project.FirstLight.Direction));
        yield return (new TestProject("look_materials", blocks, $"""
            自作のPMD {MaterialsFile}。左から不透明度と輪郭線の印: {string.Join("、", SmallPmd.Blocks.Select(b => $"{b.Opacity}{(b.Edge ? "あり" : "なし")}"))}。
            上の棒が各ブロックの上半分に影を落とし、ブロックの影が後ろの壁に落ちる。
            見る点: 0.98 のとき、影を受けるか、影を落とすか、地面影があるか。輪郭線の印がないと地面影がないか。
            """, Images: [0, 30]), "PMDの材質の不透明度0.98が、セルフシャドウと地面影を切る印か。輪郭線の印が地面影も切るか");

        static (TestProject, string) Made(string name, Project project, string decides, float side = 30)
        {
            project.Camera.AddRange([Project.FirstCamera, new CameraKey(30, -30, new Vector3(0, 12, 0), new Vector3(Radians(-10), Radians(side), 0))]);
            project.Light.Add(new LightKey(0, new Vector3(0.6f), Project.FirstLight.Direction));
            return (new TestProject(name, project, Look + decides + "。", Images: [0, 30]), decides);
        }
    }

    private static ProjectModel Dancer(string path, float x, bool isAdditive = false, float edge = 1, bool hasSelfShadow = true)
    {
        var model = new ProjectModel(ModelInfo.Load(path), path) { IsAdditive = isAdditive, EdgeSize = edge, HasSelfShadow = hasSelfShadow };
        model.Bone("左腕", Turn(0, Vector3.UnitZ, 0), Turn(30, new Vector3(0, 1, 1), 60));
        EffectScenes.Stand(model, x);
        return model;
    }

    /// <summary>Forward or backward, for one that <see cref="Dancer"/> has placed.</summary>
    private static void Step(ProjectModel model, float z)
    {
        foreach (var keys in new[] { "センター", "左足ＩＫ", "右足ＩＫ" }.Select(bone => model.Bones[bone]))
        {
            keys[0] = keys[0] with { Move = keys[0].Move with { Z = z } };
        }
    }

    /// <summary>
    /// The first five seconds of the dance, in which the head turns by nearly 60 degrees within ten frames twice, at 25 and at 140, with hair of which the first link has no body. The model and
    /// the motion stay where they are. The terms of both allow to use them for films and pictures; neither is passed on.
    /// </summary>
    private static TestProject CreateHair(Folders folders)
    {
        const int last = 150;
        var model = Folders.Load(folders.V4xModel);
        AddMotion(model, folders.AliciaMotion, last);
        var project = new Project { Models = { model }, Physics = PhysicsNumber.One, GroundShadow = false };
        project.Camera.Add(new CameraKey(0, -40, new Vector3(0, 12, 0), Vector3.Zero));
        return new TestProject(Hair, project, $"""
            Tda式初音ミクV4X（作者 Tda）と、「2分ループステップ1」の初めの5秒。フレーム 0～{last}。物理あり。
            「右髪ＩＫ」と「左髪ＩＫ」は8本つなぎで、「右髪１」と「左髪１」だけに剛体がない。
            見る点: 物理で揺れるボーンが混じったつなぎを、MMDのIKがどうするか。考えられるのは次の3つ。
            1. つなぎ全体に何もしない（今のFacetStage）。「右髪１」と「左髪１」は、頭に対して回らない（全部の絵で0度）。
            2. 揺れないボーンだけを回す。「右髪１」と「左髪１」は、半分以上の絵で100度より大きく回り（いちばん大きい所で約180度）、髪が頭の所でちぎれる。
            3. 揺れるボーンも含めて全部を回し、そのあと揺れるボーンだけを物理の場所に戻す。「右髪１」と「左髪１」は、ほとんどの絵で1度より小さく回り（大きくて3度ほど）、
               「右髪９」は、「右髪８」について行かず、最大で7ほど離れる。
            髪の先の「右髪９」の場所は、3つのどれかで、大きい所では5以上違う。物理は毎回同じではないので、2枚の絵は目で見るためのもの。決めるのはボーンの記録。
            """, Images: [30, 145]);
    }

    private static TestProject CreateBones(Folders folders)
    {
        var path = Path.Combine(folders.Out, BonesFile);
        var model = Folders.Load(path);
        foreach (var ik in new[] { SmallPmd.FootIk, SmallPmd.SwingingIk })
        {
            model.Bone(ik, Move(0, 0, 0, 0), Move(30, 0, 4, -2), Move(60, 0, 2, 3), Move(90, 0, 0, 0));
        }

        model.Bone(SmallPmd.Shin, Turn(0, Vector3.UnitX, 0), Turn(45, Vector3.UnitX, 20), Turn(90, Vector3.UnitX, 0));
        var project = new Project { Models = { model }, Physics = PhysicsNumber.One };
        return new TestProject("ik_bones", project, $"""
            自作のPMD {BonesFile}。フレーム 0～90。物理あり（右の足だけが揺れる）。
            左の足: 「{SmallPmd.Shin}」（IKのリンク）に付くボーン {string.Join("、", SmallPmd.OnTheLink)}。
            見る点: それぞれが「{SmallPmd.Shin}」と一緒に動くか、IKの前の場所に残るか。
            右の足: 物理で揺れるボーンの下に、同じ足がある。{string.Join("、", SmallPmd.OnTheSwingingLink)}が揺れに付いて行くか。
            """);
    }
}
