using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>The projects from which the recordings of the rest of MMD start.</summary>
internal static class RestScenes
{
    /// <summary>The size of the pictures of "look", in which the lines must be told apart.</summary>
    public const int Wide = 960, High = 540;

    /// <summary>Of all other projects but those of the noise.</summary>
    public const int Width = 480, Height = 270;

    /// <summary>For the films of the noise, of which only the motion counts.</summary>
    public const int SmallWidth = 160, SmallHeight = 90;

    /// <summary>20 seconds.</summary>
    public const int NoiseLast = 600;

    /// <summary>The project of the noise "keys": the noise grows until the first of these frames, then stays, is no longer used from the second one on, and is again from the third.</summary>
    public static readonly (int Frame, int Noise, bool IsUsed)[] NoiseKeys = [(0, 0, true), (240, 100, true), (360, 100, false), (480, 100, true)];

    /// <summary>600 seconds for the eyes.</summary>
    public const int BlinkLast = 18000;

    /// <summary>The support of the pendulum goes to and fro all the time while MMD plays; twice as fast as slow at last. Frame and place.</summary>
    public static readonly (int Frame, float X)[] Pushes = [(0, 0), (15, 0), (20, 4), (50, 4), (55, 0), (85, 0), (90, 4), (120, 4), (125, 0), (180, 0), (185, 4), (215, 4), (220, 0), (300, 0)];

    /// <summary>The frame at which some projects of the lips and eyes stand.</summary>
    public const int Middle = 100;

    /// <summary>The keys of lips before the shift, and one of the eye and one of another mouth that may stay.</summary>
    public static readonly (string Morph, int Frame, float Weight)[] ShiftKeys =
        [("あ", 0, 0.1f), ("あ", 30, 0), ("あ", 33, 1), ("あ", 45, 0.5f), ("あ", 48, 0), ("い", 5, 0.8f), ("ん", 60, 0.6f), ("にやり", 40, 0.7f), ("まばたき", 40, 1), ("まばたき", 43, 0)];

    public const string EditedPmd = @"モデル\edited.pmd", EditedPmx = @"モデル\edited.pmx", Toon = @"モデル\toon_stripes.bmp";

    /// <param name="recipe">The name of the recording.</param>
    /// <param name="folders">Their output folder has the parts and inputs already.</param>
    public static OutputProject[] Create(string recipe, Folders folders)
    {
        var parts = Path.Combine(folders.Out, OutputParts.Folder);
        return recipe switch
        {
            RestRecipes.Look => [LookWires(), LookFloor(), LookStill()],
            RestRecipes.Lips =>
            [
                new("before", Editing(Of(RestParts.Lips)), null, "ブロックが横に並んだモデル「口と目」を編集中。表情1つに、ブロック1つ（左から あいうえおん、▲、にやり、まばたき、笑い、ウィンク、真面目、頬）。表情が大きいほどブロックが上がる。キーはない。フレーム0。"),
                new("before_2", Editing(Of(RestParts.Lips)).At(Middle), null, $"`before.pmm` と同じで、フレーム{Middle}に立つ。"),
                new("before_3", Editing(WithKeys([("あ", 0, 0.3f), ("あ", 35, 0.9f), ("い", 62, 0.7f), ("う", 100, 0.4f), ("あ", 2000, 0.6f), ("にやり", 40, 0.7f), ("まばたき", 40, 1)])), null, "`before.pmm` に、先にキーがある: あ（0、35、2000）、い（62）、う（100）、にやり（40）、まばたき（40）。"),
                new("before_4", Editing(Of(RestParts.LipsTwo)), null, "表情が あ、い、にやり だけのモデル。"),
                new("before_5", Editing(Of(RestParts.Box)), null, "表情が1つもないモデル（箱が並んだ物）。"),
                new("before_6", Editing(EditState.Open(Project(folders.Miku))), null, "初音ミク（「ん」の表情がない）。"),
                new("before_7", Editing(WithKeys(ShiftKeys)), null, $"時間シフトの前の作品。キー: {string.Join("、", ShiftKeys.Select(k => $"{k.Morph}@{k.Frame}"))}。"),
            ],
            RestRecipes.Blink =>
            [
                new("before", Editing(WithEnd(WithKeys([]))), null, $"ブロックが並んだモデル「口と目」を編集中。センターのキーがフレーム0と{BlinkLast}にある（600秒の作品）。フレーム0。"),
                new("before_2", Editing(WithEnd(WithKeys([("まばたき", 0, 0.2f), ("まばたき", 50, 1), ("まばたき", 200, 0.5f), ("笑い", 100, 1), ("ウィンク", 120, 1)]))), null, "目のキーが先にある: まばたき（0、50、200）、笑い（100）、ウィンク（120）。"),
                new("before_3", Editing(Of(RestParts.LipsTwo)), null, "目の表情がないモデル。"),
                new("before_4", Editing(WithEnd(WithKeys([]))).At(Middle), null, $"`before.pmm` と同じで、フレーム{Middle}に立つ。"),
            ],
            RestRecipes.Bodies => [OneOfBodies("before", 0), ManyBodies(), OneOfBodies("before_3", -18)],
            RestRecipes.Noise => [.. RestParts.NoiseLevels.Select((l, i) => Noise(Before(i), l.Name, l.Noise, l.IsUsed))],
            RestRecipes.Rate60 => [Rate()],
            RestRecipes.Kept => [Ratio("before", 480, 270)],
            RestRecipes.Windows or RestRecipes.FullScreen => [Ratio("before", 480, 270), Ratio("before_2", 480, 360), Ratio("before_3", 270, 480)],
            RestRecipes.Extend =>
            [
                new("before", Editing(EditState.Open(Project(InRecipe(EditedPmd)))), null, $"自作のPMD（`{EditedPmd}`）を編集中。体の箱と、右に髪。英語名はない。"),
                new("before_2", Editing(EditState.Open(Project(InRecipe(EditedPmx)))), null, $"自作のPMX（`{EditedPmx}`）を編集中。剛体が並ぶ。"),
                new("before_3", Editing(EditState.Open(Project(folders.Miku))), null, "初音ミク（PMD）を編集中。"),
            ],
            RestRecipes.English => [English()],
            _ => throw new ArgumentException($"「{recipe}」の作品がありません。"),
        };

        string Part(string file) => Path.Combine(parts, file);

        string InRecipe(string file) => Path.Combine(folders.Out, recipe, file);

        static Project Project(params string[] models)
        {
            var project = new Project { Width = Width, Height = Height };
            project.Models.AddRange(models.Select(Folders.Load));
            return project;
        }

        PmmDocument Of(string model) => EditState.Open(Project(Part(model)));

        Project WithKeys((string Morph, int Frame, float Weight)[] keys)
        {
            var project = Project(Part(RestParts.Lips));
            foreach (var morph in keys.GroupBy(k => k.Morph))
            {
                project.Models[0].Morph(morph.Key, [.. morph.Where(k => k.Frame > 0).Select(k => new MorphKey(k.Frame, k.Weight)).Prepend(new MorphKey(0, morph.FirstOrDefault(k => k.Frame == 0).Weight))]);
            }

            return project;
        }

        static Project WithEnd(Project project)
        {
            project.Models[0].Bone("センター", Move(0, 0, 0, 0), Move(BlinkLast, 0, 0, 0));
            return project;
        }

        // Everything that may be drawn as wires: a body with an outline and one without, opaque and not, an accessory, both shadows, a background.
        OutputProject LookWires()
        {
            var project = new Project { Width = Wide, Height = High, Camera = { new CameraKey(0, -55, new Vector3(0, 8, 0), new Vector3(Radians(-12), 0, 0)) } };
            var (miku, box) = (Folders.Load(folders.Miku), Folders.Load(Part(RestParts.Box)));
            miku.Bone("センター", Move(0, -14, 0, 0));
            box.Bone("センター", Move(0, 6, 0, 0));
            project.Models.AddRange([miku, box]);
            var board = new ProjectAccessory(Part(RestParts.RedBoard));
            board.Keys.Add(new AccessoryKey(0, new Vector3(-3, 14, 6), Vector3.Zero, 0.3f) { Shadow = true });
            project.Accessories.Add(board);
            var document = EditState.Open(project);
            document = document with { Settings = document.Settings with { Picture = new PmmBackground(Part(RestParts.Grid), 0, 0, 4, true) } };
            return new("before", document, NoEffects(project), "左に初音ミク、右に箱が6つ（左から、輪郭線あり、なし、あり、なし、あり、なし）、まん中の上に赤い板（アクセサリ）。色の升目の背景。地面影とセルフシャドウがある。");
        }

        OutputProject LookFloor()
        {
            var project = Project(Part(RestParts.Floor));
            var wide = new Project { Width = Wide, Height = High, GroundShadow = false, Camera = { new CameraKey(0, -30, new Vector3(0, 5, 0), new Vector3(Radians(-8), 0, 0)) } };
            wide.Models.AddRange(project.Models);
            wide.Accessories.Add(new ProjectAccessory(Part(RestParts.FloorAccessory)));
            return new("before_2", EditState.Open(wide), NoEffects(wide), "奥へ伸びる市松模様の床が2枚。左はモデル、右はアクセサリで、同じ絵を貼った物。遠くほど細かい。");
        }

        OutputProject LookStill()
        {
            var project = Project(folders.Miku);
            return new("before_3", WithInformation(EditState.Open(project)), NoEffects(project), "初音ミクが立っているだけ。キーはない。情報表示が入っていて、絵の左上にfpsの文字が出る。");
        }

        string NoEffects(Project project) => new Emm(folders.Mmd, project).ToString();

        OutputProject OneOfBodies(string file, float distance)
        {
            var project = new Project { Width = Wide, Height = High, GroundShadow = false };
            project.Models.Add(Folders.Load(Part(RestParts.Bodies)));
            if (distance != 0)
            {
                project.Camera.Add(new CameraKey(0, distance, RestParts.BodyPlace(1, 1), Vector3.Zero));
                return new(file, Editing(EditState.Open(project)), null, "「剛体の見本」のまん中（箱の段）に、カメラを近づけた物。");
            }

            return new(file, Editing(EditState.Open(project)), null,
                "自作のモデル「剛体の見本」を編集中。小さいブロックがボーンの場所。上の3段が球、箱、カプセル、左から ボーン追従、物理演算、物理演算＋位置合せ。下の2段は、グループ1から16の球。左下の土台も剛体。物理は「演算しない」。");
        }

        OutputProject ManyBodies()
        {
            var project = new Project { Width = Wide, Height = High, GroundShadow = false };
            var (bodies, box, pendulum) = (Folders.Load(Part(RestParts.Bodies)), Folders.Load(Part(RestParts.Box)), Folders.Load(Part(RestParts.Pendulum)));
            box.Bone("センター", Move(0, 2, 6, -4));
            pendulum.Bone(SmallPmd.Support, Move(0, 17, 0, 0));
            project.Models.AddRange([bodies, box, pendulum]);
            var board = new ProjectAccessory(Part(RestParts.RedBoard));
            board.Keys.Add(new AccessoryKey(0, new Vector3(-8, 6, -4), Vector3.Zero, 0.25f));
            project.Accessories.Add(board);
            return new("before_2", Editing(EditState.Open(project)), null, "「剛体の見本」の手前に、箱の並んだモデルと、左に赤い板（アクセサリ）。右に、別のモデルの振り子。編集中は「剛体の見本」。");
        }

        OutputProject Noise(string file, string level, int noise, bool isUsed)
        {
            var project = new Project { Width = SmallWidth, Height = SmallHeight, Physics = PhysicsNumber.One, GroundShadow = false };
            project.Models.Add(Folders.Load(Part(RestParts.Noise(level))));
            project.Gravity.Add(Motions.Project.FirstGravity);
            var document = EditState.Open(project);
            var down = -Vector3.UnitY;
            ImmutableArray<PmmGravityKey> keys = level == "keys"
                ? [.. NoiseKeys.Select(k => new PmmGravityKey(k.Frame, k.IsUsed, k.Noise, 9.8f, down, false))]
                : [new PmmGravityKey(0, isUsed, noise, 9.8f, down, false)];
            document = document with { Gravity = keys, GravityNow = new PmmGravityNow(9.8f, keys[0].Noise, down, keys[0].UsesNoise) };
            var what = level switch
            {
                "off" => "重力のノイズは使わない",
                "keys" => $"重力のノイズのキー: {string.Join("、", NoiseKeys.Select(k => $"{k.Frame}で{k.Noise}{(k.IsUsed ? "" : "（使わない）")}"))}",
                _ => $"重力のノイズ {noise}",
            };
            return new(file, document, null, $"上から下がる3つのおもりと、ばねで上下する1つ。物理は「常に演算」。{what}。モデルのファイルは `{RestParts.Noise(level)}`（名前だけが違う同じモデル）。");
        }

        OutputProject Rate()
        {
            var (pendulum, pointer) = (Folders.Load(Part(RestParts.Pendulum)), Folders.Load(Part(RestParts.Pointer)));
            pendulum.Bone(SmallPmd.Support, [.. Pushes.Select(p => Move(p.Frame, p.X, 0, 0))]);
            pointer.Bone(OutputParts.Needle, Move(0, 0, 2, 0), Move(Pushes[^1].Frame, 24, 2, 0));
            var project = new Project { Width = Width, Height = Height, Physics = PhysicsNumber.One, GroundShadow = false, Models = { pendulum, pointer } };
            var document = WithInformation(EditState.Open(project));
            return new("before", document with { Settings = document.Settings with { PlayFrom = 0, PlayTo = Pushes[^1].Frame } }, null,
                $"左右に動く支えの下で揺れるおもりと、下に、フレームとともに右へ動く針。物理は「常に演算」、再生の範囲は0から{Pushes[^1].Frame}。情報表示が入っている。曲はない。");
        }

        OutputProject Ratio(string file, int width, int height)
        {
            var project = new Project { Width = width, Height = height };
            project.Models.Add(Folders.Load(folders.Miku));
            project.Models[0].Bone("センター", Move(0, 0, 0, 0), Move(150, 5, 0, 0));
            var document = WithInformation(EditState.Open(project));

            // The grid fills the output, so its edges show where the picture ends in the window.
            var size = Math.Max(1280f / OutputParts.BmpWidth, 1280f / width * height / OutputParts.BmpHeight);
            return new(file, document with { Settings = document.Settings with { Picture = new PmmBackground(Part(RestParts.Grid), 0, 0, size, true), PlayFrom = 0, PlayTo = 150 } }, null,
                $"出力サイズ {width}x{height}。初音ミクが、フレーム0から150まで、ゆっくり右へ動く。後ろに色の升目。情報表示が入っている。曲はない。");
        }

        OutputProject English()
        {
            var project = Project(Part(RestParts.Lips), Part(RestParts.Box), folders.Miku);
            project.Models[0].Bone("センター", Move(0, -6, 0, 0));
            project.Models[1].Bone("センター", Move(0, 0, 10, 0));
            project.Models[2].Bone("センター", Move(0, 8, 0, 0));
            project.Accessories.Add(new ProjectAccessory(Part(RestParts.RedBoard)));
            return new("before", Editing(EditState.Open(project)), null, "英語名が全部ある自作のPMX「口と目」（編集中）、英語名のない自作のPMD（箱）、初音ミク、赤い板。");
        }
    }

    /// <summary>The other files in the folder of a recording that MMD opens: models that it is to change, with the toon beside them that they are to get.</summary>
    public static IEnumerable<(string Path, byte[] Bytes)> Inputs(string recipe, Folders folders)
    {
        if (recipe != RestRecipes.Extend)
        {
            yield break;
        }

        yield return (EditedPmd, SmallPmd.WriteEdited());
        yield return (EditedPmx, RestParts.WriteNoise());
        yield return (Toon, GridPicture.Bmp(DrawToon()));
    }

    public static bool IsInput(string recipe, string file) => recipe == RestRecipes.Extend && file is EditedPmd or EditedPmx or Toon;

    /// <summary>Stripes of colours that no light makes, from the lit side at the top down.</summary>
    private static Image DrawToon()
    {
        const int size = 32;
        (byte, byte, byte)[] colors = [(255, 255, 0), (0, 255, 0), (0, 255, 255), (255, 0, 255)];
        var rgba = new byte[size * size * 4];
        for (var i = 0; i < size * size; i++)
        {
            (rgba[i * 4], rgba[(i * 4) + 1], rgba[(i * 4) + 2]) = colors[i / size / (size / colors.Length)];
            rgba[(i * 4) + 3] = 255;
        }

        return new Image(size, size, rgba);
    }

    /// <summary>With MMD's own text over the picture, which has the frames in a second.</summary>
    private static PmmDocument WithInformation(PmmDocument document) => document with { Settings = document.Settings with { ShowsInformation = true } };

    private static PmmDocument Editing(PmmDocument document) => document with { View = document.View with { IsEditingCamera = false, SelectedModel = 0 } };

    private static PmmDocument Editing(Project project) => Editing(EditState.Open(project));

    private static string Before(int index) => index == 0 ? "before" : $"before_{index + 1}";
}
