using FacetStage.Edit;
using System.Text.RegularExpressions;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>The menus 表示, 背景 and 物理演算, as far as they are settings.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording ChangingRate { get; } = new("fps制限の変更", "change fps limit");
    public static Wording ChangingCapture { get; } = new("ｽｸﾘｰﾝ用ｷｬﾌﾟﾁｬの変更", "change screen capture mode");
    public static Wording ChangingPhysics { get; } = new("物理演算の種類の変更", "change physics mode");

    // The small windows
    public static string PictureWidth => Say("幅", "width");
    public static string PictureHeight => Say("高さ", "height");
    public static string Brightness => Say("明るさ", "brightness");
    public static string AboutShadowColor => Say("1がふつうで、0に近いほど黒くなります。", "1 is normal; the nearer to 0, the darker it gets.");
    public static string AboutEdgeColor => Say("PMDのモデルに使います。PMXのモデルの輪郭は、材質の色のままです。", "This is for PMD models. The outline of PMX models keeps the color of the material.");

    public static string ViewIsHeld => Say("カメラに追従しているので、視点は変えられません。「追従」を外すと、自由に動かせます。", "The view follows the camera, so it cannot be changed. Switch off \"track\" to move it freely.");

    /// <summary>Said when the lines cannot be as thin as in MMD.</summary>
    public static Wording LinesAreWide { get; } = new(
        "このPCでは、ワイヤーフレームの線が、MMDより少し太くなります。Windowsとグラフィックボードのドライバーを新しくすると、直ることがあります。",
        "On this PC the lines of the wire frame are a little thicker than in MMD. Updating Windows and the driver of the graphics card may help.");

    /// <summary>Whatever else stands there, it looks as if the project were lost.</summary>
    public static Wording ModelsAreHidden { get; } = Wording.Of(() => Say(
        $"「{PlainName(Command.HideModel)}」がオンなので、モデルは見えません。メニューの「表示」の「{PlainName(Command.HideModel)}」か、Shift＋Vで、また見えるようになります。",
        $"\"{PlainName(Command.HideModel)}\" is on, so the models cannot be seen. Switch it off with \"{PlainName(Command.HideModel)}\" in the menu \"view\", or press Shift+V."));

    /// <summary>What there is of them, one below the other.</summary>
    public static string Lines(params string?[] parts) => string.Join(Environment.NewLine, parts.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>As in the menu, without the letter for the keyboard.</summary>
    public static string PlainName(Command command) => KeyInName().Replace(NameOf(command), "").Replace("&&", "&");

    public static Wording Switching(Command command) => Wording.Of(() => Say($"{PlainName(command)}の切り替え", $"switch {PlainName(command)}"));

    public static Wording Changing(Command command) => Wording.Of(() => Say($"{PlainName(command)}の変更", $"change {PlainName(command)}"));

    public static string OptionsNotKept(string why) => Say($"この設定は今は使いますが、次に開いたときのために書いておくことができませんでした。{why}", $"This setting is used now, but it could not be kept for the next time. {Details(why)}");

    [GeneratedRegex(@"\s*\(&.\)")]
    private static partial Regex KeyInName();
}
