using System.Numerics;
using FacetStage.Scene;
using static FacetStage.Motions.Shared;

namespace FacetStage.Motions;

internal static class CameraScene
{
    public static TestProject Create(Folders folders)
    {
        var miku = Folders.Load(folders.Miku);
        miku.Bone("右腕", 
            Turn(260, Vector3.UnitZ, 0), Turn(270, new Vector3(0, 1, 1), 50), Turn(300, new Vector3(0, 1, 1), 100), Turn(330, Vector3.UnitZ, -60), Turn(340, Vector3.UnitZ, 0));
        miku.Bone("センター", Move(270, 0, 0, 0), Move(300, 5, 2, 0), Move(330, 0, 0, 0));
        var middle = new Vector3(0, 10, 0);
        var follow = new Parent(0, miku.Info.Bone("右手首"));
        var there = new Vector3(10, 20, 10);
        var turned = new Vector3(0, Radians(90), 0);

        var project = new Project { Models = { miku } };
        project.Camera.AddRange(
        [
            Project.FirstCamera,
            new CameraKey(20, -45, middle, new Vector3(Radians(-30), 0, 0)),
            new CameraKey(40, -45, middle, new Vector3(0, 0, Radians(45))),
            new CameraKey(60, -45, middle, new Vector3(Radians(-20), Radians(130), Radians(-60))),
            new CameraKey(70, -45, middle, Vector3.Zero),
            new CameraKey(90, -45, middle, Vector3.Zero) { ViewAngle = 75 },
            new CameraKey(100, -45, middle, Vector3.Zero) { ViewAngle = 10 },
            new CameraKey(110, -45, middle, Vector3.Zero),
            new CameraKey(120, -45, middle, Vector3.Zero) { Perspective = false },
            new CameraKey(130, -30, middle, new Vector3(0, Radians(40), 0)) { Perspective = false, ViewAngle = 50 },
            new CameraKey(140, -45, middle, Vector3.Zero),
            // A cut: nothing may be drawn between the two.
            new CameraKey(150, -45, middle, Vector3.Zero),
            new CameraKey(151, -20, new Vector3(0, 16, 0), new Vector3(0, Radians(-50), 0)),
            new CameraKey(160, -20, new Vector3(0, 16, 0), new Vector3(0, Radians(-50), 0)),
            new CameraKey(161, -45, middle, Vector3.Zero),
            // The curves of X, Y and Z, then those of rotation, distance and view angle.
            new CameraKey(170, -45, new Vector3(0, 10, 0), Vector3.Zero),
            new CameraKey(200, -45, there, Vector3.Zero) { X = A, Y = B, Z = C, R = D, L = D, V = D },
            new CameraKey(230, -65, there, turned) { ViewAngle = 60, R = A, L = B, V = C, X = D, Y = D, Z = D },
            new CameraKey(260, -45, middle, Vector3.Zero),
            // A place and an angle of its own, while the wrist turns: only so the ways to calculate the centre differ.
            new CameraKey(270, -45, new Vector3(6, 2, -4), new Vector3(Radians(-10), Radians(25), 0)) { Follow = follow },
            new CameraKey(330, -45, new Vector3(-3, 5, 2), new Vector3(Radians(15), Radians(-20), 0)) { Follow = follow },
            new CameraKey(331, -45, middle, Vector3.Zero),
            new CameraKey(350, 5, middle, Vector3.Zero),    // behind the point it looks at
        ]);
        project.Light.AddRange(
        [
            Project.FirstLight,
            new LightKey(30, new Vector3(1, 0.5f, 0), new Vector3(-0.5f, -1, 0.5f)),
            new LightKey(60, new Vector3(0, 0.25f, 1), new Vector3(1, 0, 0)),
            new LightKey(61, new Vector3(0.602f), new Vector3(0, 0, 1)),
            new LightKey(230, new Vector3(0.602f), new Vector3(0, 0, 1)),
            new LightKey(260, new Vector3(0.602f), new Vector3(-0.5f, -0.5f, 0)),
        ]);

        return new TestProject("camera", project, $"""
            付属の初音ミクとカメラ、照明。物理は「演算しない」。再生はカメラ・照明の編集のまま。フレーム 0～350。

            0～70      回転: X-30度（20）、Z45度（40）、3軸（60）
            70～110    視野角 30→75→10→30
            120～130   遠近オフ
            150/151、160/161  切り替え（隣り合うキー）
            170～200   位置X・Y・Zで違う曲線。200～230 回転・距離・視野角で違う曲線
            270～330   ミクの右手首を追従（ミクは動き、手首は回る）。位置の値は(6,2,-4)→(-3,5,2)、角度の値も変わる
            331～350   距離が正（見る点を通り越す）
            照明: 0～60 色、60 向き(1,0,0)、61～230 向き(0,0,1)で一定、230～260 向き

            問い10: 補間24バイトの並び（X、Y、Z、回転、距離、視野角の順か）
              motion-camera --frames 170,180,185,190 の「位置」。割合は、X÷10、(Y－10)÷10、(Z＋45)÷10。
            {CurveTable("ABC", MmdAssumptions.CameraCurveUnit, 170, 30, 10, 15, 20)}
              答え（記録で確認）: X=A、Y=B、Z=C。
              続けて --frames 210,215,220。割合は、「前」の向きの角度÷90、(位置と(10,20,10)の距離－45)÷20、(視野角－30)÷30。
            {CurveTable("ABC", MmdAssumptions.CameraCurveUnit, 200, 30, 10, 15, 20)}
              答え（記録で確認）: 回転=A、距離=B、視野角=C。
            問い11: 照明の向きは空間に固定か、カメラと一緒に回るか
              motion-camera --frames 170,230 の「照明の向き」。照明は(0,0,1)で一定、カメラは90度回る。値が変わればカメラの向きが混ざっている。
              続けて --frames 0,245,260。キーの向きの長さは1ではない（0は1.22、260は0.71）。記録の長さが1なら、MMDが長さをそろえている。
              245は(0,0,1)と(-0.5,-0.5,0)の間。そろえる前に混ぜていれば(-0.41,-0.41,0.82)、そろえてからなら(-0.5,-0.5,0.71)（カメラが回っていないとき。
              245ではカメラも戻る途中なので、値はカメラの向きで回して比べる。Light_MatchesMmd がそうしている）。
              答え（記録で確認）: カメラと一緒に回る。長さはそろえず、キーの値をそのまま混ぜる（0は1.22、245は0.61、260は0.71）。
            問い12: 遠近オフの旗（ファイルでは1をオフとした）
              motion-camera --frames 110,120,125,130 の遠近。110がオンで、120、125、130がオフなら1がオフ（オフのキーは120と130）。逆なら旗の意味が逆。
              115がオンで135がオフなら、次のキーまで変わらない。
              答え（記録で確認）: 1がオフで、次のキーまで続く。オフのときの絵は、横幅が距離と同じ（120で45、130で30）。16:9なので「高さ」は
              距離×9÷16（120で25.31、130で16.88）。視野角は関係ない。16:9以外の絵で、幅と高さのどちらが決まるかは未確認。
            問い20: 視野角は、キーの間で整数に丸められるか
              motion-camera --frames 80,95,210 の視野角。丸めないなら 52.5、42.5、31.9。
              答え（記録で確認）: 丸めない。
            問い13: 追従の中心は、ボーンの位置に位置の値を足したものか
              motion-camera --frames 270,300,330 --distance 45 の「見る点」と、motion-value --bone 右手首 の同じフレームを比べる。
              位置の値: 270は(6,2,-4)、300は(1.5,3.5,-1)、330は(-3,5,2)。見る点－手首の位置が
                この値のままなら、位置をそのまま足している。この値を手首の回転で回したものなら、手首の軸に沿って足している。
                0なら、位置の値を使っていない。
              「前」の向きが角度の値だけで決まる（270なら上下-10度、左右25度）か、手首の回転も加わるかも見る。
              答え（記録で確認）: 見る点が手首の位置にあり、カメラは手首と一緒に回り、そのうえで角度の値だけ回る。位置のXとYは、見る点の、絵の横と縦へのずれ、
              Zが見る点からカメラまでの距離（ここでは-4から2）。「距離」の値（-45）は使われない。だから --distance 45 の「見る点」には意味が無い。
              未確認: 距離がZと「距離」のどちらの曲線で変わるか（ここではどちらも直線）、追従から別のボーンや「なし」へ離れたキーで移る間。
            問い21: 追従が始まる前の区間で、位置の値はもう次のキーへ動いているか
              motion-camera --frames 262,265,268 --distance 45 の「見る点」。動いているなら265で(3,6,-2)、待っているなら(0,10,0)、
              手首の位置へ向かっているならどちらでもない。
              答え（記録で確認）: もう動いている。
            問い16: 隣り合うキー（150/151、160/161、330/331）の間
              30fpsの記録には整数のフレームしかないので、キーのフレームで値が切り替わることだけが分かる。間に絵が出るか、そのとき混ざるかは
              camera_60（60fpsで出力）の motion-camera --frames 150,150.5,151 で読む。照明の60、60.5、61も同じ記録で読む。60fpsの記録にも半端なフレームが無ければ、決められない。
              答え（記録で確認）: カメラは次のキーまで動かずに切り替わる。照明は混ざる。
            """, WriteVmd: true, Images: [0, 40, 60, 125, 151, 215, 300, 350]);
    }
}
