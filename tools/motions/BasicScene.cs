using System.Numerics;
using FacetStage.Scene;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>Curves, large turns, morphs, IK, hiding: 初音ミク, 301 frames. Then she stands still while the self shadow changes.</summary>
internal static class BasicScene
{
    public const int LastFrame = 300;

    /// <summary>Moves 0.1 along X in every frame. Its parent センター therefore only moves along Y here and never turns.</summary>
    public const string Counter = "ﾈｸﾀｲＩＫ";

    public static TestProject Create(Folders folders)
    {
        var model = Folders.Load(folders.Miku);
        model.Bone(Counter, Move(0, 0, 0, 0), Move(LastFrame, 30, 0, 0));

        // Frames 0-90: the order of the curves. X, Y, Z go 10 along, the rotation 90 degrees around Y.
        var there = new Vector3(10, 10, 10);
        var turned = Around(Vector3.UnitY, 90);
        model.Bone("右髪ＩＫ",
            Move(0, 0, 0, 0),
            new BoneKey(30, there, turned) { X = A, Y = B, Z = C, R = D },
            new BoneKey(60, Vector3.Zero, Quaternion.Identity) { X = E, Y = F, Z = G, R = H },
            new BoneKey(90, there, turned));

        // One curve for all four, once extreme and once in the shape of an S.
        model.Bone("左髪ＩＫ",
            Move(0, 0, 0, 0),
            new BoneKey(30, there, turned) { X = C, Y = C, Z = C, R = C },
            new BoneKey(60, Vector3.Zero, Quaternion.Identity) { X = D, Y = D, Z = D, R = D });

        // Round twice, in steps of 100 degrees, and once 200 degrees in a single step: the short or the long way?
        model.Bone("頭",
            [Turn(100, Vector3.UnitY, 0), .. Enumerable.Range(1, 7).Select(i => Turn(100 + (10 * i), Vector3.UnitY, 100 * i)), Turn(180, Vector3.UnitY, 720)]);
        model.Bone("左腕", Turn(100, Vector3.UnitZ, 0), Turn(130, Vector3.UnitZ, 200), Turn(160, Vector3.UnitZ, 0), Turn(190, new Vector3(1, 2, 3), 170));

        model.Morph("まばたき", new MorphKey(10, 0), new MorphKey(20, 1), new MorphKey(35, 0));
        model.Morph("あ", new MorphKey(40, 0), new MorphKey(41, 1), new MorphKey(42, 0.25f), new MorphKey(72, 0.75f));
        model.Morph("真面目", new MorphKey(0, 0.5f), new MorphKey(LastFrame, 1));

        // The leg: a little, deep, out of reach, with the foot turned, then moving while IK is off.
        model.Bone("左足ＩＫ",
            Move(30, 0, 0, 0), Move(45, 0, 1, 0), Move(60, 0, 7, -2), Move(80, 6, -6, 8), Move(95, 0, 0, 0),
            Turn(110, Vector3.UnitX, 0), Turn(125, new Vector3(1, 1, 0), 50), Turn(140, Vector3.UnitX, 0),
            Move(150, 0, 0, 0), Move(170, 0, 5, -3), Move(200, 0, 0, 0));
        model.Bone("左つま先ＩＫ", Move(60, 0, 0, 0), Move(70, 1, 1.5f, 0), Move(85, 0, -1, 1), Move(95, 0, 0, 0));
        model.Bone("右足ＩＫ", Move(239, 0, 0, 0), Move(240, 0, 0, 0), Move(241, -3, 2, 0), Move(242, 0, 0, 0));
        model.Bone("センター", Move(250, 0, 0, 0), Move(270, 0, -4, 0), Move(290, 0, 0, 0));

        model.Display(0);
        model.Display(155, ikOff: ["左足ＩＫ", "左つま先ＩＫ"]);
        model.Display(185);
        model.Display(210, visible: false);
        model.Display(230);

        // The range so short that it ends before the model: half way there, the shadows on the model are already gone.
        const float usual = 0.01125f, little = 0.09f;
        var project = new Project { Models = { model } };
        project.SelfShadow.AddRange(
        [
            new SelfShadowKey(310, 1, usual), new SelfShadowKey(330, 1, little), new SelfShadowKey(340, 1, usual),
            new SelfShadowKey(360, 2, usual), new SelfShadowKey(380, 0, usual),
        ]);

        var hair = model.Info.Bone("右髪ＩＫ");
        return new TestProject("move_basic", project, $"""
            付属の初音ミク。物理は「演算しない」。フレーム 0～{project.LastFrame}。

            全体       {Counter}: Xが毎フレーム0.1ずつ増える（時刻と値のずれ。motion-offset で読む）
            0～90      右髪ＩＫ（{hair}番）: 移動X・Y・Zと回転で違う曲線。左髪ＩＫ: 4つとも同じ曲線
            10～72     モーフ: まばたき、あ（隣り合うキー）、真面目
            30～95     左足ＩＫ: 浅い、深い、届かない。左つま先ＩＫ
            100～180   頭: Y軸まわりに100度ずつ2回転
            100～190   左腕: 1回で200度（100～130）、戻る、斜めの軸で170度
            110～140   左足ＩＫ: 足首の回転
            155～185   左足と左つま先のIKオフ（その間も足ＩＫは動く）
            210～230   モデルの非表示
            240～242   右足ＩＫ: 隣り合うキー
            250～290   センターの上下
            300～380   モデルは止まったまま。セルフシャドウのキー: モード1で影範囲 8875（310）→1000（330）→8875（340）、
                       モード2（360）、影なし（380）

            問い1: 補間16バイトの並び（X、Y、Z、回転の順か）
              motion-value --bone 右髪ＩＫ --frames 0,10,15,20 で読む。フレーム0からの移動量÷10が、軸ごとの割合。
              回転の割合は、Y軸まわりの角度÷90。
            {CurveTable("ABCD", MmdAssumptions.BoneCurveUnit, 0, 30, 10, 15, 20)}
              答え（記録で確認）: X=A、Y=B、Z=C、回転=D。Cが15で0.5にならないのは、MMDの計算の粗さ（そこで曲線が垂直に立っている）。

            問い2: 1つの曲線の中の4バイト（x1、y1、x2、y2の順か）
              同じボーンのフレーム40、45、50。戻る動きなので、割合は 1－移動量÷10。
            {CurveTable("EFGH", MmdAssumptions.BoneCurveUnit, 30, 30, 10, 15, 20)}
              答え（記録で確認）: X=E、Y=F、Z=G、回転=H。

            問い16: 隣り合うキーの間（モーフ「あ」の40～42、右足ＩＫの240～242）
              30fpsの記録には整数のフレームしかないので、キーの値がそのまま出ることだけが分かる。間の値は move_basic_60（60fpsで出力）の
              motion-value --bone 右足ＩＫ --frames 240,240.5,241,241.5,242 で読む。モーフは Morphs_MatchMmd（40.5、41.5）が比べる。60fpsの記録にも半端なフレームが無ければ、決められない。
              答え（記録で確認）: どちらも切り替わらず、間で混ざる。

            問い19: セルフシャドウの影範囲は、キーの間で少しずつ変わるか、キーで切り替わるか。モードはいつ切り替わるか
              動きの記録には入らないので、残した画像を見比べる。300からは影のほかに動く物が無く、310と340は同じ絵になるはず
              （違えば、ほかの物が混ざっている）。
              範囲: 315と320が310と同じなら、次のキー（330）まで変わらない。315で影の縁が310より細かくなり、320で体の影が消えるか
                    330に近づいていれば、少しずつ変わっている。315からもう330と同じなら、前のキーで切り替わっている。
              モード: 350が340と同じで360と違えば、360のキーから変わる。370が360と同じで380に影が無ければ、オフも同じ。
              答え（画像で確認）: 範囲もモードも、次のキーまで変わらない。

            問い3: 1回で180度を超える回転は近い方へ回るか
              motion-value --bone 左腕 --frames 100,115,130。フレーム115で、書いたとおりに回れば100度、近い方なら反対向きに80度。
              答え（記録で確認）: 近い方へ回る。
            """, WriteVmd: true, Images: [0, 15, 60, 220, 310, 315, 320, 330, 340, 350, 360, 370, 380]);
    }
}
