using static FacetStage.Edit.Speech;

namespace FacetStage.Edit;

/// <summary>The names of rows that no file has. They stand here because the window, which has all other texts, cannot be seen from this part.</summary>
internal static class TimelineTexts
{
    public static string Display => Say("表示・IK・外親", "Disp/IK/OP");
    public static string Morphs => Say("表情", "Facial");
    public static string Camera => Say("カメラ", "camera");
    public static string Light => Say("照明", "light");
    public static string SelfShadow => Say("セルフ影", "s shadow");
    public static string Gravity => Say("重力", "gravity");

    /// <summary>Not in MMD, which does not show these bones at all.</summary>
    public static string InNoGroup => Say("枠にない物", "in no group");

    /// <summary>When the model file is missing nobody knows the groups.</summary>
    public static string Bones => Say("ボーン", "bone");

    /// <summary>In the list for 範囲選択, written as there.</summary>
    public static string AllKeys => Say("全ﾌﾚｰﾑ", "All frame");
    public static string SelectedBones => Say("選択ﾎﾞｰﾝ", "Sel Bone");
    public static string SelectedMorphs => Say("選択表情", "Sel facial");
    public static string DisplayKeys => Say("表示･IK･外親", "disp/IK/OP");
    public static string AllMorphKeys => Say("全表情ﾌﾚｰﾑ", "All facial");
    public static string AllBoneKeys => Say("全ボーンﾌﾚｰﾑ", "All bone");

    public static string NoName => Say("（名前なし）", "(no name)");
}
