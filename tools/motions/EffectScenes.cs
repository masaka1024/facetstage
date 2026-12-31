using System.Numerics;
using System.Text;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>One project with an effect for each function of MME that no scene of stage 1 uses, and one with ray-mmd's fog and lights.</summary>
internal static class EffectScenes
{
    public const string Folder = "effects";

    /// <summary>Accessories that only carry an effect; each has its own copy of the rectangle, named as the effect.</summary>
    public static readonly string[] Patches =
    [
        "background", "item_x", "item_xyz", "item_si", "item_rxyz", "item_tr", "time_sync", "time_free", "time_elapsed",
        "gif_plain", "gif_fast", "gif_seek", "owner_a", "owner_b", "main_default", "marker",
    ];

    /// <summary>From -1 to 1 in X and Y. Every float needs its decimal point: MMD does not draw a rectangle whose alpha is written "1".</summary>
    internal const string Rectangle = """
        xof 0303txt 0032
        Mesh {
          4;
          -1.0;-1.0;0.0;, -1.0;1.0;0.0;, 1.0;1.0;0.0;, 1.0;-1.0;0.0;;
          2;
          3;0,1,2;, 3;0,2,3;;
          MeshNormals {
            1; 0.0;0.0;-1.0;;
            2; 3;0,0,0;, 3;0,0,0;;
          }
          MeshTextureCoords {
            4; 0.0;1.0;, 0.0;0.0;, 1.0;0.0;, 1.0;1.0;;
          }
          MeshMaterialList {
            1; 2; 0, 0;;
            Material { 0.8;0.8;0.8;1.0;; 5.0; 0.0;0.0;0.0;; 0.4;0.4;0.4;; }
          }
        }
        """;

    /// <summary>Writes the effects and what they use into the folder "effects" of the output folder.</summary>
    public static void WriteFiles(string output)
    {
        var folder = Directory.CreateDirectory(Path.Combine(output, Folder)).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, Folder)))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var name in Patches)
        {
            File.WriteAllText(Path.Combine(folder, name + ".x"), Rectangle, Encoding.ASCII);
        }

        File.WriteAllBytes(Path.Combine(folder, "colors.gif"), Gif.Write(50, [0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00]));
    }

    public static TestProject CreateMisc(Folders folders, string rig)
    {
        var effects = Path.Combine(folders.Out, Folder);
        var miku = Folders.Load(folders.Miku);
        var luka = Folders.Load(folders.Luka);
        var bones = Folders.Load(rig);
        // Shadows fall to the left: side by side in this order, none falls on 初音ミク, who casts none herself.
        bones.Bone("全ての親", Move(0, -17, 0, 0));
        Stand(miku, 0);
        Stand(luka, 17);
        bones.Bone(RigModel.Source, Turn(0, Vector3.UnitY, 0), Turn(300, Vector3.UnitY, 90));

        var project = new Project { Models = { miku, luka, bones } };
        project.Camera.Add(new CameraKey(0, -80, new Vector3(0, 10, 0), Vector3.Zero));
        foreach (var name in Patches)
        {
            var accessory = new ProjectAccessory(Path.Combine(effects, name + ".x"));
            accessory.Keys.AddRange(name switch
            {
                // X, Y and Z wait for the next key, so there is one at each recorded frame that shall show another value.
                "item_x" => [Panel(0, x: 0), Panel(96, x: 0.32f), Panel(156, x: 0.52f), Panel(291, x: 0.97f), Panel(300, x: 1)],
                "item_xyz" => [Panel(0, 0.2f, 0.5f, 0.8f), Panel(300, 0.8f, 0.2f, 0.5f)],
                "item_si" => [Panel(0) with { Size = 0.25f }, Panel(300) with { Size = 0.75f }],
                "item_rxyz" => [Panel(0) with { Turn = new Vector3(Radians(45), Radians(90), Radians(135)) }],
                "item_tr" => [Panel(0) with { Transparency = 0 }, Panel(300) with { Transparency = 80 }],
                "gif_seek" => [Panel(0, x: 0.1f), Panel(96, x: 0.68f), Panel(156, x: 1.04f), Panel(291, x: 1.85f), Panel(300, x: 1.9f)],
                "owner_a" => [Panel(0, 0.25f, 0.75f), Panel(156, 0.5f, 0.75f), Panel(300, 0.75f, 0.75f)],
                "owner_b" => [Panel(0, 1, 0.25f)],
                _ => [Panel(0)],
            });
            project.Accessories.Add(accessory);
        }

        var emm = new Emm(folders.Mmd, project);
        foreach (var accessory in project.Accessories)
        {
            var name = Path.GetFileNameWithoutExtension(accessory.Path);
            emm.Main(accessory.Path, Path.Combine(effects, name == "marker" ? "marker_main.fx" : name + ".fx"));
        }

        emm.Main(miku.Path, Path.Combine(effects, "zplot_none.fx"));
        emm.Main(luka.Path, Path.Combine(effects, "zplot_near.fx"));
        emm.Main(bones.Path, Path.Combine(effects, "edge_shadow.fx"));

        // The four ways to read Offset and Speed, at recorded frames.
        (string Text, Func<double, double> Seconds)[] ways =
            [("(t-0.25)×2", t => (t - 0.25) * 2), ("t×2-0.25", t => (t * 2) - 0.25), ("t×2+0.25", t => (t * 2) + 0.25), ("(t+0.25)×2", t => (t + 0.25) * 2)];
        var fast = string.Join("\n", ways.Select(way => $"      {way.Text,-12}" + string.Join("  ", new[] { 10, 20, 39, 57, 96, 156, 291 }.Select(f =>
            $"{f}:{"赤緑青黄"[(int)Math.Floor(way.Seconds(f / 30.0) / 0.5) & 3]}"))));

        return new TestProject("effects_misc", project, $"""
            MMEffectを有効にして開く。割り当ては effects_misc.emm（同じ名前の.fxも横にある）。フレーム 0～300。
            色は 0～1 の値。画面の下に11枚、上に4枚の四角が並ぶ。

            背景（preprocess）         左の青(0.2,0.2,0.8)から右の緑(0.2,0.8,0.2)へ変わる。白いままなら、呼ばれていないか後で消されている
            下1 X                      赤: 0、フレーム96から0.32、156から0.52、291から0.97、300から1
            下2 XYZ                    (0.2,0.5,0.8)、フレーム300から(0.8,0.2,0.5)
            下3 Si                     赤と緑: 0.25→0.75（同じ値なら黄色系。Siはパネルの10倍）
            下4 Rx Ry Rz               (0.25,0.5,0.75)（45、90、135度をラジアンで受け取り、πで割った値）
            下5 Tr                     不透明なら1: 白→(0.2,0.2,1)。逆の意味なら青→(0.8,0.8,1)
            下6 TIME（SyncInEditMode） 赤: フレーム÷300。止めていても、フレームに合う
            下7 TIME                   緑: 再生中はフレーム÷300。止めている間は時計で進む
            下8 ELAPSEDTIME            青: 1フレーム分の秒×10（30fpsなら0.333）
            下9 ANIMATEDTEXTURE        0.5秒ごとに赤、緑、青、黄（フレーム0、15、30、45で切り替わる）。
                                       0と10は赤、20は緑、39は青、57は黄、96と156は青、291は黄
            下10 同、2倍速で0.25秒遅れ 遅れと速さの掛かる順は、次の表のどれと合うかで読む（t は秒）
            {fast}
            下11 同、SeekVariable      Xの値の秒で選ぶ: 0～57は赤（0.1）、96は緑（0.68）、156は青（1.04）、291は黄（1.85）
            上1 (OffscreenOwner)       (0.25、フレーム156から0.5、300から0.75, 0.75, 1)
            上2 (OffscreenOwner)       (1, 0.25, 1)。上1と同じ中身のエフェクトで、持ち主だけが違う
            上3 main_default           紫(0.6,0,0.8)。marker.x と同じ名前の marker.fx が使われた印。オレンジなら画面の割り当て、黒なら描かれていない
            上4 marker                 オレンジ(1,0.5,0)
            ミク（中央）zplotなし      セルフシャドウの影がまったく無い
            ルカ（右）zplotを手前に    全体が影の色になる
            骨組み（左）EDGECOLOR      輪郭線が(0.1,0.6,0.9)
            骨組み GROUNDSHADOWCOLOR   地面の影が、赤=色の濃さ、緑=アルファ、青=1

            「止めているとき」（effects_misc_stopped）は、フレーム150で止めて2枚、数秒おいて画像を残す（下6は同じ、下7は変わる、下8は描く間隔）。
            オフスクリーンの割り当ては.emmに書いていない（書くとDefaultEffectを調べられない）。
              開いたあと「MMEffect」→「エフェクト割当」で OwnerMapA、OwnerMapB、MainDefaultMap のタブがあり、marker.x に割り当てがあることを確かめる。
            """, emm.ToString(), false, 0, 10, 20, 39, 57, 96, 156, 291);

        static AccessoryKey Panel(int frame, float x = 0, float y = 0, float z = 0) => new(frame, new Vector3(x, y, z), Vector3.Zero, 1);
    }

    public static TestProject CreateRay(Folders folders)
    {
        var ray = new ProjectAccessory(folders.Ray("ray.x"));
        var miku = Folders.Load(folders.Miku);
        var sky = Folders.Load(folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.pmx"));
        var point = Folders.Load(folders.Ray(@"Lighting\PointLight.pmx"));
        var spot = Folders.Load(folders.Ray(@"Lighting\SpotLight.pmx"));
        var ground = Folders.Load(folders.Ray(@"Fog\GroundFog.pmx"));
        var air = Folders.Load(folders.Ray(@"Fog\AtmosphericFog.pmx"));
        var controller = Folders.Load(folders.Ray("ray_controller.pmx"));
        point.Bone("Position", Move(0, -8, 14, -8), Move(60, 8, 14, -8));
        point.Morph("R+", new MorphKey(0, 1));
        spot.Bone("光源位置", Move(0, 10, 20, -10));
        spot.Bone("光源方向", Move(0, -10, -10, 10));
        spot.Morph("B+", new MorphKey(0, 1));
        ground.Morph("Density+", new MorphKey(0, 0), new MorphKey(60, 0.5f));

        var project = new Project { Models = { miku, sky, point, spot, ground, air, controller }, Accessories = { ray } };
        var emm = new Emm(folders.Mmd, project);
        var main = folders.Ray(@"Main\main.fx");
        emm.Main(miku.Path, main);
        emm.Main(sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.fx"));
        emm.Main(point.Path, main);
        emm.Main(spot.Path, main);
        foreach (var hidden in new[] { ground, air, controller })
        {
            emm.Main(hidden.Path, null);
        }

        emm.Offscreen("EnvLightMap", ray.Path, (sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with lighting.fx")));
        emm.Offscreen("FogMap", ray.Path,
            (ground.Path, folders.Ray(@"Fog\GroundFog\ground_fog.fx")), (air.Path, folders.Ray(@"Fog\AtmosphericFog\atmospheric_fog.fx")));
        emm.Offscreen("LightMap", ray.Path,
            (point.Path, folders.Ray(@"Lighting\PointLight\Default\point_lighting.fx")),
            (spot.Path, folders.Ray(@"Lighting\SpotLight\Default\spot_lighting.fx")));
        var light = folders.Ray(@"materials\Emissive\material_lighting.fx");
        emm.Offscreen("MaterialMap", ray.Path,
            (miku.Path, folders.Ray(@"materials\material_2.0.fx")), (sky.Path, folders.Ray(@"materials\material_skybox.fx")), (point.Path, light), (spot.Path, light));
        foreach (var (map, effect) in new[] { ("PSSM1", "PSSM1"), ("PSSM2", "PSSM2"), ("PSSM3", "PSSM3"), ("PSSM4", "PSSM4"), ("SSAOMap", "SSAO visibility 1.0") })
        {
            var file = folders.Ray($@"shadow\{effect}.fx");
            emm.Offscreen(map, ray.Path, (miku.Path, file), (sky.Path, file), (point.Path, file), (spot.Path, file));
        }

        return new TestProject("effects_ray", project, """
            MMEffectとray-mmd（記録用の写しの ray-mmd）。割り当ては effects_ray.emm。フレーム 0～60。

            霧: GroundFog（濃さ Density+ が 0→0.5）と AtmosphericFog。MMDの画面では、どちらのモデルも描かない
            照明: PointLight（赤、左から右へ動く）と SpotLight（青、右手前の上からミクへ）
            開いたとき、足りないファイルの知らせが出ないこと、霧と2色の光が見えることを確かめる。
            """, emm.ToString(), false, 0, 60);
    }

    /// <summary>Moves a PMD model sideways as a whole: the IK bones of its feet hang on nothing.</summary>
    public static void Stand(ProjectModel model, float x)
    {
        foreach (var bone in new[] { "センター", "左足ＩＫ", "右足ＩＫ" })
        {
            model.Bone(bone, Move(0, x, 0, 0));
        }
    }
}
