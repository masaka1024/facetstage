using FacetStage.Edit;
using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>モデル拡張: what is changed of a model itself, and saving it as a new file. The names of the windows and of what is in them are those that MMD has.</content>
internal static partial class Texts
{
    // Steps of undo
    public static Wording ChangingEnglishNames { get; } = new("英語名の編集", "edit English names");
    public static Wording ChangingToons { get; } = new("トゥーンの変更", "change toon textures");
    public static Wording UsingNewModel { get; } = new("新しいモデルへの切り替え", "switch to the new model");

    // The small windows
    public static string EnglishNamesTitle => Say("英語名編集", "edit English name");
    public static string ModelNameLabel => Say("モデル名", "Model Name");
    public static string BoneNameLabel => Say("ボーン名", "Bone Name");
    public static string MorphNameLabel => Say("表情名", "Facial Name");
    public static string FrameNameLabel => Say("区分名", "Division Name");
    public static string PreviousName => Say("<", "<");
    public static string NextName => Say(">", ">");
    public static string EnglishNamesHint => Say("Enterキーで、次の名前へ進みます。", "Press Enter to go to the next name.");
    public static string ToonsTitle => Say("トゥーンテクスチャ", "toon texture");
    public static string ToonsHint => Say("選べるのは、共有のトゥーンと、モデルと同じフォルダーにある絵です。", "You can choose the shared toons and the pictures in the folder of the model.");
    public static string UnusedToons => Say("灰色のトゥーンは、使っている材質がないので変えられません。", "A gray toon is used by no material, so it cannot be changed.");

    private static string RulesOfAuthors => Say("配られているモデルは、作者の決まりで改造や再配布ができないことがあります", "The authors of models may forbid changing or redistributing them");

    /// <summary>The window for the file says it itself, in its title. Where that is cut off the questions around it say it too.</summary>
    public static string SaveModelTitle => Say("拡張モデル保存　－　" + RulesOfAuthors, "save enhanced model - " + RulesOfAuthors);
    public static Wording ReadingBeforeModels { get; } = new("ファイルを読み込んでいます。モデルに保存していない変更があるので、読み込みが終わってから、もう一度操作してください。", "Files are being read. Models have unsaved changes, so please try again when reading is finished.");
    public static string PmdFilter => Say("PMDモデル（*.pmd）|*.pmd", "PMD models (*.pmd)|*.pmd");
    public static string PmxFilter => Say("PMXモデル（*.pmx）|*.pmx", "PMX models (*.pmx)|*.pmx");
    public static string SaveModelButton => Say("保存する", "Save");
    public static string LeaveModelButton => Say("保存しない", "Don't save");
    public static string StayButton => Say("キャンセル", "Cancel");
    public static string UseButton => Say("使う", "Use it");
    public static string KeepOldModelButton => Say("今のモデルのままにする", "Keep the present model");
    public static string CopyButton => Say("コピーする", "Copy");
    public static string WithoutCopyButton => Say("コピーしない", "Don't copy");
    public static string SaveSoButton => Say("このまま保存する", "Save anyway");
    public static string PicturesElsewhere => Say("モデルの絵が、保存するフォルダーにそろっていません。", "Not all pictures of the model are in the folder where you save it.");
    public static string ModelsStillToSave => Say("モデルの変更も残っています。「ヘルプ」の「モデル拡張」の「拡張モデル保存」で保存できます。", "Changes of models are still unsaved too. You can save them with \"help\", \"enhance model\", \"save enhanced model\".");

    /// <param name="index">From 0.</param>
    public static string ToonLabel(int index) => Say($"ﾄｩｰﾝ{index + 1:00}", $"tex{index + 1:00}");

    /// <param name="label">What the name is of.</param>
    public static string EnglishOf(string label) => Say($"{label}（英語）", $"{label} (English)");

    public static string ModelChanged(string model) => Say(
        $"「{model}」を変えました。作品（.pmm）には入りません。「ヘルプ」の「モデル拡張」の「拡張モデル保存」で、新しいモデルとして保存してください。",
        $"\"{model}\" was changed. The change does not go into the project (.pmm). Please save it as a new model with \"help\", \"enhance model\", \"save enhanced model\".");

    public static string AskSavingModel(string model) => Say($"モデル「{model}」に、保存していない変更があります。新しいモデルとして保存しますか？", $"The model \"{model}\" has unsaved changes. Save it as a new model?");

    public static string AboutSavingModel => Say(
        $"英語名やトゥーンなどの変更は、作品（.pmm）には入りません。「{LeaveModelButton}」を選ぶと、変更が失われます。元のモデルのファイルは、どちらでも変わりません。{RulesOfAuthors}。",
        $"Changes such as English names and toons do not go into the project (.pmm). If you choose \"{LeaveModelButton}\", they are lost. The original model file does not change either way. {RulesOfAuthors}.");

    public static string AskUsingModel(string file) => Say($"「{file}」に保存しました。この作品でも、新しいモデルを使いますか？", $"Saved as \"{file}\". Use the new model in this project too?");

    public static string AboutUsingModel => Say(
        $"「{UseButton}」を選ぶと、作品のモデルが新しいファイルに替わります。動き、表示、エフェクトの割り当てはそのままです。「元に戻す」で戻せます。{RulesOfAuthors}。",
        $"With \"{UseButton}\" the model of the project is replaced by the new file. Motions, display and effect assignments stay. You can go back with \"undo\". {RulesOfAuthors}.");

    public static string ModelIsUsed(string file) => Say($"作品のモデルを「{file}」に替えました。作品も保存してください。", $"The model of the project is now \"{file}\". Please save the project too.");

    public static string ModelIsNotUsed(string file) => Say($"「{file}」に保存しました。作品のモデルは替えていません。", $"Saved as \"{file}\". The model of the project was not replaced.");

    public static string AboutPictures(IReadOnlyList<string> missing, IReadOnlyList<string> others) => string.Join(Environment.NewLine + Environment.NewLine, new[]
    {
        missing.Count == 0 ? "" : Say($"次の絵がありません。コピーしないと、新しいモデルではその絵が出ません。{Lines(Some(missing))}",
            $"These pictures are missing there. If they are not copied, the new model is shown without them.{Lines(Some(missing))}"),
        others.Count == 0 ? "" : Say($"次の絵は、同じ名前の別の絵があるか、フォルダーの外にあるので、コピーできません。新しいモデルでは、見え方が変わることがあります。{Lines(Some(others))}",
            $"These pictures cannot be copied, as there is another one with the same name or they are outside of the folder. The new model may look different.{Lines(Some(others))}"),
    }.Where(text => text.Length > 0));

    private static IEnumerable<string> Some(IReadOnlyList<string> names)
    {
        const int most = 10;
        return names.Count <= most ? names : names.Take(most).Append(Say($"ほかに{names.Count - most}個", $"and {names.Count - most} more"));
    }
}
