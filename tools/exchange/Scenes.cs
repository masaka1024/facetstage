using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;

namespace FacetStage.Exchange;

/// <summary>A project that was made or changed, for the list.</summary>
/// <param name="Content">What is in it, for whoever looks at it in MMD.</param>
/// <param name="ToDo">What is done with it in MMD.</param>
internal sealed record Made(string Name, Studio Studio, string Content, string ToDo);

/// <summary>What a careful user would try, each made with FacetStage's own edits.</summary>
internal static class Scenes
{
    public const string Reopen = "MMDで開き、何もせずに「MMD」フォルダーへ同じ名前で保存する。";

    /// <summary>In 10b a window that stayed open and was cancelled with the next project gave that one the lines of the one before.</summary>
    public const string CloseEffects = "「エフェクト割当」の窓は、次の作品を開く前に必ず閉じる（残したまま次を開いてキャンセルすると、前の割り当てが次の作品に付く）。";

    private const int End = 180;

    private static readonly KeyCurve Linear = new(20, 20, 107, 107);

    /// <summary>A short dance of the bundled Miku that uses each kind of thing at least once.</summary>
    public static Studio Dance(Folders folders)
    {
        var studio = Studio.New(folders.Mmd);
        studio.AddAccessory(folders.Stage);

        // One that goes again, so that numbers and orders have to follow.
        var passing = studio.AddModel(folders.Luka);
        studio.AddModel(folders.Miku);
        studio.Do("モデル削除", d => ModelEdits.RemoveModel(d, passing));
        var luka = studio.AddModel(folders.Luka);
        var miku = studio.Find(folders.Miku);

        // The .vac names a bone of the model that is worked on.
        studio.At(0, miku);
        var negi = studio.AddAccessory(Path.Combine(folders.Mmd, @"UserFile\Accessory\ネギ(右手).vac"));

        for (var beat = 0; beat <= End; beat += 20)
        {
            var side = beat % 40 == 0 ? 1 : -1;
            studio.Pose(miku, beat, "センター", new Vector3(side * 0.8f, beat % 40 == 0 ? 0 : -0.6f, 0));
            studio.Pose(miku, beat, "上半身", degrees: new Vector3(4, side * 12, side * -5));
            studio.Pose(miku, beat, "頭", degrees: new Vector3(-6, side * -14, side * 7));
            studio.Pose(miku, beat, "右腕", degrees: new Vector3(0, 20, 35 + (side * 15)));
            studio.Pose(miku, beat, "左腕", degrees: new Vector3(0, -20, -35 + (side * 15)));
            studio.Pose(miku, beat, "左足ＩＫ", side > 0 ? default : new Vector3(0.5f, 0.8f, -0.4f));
            studio.Face(miku, beat, "あ", beat % 40 == 0 ? 0.1f : 0.9f);
        }

        foreach (var (frame, weight) in new[] { (0, 0f), (57, 0f), (60, 1f), (63, 0f), (End, 0f) })
        {
            studio.Face(miku, frame, "まばたき", weight);
        }

        // Curves: a hard one, one that swings over, and one for the ways alone.
        studio.Curve(miku, "センター", 20, 100, CurveTarget.Y, new KeyCurve(0, 127, 127, 127));
        studio.Curve(miku, "上半身", 40, End, CurveTarget.Rotation, new KeyCurve(64, 0, 64, 127));
        studio.Curve(miku, "頭", 0, 80, CurveTarget.All, new KeyCurve(127, 0, 0, 127));

        // The left leg without its IK for a while.
        studio.Ik(miku, 0, "左足ＩＫ", true);
        studio.Ik(miku, 100, "左足ＩＫ", false);
        studio.Pose(miku, 100, "左足", degrees: new Vector3(-25, 0, 8));
        studio.Pose(miku, 139, "左足", degrees: new Vector3(-10, 0, 0));
        studio.Ik(miku, 140, "左足ＩＫ", true);

        // Luka stands beside, then hangs on Miku's hand and stays where she is, and lets go again.
        foreach (var bone in new[] { "センター", "左足ＩＫ", "右足ＩＫ" })
        {
            studio.Pose(luka, 0, bone, new Vector3(9, 0, 2));
        }

        studio.Hang(luka, 60, "センター", studio.Place(miku, "左手首"), stays: true);
        studio.Hang(luka, 120, "センター", PmmBoneRef.None, stays: true);
        studio.Pose(luka, End, "センター", new Vector3(9, 0, 2));

        studio.Pose(luka, 0, "頭", degrees: new Vector3(0, 25, 5));
        studio.Pose(luka, 40, "頭", degrees: new Vector3(0, -25, -5));
        studio.Pose(luka, 40, "左腕捩", degrees: default);

        // Copied, and put on the other arm.
        studio.Pose(miku, 155, "右ひじ", degrees: default);
        studio.Pose(miku, 165, "右ひじ", degrees: new Vector3(0, 30, 0));
        studio.Mirror(miku, "右ひじ", 155, 165);

        studio.Accessory(negi, 0, a => a with { Size = 1.2f });
        studio.Accessory(negi, 90, a => a with { Transparency = 40, Turn = new Vector3(0.3f, 0, 0) });
        studio.Accessory(negi, 150, a => a with { IsVisible = false, HasShadow = false });

        studio.Camera(0, new Vector3(0, 10, 0), 45, default, 30);
        studio.Camera(60, new Vector3(2, 12, 0), 30, new Vector3(-8, 20, 0), 38);
        studio.CameraFollows(100, studio.Place(miku, "頭"), new Vector3(1, 0, -22));
        studio.CameraIsFree(150, new Vector3(0, 10, 0));
        studio.Camera(End, new Vector3(0, 10, 0), 50, new Vector3(-4, -200, 3), 30);

        studio.Light(0, new Vector3(154, 154, 154), new Vector3(-0.5f, -1, 0.5f));
        studio.Light(End, new Vector3(200, 120, 80), new Vector3(0.6f, -0.8f, 0.3f));
        studio.Shadow(0, 1, 8875);
        studio.Shadow(90, 2, 7000);
        studio.Gravity(0, 9.8f, new Vector3(0, -1, 0));
        studio.Gravity(110, 6, new Vector3(0.4f, -1, 0), noise: 10);

        studio.Do("表示", d => SceneEdits.SetSettings(d, s => s with { EdgeColor = (40, 20, 60), ShowsAxes = false, PhysicsMode = 2 }));
        studio.Do("輪郭線", d => ModelEdits.SetEdgeSize(d, luka, 0.5f));
        studio.Do("描画順", d => ModelEdits.SetDrawOrder(d, [luka, miku]));
        studio.At(0, null);
        return studio;
    }

    /// <summary>The work of stage 2 with ray-mmd, opened and changed so that the numbers of its effects move.</summary>
    public static Studio Ray(Folders folders, string file)
    {
        var studio = Studio.Open(folders.Mmd, file);
        var (alicia, controller) = (studio.Find("Alicia_solid.pmx"), studio.Find("ray_controller.pmx"));
        studio.Pose(alicia, 300, "頭", degrees: new Vector3(-5, 20, 8));
        studio.Pose(alicia, 330, "頭", degrees: new Vector3(5, -20, -8));
        studio.Face(alicia, 300, "あ", 0.6f);
        studio.Curve(alicia, "頭", 300, 330, CurveTarget.Rotation, new KeyCurve(64, 0, 64, 127));
        studio.Face(controller, 0, "SunLight+", 0);
        studio.Face(controller, 300, "SunLight+", 0.25f);
        studio.Light(0, new Vector3(154, 154, 154), new Vector3(-0.5f, -1, 0.5f));
        studio.Light(300, new Vector3(154, 130, 110), new Vector3(0.5f, -0.7f, 0.6f));
        studio.Camera(300, new Vector3(0, 14, 0), 28, new Vector3(-3, 15, 0), 30);

        // Drawn before all others, in the hand: every number in the list of effects moves by one.
        var negi = studio.AddAccessory(folders.Negi);
        studio.Accessory(negi, 0, a => a with { Parent = studio.Place(alicia, "左手首"), Size = 1 });
        int[] order = [negi, .. Enumerable.Range(0, negi).OrderBy(i => studio.Document.Accessories[i].DrawOrder)];
        studio.Do("アクセサリ編集", d => ModelEdits.SetAccessories(d, [.. order.Select(i => (i, d.Accessories[i].Name.Text))], d.Settings.FirstAccessoryAfterModels + 1));

        // And one more model, which is drawn first.
        var miku = studio.AddModel(folders.Miku);
        studio.Pose(miku, 0, "センター", new Vector3(-10, 0, 4));
        int[] models = [miku, .. Enumerable.Range(0, miku).OrderBy(i => studio.Document.Models[i].DrawOrder)];
        studio.Do("モデル描画順", d => ModelEdits.SetDrawOrder(d, models));
        studio.Do("モデル計算順", d => ModelEdits.SetCalculationOrder(d, models));
        studio.Undo();
        studio.Redo();
        studio.At(0, null);
        return studio;
    }

    /// <summary>A film and a picture behind the scene, both elsewhere than where they come to be when they are read, and a board that shows the screen.</summary>
    public static Studio Backdrop(Folders folders)
    {
        var studio = Alone(folders);
        studio.AddAccessory(Path.Combine(Parts, "screen.x"));
        Film(studio, 40, 380, 1.5f);
        studio.Do("背景画像読込", d => BackdropEdits.Load(d, false, Path.Combine(Parts, "grid_4x3.jpg"), 240, 180));
        studio.Do("背景画像位置", d => BackdropEdits.Place(d, false, 900, 30, 1.25f));
        Capture(studio, 3);
        studio.At(0, null);
        return studio;
    }

    public static Studio BackdropHidden(Folders folders)
    {
        var studio = Backdrop(folders);
        studio.Do("背景AVI表示", d => BackdropEdits.Show(d, true, false));
        studio.Do("背景画像位置", d => BackdropEdits.Place(d, false, -60, -40, 0.5f));
        Capture(studio, 1);
        return studio;
    }

    /// <summary>The objects of the recording assign as MME has saved them, with other effects.</summary>
    public static Studio Effects(Folders folders)
    {
        var (studio, parts) = (Studio.Open(folders.Mmd, Path.Combine(OutputOf, @"assign\after.pmm")), Parts);
        var (box, second, miku) = (Id("box.pmd"), Id("box_2.pmd"), Id("初音ミク.pmd"));
        studio.DoEffects("割当", c => EffectEdits.Assign(c, EmmTab.MainName, box, null, Path.Combine(parts, "yellow.fx")));
        studio.DoEffects("割当", c => EffectEdits.Assign(c, EmmTab.MainName, box, 0, Path.Combine(parts, "green.fx")));
        studio.DoEffects("非表示", c => EffectEdits.Hide(c, EmmTab.MainName, second, null, false));
        studio.DoEffects("割当", c => EffectEdits.Assign(c, "MapZ", miku, null, Path.Combine(parts, "red.fx")));
        studio.DoEffects("解除", c => EffectEdits.Remove(c, "MapZ", second, null));
        Film(studio, 160, 90, 3);
        Capture(studio, 3);
        return studio;

        string Id(string file) => EffectEdits.IdOf(studio.Document, new ProjectObject(false, studio.Find(file)));
    }

    /// <summary>A model with an .emd of FacetStage beside it, in a project that says nothing about effects.</summary>
    public static Studio Emd(Folders folders, string output)
    {
        var models = Directory.CreateDirectory(Path.Combine(output, "モデル")).FullName;
        var model = Path.Combine(models, "box_emd.pmd");
        File.Copy(Path.Combine(Parts, "box.pmd"), model, overwrite: true);
        var assigned = Effects(folders);
        assigned.SaveEffects(Path.ChangeExtension(model, ".emd"), EffectEdits.IdOf(assigned.Document, new ProjectObject(false, assigned.Find("box.pmd"))));
        var studio = Studio.New(folders.Mmd);
        studio.At(0, studio.AddModel(model));
        return studio;
    }

    private static string OutputOf => Folders.ForOutput(null).Out;

    /// <summary>Films, pictures, shapes and effects of our own, made for the recordings of stage 4.</summary>
    private static string Parts => Path.Combine(OutputOf, "部品");

    private static void Film(Studio studio, int x, int y, float size)
    {
        studio.Do("背景AVI読込", d => BackdropEdits.Load(d, true, Path.Combine(Parts, "grid30.avi"), 320, 180));
        studio.Do("背景AVI位置", d => BackdropEdits.Place(d, true, x, y, size));
    }

    private static void Capture(Studio studio, int mode) => studio.Do("画面取り込み", d => SceneEdits.SetSettings(d, s => s with { ScreenCapture = mode }));

    /// <summary>The bundled Miku alone, for the motion of the dance.</summary>
    public static Studio Alone(Folders folders)
    {
        var studio = Studio.New(folders.Mmd);
        studio.At(0, studio.AddModel(folders.Miku));
        return studio;
    }

    /// <summary>A model whose IKs are partly off, and a motion that says something about the others alone.</summary>
    public static (Studio Before, VmdData Motion) IkByMotion(Folders folders)
    {
        var studio = Studio.New(folders.Mmd);
        var miku = studio.AddModel(folders.Miku);
        studio.Ik(miku, 0, "左足ＩＫ", false);
        studio.Ik(miku, 0, "左髪ＩＫ", false);
        studio.At(10, miku);
        return (studio, Motion("初音ミク") with
        {
            Bones = [new VmdTrack<VmdBoneKey>(VmdName.ToWrite("頭", VmdName.TrackSize), [Key(0, Studio.Turn(new Vector3(0, 20, 0)))])],
            Display = [Display(0, ("右足ＩＫ", false)), Display(10, ("右髪ＩＫ", false))],
        });
    }

    /// <summary>A bone with one axis, and turns that lie exactly across it, so that no side is the nearer one.</summary>
    public static (Studio Before, VmdData Motion) TurnAcross(Folders folders)
    {
        var studio = Studio.New(folders.Mmd);
        var luka = studio.AddModel(folders.Luka);
        var axis = BoneDrags.OnlyAxis(studio.Document.Models[luka], studio.Bone(luka, "左腕捩")) ?? throw new FormatException("左腕捩に軸がありません。");

        // Not brought to any length: so the products are exactly the same and take each other away.
        var across = new Vector3(-axis.Y, axis.X, 0);
        var other = new Vector3(0, -axis.Z, axis.Y);
        return (studio, Motion("巡音ルカ") with
        {
            Bones = [new VmdTrack<VmdBoneKey>(VmdName.ToWrite("左腕捩", VmdName.TrackSize), [Key(0, With(across)), Key(10, With(-across)), Key(20, With(other)), Key(30, With(-other))])],
        });

        static Quaternion With(Vector3 way) => new(way, MathF.Sqrt(1 - way.LengthSquared()));
    }

    private static VmdData Motion(string model) =>
        new() { ModelName = model, Bones = [], Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [] };

    private static VmdBoneKey Key(int frame, Quaternion turn) => new(frame, Vector3.Zero, turn, KeyCurves.ToVmdBone([Linear, Linear, Linear, Linear], isPhysicsOff: false));

    private static VmdDisplayKey Display(int frame, params (string Name, bool IsOn)[] ik) => new(frame, true, [.. ik.Select(i => new VmdIk(VmdName.ToWrite(i.Name, VmdName.IkSize), i.IsOn))]);
}
