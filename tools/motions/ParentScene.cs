using System.Numerics;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>Two models that hang on each other in turn, and an accessory that changes hands.</summary>
internal static class ParentScene
{
    /// <param name="swapped">The second model is calculated first.</param>
    public static TestProject Create(Folders folders, bool swapped)
    {
        var miku = new ProjectModel(ModelInfo.Load(folders.Miku), folders.Miku) { CalculationOrder = swapped ? 2 : 1 };
        var luka = new ProjectModel(ModelInfo.Load(folders.Luka), folders.Luka) { CalculationOrder = swapped ? 1 : 2 };
        var (mikuHand, lukaHand) = (miku.Info.Bone("左手首"), luka.Info.Bone("右手首"));

        // Both hands move all the time, so that a value of the frame before is told from one of the same frame.
        miku.Bone("左腕", [.. Enumerable.Range(0, 11).Select(i => Turn(30 * i, new Vector3(0, 1, 1), i % 2 == 0 ? 0 : 70))]);
        miku.Bone("センター", Move(0, -8, 0, 0), new BoneKey(300, new Vector3(-8, 0, 6), Around(Vector3.UnitY, 90)));
        miku.Bone("左足ＩＫ", Move(0, -8, 0, 0), Move(300, -8, 0, 6));
        miku.Bone("右足ＩＫ", Move(0, -8, 0, 0), Move(300, -8, 0, 6));
        luka.Bone("右腕", [.. Enumerable.Range(0, 11).Select(i => Turn(30 * i, new Vector3(1, 0, 1), i % 2 == 0 ? 0 : -60))]);
        luka.Bone("センター", Move(0, 8, 0, 0), Move(150, 8, 1, 3), Move(300, 8, 0, 0));

        // MMD gives NaN for a bone with an outer parent that has only one key of its own, in every frame until the parent ends.
        luka.Bone("左足ＩＫ", Move(0, 0, 0, 0), Move(300, 0, 0, 0));

        luka.Display(0);
        luka.Display(30, parents: ("センター", new Parent(0, mikuHand)));
        luka.Display(80, parents: ("センター", new Parent(0, miku.Info.Bone("頭"))));
        luka.Display(110);
        luka.Display(200, parents: ("左足ＩＫ", new Parent(0, mikuHand)));
        luka.Display(230, parents: (null, new Parent(0, mikuHand)));
        luka.Display(260);
        miku.Display(0);
        miku.Display(140, parents: ("センター", new Parent(1, lukaHand)));
        miku.Display(180);

        var turn = new Vector3(Radians(90), 0, 0);
        var negi = new ProjectAccessory(folders.Negi);
        negi.Keys.AddRange(
        [
            new AccessoryKey(0, Vector3.Zero, Vector3.Zero, 1),
            new AccessoryKey(20, new Vector3(0, 5, 0), turn, 1),
            new AccessoryKey(40, new Vector3(0, 5, 0), new Vector3(Radians(30), Radians(50), Radians(70)), 2),
            new AccessoryKey(60, Vector3.Zero, Vector3.Zero, 1) { Parent = new Parent(0, mikuHand) },
            new AccessoryKey(90, new Vector3(1, 2, 3), turn, 1.5f) { Parent = new Parent(0, mikuHand), Transparency = 50 },
            new AccessoryKey(120, new Vector3(1, 2, 3), turn, 1.5f) { Parent = new Parent(1, lukaHand) },
            new AccessoryKey(150, Vector3.Zero, Vector3.Zero, 1) { Parent = new Parent(1, lukaHand), Transparency = 100 },
            new AccessoryKey(170, Vector3.Zero, Vector3.Zero, 1) { Parent = new Parent(1, lukaHand), Visible = false },
            new AccessoryKey(190, Vector3.Zero, Vector3.Zero, 1) { Parent = new Parent(1, lukaHand) },
            new AccessoryKey(220, new Vector3(0, 10, 0), Vector3.Zero, 1),
        ]);

        return new TestProject(swapped ? "move_parent_swapped" : "move_parent", new Project { Models = { miku, luka }, Accessories = { negi } }, $"""
            初音ミク（0）と巡音ルカ（1）、アクセサリ negi.x。物理は「演算しない」。フレーム 0～300。
            計算の順番: {(swapped ? "ルカ→ミク" : "ミク→ルカ")}（同じ動きで順番だけ違う2つのPMMがある）

            30～80     ルカのセンターの外部親 = ミクの左手首
            80～110    ルカのセンターの外部親 = ミクの頭（付け替え）。110で外す
            140～180   ミクのセンターの外部親 = ルカの右手首
            200～230   ルカの左足ＩＫの外部親 = ミクの左手首
            230～260   ルカの「モデル全体」（番号-1）の外部親 = ミクの左手首
            アクセサリ: 0～40 地面で位置・回転・大きさ、60 ミクの左手首へ、90 位置(1,2,3)・回転X90度・大きさ1.5・半透明、
                        120 ルカの右手首へ、150 透明、170～190 非表示、220 地面

            問い7: 親の計算が後のとき、同じフレームの値か、前のフレームの値か
              motion-value --model 0 --bone 左手首 と --model 1 --bone センター を、2つのPMMの記録で比べる（--frames 40,41,42）。
              答え（記録で確認）: 先に計算される方は、相手の前のフレームの位置を使う。
              あわせて分かったこと: 外部親が付くか外れるかする区間では、そのボーンはキーの間を動かず、切り替わるフレームで次のキーの値になる。
            問い8: アクセサリの回転の単位と順番、透明度の入れ方
              motion-accessory --frames 20,30,40,76,77,90,150 で読む。ラジアンなら、20で行列がX軸まわり90度、40で30・50・70度。
              度なら、ほとんど回っていない。Trの値は、90で0.5、150で0になるはず。
              76と77のTrが0.7333、0.7167なら、キーの間でパーセントに丸めていない（丸めるなら0.73か0.74、0.71か0.72）。
              答え（記録で確認）: ラジアンで、Z、X、Yの順。透明度は丸めない。
            問い9: 親が切り替わる間（40～60など）のアクセサリの位置の補間
              motion-accessory --frames 45,50,55,59,60。
              答え（記録で確認）: 位置と回転は次のキーまで変わらない（親が同じでも）。大きさと透明度は少しずつ変わる。
            ルカの左足ＩＫにキーが2つあるのは、キーが1つだけで外部親を持つボーンを、MMDが親の終わるフレームまで数でない値にするため。
            """, Images: [0, 40, 90, 240]);
    }
}
