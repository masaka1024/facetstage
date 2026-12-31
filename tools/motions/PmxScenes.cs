using System.Numerics;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

/// <summary>What only PMX models have: IA, and a small model of our own for what IA lacks.</summary>
internal static class PmxScenes
{
    public static TestProject CreateIa(Folders folders)
    {
        var model = Folders.Load(folders.IaModel);
        model.Bone("センター", Move(0, 0, 0, 0), new BoneKey(40, new Vector3(2, -3, 1), Around(Vector3.UnitY, 30)) { X = A, Y = B, Z = C, R = D }, Move(80, 0, 0, 0));
        model.Bone("全ての親", Move(200, 0, 0, 0), new BoneKey(230, new Vector3(4, 1, -3), Around(new Vector3(1, 3, 0), 80)), Move(260, 0, 0, 0));
        model.Bone("上半身", Turn(0, Vector3.UnitX, 0), Turn(30, new Vector3(2, 1, 0.5f), 40), Turn(60, Vector3.UnitX, 0));
        model.Bone("頭", Turn(0, Vector3.UnitY, 0), new BoneKey(40, Vector3.Zero, Around(new Vector3(1, 2, -1), 60)) { R = E }, Turn(80, Vector3.UnitY, 0));

        // The eyes follow 両目 with a rate of 0.7, in layer 2.
        model.Bone("両目",
            Turn(60, Vector3.UnitY, 0), Turn(80, Vector3.UnitY, 30), Turn(100, Vector3.UnitX, 40), Turn(120, new Vector3(1, 1, 1), 150),
            Turn(140, Vector3.UnitY, 220), Turn(160, Vector3.UnitY, 0));
        model.Bone("右目", Turn(80, Vector3.UnitX, 0), Turn(100, Vector3.UnitX, 25), Turn(120, Vector3.UnitX, 0));

        // The knees may only bend one way.
        model.Bone("右足ＩＫ",
            Move(80, 0, 0, 0), Move(95, 0, 1, 0), Move(110, 0, 8, -2), Move(125, 0, 6, 5), Move(140, -6, -5, 6), Move(155, 0, 0, 0),
            Turn(170, Vector3.UnitX, 0), Turn(180, new Vector3(1, 0, 1), 45), Turn(190, Vector3.UnitX, 0));
        model.Bone("右つま先ＩＫ", Move(155, 0, 0, 0), Move(165, 1, 1, 0), Move(175, 0, -1, 1), Move(190, 0, 0, 0));
        model.Bone("左足ＩＫ", Move(100, 0, 0, 0), new BoneKey(120, new Vector3(3, 5, -4), Around(Vector3.UnitY, 60)), Move(150, 0, 0, 0));

        // IK in the arms, hung on the arm itself.
        model.Bone("右腕", Turn(150, Vector3.UnitZ, 0), Turn(170, new Vector3(0, 1, 1), 70), Turn(200, Vector3.UnitZ, 0));
        model.Bone("右ひじＩＫ", Turn(150, Vector3.UnitZ, 0), Turn(175, Vector3.UnitZ, 60), Turn(200, Vector3.UnitZ, 0));
        model.Bone("左腕", Turn(150, Vector3.UnitZ, 0), Turn(170, new Vector3(1, 0, -1), 90), Turn(200, Vector3.UnitZ, 0));
        model.Bone("右手首", Turn(180, Vector3.UnitX, 0), Turn(200, new Vector3(1, 1, 0), 80), Turn(220, Vector3.UnitX, 0));
        model.Display(0);
        model.Display(105, ikOff: ["左足ＩＫ", "左つま先ＩＫ", "左ひじIK"]);
        model.Display(135);

        return new TestProject("move_pmx", new Project { Models = { model } }, """
            IA。物理は「演算しない」。フレーム 0～260。

            付与: 右目・左目（120、121番）が両目（119番）の回転を0.7倍で受ける。どちらも変形階層2。60～160
            変形階層: 階層1に6つのIK（右足、右つま先、左足、左つま先、右ひじ、左ひじ）、階層2に両目の付与
            角度制限: 右ひざ・左ひざ（124、127番）がX軸だけ、-180度～-0.5度。80～190
            ひじのIK: 右ひじＩＫ・左ひじIK（親は腕）。150～200
            曲線: センターと頭、0～80。IKオフ（左足、左つま先、左ひじ）: 105～135
            全ての親: 200～260

            このモデルに無い物（軸固定、移動の付与、複数の軸の角度制限）は move_rig で調べる。
            問い4: 180度を超える回転（両目、140）への付与の掛け方は、motion-value --bone 右目 と 両目 の角度の比で読む。
              答え（記録で確認）: 180度を超える分は近い方へ回る角度にしてから倍率を掛ける。引くのは360度ではなく6.28ラジアン（220度は-139.8175度）。
            """, WriteVmd: true, Images: [0, 110, 140]);
    }

    public static TestProject CreateRig(string path)
    {
        var model = Folders.Load(path);
        model.Bone(RigModel.Fixed,
            Turn(0, RigModel.Axis, 0), Turn(20, RigModel.Axis, 90), Turn(40, RigModel.Axis, 0),
            Turn(60, Vector3.UnitY, 90), Turn(80, Vector3.UnitZ, 90), Turn(100, RigModel.Axis, 0));
        model.Bone(RigModel.Source,
            Move(0, 0, 0, 0), Move(20, 2, 4, -6), Turn(40, Vector3.UnitY, 60), Turn(60, new Vector3(1, 2, 3), 120), Turn(80, Vector3.UnitZ, 200),
            new BoneKey(100, new Vector3(1, 1, 1), Around(Vector3.UnitX, -90)), Move(120, 0, 0, 0));
        // Still at first; then ordinary and local append differ.
        model.Bone(RigModel.SourceParent,
            Move(70, 0, 0, 0), new BoneKey(90, new Vector3(3, 1, -2), Around(new Vector3(1, 1, 0), 60)),
            new BoneKey(110, new Vector3(-2, 2, 1), Around(Vector3.UnitZ, -70)), Move(130, 0, 0, 0));
        model.Bone(RigModel.Late, Move(0, 0, 0, 0), new BoneKey(30, new Vector3(0, 3, 0), Around(Vector3.UnitZ, 90)), Move(60, 0, 0, 0));
        model.Bone(RigModel.ParentLater, Move(0, 0, 0, 0), new BoneKey(30, new Vector3(0, 0, 3), Around(Vector3.UnitX, 90)), Move(60, 0, 0, 0));
        foreach (var leg in RigModel.Legs)
        {
            model.Bone(leg.Ik,
                Move(100, 0, 0, 0), Move(120, 2, 3, 0), Move(140, -2, 5, 3), Move(160, 0, 4, -4), Move(180, 5, -5, 5), Move(200, 0, 0, 0));
        }

        model.Morph(RigModel.BoneMorph, new MorphKey(200, 0), new MorphKey(220, 1), new MorphKey(240, 0.5f), new MorphKey(260, 0));
        model.Morph(RigModel.GroupMorph, new MorphKey(260, 0), new MorphKey(280, 1), new MorphKey(300, 0));
        AddLater(model);

        return new TestProject("move_rig", new Project { Models = { model } }, $"""
            自作の小さなモデル rig.pmx。物理は「演算しない」。フレーム 0～400。

            軸固定: 「{RigModel.Fixed}」の軸は(1,1,0)。0～40は軸のまわり、40～100は軸から外れた回転
            付与（元は「{RigModel.Source}」、0～120）: 回転0.5倍、-1倍、2倍、移動0.5倍、回転と移動1倍、ローカル付与、付与の付与
                        元の親「{RigModel.SourceParent}」は0～70は止まり、70～130に動いて回る
            変形階層: 階層0のボーンが、階層1のボーン「{RigModel.Late}」から付与を受ける
            番号の順: 親の番号が自分より後のボーン
            IK（100～200）: 制限なし・回数3、X・Y・Zの制限、Y軸だけの制限、Z軸だけの制限。IKで曲がったボーンからの付与
            モーフ（200～300）: ボーンモーフ、グループモーフ（0.5倍）
            300～400は、300まで止まっている別のボーンだけが動く（問い22～28）。それまでのボーンは止まっている

            問い5: 軸固定のボーンに、軸から外れた回転のキーがあるとき（フレーム60は軸(0,1,0)で90度、80は(0,0,1)で90度）
              motion-value --bone {RigModel.Fixed} --frames 60,80 の回転が、書いたとおりか、軸(1,1,0)まわりに直されているかを見る。
              答え（記録で確認）: 書いたとおり。軸はキーの回転を変えない。
            問い17: ローカル付与は、元のボーンの何を受けるか（自分の親から見た値か、全体での値か）
              motion-value --bone ローカル と --bone 回転移動 を --frames 40,80,90,100,110 で比べる。40（元の親は動かない）では同じになるはず。
              80～110で同じなら、元の親の動きは入らない。違えば、「{RigModel.Source}」の全体での動き（親の動きを含む）と比べる。
              答え（記録で確認）: 全フレームで同じ。ローカル付与の旗は効かない。
            問い6: 階層が後のボーンから付与を受けると、同じフレームの値か、前のフレームの値か、0か
              motion-value --bone {RigModel.EarlyFollower} --frames 15,30 を「{RigModel.Late}」と比べる。
              答え（記録で確認）: 移動は同じフレーム、回転は前のフレーム。親が後の「先の子」も、前のフレームの親につく。
              こちらは前のフレームも毎回計算し直して同じ値にする（同じフレームは、いつも同じ絵になる）。
            問い22: 多重付与。付与を受けるボーン「{RigModel.ChainMiddle}」に自分のキーもあるとき、次の「{RigModel.ChainEnd}」へ何が伝わるか
              320: 受けた分だけなら Z軸まわり40度で、Xへ1動く。自分のキーも伝わるなら、X軸まわり60度が加わり、Zへも1動く。
              答え（記録で確認）: 自分のキーも伝わる。
            問い23: 同じボーンの、ボーンモーフとキーの順（「{RigModel.MorphAndKey}」、320はキーがX軸90度、モーフがZ軸90度）
              ボーンのX軸の向きが、モーフが先なら+Z、キーが先なら+Y。
              答え（記録で確認）: キーが先（+Y）。
            問い24: 物理後のボーン（剛体なし）。「{RigModel.AfterMiddle}」は階層1で「{RigModel.AfterSource}」から付与を受け、階層0の物理後のボーンがそれから受ける
              320: 「{RigModel.After}」がX軸まわり50度なら、物理後の旗が階層より優先。0度なら旗は使われていない。「{RigModel.AfterLocal}」（ローカル）も同じ。
              「{RigModel.AfterChild}」（物理後のボーンの、ふつうの子）は親について動くか。
              「{RigModel.OfAfter}」（階層2、物理後ではない）は、後で計算されるボーンからは付与の分を受けず、動かないはず。
              「{RigModel.AfterIk}」: 「{RigModel.BesideAfterIk}」（階層1）が回らなければ、IKも物理後に計算されている。
              答え（記録で確認）: 物理後の旗が階層より優先で、IKも同じ。物理後のボーンは、付与の回転は受けるが移動は受けない（元が自分の移動キーを
              持つ場合は、記録が無い）。「{RigModel.OfAfter}」は0ではなく前のフレームの回転を受ける。「{RigModel.AfterChild}」も前のフレームの親につく。
            問い25: 軸固定のボーンがIKで曲がるとき（「{RigModel.TwistIk}軸」、軸は(1,0,1)）
              「{RigModel.TwistIk}根」から見て、軸(1,0,1)の向きが変わらなければ、軸のまわりだけに回っている。違いが大きいのは313と348。
              答え（記録で確認）: 軸のまわりだけ。角度は、目標へ向く角度に、軸の向きの近さを掛けたもの。
            問い26: 三つの軸の角度をすべて動かせるリンク（「{RigModel.WideIk}中」）の、角度の分け方。違いが大きいのは346と350。
              答え（記録で確認）: Z、X、Yの順に分け、真ん中の角度は88度まで。
            問い27: IKの角度制限は、付与で受けた回転も数えるか（「{RigModel.AppendIk}中」、付与の元は「{RigModel.AppendIkSource}」）。違いが大きいのは348。
              答え（記録で確認）: 数えない。IKで曲がるボーンは付与の回転を失い、キーの姿勢から始まる（最初の一歩だけ、付与を受けた位置から測る）。
            問い28: IKより前に計算されるボーン「{RigModel.BeforeIk}」は、IKで曲がるボーンから何を受けるか
              320: X軸まわり-50度（付与で受けた分）だけなら、IKの分は入らない。340で、IKの分が入るかがはっきり違う。
              答え（記録で確認）: 入る。同じ階層のIKの後で、付与がもう一度計算される。
            問い29: IKは前のフレームの曲がりから始めるか
              200～300: 目標は元の位置に戻っている。「IK制限なし根」などが曲がったままなら、前のフレームから続けている。まっすぐなら、毎回キーの姿勢から。
              move_basic の33～45（左足首と左足ＩＫの距離）も同じ問いに答える。36で、0.34なら今の作りのまま、0.05なら回数が2倍、0.01なら前のフレームから。
              答え（記録で確認）: 始めない。毎回キーの姿勢から。
            """, Images: [0, 60, 90, 120, 240, 320, 340, 360]);
    }

    /// <summary>What no other project decides, on bones that stand still before. The numbers were calculated with each of the readings.</summary>
    private static void AddLater(ProjectModel model)
    {
        model.Bone(RigModel.ChainSource,
            Move(300, 0, 0, 0), new BoneKey(320, new Vector3(2, 0, 0), Around(Vector3.UnitZ, 80)), new BoneKey(360, new Vector3(0, 2, 0), Around(Vector3.UnitX, 100)), Move(400, 0, 0, 0));
        model.Bone(RigModel.ChainMiddle,
            Move(300, 0, 0, 0), new BoneKey(320, new Vector3(0, 0, 1), Around(Vector3.UnitX, 60)), new BoneKey(360, new Vector3(0, 0, -1), Around(Vector3.UnitY, 60)), Move(400, 0, 0, 0));
        model.Bone(RigModel.MorphAndKey, Turn(300, Vector3.UnitX, 0), Turn(320, Vector3.UnitX, 90), Turn(360, Vector3.UnitY, 60), Turn(400, Vector3.UnitX, 0));
        model.Morph(RigModel.MorphAndKey, new MorphKey(300, 0), new MorphKey(320, 1), new MorphKey(360, 0.5f), new MorphKey(400, 0));

        model.Bone(RigModel.AfterParent, Move(300, 0, 0, 0), new BoneKey(320, new Vector3(0, 0, 2), Around(Vector3.UnitZ, 40)), Move(400, 0, 0, 0));
        model.Bone(RigModel.AfterSource, Move(300, 0, 0, 0), new BoneKey(320, new Vector3(1, 0, 0), Around(Vector3.UnitX, 50)), new BoneKey(360, new Vector3(-1, 1, 0), Around(Vector3.UnitY, 90)), Move(400, 0, 0, 0));
        model.Bone(RigModel.AppendIkSource, Turn(300, Vector3.UnitX, 0), Turn(320, Vector3.UnitX, -50), Turn(360, Vector3.UnitX, -30), Turn(400, Vector3.UnitX, 0));
        foreach (var ik in RigModel.LaterIks)
        {
            model.Bone(ik, Move(300, 0, 0, 0), Move(320, 1, 2, 1), Move(340, -2, 4, 2), Move(360, 1, 3, -4), Move(380, 2, 2, 3), Move(400, 0, 0, 0));
        }
    }
}
