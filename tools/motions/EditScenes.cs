using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>A project from which recordings of MMD's editing start. Several recordings share one, as each costs a recording without an edit too.</summary>
/// <param name="Notes">What stands where, and why, for the person who reads a recording.</param>
/// <param name="Inputs">Other files that a recording with this project opens, by their names.</param>
internal sealed record EditScene(string Name, PmmDocument Document, string Notes, params (string Name, byte[] Bytes)[] Inputs)
{
    public byte[] Write()
    {
        var stream = new MemoryStream();
        Formats.PmmWriter.Write(stream, Document);
        return stream.ToArray();
    }
}

/// <summary>
/// The projects. No key has the values or the curves of another one, or MMD's own ones, so that each is known again in the file that MMD saves;
/// where a key has special values on purpose, the notes say so.
/// </summary>
internal static class EditScenes
{
    public const string Bones = "bones", Batch = "batch", Stage = "stage", Models = "models", Names = "names", Twist = "twist", Mouse = "mouse", Empty = "empty";
    public const string OtherMotion = "別のモデルの動き.vmd", DisplayFirst = "表示が先の動き.vmd", OwnPose = "試しのポーズ.vpd", OwnNames = "自作の切り方.vmd";

    /// <param name="names">Where <see cref="NamesModel"/> is.</param>
    public static List<EditScene> Create(Folders folders, string names) =>
    [
        CreateBones(folders), CreateBatch(folders), CreateModels(folders), CreateTwist(folders), CreateNames(names), CreateMouse(folders), CreateEmpty(), CreateStage(folders),
    ];

    /// <summary>Gives each key values of its own.</summary>
    private sealed class Values
    {
        private int _count;

        public BoneKey[] Turns(params int[] frames) => [.. frames.Select(f => Next(f, false))];

        public BoneKey[] Moves(params int[] frames) => [.. frames.Select(f => Next(f, true))];

        /// <summary>The values as given, only the curves are of their own.</summary>
        public BoneKey[] Curved(params BoneKey[] keys) => [.. keys.Select(k => k with { X = Curve(++_count, 0), Y = Curve(_count, 1), Z = Curve(_count, 2), R = Curve(_count, 3) })];

        public CameraKey Camera(int frame, Parent? follow = null)
        {
            var n = ++_count;
            return new CameraKey(frame, -40 - (0.7f * n), new Vector3(1 + (0.3f * n), 9 + (0.2f * n), -2 - (0.1f * n)), new Vector3(0.05f + (0.01f * n), -0.3f + (0.02f * n), 0.02f * n))
            {
                Follow = follow ?? Parent.None, ViewAngle = 25 + n,
                X = Curve(n, 0), Y = Curve(n, 1), Z = Curve(n, 2), R = Curve(n, 3), L = Curve(n, 4), V = Curve(n, 5),
            };
        }

        public LightKey Light(int frame)
        {
            var n = ++_count;
            return new LightKey(frame, new Vector3(100 + n, 130 + n, 170 + n) / 256, new Vector3(-0.3f - (0.01f * n), -0.8f, 0.4f + (0.01f * n)));
        }

        public SelfShadowKey Shadow(int frame, byte mode) => new(frame, mode, 0.02f + (0.001f * ++_count));

        public GravityKey Gravity(int frame) => new(frame, 5 + (0.1f * ++_count), new Vector3(0.1f * _count, -1, 0.05f * _count));

        public AccessoryKey Accessory(int frame, Parent? parent = null)
        {
            var n = ++_count;
            return new AccessoryKey(frame, new Vector3(2 + (0.3f * n), 5 + (0.2f * n), -1 - (0.1f * n)), new Vector3(0.2f + (0.03f * n), 0.4f + (0.02f * n), -0.1f - (0.01f * n)), 1.2f + (0.05f * n))
            {
                Transparency = 10 + n, Parent = parent ?? Parent.None,
            };
        }

        private BoneKey Next(int frame, bool moves)
        {
            var n = ++_count;
            return new BoneKey(frame, moves ? new Vector3(0.5f + (0.05f * n), 0.3f + (0.03f * n), -0.4f - (0.02f * n)) : Vector3.Zero, Around(new Vector3(1, 0.2f + (0.05f * (n % 13)), -0.3f), 8 + (0.5f * n)))
            {
                X = Curve(n, 0), Y = Curve(n, 1), Z = Curve(n, 2), R = Curve(n, 3),
            };
        }

        private static Curve Curve(int n, int axis) =>
            new((byte)(5 + (((n * 7) + (axis * 31)) % 100)), (byte)(3 + (((n * 11) + (axis * 17)) % 110)), (byte)(20 + (((n * 13) + (axis * 23)) % 100)), (byte)(9 + (((n * 5) + (axis * 41)) % 110)));
    }

    private static EditScene CreateBones(Folders folders)
    {
        var v = new Values();
        var miku = Folders.Load(folders.Miku);
        miku.Bone("センター", v.Moves(0, 10, 30));
        miku.Bone("上半身", v.Turns(0, 10, 17));
        miku.Bone("首", v.Turns(0, 17, 30, 60));
        miku.Bone("頭", v.Turns(0, 12, 30, 52));
        miku.Bone("左腕", v.Turns(0, 10, 40, 57));
        miku.Bone("右腕", v.Turns(0, 40, 50));
        miku.Bone("左ひじ", v.Turns(0, 39, 41));
        miku.Bone("右ひじ", v.Turns(0, 10, 50));
        miku.Bone("左人指１", v.Turns(15, 79, 80, 81, 89, 90, 91));
        miku.Bone("左人指２", v.Turns(59, 60, 61));
        miku.Bone("左髪１", v.Turns(0, 15, 30));
        miku.Bone("左肩", v.Turns(10, 13, 17, 43));
        miku.Bone("下半身", v.Turns(0, 10, 17, 20, 24));
        miku.Bone("左足", v.Turns(0, 1, 15));
        miku.Bone("右髪ＩＫ", v.Moves(0, 10));
        miku.Bone("左足ＩＫ", v.Moves(0, 10, 60));
        miku.Bone("右足ＩＫ", v.Moves(0, 20));
        miku.Morph("真面目", new MorphKey(12, 0.7f), new MorphKey(20, 0.3f));
        miku.Morph("まばたき", new MorphKey(0, 0.1f), new MorphKey(10, 0.35f), new MorphKey(40, 0.6f));
        miku.Morph("あ", new MorphKey(10, 0.2f), new MorphKey(30, 0.9f), new MorphKey(50, 0.45f));
        miku.Morph("う", new MorphKey(12, 0.55f), new MorphKey(60, 0.15f));
        miku.Morph("い", [.. new[] { 79, 80, 81, 89, 90, 91 }.Select((f, i) => new MorphKey(f, 0.11f + (0.05f * i)))]);
        miku.Morph("にこり", new MorphKey(0, 0.24f), new MorphKey(1, 0.34f), new MorphKey(5, 0.44f));
        miku.Morph("お", new MorphKey(59, 0.42f), new MorphKey(60, 0.52f), new MorphKey(61, 0.62f));
        miku.Display(0);
        miku.Display(1, ikOff: ["右つま先ＩＫ"]);
        miku.Display(10, ikOff: ["左足ＩＫ"]);
        miku.Display(30);
        miku.Display(50, ikOff: ["左つま先ＩＫ"]);
        miku.Display(80, ikOff: ["右髪ＩＫ"]);
        miku.Display(90, ikOff: ["左髪ＩＫ"]);

        var luka = Folders.Load(folders.Luka);
        luka.Bone("センター", v.Curved(Move(0, 12, 0.5f, 1), Move(30, 13, 0.7f, 2)));
        luka.Bone("頭", v.Turns(0, 40, 52));
        luka.Bone("左腕", v.Turns(0, 10));
        luka.Morph("あ", new MorphKey(40, 0.33f));

        var document = EditState.Open(new Project { Models = { miku, luka } }).At(40).With(0, m => m
            .SelectBone("センター", 0, 10).SelectBone("首", 17).SelectBone("頭", 12).SelectBone("左腕", 10).SelectBone("左肩", 10, 17).SelectBone("右ひじ", 10).SelectBone("左足ＩＫ", 10).SelectBone("右髪ＩＫ", 10)
            .SelectMorph("まばたき", 10).SelectMorph("う", 12).SelectMorph("真面目", 12)
            .Choose("センター", "首", "頭", "左腕", "左ひじ", "左足ＩＫ", "左髪１")
            .Pose("センター", new Vector3(1.5f, -0.75f, 2.25f), Vector3.UnitY, 21).Pose("頭", Vector3.Zero, Vector3.UnitX, 17).Pose("左腕", Vector3.Zero, Vector3.UnitZ, 33)
            .Pose("左ひじ", Vector3.Zero, Vector3.UnitY, 41).Pose("左足ＩＫ", new Vector3(0.4f, 1.2f, -1.6f), Vector3.UnitX, -13)
            .Pose("右腕", Vector3.Zero, Vector3.UnitZ, -27).Pose("右ひじ", Vector3.Zero, Vector3.UnitY, -36)
            .Pose("左髪１", Vector3.Zero, Vector3.UnitX, 11, isMarked: false)
            .Pose("あ", 0.77f).Pose("い", 0.66f).Pose("まばたき", 0.88f).Pose("困る", 0.25f)
            .Ik("右足ＩＫ", false).ShowMorph("あ").ShowMorph("まばたき").ShowMorph("困る").Open("ＩＫ", "体(上)", "体(下)"));
        document = document.With(0, m => m with { Display = m.Display.Selected(10) });
        return new EditScene(Bones, Editing(document), """
            0番 初音ミク、1番 巡音ルカ。物理は「演算しない」。フレーム40に立つ。どのキーも曲線は線形でなく、値も1つずつ違う。

            フレーム40で登録したときの立場（選択中のボーン）:
            - センター: 最後のキー（30）より後。変えてある。移動と回転
            - 頭: キー30と52の間。変えてある
            - 首: キー30と60の間。変えていない（途中の値のまま）
            - 左腕: 40に既にキーがある（曲線つき、後ろにも57がある）。変えてある
            - 左ひじ: すぐ前（39）とすぐ後（41）にキーがある。変えてある
            - 左足ＩＫ: 10と60の間。変えてある
            - 左髪１: 物理のある骨。変えてあるが、「未登録の変更」と思われる旗は立てていない
            選んでいないが変えてあるボーン: 右腕（40にキーがある）、右ひじ（間）

            選択中のキーのうち、フレーム0はセンターだけ。それを外して40へ貼ると、一番前（10）から数えるなら 10→40、12→42、17→47。そのままのフレームを足すなら 50、52、57。
              左腕の40、まばたきの40には、前からキーがある。左肩は40と47に入り、間の43に前からのキーがある（消えるなら、貼ると範囲が空になる）。
            0を外さずに貼ると 0→40、10→50、12→52、17→57。頭の52、右ひじの50、表示の50には、前からキーがある。反転すると右腕の50にも。
            下半身は、10と17を7つ右へ動かすと17と24へ行く。24と、間の20には選んでいないキーがある。
            フレーム1のキー（フレーム0の列を消したときのため）: 左足、にこり、表示（右つま先ＩＫオフ）。どれも0にもキーがある。
            別のモデル（ルカ）に無い物: 右髪ＩＫ、真面目。
            列の挿入と削除のための塊: フレーム59～61、79～81、89～91（左人指１、左人指２、い、お、表示の80と90）。
            """);
    }

    private static EditScene CreateBatch(Folders folders)
    {
        var v = new Values();
        var miku = Folders.Load(folders.Miku);
        (string Bone, int After)[] single = [("左親指１", 1), ("左親指２", 2), ("左人指１", 3), ("左人指２", 5), ("左人指３", 6), ("左中指１", 7), ("左中指２", 10), ("左中指３", 20)];
        foreach (var (bone, after) in single)
        {
            miku.Bone(bone, v.Turns(0, 10 + after));
        }

        int[] row = [.. Enumerable.Range(10, 11), 30];
        miku.Bone("頭", v.Turns([0, .. row, 36]));
        miku.Bone("首", v.Turns(0, 10, 15, 20, 25, 30, 33, 37));
        miku.Morph("あ", new MorphKey(11, 0.21f), new MorphKey(12, 0.32f), new MorphKey(13, 0.43f), new MorphKey(15, 0.54f), new MorphKey(34, 0.65f));
        miku.Display(0);
        miku.Display(10, ikOff: ["左足ＩＫ"]);
        miku.Display(13, ikOff: ["右足ＩＫ"]);
        miku.Display(16, ikOff: ["左つま先ＩＫ"]);

        // How far off the straight line may a key be that is needless?
        var x = Vector3.UnitX;
        miku.Bone("左足", Turn(100, x, 5), Turn(110, x, 15), Turn(120, x, 25));
        miku.Bone("右足", Turn(100, x, 5), Turn(110, x, 15.01f), Turn(120, x, 25));
        miku.Bone("左ひざ", Turn(100, x, 5), Turn(110, x, 15.1f), Turn(120, x, 25));
        miku.Bone("右ひざ", Turn(100, x, 5), Turn(110, x, 16), Turn(120, x, 25));
        miku.Bone("左足ＩＫ", Move(100, 0.25f, 1, 2), Move(110, 0.5f, 1.5f, 3), Move(120, 0.75f, 2, 4));
        miku.Bone("右足ＩＫ", Move(100, 0.25f, 1, 2), Move(110, 0.501f, 1.5f, 3), Move(120, 0.75f, 2, 4));
        miku.Bone("左つま先ＩＫ", Move(100, 0.25f, 1, 2), Move(110, 0.51f, 1.5f, 3), Move(120, 0.75f, 2, 4));
        miku.Bone("右つま先ＩＫ", Move(100, 0.25f, 1, 2), Move(110, 0.6f, 1.5f, 3), Move(120, 0.75f, 2, 4));
        miku.Bone("左肩", v.Curved(Turn(100, x, 12), Turn(110, x, 12), Turn(120, x, 12)));
        miku.Bone("右肩", Turn(100, x, 5), Turn(110, x, 15) with { R = C }, Turn(120, x, 25) with { R = C });
        miku.Bone("左腕", Turn(100, x, 9), Turn(105, x, 9), Turn(110, x, 9), Turn(115, x, 9), Turn(120, x, 9), Turn(130, x, 19));
        miku.Bone("右腕", Turn(100, x, 9), Turn(130, x, 19), Turn(150, x, 19));
        miku.Bone("センター", v.Curved(Move(0, 0.5f, 1.5f, 2.5f), Move(100, 0.5f, 1.5f, 2.5f)));
        miku.Morph("まばたき", new MorphKey(100, 0.2f), new MorphKey(110, 0.3f), new MorphKey(120, 0.4f));
        miku.Morph("笑い", new MorphKey(100, 0.2f), new MorphKey(110, 0.301f), new MorphKey(120, 0.4f));
        miku.Morph("はぅ", new MorphKey(100, 0.2f), new MorphKey(110, 0.31f), new MorphKey(120, 0.4f));
        miku.Morph("困る", new MorphKey(100, 0.6f), new MorphKey(110, 0.6f), new MorphKey(120, 0.6f));
        miku.Display(100, ikOff: ["左足ＩＫ"]);
        miku.Display(110, ikOff: ["左足ＩＫ"]);
        miku.Display(120, ikOff: ["左足ＩＫ"]);
        miku.Display(130, ikOff: ["右足ＩＫ"]);
        miku.Display(140, ikOff: ["右足ＩＫ"]);

        var document = EditState.Open(new Project { Models = { miku } }).With(0, m => single.Aggregate(m, (n, s) => n.SelectBone(s.Bone, 10 + s.After))
            .SelectBone("頭", row).SelectBone("首", 10, 20, 30).SelectMorph("あ", 11, 12, 13, 15).Choose("首", "頭"));
        document = document.With(0, m => m with { Display = m.Display.Selected(10, 13, 16) });
        return new EditScene(Batch, Editing(document), """
            0番 初音ミク。物理は「演算しない」。フレーム0に立つ。

            拡大縮小のため（フレーム10～30、選択中）:
            - 指8本に、選択中のキーが1つずつ: 左親指１=11、左親指２=12、左人指１=13、左人指２=15、左人指３=16、左中指１=17、左中指２=20、左中指３=30
            - 頭: 10～20の全部と30（縮めるとぶつかる）。36は選んでいない（伸ばすと30がどこへ行くか）
            - 首: 10、20、30だけ選んである。15、25、33、37は選んでいない。30は、25までに縮めると25の、37まで伸ばすと37のキーの真上に来る。33は飛び越える
            - あ: 11、12、13、15（34は選んでいない。動かないはず）。表示: 10、13、16
            端数の丸め方: 0.75倍なら、10からの距離 1→0.75、2→1.5、3→2.25、5→3.75、6→4.5、7→5.25、10→7.5。1.35倍なら 1→1.35、2→2.7、3→4.05、5→6.75、6→8.1、7→9.45、10→13.5、20→27。
              2→2で6→5なら四捨五入、2→2で6→4なら偶数への丸め、1→0なら切り捨て。頭のキーのどれが残ったかで、ぶつかったときの勝ち負けが分かる。

            不要フレームのため（フレーム100～150、選んでいない）。真ん中（110）のキーが、両側を直線で結んだ所からずれている量:
            - 回転: 左足 0度、右足 0.01度、左ひざ 0.1度、右ひざ 1度
            - 移動X: 左足ＩＫ 0、右足ＩＫ 0.001、左つま先ＩＫ 0.01、右つま先ＩＫ 0.1
            - モーフ: まばたき 0、笑い 0.001、はぅ 0.01、困る（3つとも同じ値）
            - 左肩: 同じ値が3つ、曲線つき。右肩: 値は直線の上だが、曲線がS字
            - 左腕: 同じ値が5つ続いてから変わる。右腕: 最後のキーが1つ前と同じ。センター: 0と100が同じで、他に無い
            - 表示: 100、110、120が同じ、130で変わり、140は130と同じ
            """);
    }

    private static EditScene CreateModels(Folders folders)
    {
        var v = new Values();
        var (miku, luka) = (Folders.Load(folders.Miku), Folders.Load(folders.Luka));
        var neru = Folders.Load(Path.Combine(Path.GetDirectoryName(folders.Miku)!, "亞北ネル.pmd"));
        Parent On(int number, string bone) => new(number, new[] { miku, luka, neru }[number].Info.Bone(bone));

        // MMD makes NaN of a bone that has an outer parent and only one key of its own.
        foreach (var (model, x) in new[] { (miku, -9f), (luka, 1f), (neru, 10f) })
        {
            model.Bone("センター", v.Curved(Move(0, x, 0.2f, 0.3f), Move(10, x + 1, 0.6f, 1.2f) with { Turn = Around(Vector3.UnitY, 25 + x) }, Move(60, x + 2, 0.4f, 0.7f)));
            model.Bone("左足ＩＫ", v.Moves(0, 10, 60));
            model.Bone("右足ＩＫ", v.Moves(0, 10, 60));
            model.Bone("頭", v.Turns(0, 10, 60));
            model.Bone("左腕", v.Turns(0, 10, 60));
            model.Display(0);
        }

        miku.Display(10, parents: [("左足ＩＫ", On(1, "右手首")), ("右足ＩＫ", On(2, "左手首"))]);
        luka.Display(10, parents: [("左足ＩＫ", On(0, "頭")), ("右足ＩＫ", On(0, "右手首"))]);
        neru.Display(10, parents: [("センター", On(1, "左手首")), ("左足ＩＫ", On(0, "左手首"))]);
        foreach (var model in new[] { miku, luka, neru })
        {
            model.Display(40);
        }

        var (negi, ears, phone) = (new ProjectAccessory(folders.Negi), Accessory(folders, "nekomimi.x"), Accessory(folders, "keitai.x"));
        negi.Keys.AddRange([v.Accessory(0), v.Accessory(10, On(1, "右手首")), v.Accessory(50, On(2, "頭"))]);
        ears.Keys.AddRange([v.Accessory(0), v.Accessory(10, On(2, "頭"))]);
        phone.Keys.AddRange([v.Accessory(0), v.Accessory(20)]);
        var project = new Project
        {
            Models = { miku, luka, neru }, Accessories = { negi, ears, phone },
            Camera = { v.Camera(0), v.Camera(10, On(1, "頭")), v.Camera(30, On(2, "頭")), v.Camera(50) },
        };
        var document = EditState.Open(project).At(10);
        // Not the order of the numbers, so that one sees which of the two a command follows.
        document = document with { Models = [.. document.Models.Select((m, i) => m with { DrawOrder = document.Models[new[] { 0, 2, 1 }[i]].DrawOrder })] };
        var key = document.Camera[1];
        document = document with
        {
            CameraNow = new PmmCameraNow(key.Position, new Vector3(0, 0, key.Distance), key.Angle, false, key.Follow),
            Accessories = [.. document.Accessories.Select(a => a with { Now = a.Keys.LastOrDefault(k => k.Frame <= 10)! })],
            Settings = document.Settings with { FirstAccessoryAfterModels = 2 },
        };
        return new EditScene(Models, Editing(document, selected: 1), """
            モデル3体（番号＝並び順＝計算順）: 0番 初音ミク、1番 巡音ルカ、2番 亞北ネル。描画順だけは ミク、ネル、ルカ。アクセサリ3つ: negi、nekomimi（ここまでモデルの前に描く）、keitai。フレーム10に立つ。操作中はルカ。

            ルカ（1番）を追う物（フレーム10から）: ミクの左足ＩＫ→右手首、ネルのセンター→左手首、カメラ→頭（今の値も）、negi→右手首（今の値も）
            ルカより後の番号（2番ネル）を追う物: ミクの右足ＩＫ→左手首（10から）、カメラ→頭（30から）、negi→頭（50から）、nekomimi→頭（10から、今の値も）
            ルカ自身の外部親: 左足ＩＫ→ミクの頭、右足ＩＫ→ミクの右手首（10から）。外部親はどれもフレーム40で外れる。
            ルカのセンター、ミクの両手首は、どの外部親の輪にも入っていない。
            """);
    }

    private static EditScene CreateTwist(Folders folders)
    {
        var v = new Values();
        var miku = Folders.Load(Path.Combine(Path.GetDirectoryName(folders.Miku)!, "初音ミクVer2.pmd"));
        miku.Bone("センター", v.Moves(0, 14));
        miku.Bone("頭", v.Turns(0, 15, 25));
        miku.Bone("左腕", v.Turns(0, 10));
        miku.Morph("あ", new MorphKey(12, 0.4f), new MorphKey(20, 0.8f));
        miku.Display(0);
        miku.Display(15, ikOff: ["右足ＩＫ"]);
        var document = EditState.Open(new Project { Models = { miku } }).At(10);
        var axis = document.Models[0].Data!.Bones[document.Models[0].Bone("左腕捩")].FixedAxis;
        document = document.With(0, m => m.Choose("頭", "左腕").Pose("頭", Vector3.Zero, Vector3.UnitX, 23).Pose("左腕捩", Vector3.Zero, axis, 31)
            .Pose("あ", 0.35f).Pose("まばたき", 0.6f).ShowMorph("あ").ShowMorph("まばたき"));

        var off = new Vector3(1, 2, 3);
        VmdTrack<VmdBoneKey> Bone(string name, params BoneKey[] keys) => new(VmdName.ToWrite(name, VmdName.TrackSize), [.. v.Curved(keys).Select(ToVmd)]);
        VmdTrack<VmdMorphKey> Morph(string name, params (int Frame, float Weight)[] keys) => new(VmdName.ToWrite(name, VmdName.TrackSize), [.. keys.Select(k => new VmdMorphKey(k.Frame, k.Weight))]);
        VmdDisplayKey Display(int frame, bool visible, params (string Name, bool IsOn)[] ik) => new(frame, visible, [.. ik.Select(i => new VmdIk(VmdName.ToWrite(i.Name, VmdName.IkSize), i.IsOn))]);
        var other = Motion("巡音ルカ") with
        {
            Bones =
            [
                Bone("センター", Move(0, 0.6f, 1.6f, -0.6f), Move(10, 0.9f, 1.1f, -1.3f)), Bone("頭", Turn(0, off, 14), Turn(5, off, 24), Turn(12, off, 34)),
                Bone("上半身2", Turn(0, off, 19), Turn(10, off, 29)), Bone("左腕捩", Turn(0, off, 40), Turn(10, Vector3.UnitY, 50)), Bone("左手捩", Turn(0, off, -45), Turn(10, Vector3.UnitX, 170)),
            ],
            Morphs = [Morph("あ", (0, 0.27f), (10, 0.57f)), Morph("青ざめ", (0, 0.37f), (10, 0.67f)), Morph("真面目", (3, 0.47f))],
            Display = [Display(0, true, ("左足ＩＫ", false), ("右足ＩＫ", true), ("無いＩＫ", false)), Display(12, false, ("左足ＩＫ", true), ("右足ＩＫ", false))],
        };
        var first = Motion("初音ミク") with
        {
            Bones = [Bone("頭", Turn(0, off, 11), Turn(8, off, 21))], Morphs = [Morph("い", (0, 0.31f), (8, 0.61f))],
            Display = [Display(0, true, ("左足ＩＫ", false), ("右足ＩＫ", false))],
        };
        var pose = new VpdData("miku.osm",
            [
                new VpdBone("頭", Vector3.Zero, Around(off, 26)), new VpdBone("左腕捩", Vector3.Zero, Around(off, 44)), new VpdBone("左手捩", Vector3.Zero, Around(Vector3.UnitY, 52)),
                new VpdBone("センター", new Vector3(0.7f, -1.4f, 2.1f), Around(Vector3.UnitZ, 9)), new VpdBone("無いボーン", new Vector3(1, 2, 3), Around(off, 15)),
            ],
            [new VpdMorph("あ", 0.72f), new VpdMorph("い", 0.44f)]);
        return new EditScene(Twist, Editing(document), $"""
            0番 初音ミクVer2（捩りボーンがある）。物理は「演算しない」。フレーム10に立つ。キー: センター0,14、頭0,15,25、左腕0,10、あ12,20、表示0,15（右足ＩＫオフ）。
            選択中のボーンは頭と左腕、変えたのは頭と左腕捩。ポーズの保存で、選んだ物（頭、左腕）、変えた物（頭、左腕捩）、両方（頭だけ）が見分けられる。

            {OtherMotion}（巡音ルカ用。フレーム10に読むと、10を足した所に入るはず）:
              センター0,10、頭0,5,12（5は15の、前からあるキーと同じ所）、上半身2（このモデルに無い）、左腕捩と左手捩（軸から外れた回転。右の計算で軸に直されるかを見る）、
              あ0,10（20は前からあるキーと同じ所）、青ざめ（無い）、真面目3、表示0（左足ＩＫオフ、無いＩＫという名前も入り）,12（非表示、右足ＩＫオフ）
            {DisplayFirst}: 表示とIKの部分がモーフのすぐ後にあり、その後ろにカメラ、照明、影の空の数。手元の9個のVMDと同じ並び（段階2の残り）。頭0,8、い0,8、表示0（両足のIKオフ）。
            {OwnPose}: 頭、左腕捩と左手捩（軸から外れた回転）、センター、無いボーン。モーフ（あ 0.72、い 0.44）は Morph0の形。
            """, (OtherMotion, Bytes(other)), (DisplayFirst, WithDisplayFirst(first)), (OwnPose, Bytes(s => VpdWriter.Write(s, pose))));
    }

    private static EditScene CreateNames(string path)
    {
        var v = new Values();
        var model = Folders.Load(path);
        var document = EditState.Open(new Project { Models = { model } });

        // By place and not by name, as several names are the same in a project.
        document = document.With(0, m => m with
        {
            Bones = [.. m.Bones.Select(_ => v.Moves(0, 10, 20).Select(k => ToPmm(k) with { IsSelected = k.Frame > 0 }).ToImmutableArray())],
            Morphs = [.. m.Morphs.Select((_, i) => ImmutableArray.Create(new PmmMorphKey(0, 0.1f + (0.05f * i), false), new PmmMorphKey(10, 0.5f + (0.05f * i), true)))],
            Display = [m.Display[0], m.Display[0] with { Frame = 10, Ik = [false], IsSelected = true }],
            LastFrame = 20,
        }).At(0);

        var data = document.Models[0];
        var motion = Motion("自作") with
        {
            Bones = [.. data.BoneNames.Select((n, i) => new VmdTrack<VmdBoneKey>(VmdName.ToWrite(n, VmdName.TrackSize), [ToVmd(Move(0, 50 + i, 0.5f, 0.25f) with { X = E, Y = F, Z = G, R = H })]))],
            Morphs = [.. data.MorphNames.Select((n, i) => new VmdTrack<VmdMorphKey>(VmdName.ToWrite(n, VmdName.TrackSize), [new VmdMorphKey(0, 0.9f - (0.05f * i))]))],
            Display = [new VmdDisplayKey(0, true, [new VmdIk(VmdName.ToWrite(NamesModel.LongIk, VmdName.IkSize), false)])],
        };
        // What becomes equal after the cut stands in the file once.
        motion = motion with { Bones = [.. motion.Bones.DistinctBy(t => t.Name.Key)], Morphs = [.. motion.Morphs.DistinctBy(t => t.Name.Key)] };
        return new EditScene(Names, Editing(document), $"""
            自作の小さいPMX（{NamesModel.File}）だけ。名前に、cp932にない文字と、VMDの欄（ボーンとモーフ15、IKとモデル名20バイト）に入らない長さがある。

            ボーン（番号、名前、ねらい）:
            {string.Join("\n", NamesModel.BoneNames.Index().Select(b => $"  {b.Index} {b.Item.Name}  {b.Item.What}"))}
            モーフ:
            {string.Join("\n", NamesModel.MorphNames.Index().Select(b => $"  {b.Index} {b.Item.Name}  {b.Item.What}"))}

            before.pmm は FacetStage の書き方（cp932にない文字は1つずつ「?」）。どのボーンも0、10、20に、モーフは0、10に、表示は0、10（IKオフ）にキーがあり、0のほかは全部選んである。値で、どのボーンのキーだったかが分かる。
            {OwnNames}: 名前を、欄に入る最後の文字までで切った物（文字の途中では切らない）。フレーム0に1つずつ、移動X = 50＋ボーンの番号。切ると同じになる名前は先の1つだけ。
            """, (OwnNames, Bytes(motion)));
    }

    private static EditScene CreateMouse(Folders folders)
    {
        var miku = Folders.Load(folders.Miku);
        // Turned, so that global and local differ.
        miku.Bone("センター", new Values().Curved(Move(0, 1, -0.5f, 0.75f) with { Turn = Around(Vector3.UnitY, 30) }));
        var project = new Project { Models = { miku }, Camera = { new CameraKey(0, -45, new Vector3(0.5f, 10.5f, 0.25f), new Vector3(Radians(-7), Radians(12), 0)) } };
        return new EditScene(Mouse, Editing(EditState.Open(project).With(0, m => m.Choose("センター"))), """
            0番 初音ミク。物理は「演算しない」。フレーム0に立つ。センターは移動 (1, -0.5, 0.75)、Y軸まわりに30度（localとglobalの違いが出る）。
            カメラは距離-45、中心 (0.5, 10.5, 0.25)、角度 X -7度、Y 12度、視野角30。
            """);
    }

    private static EditScene CreateEmpty() => new(Empty, EditState.Open(new Project()), "モデルもアクセサリもない。FacetStageが「新しい作品」と考えている物。");

    private static EditScene CreateStage(Folders folders)
    {
        var v = new Values();
        var (miku, luka) = (Folders.Load(folders.Miku), Folders.Load(folders.Luka));
        miku.Bone("センター", v.Curved(Move(0, -5, 0.5f, 0.3f), Move(10, -6, 0.6f, 0.4f), Move(50, -7, 0.7f, 0.5f), Move(81, -8, 0.8f, 0.6f)));
        miku.Morph("あ", new MorphKey(50, 0.4f), new MorphKey(81, 0.6f));
        luka.Bone("センター", v.Curved(Move(0, 6, 0.4f, 0.2f)));
        var (negi, ears) = (new ProjectAccessory(folders.Negi), Accessory(folders, "nekomimi.x"));
        negi.Keys.AddRange([v.Accessory(0), v.Accessory(10), v.Accessory(12), v.Accessory(30), v.Accessory(50), v.Accessory(80), v.Accessory(81)]);
        ears.Keys.AddRange([v.Accessory(0), v.Accessory(12), v.Accessory(40), v.Accessory(52)]);
        var project = new Project
        {
            Models = { miku, luka }, Accessories = { negi, ears },
            Camera = { v.Camera(0), v.Camera(10), v.Camera(30), v.Camera(50), v.Camera(60), v.Camera(80), v.Camera(81) },
            Light = { v.Light(0), v.Light(10), v.Light(40), v.Light(60), v.Light(80) },
            SelfShadow = { v.Shadow(0, 1), v.Shadow(10, 2), v.Shadow(30, 1), v.Shadow(60, 2), v.Shadow(80, 0) },
            Gravity = { v.Gravity(0), v.Gravity(10), v.Gravity(30), v.Gravity(60), v.Gravity(80) },
        };
        var document = EditState.Open(project).At(40);
        document = document with
        {
            Camera = document.Camera.Selected(0, 10), Light = document.Light.Selected(0, 10), SelfShadow = document.SelfShadow.Selected(0, 10),
            Gravity = [.. document.Gravity.Selected(0, 10).Select((k, i) => k with { UsesNoise = i % 2 == 1, Noise = 11 + i })],
            Accessories =
            [
                document.Accessories[0] with { Keys = document.Accessories[0].Keys.Selected(0, 10, 12), Now = Now(document.Accessories[0], new Vector3(4.5f, 6.5f, -3.5f), 1.9f) },
                document.Accessories[1] with { Keys = document.Accessories[1].Keys.Selected(12), Now = Now(document.Accessories[1], new Vector3(-4.25f, 7.25f, 2.75f), 2.3f) },
            ],
            CameraNow = new PmmCameraNow(new Vector3(3.5f, 11, -2), new Vector3(0, 0, -52), new Vector3(Radians(12), Radians(-25), Radians(5)), false, PmmBoneRef.None),
            View = document.View with { ViewAngle = 37 },
            LightNow = new PmmLightNow(new Vector3(90, 140, 190) / 256, new Vector3(-0.35f, -0.65f, 0.75f)),
            GravityNow = new PmmGravityNow(7.7f, 17, new Vector3(0.2f, -0.9f, 0.3f), true),
            Settings = document.Settings with { SelfShadowDistance = 0.04125f },
        };
        return new EditScene(Stage, document, """
            カメラモード。0番 初音ミク、1番 巡音ルカ、アクセサリ negi と nekomimi。フレーム40に立つ。

            キー（選択中は0と10、negiは0と10と12、nekomimiは12。0を外して40へ貼ると、一番前から数えるなら 10→40、12→42）: カメラ0,10,30,50,60,80,81、照明0,10,40,60,80、セルフ影0,10,30,60,80、重力0,10,30,60,80、negi 0,10,12,30,50,80,81、nekomimi 0,12,40,52。
            モデルのキー（カメラモードの操作で動くか）: ミクのセンター0,10,50,81、あ50,81。
            登録していない今の値（どのキーとも違う）: カメラ（中心 3.5,11,-2、距離52、角度12,-25,5、視野角37）、照明（90,140,190、-0.35,-0.65,0.75）、セルフ影の範囲5875、重力（7.7、ノイズ17、0.2,-0.9,0.3）、negi（位置4.5,6.5,-3.5、大きさ1.9）、nekomimi（位置-4.25,7.25,2.75、大きさ2.3）。
            """);

        static PmmAccessoryKey Now(PmmAccessory accessory, Vector3 place, float size) =>
            accessory.Keys.Last(k => k.Frame <= 40) with { Position = place, Size = size, Turn = new Vector3(Radians(15), Radians(-20), Radians(35)), Transparency = 45, IsSelected = false };
    }

    private static PmmDocument Editing(PmmDocument document, int selected = 0) => document with { View = document.View with { IsEditingCamera = false, SelectedModel = selected } };

    private static ProjectAccessory Accessory(Folders folders, string name) => new(Path.Combine(Path.GetDirectoryName(folders.Negi)!, name));

    private static VmdData Motion(string model) =>
        new() { ModelName = model, Bones = [], Morphs = [], Camera = [], Light = [], SelfShadow = [], Display = [], Warnings = [] };

    private static KeyCurve[] Curves(BoneKey key) => [.. new[] { key.X, key.Y, key.Z, key.R }.Select(c => new KeyCurve(c.X1, c.Y1, c.X2, c.Y2))];

    private static VmdBoneKey ToVmd(BoneKey key) => new(key.Frame, key.Move, key.Turn, KeyCurves.ToVmdBone(Curves(key), false));

    private static PmmBoneKey ToPmm(BoneKey key) => new(key.Frame, key.Move, key.Turn, KeyCurves.ToPmm(Curves(key)), false, false);

    private static byte[] Bytes(VmdData motion) => Bytes(s => Formats.VmdWriter.Write(s, motion));

    private static byte[] Bytes(Action<Stream> write)
    {
        var stream = new MemoryStream();
        write(stream);
        return stream.ToArray();
    }

    /// <summary>Display and IK right behind the morphs, then no camera, no light and no self shadow.</summary>
    private static byte[] WithDisplayFirst(VmdData motion)
    {
        const int empty = 3 * sizeof(int);
        var usual = Bytes(motion);
        var display = Bytes(motion with { Display = [] }).Length - empty - sizeof(int);
        return [.. usual[..display], .. usual[(display + empty)..], .. new byte[empty]];
    }
}
