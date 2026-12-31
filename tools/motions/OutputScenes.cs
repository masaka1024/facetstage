using System.Numerics;
using System.Text;
using FacetStage.Formats;
using FacetStage.Scene;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>A project that MMD opens for a recording.</summary>
/// <param name="File">Without the extension: "before", "before_2" and so on.</param>
/// <param name="Emm">Null for none.</param>
/// <param name="Notes">What one sees after opening it, for the person who records.</param>
internal sealed record OutputProject(string File, PmmDocument Document, string? Emm, string Notes)
{
    public byte[] Write()
    {
        var stream = new MemoryStream();
        Formats.PmmWriter.Write(stream, Document);
        return stream.ToArray();
    }
}

/// <summary>The projects from which the recordings of films, pictures, backgrounds and effects start.</summary>
internal static class OutputScenes
{
    /// <summary>The size of nearly all pictures that MMD writes for them.</summary>
    public const int Width = 480, Height = 270;

    /// <summary>All projects have keys until here.</summary>
    public const int Last = 60;

    /// <summary>The frame that the recording of single pictures begins with, and where the needle stands there without a key.</summary>
    public const int PictureFrame = 30, UnregisteredFrame = 40;

    /// <summary>In the folder of the recording "emd": models that lie beside effects and assignments with their names.</summary>
    public const string Models = "モデル", OnlyFx = "only_fx", OnlyEmd = "only_emd", Both = "both", Neither = "neither";

    public static readonly string[] Named = [OnlyFx, OnlyEmd, Both, Neither];

    /// <summary>The place that nearly all projects give their background, and one that leaves its edges free. As the trial showed, 4 fills the width with a picture 320 wide: the size, X and Y count as in an output 1280 wide, whatever the window is.</summary>
    public static readonly (int X, int Y, float Size) Usual = (0, 0, 4), Small = (0, 0, 2);

    /// <summary>Where the board of "capture3" is in the picture, with a border: left, top, width, height.</summary>
    public static readonly (int Left, int Top, int Width, int Height) Board = (165, 50, 150, 148);

    /// <summary>In places relative to the picture at MMD's own size. The numbers count as in an output 1280 wide, as the recordings showed.</summary>
    /// <param name="Film">X, Y and size.</param>
    /// <param name="Picture">The same.</param>
    public readonly record struct Places((int X, int Y, float Size) Film, (int X, int Y, float Size) Picture);

    public static readonly Places[] Placed =
    [
        new(Usual, Small),
        new((100, 0, 4), (0, 60, 4)),
        new((0, 60, 4), (100, 0, 4)),
        new((-50, -30, 4), (-50, -30, 8)),
        new((100, 60, 2), (100, 60, 2)),
        new((0, 0, 8), (100, 60, 8)),
    ];

    /// <summary>The effects that lie beside the models of "emd", by their paths in the folder of the recording.</summary>
    public static readonly (string Path, string Effect)[] EffectsForEmd =
    [
        ($@"{Models}\{OnlyFx}.fx", "blue"), ($@"{Models}\{Both}.fx", "blue"), ($@"{Models}\beside.fx", "yellow"), ($@"{Models}\below\below.fx", "magenta"),
    ];

    public static readonly string[] ModelsForEmd = [.. Named.Select(n => n + ".pmd").Prepend(OutputParts.Box).Select(f => $@"{Models}\{f}")];

    /// <param name="recipe">The name of the recording.</param>
    /// <param name="folders">Their output folder has the parts already.</param>
    public static OutputProject[] Create(string recipe, Folders folders)
    {
        var parts = Path.Combine(folders.Out, OutputParts.Folder);
        return recipe switch
        {
            OutputRecipes.Film => [FilmProject(0, null)],
            OutputRecipes.Picture => [FilmProject(PictureFrame, UnregisteredFrame)],
            OutputRecipes.Backdrop => [new("before", Backdrop(), null, "背景は何もない（白）。左奥に青い板、右手前に赤い板、まん中の下寄りに小さく初音ミク。地面影がある。")],
            OutputRecipes.BackdropPlace => [.. Placed.Select((p, i) => new OutputProject(
                Before(i), Behind(Nothing(), (Part(OutputParts.Film30.File), p.Film, true), (Part(OutputParts.Bmp), p.Picture, true)), NoEffects(Nothing()),
                $"モデルはない。動画 `{OutputParts.Film30.File}` が X {p.Film.X}、Y {p.Film.Y}、大きさ {Number(p.Film.Size)}、画像 `{OutputParts.Bmp}` が X {p.Picture.X}、Y {p.Picture.Y}、大きさ {Number(p.Picture.Size)}。どちらも表示。"))],
            OutputRecipes.BackdropTime => [.. new[] { OutputParts.Film24, OutputParts.Film60, OutputParts.FilmShort }.Select((f, i) => new OutputProject(
                Before(i), Behind(WithPointer(), (Part(f.File), Usual, true), null), NoEffects(WithPointer()), $"背景の動画は `{f.File}`（毎秒{f.Rate}枚、{f.Count}枚、{f.Width}x{f.Height}）。下に指針。"))],
            OutputRecipes.Capture3 =>
            [
                new("before", ScreenBoard((Part(OutputParts.Film30.File), Usual, true), (Part(OutputParts.Bmp), Usual, false)), NoEffects(BoardProject()), "背景の動画が表示、背景の画像は読んであるが非表示。まん中に、画面を映す板。取り込みはモード3。"),
            ],
            OutputRecipes.Capture3None =>
            [
                new("before", ScreenBoard(null, (Part(OutputParts.Bmp), Usual, true)), null, "背景の動画がない。背景の画像が表示。取り込みはモード3。"),
            ],
            OutputRecipes.BackdropRay => [Ray("before", hasSky: true), Ray("before_2", hasSky: false)],
            OutputRecipes.BackdropMouse =>
            [
                new("before", Behind(Nothing(), (Part(OutputParts.Film30.File), Usual, true), (Part(OutputParts.Bmp), Small, true)), NoEffects(Nothing()), "モデルはない。動画と画像がどちらも表示されている。"),
            ],
            OutputRecipes.AssignLook or OutputRecipes.Assign => [Assign()],
            OutputRecipes.Emd => [Emd()],
            OutputRecipes.EmdBeside => EmdBeside(),
            _ => throw new ArgumentException($"「{recipe}」の作品がありません。"),
        };

        string Part(string file) => Path.Combine(parts, file);

        string Effect(string name) => Part(name + ".fx");

        static Project Nothing() => new() { Width = Width, Height = Height };

        // For a project that may be opened after one with assignments: MME need not keep anything of that.
        string NoEffects(Project project) => new Emm(folders.Mmd, project).ToString();

        // Accessories for numbers in the picture, a weight that swings and a needle that shows the frame.
        OutputProject FilmProject(int frame, int? unregistered)
        {
            var pendulum = Folders.Load(Part(OutputParts.Pendulum));
            pendulum.Bone(SmallPmd.Support, [.. OutputParts.Pushes.Select(p => Move(p.Frame, p.X, 0, 0))]);
            var project = WithPointer(pendulum, sound: Part(OutputParts.Sound));
            project.Accessories.AddRange(OutputParts.TimeCodes.Select(name => new ProjectAccessory(Part(name + ".x"))));
            var emm = new Emm(folders.Mmd, project);
            foreach (var name in OutputParts.TimeCodes)
            {
                emm.Main(Part(name + ".x"), Effect(name));
            }

            var document = EditState.Open(project).At(frame);
            if (unregistered is { } shown)
            {
                document = document.With(document.Models.Length - 1, m => m.Pose(OutputParts.Needle, new Vector3(shown * OutputParts.PointerStep, 0, 0), Vector3.UnitY, 0));
            }

            return new("before", document, emm.ToString(),
                "絵の上に、白黒の帯が4本（数を色で書いた物。エフェクトが効いていないと出ない）。右に揺れるおもり、下に指針。背景は白。"
                + (unregistered is null ? "" : $"指針は、フレーム{frame}の場所（まん中の印）ではなく、登録していない場所（フレーム{unregistered}に当たる、右寄り）にある。"));
        }

        Project WithPointer(ProjectModel? first = null, string? sound = null)
        {
            var pointer = Folders.Load(Part(OutputParts.Pointer));
            pointer.Bone(OutputParts.Needle, Move(0, 0, 0, 0), Move(Last, Last * OutputParts.PointerStep, 0, 0));
            var project = new Project { Width = Width, Height = Height, Physics = first is null ? PhysicsNumber.Off : PhysicsNumber.One, GroundShadow = false, Sound = sound };
            project.Models.AddRange(first is null ? [pointer] : [first, pointer]);
            project.Camera.Add(new CameraKey(0, -45, new Vector3(0, 7, 0), Vector3.Zero));
            return project;
        }

        PmmDocument Backdrop()
        {
            var project = new Project
            {
                Width = Width, Height = Height, Models = { Folders.Load(folders.Miku) },
                Accessories =
                {
                    new ProjectAccessory(Part(OutputParts.BlueBoard)) { Keys = { new AccessoryKey(0, new Vector3(-9, 4, 5), Vector3.Zero, 0.3f) } },
                    new ProjectAccessory(Part(OutputParts.RedBoard)) { Keys = { new AccessoryKey(0, new Vector3(9, 4, -5), Vector3.Zero, 0.3f) } },
                },
            };
            project.Camera.Add(Far());
            return EditState.Open(project);
        }

        // Everything in the lower part, so that the upper bar code of the background stays free.
        CameraKey Far() => new(0, -90, new Vector3(0, 15, 0), Vector3.Zero);

        PmmDocument ScreenBoard((string, (int, int, float), bool)? film, (string, (int, int, float), bool)? picture)
        {
            var document = Behind(BoardProject(), film, picture);
            return document with { Settings = document.Settings with { ScreenCapture = 3 } };
        }

        Project BoardProject()
        {
            var project = WithPointer();
            project.Accessories.Add(new ProjectAccessory(Part(OutputParts.Screen)) { Keys = { new AccessoryKey(0, new Vector3(0, 8, 0), Vector3.Zero, 0.6f) { Shadow = true } } });
            return project;
        }

        OutputProject Ray(string file, bool hasSky)
        {
            var (ray, miku, sky, controller) = (new ProjectAccessory(folders.Ray("ray.x")), Folders.Load(folders.Miku), Folders.Load(folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.pmx")), Folders.Load(folders.Ray("ray_controller.pmx")));
            var project = new Project { Width = Width, Height = Height, Accessories = { ray } };
            project.Camera.Add(Far());
            project.Models.AddRange(hasSky ? [miku, sky, controller] : [miku, controller]);
            var emm = new Emm(folders.Mmd, project);
            emm.Main(miku.Path, folders.Ray(@"Main\main.fx"));
            emm.Main(controller.Path, null);
            List<(string, string)> materials = [(miku.Path, folders.Ray(@"materials\material_2.0.fx"))];
            if (hasSky)
            {
                emm.Main(sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.fx"));
                emm.Offscreen("EnvLightMap", ray.Path, (sky.Path, folders.Ray(@"Skybox\Sky Hemisphere\Sky with lighting.fx")));
                materials.Add((sky.Path, folders.Ray(@"materials\material_skybox.fx")));
            }
            else
            {
                emm.Offscreen("EnvLightMap", ray.Path);
            }

            emm.Offscreen("FogMap", ray.Path);
            emm.Offscreen("LightMap", ray.Path);
            emm.Offscreen("MaterialMap", ray.Path, [.. materials]);
            foreach (var (map, effect) in new[] { ("PSSM1", "PSSM1"), ("PSSM2", "PSSM2"), ("PSSM3", "PSSM3"), ("PSSM4", "PSSM4"), ("SSAOMap", "SSAO visibility 1.0") })
            {
                var shadow = folders.Ray($@"shadow\{effect}.fx");
                emm.Offscreen(map, ray.Path, [.. (hasSky ? new[] { miku.Path, sky.Path } : [miku.Path]).Select(p => (p, shadow))]);
            }

            return new(file, Behind(project, (Part(OutputParts.Film30.File), Usual, true), (Part(OutputParts.Bmp), Small, true)), emm.ToString(),
                $"ray-mmdで描いた初音ミク。空のモデルが{(hasSky ? "ある" : "ない")}。背景の動画と画像は、どちらも表示の印が付いている（見えるかどうかが問い）。");
        }

        Project Boxes(params string[] models)
        {
            var project = new Project { Width = Width, Height = Height, GroundShadow = false };
            project.Models.AddRange(models.Select(Folders.Load));
            project.Camera.Add(new CameraKey(0, -75, new Vector3(0, 7, 0), new Vector3(Radians(-15), 0, 0)));
            return project;
        }

        OutputProject Assign()
        {
            var (box, second) = (Part(OutputParts.Box), Part(OutputParts.BoxAgain));
            var project = Boxes(box, second, folders.Miku);
            project.Models[0].Bone("センター", Move(0, -16, 0, 0));
            project.Models[1].Bone("センター", Move(0, -16, 9, 0));
            project.Accessories.AddRange(OutputParts.Tabs.Select(name => new ProjectAccessory(Part(name + ".x"))));
            var emm = new Emm(folders.Mmd, project);
            foreach (var name in OutputParts.Tabs)
            {
                emm.Main(Part(name + ".x"), Effect(name));
            }

            // Nothing is said about the offscreen targets, so that MME fills them in by itself.
            return new("before", EditState.Open(project), emm.ToString(),
                $"箱が並んだモデルが上下に2つ（下が `{OutputParts.Box}`、上がその写し `{OutputParts.BoxAgain}`）と、右に初音ミク。左上と右上に、オフスクリーンの絵を見せる四角。割当の窓にはタブが、本画面のほかに3つある（MapZ、MapM、MapA）。");
        }

        // The models of both recordings of .emd files lie in the folder of the first.
        string InEmd(string file) => Path.Combine(folders.Out, OutputRecipes.Emd, Models, file);

        OutputProject Emd()
        {
            var main = Boxes(InEmd(OutputParts.Box), folders.Ray(@"Skybox\Sky Hemisphere\Sky with box.pmx"));
            main.Accessories.Add(new ProjectAccessory(Part("tabs_first.x")));
            var emm = new Emm(folders.Mmd, main);
            emm.Main(Part("tabs_first.x"), Effect("tabs_first"));
            return new("before", EditState.Open(main), emm.ToString(), $"箱が並んだモデル（この記録の `{Models}\\{OutputParts.Box}`）と、ray-mmdの空のモデル、アクセサリ `tabs_first.x`。");
        }

        OutputProject[] EmdBeside()
        {
            string Model(string name) => InEmd(name + ".pmd");
            var empty = Boxes();
            var named = Boxes([.. Named.Select(Model)]);
            foreach (var (i, model) in named.Models.Index())
            {
                model.Bone("センター", Move(0, 0, -6 + (6 * i), 0));
            }

            var none = new Emm(folders.Mmd, named);
            foreach (var name in Named)
            {
                none.Main(Model(name), Effect("magenta"));
            }

            return
            [
                new("before", EditState.Open(named), null, $"箱が並んだモデルが上下に4つ（下から {string.Join("、", Named.Select(n => $"`{n}`"))}）。`.emm` はない。"),
                new("before_2", EditState.Open(empty), new Emm(folders.Mmd, empty).ToString().Replace("Default = none", $"Default = {Effect("red")}", StringComparison.Ordinal), "何もない作品。割当の窓の (default) の行は `red.fx`。"),
                new("before_3", EditState.Open(named), none.ToString(), "`before.pmm` と同じ。`.emm` があり、4つとも `magenta.fx`。"),
            ];
        }
    }

    /// <summary>The other files in the folder of a recording that MMD opens, by their paths there.</summary>
    public static IEnumerable<(string Path, byte[] Bytes)> Inputs(string recipe, Folders folders)
    {
        if (recipe != OutputRecipes.Emd)
        {
            yield break;
        }

        foreach (var path in ModelsForEmd)
        {
            yield return (path, SmallPmd.WriteMaterials());
        }

        var parts = Path.Combine(folders.Out, OutputParts.Folder);
        var lines = File.ReadAllText(Path.Combine(parts, "color.fxsub"));
        foreach (var (path, color) in EffectsForEmd)
        {
            // Whole in one file, as they lie in other folders than the part.
            yield return (path, Encoding.ASCII.GetBytes(File.ReadAllText(Path.Combine(parts, color + ".fx")).Replace("#include \"color.fxsub\"", lines, StringComparison.Ordinal)));
        }
    }

    private static string Before(int index) => index == 0 ? "before" : $"before_{index + 1}";

    private static string Number(float value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <param name="film">File; X, Y and size; whether it is shown. Null for none.</param>
    private static PmmDocument Behind(Project project, (string File, (int X, int Y, float Size) Place, bool IsShown)? film, (string File, (int X, int Y, float Size) Place, bool IsShown)? picture)
    {
        var document = EditState.Open(project);
        return document with { Settings = document.Settings with { Film = Of(film), Picture = Of(picture) } };

        // Without a file as MMD's own writer of new projects has it.
        static PmmBackground Of((string File, (int X, int Y, float Size) Place, bool IsShown)? from) =>
            from is { } b ? new PmmBackground(b.File, b.Place.X, b.Place.Y, b.Place.Size, b.IsShown) : new PmmBackground("", 0, 0, 0, false);
    }
}
