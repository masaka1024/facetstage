using System.Numerics;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>The same motion of 巡音ルカ (hair and skirt with physics) with each setting of physics.</summary>
internal static class PhysicsScenes
{
    /// <summary>A whole strand, one link in the middle of another, and a piece of the skirt.</summary>
    private static readonly string[] Switched = ["肩髪１", "肩髪２", "肩髪３", "肩髪４", "肩髪５", "後髪前列２", "右前スカート裾"];

    public static IEnumerable<TestProject> Create(Folders folders)
    {
        foreach (var number in Enum.GetValues<PhysicsNumber>())
        {
            yield return Create(folders, $"physics_{(int)number}", number, floor: true);
        }

        yield return Create(folders, "physics_1_nofloor", PhysicsNumber.One, floor: false);
    }

    private static TestProject Create(Folders folders, string name, PhysicsNumber number, bool floor)
    {
        var luka = Folders.Load(folders.Luka);
        luka.Bone("センター",
            Move(0, 0, 0, 0), Move(30, 0, 0, 0), Move(40, 6, 0, 0), Move(50, -6, 0, 0), Move(60, 0, 0, 0),
            Turn(70, Vector3.UnitY, 0), Turn(85, Vector3.UnitY, 120), Turn(100, Vector3.UnitY, 240), Turn(115, Vector3.UnitY, 360),
            // Low enough for hair and skirt to reach the floor.
            Move(300, 0, 0, 0), Move(330, 0, -7, 0), Move(390, 0, -7, 0), Move(410, 0, 0, 0));
        luka.Bone("左足ＩＫ", Move(300, 0, 0, 0), Move(330, 4, 0, -5), Move(390, 4, 0, -5), Move(410, 0, 0, 0));
        luka.Bone("右足ＩＫ", Move(300, 0, 0, 0), Move(330, -4, 0, -5), Move(390, -4, 0, -5), Move(410, 0, 0, 0));
        foreach (var bone in Switched)
        {
            luka.Bone(bone,
                Turn(0, Vector3.UnitZ, 0), Turn(420, Vector3.UnitZ, 0), Turn(430, Vector3.UnitZ, 40) with { PhysicsOff = true },
                Turn(450, Vector3.UnitX, 40) with { PhysicsOff = true }, Turn(460, Vector3.UnitZ, 0), Turn(490, Vector3.UnitZ, 0));
        }

        var project = new Project { Models = { luka }, Physics = number, Floor = floor };
        project.Gravity.AddRange(
        [
            Project.FirstGravity,
            new GravityKey(150, 9.8f, new Vector3(0, -1, 0)),
            new GravityKey(180, 30, new Vector3(0, -1, 0)),
            new GravityKey(210, 9.8f, new Vector3(1, 0, 0)),
            new GravityKey(240, 9.8f, new Vector3(0, 1, 0)),
            new GravityKey(270, 9.8f, new Vector3(0, -1, 0)),
        ]);
        return new TestProject(name, project, $"""
            巡音ルカ。物理の番号 {(int)number}、床{(floor ? "あり" : "なし")}。フレーム 0～490。

            30～60     左右へ速く動く。70～115 1回転
            150～270   重力のキー: 強さ30（180）、向き(1,0,0)（210）、向き(0,1,0)（240）、元（270）
            300～390   しゃがんで床につく。390～410 立つ
            420～460   キーで物理を切る: 430でオフ（キーの回転は40度）、450もオフ、460でオン。ほかの髪はずっとオン
                       ボーン: {string.Join("、", Switched)}

            問い14: 物理の番号の意味
              開いたとき、メニュー「物理演算」のどれに印が付いているかを書き留める（0=演算しない、は確認済み）。
              想定: 1=常に演算、2=オン/オフモード、3=トレースモード。
            問い18: キーの「物理オフ」は、どのモードで効き、いつから効くか
              motion-value --bone 肩髪１ --frames 419,420,421,425,429,430,431,440,450,455,460,461 を、番号の違う記録どうしで比べる。
              キーのとおりに動いていればオフ。オフの範囲が430からか、その手前からか、460で物理に戻るかを見る。
              答え（記録で確認）: 番号2と3で効き、1では効かない。1つ前のキー（420）で物理を離れ、そのときの姿勢から430のキーへ向かう。460で物理に戻る。
            問い15: 重力はキーの間で少しずつ変わるか、キーで切り替わるか
              motion-value --bone 肩髪５ --frames 180,190,200,209,210,215,225 の位置（physics_1）。180は下向き、210は真横（＋X）のキー。
              209までに髪が＋Xへ傾いていれば少しずつ変わっている。210まで真下のままで、その後に傾けばキーで切り替わっている。
              150～180は強さだけが変わるので、髪ではほとんど分からない。その間に「重力設定」の画面の値を見てもよい。
              答え（記録で確認）: キーを待たない（190ではもう＋Xへ動いている）。変わり方が一定かどうかは未確認。
            """, Images: [0, 50, 200, 240, 390, 440, 490]);
    }
}
