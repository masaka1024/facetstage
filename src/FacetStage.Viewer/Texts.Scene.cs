using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>The panels of the camera mode, and the small window for gravity. The names on them are those that MMD has.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording ChangingViewAngle { get; } = new("視野角の変更", "change view angle");
    public static Wording SwitchingPerspective { get; } = new("パースの切り替え", "switch perspective");
    public static Wording ChangingFollowed { get; } = new("ボーン追従の変更", "change followed bone");
    public static Wording ResettingCamera { get; } = new("カメラの初期化", "reset camera");
    public static Wording ChangingLight { get; } = new("照明の変更", "change light");
    public static Wording ResettingLight { get; } = new("照明の初期化", "reset light");
    public static Wording ChangingSelfShadow { get; } = new("セルフ影の変更", "change self shadow");
    public static Wording ChangingAccessory { get; } = new("アクセサリの変更", "change accessory");
    public static Wording RegisteringRows { get; } = new("選んだ行の登録", "register selected rows");

    // Rows of the timeline
    public static Wording CameraRow { get; } = new("カメラ", "camera");
    public static Wording LightRow { get; } = new("照明", "light");
    public static Wording SelfShadowRow { get; } = new("セルフ影", "s shadow");
    public static Wording GravityRow { get; } = new("重力", "gravity");

    // The camera
    public static string FollowLabel => Say("ボーン追従", "follow bone");
    public static string FollowedModelName => Say("ボーン追従のモデル", "model that the camera follows");
    public static string FollowedBoneName => Say("ボーン追従のボーン", "bone that the camera follows");
    public static string FollowsNone => Say("なし", "none");
    public static string BoneHasNoPlace => Say("追っていたボーンの場所が、まだ分かりません。変えませんでした。絵が出てから、もう一度「なし」を選んでください。", "The place of the followed bone is not known yet. Nothing was changed. Please choose \"none\" again when the picture is there.");

    // The light
    public static string Red => Say("赤", "R");
    public static string Green => Say("緑", "G");
    public static string Blue => Say("青", "B");
    public static string LightColor => Say("照明の色", "color of the light");
    public static string LightDirection => Say("照明の向き", "direction of the light");

    // The self shadow
    public static string ShadowRangeLabel => Say("影範囲", "shadow range");
    public static string FineShadows => Say("綺麗", "detail");
    public static string FarShadows => Say("遠方", "far");

    // The accessories
    public static string AccessoryListName => Say("アクセサリの一覧", "list of accessories");
    public static string AccessoryParentName => Say("アクセサリの親のモデル", "parent model of the accessory");
    public static string AccessoryBoneName => Say("アクセサリの親のボーン", "parent bone of the accessory");
    public static string ParentGround => Say("地面", "ground");
    public static string AccessoryPlace => Say("アクセサリの位置", "position of the accessory");
    public static string AccessoryAngle => Say("アクセサリの角度", "angle of the accessory");
    public static string AccessorySize => Say("アクセサリの大きさ", "size of the accessory");
    public static string AccessoryOpacity => Say("アクセサリの濃さ", "opacity of the accessory");
    public const string SizeMark = "Si", OpacityMark = "Tr", TurnMark = "R";

    // Gravity
    public static string GravityTitle => Say("重力設定", "gravity setting");
    public static string GravityStrength => Say("加速度", "acceleration");
    public static string GravityNoise => Say("ノイズ", "noise");
    public static string GravityDirection => Say("向き", "direction");
    public static string AddsNoise => Say("ノイズ付加", "add noise");
    public static string RegisterButton => Say("登録", "register");
}
