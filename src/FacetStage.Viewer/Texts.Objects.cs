using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>Models and accessories that come and go, their orders, and what hangs on what. The names of the windows and of what is in them are those that MMD has.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording LoadingModel { get; } = new("モデルの読込", "load model");
    public static Wording RemovingModel { get; } = new("モデルの削除", "delete model");
    public static Wording LoadingAccessory { get; } = new("アクセサリの読込", "load accessory");
    public static Wording RemovingAccessory { get; } = new("アクセサリの削除", "delete accessory");
    public static Wording ChangingDrawOrder { get; } = new("モデル描画順の変更", "change model draw order");
    public static Wording ChangingCalculationOrder { get; } = new("モデル計算順の変更", "change model calculate order");
    public static Wording ChangingAccessories { get; } = new("アクセサリの編集", "edit accessories");
    public static Wording HangingOn { get; } = new("外部親の登録", "register outside parent");
    public static Wording HangingOnInPlace { get; } = new("外部親とフレームの登録", "register outside parent and frame");

    // Files
    public static string ModelTitle => Say("モデルの読込", "load model");
    public static string ModelFilter => Say("モデル（*.pmd;*.pmx）|*.pmd;*.pmx|すべてのファイル（*.*）|*.*", "models (*.pmd;*.pmx)|*.pmd;*.pmx|all files (*.*)|*.*");
    public static string AccessoryTitle => Say("アクセサリの読込", "load accessory");
    public static string AccessoryFilter => Say("アクセサリ（*.x;*.vac）|*.x;*.vac|すべてのファイル（*.*）|*.*", "accessories (*.x;*.vac)|*.x;*.vac|all files (*.*)|*.*");
    public static string IsNoModel => Say("アクセサリのファイルです。アクセサリ操作の「読込」を使ってください。", "This file is an accessory. Please use \"load\" in the panel \"accessory manipulation\".");
    public static string IsNoAccessory => Say("モデルのファイルです。モデル操作の「読込」を使ってください。", "This file is a model. Please use \"load\" in the panel \"model manipulation\".");
    public static Wording PreparingFiles { get; } = new("絵の準備をしています。初めて使うエフェクトがあると、数分かかることがあります。", "Preparing the picture. With effects that are used for the first time this can take several minutes.");

    public static string ReadingGivenUp => Say("読み込みをやめました。作品は変えていません。", "Reading was cancelled. The project was not changed.");

    // The small windows
    public static string OkButton => Say("OK", "OK");
    public static string UpButton => Say("上", "up");
    public static string DownButton => Say("下", "down");
    public static string RemoveButton => Say("削除", "Delete");
    public static string ModelInformation => Say("モデル情報", "model info");
    public static string ModelComment => Say("モデルの説明", "about the model");
    public static string DrawOrderTitle => Say("モデル描画順設定", "model draw order");
    public static string CalculationOrderTitle => Say("モデル計算順設定", "model calculate order");
    public static string AccessoriesTitle => Say("アクセサリ設定", "accessory");
    public static string AccessoryNameLabel => Say("アクセサリ名", "accessory name");
    public static string AfterModels => Say("番目より後のアクセサリはモデル描写後に描写する", ": later accessories are drawn after the models");
    public static string OuterParentTitle => Say("外部親設定", "outside parent");
    public static string TargetBone => Say("対象ボーン", "target bone");
    public static string OuterParentModel => Say("外部親モデル", "parent model");
    public static string OuterParentBone => Say("外部親ボーン", "parent bone");
    public static string WholeModel => Say("ルート", "root");
    public static string KeptNumbers => Say("対象ボーンの相対位置角度(自動計算)", "relative position and angle of the target bone (automatic)");
    public static string HangButton => Say("外親登録", "register OP");
    public static string KeepPlaceButton => Say("フレーム登録", "register frame");
    public const string NoNumber = "------";

    public static Wording IsReading(string name) => Wording.Of(() => Say($"「{name}」を読み込んでいます。", $"Reading \"{name}\"."));

    public static string NotLoaded(string name, string reason) => Say($"「{name}」を読み込めませんでした。作品は変えていません。{reason}", $"\"{name}\" could not be loaded. The project was not changed. {Details(reason)}");

    public static string NotShown(string reason) => Say($"絵に出せなかったので、変える前に戻しました。{reason}", $"It could not be brought into the picture, so the change was taken back. {Details(reason)}");

    /// <summary>When there is nothing to go back to: the project has it, and the picture not.</summary>
    public static string NotShownAndNotBack(string reason) => Say($"今の作品を絵に出せません。絵は前のままです。{reason}", $"The present project cannot be brought into the picture. The picture is the earlier one. {Details(reason)}");

    /// <summary>MMD goes on with この操作は元に戻す事はできません, which is not so here.</summary>
    public static string AskRemovingModel(string name) => Say(
        $"モデル：{name}を削除します{Break}モデルのフレームデータも全て削除されます{Break}またアクセサリでこのモデルに追従するものは地面に追従するように変更されます{Break}{Break}削除してもよろしいですか？",
        $"The model \"{name}\" will be deleted.{Break}All frame data of the model will be deleted too.{Break}Accessories that follow this model will follow the ground instead.{Break}{Break}Delete it?");

    /// <inheritdoc cref="AskRemovingModel"/>
    public static string AskRemovingAccessory(string name) => Say(
        $"アクセサリ：{name}を削除します{Break}アクセサリのフレームデータも全て削除されます{Break}{Break}削除してもよろしいですか？",
        $"The accessory \"{name}\" will be deleted.{Break}All frame data of the accessory will be deleted too.{Break}{Break}Delete it?");

    private static string Break => Environment.NewLine;
}
