using static FacetStage.Edit.Speech;

namespace FacetStage.Edit;

/// <summary>What the changes of models say to the user, in one place like the texts of the window, which this part cannot see.</summary>
internal static class DraftTexts
{
    private static string NotWanted => Say(
        "変更がもう要らないときは、作品を保存してから、開き直した時に「消す」を選ぶと、次からは尋ねません。「消す」を選ぶと、自動保存した作品も消えます。",
        "If you do not need the changes any more, save the project, open the program again and choose \"Delete\"; then you will not be asked again. \"Delete\" also deletes the automatic copy of the project.");
    public static string Unchanged => Say("変えていません。", " Nothing was changed.");
    public static string ModelName => Say("モデル名", "model name");
    public static string Comment => Say("モデル情報", "model info");
    public static string IsMissing => Say("このモデルのファイルが見つからないので、変えられません。", "The file of this model was not found, so it cannot be changed.");
    public static string NumberTwice => Say(
        "この作品には、同じ番号のモデルが2つあります。どちらの変更か分からなくなるので、モデル拡張は使えません。片方のモデルを消して、もう一度読み込むと、使えるようになります。",
        "Two models in this project have the same number. It would not be clear which of them a change belongs to, so models cannot be enhanced. If you delete one of the two and load it again, it becomes possible.");
    public static string TooManyPictures => Say("このモデルのファイルには、これ以上、絵を足せません。もう使っている絵か、共有のトゥーンを選んでください。", "No more pictures can be added to the file of this model. Please choose a picture that is used already, or a shared toon.");
    public static string OriginalChanged => Say(
        "元のモデルのファイルが、開いた後に別のプログラムで書き換えられています。今の変更とは合わないので、保存できません。作品を保存して開き直し、もう一度変更してください。変更は、作品を閉じるまで残っています。",
        "Another program has changed the original model file since it was opened. Your changes do not fit it any more, so they cannot be saved. Please save the project, open it again and make the changes again. Your changes stay until you close the project.");
    public static string NoOriginal => Say("元のモデルのファイルの場所が分からないので、保存できません。", "The place of the original model file is not known, so it cannot be saved.");
    public static string CopyDamaged => Say(
        "自動保存のうち、モデルの変更（英語名、トゥーンなど）は、壊れているので戻せませんでした。作品は戻しています。モデルを変えていたら、もう一度変えてください。",
        "The changes of models (English names, toons and so on) in the automatic copy are damaged and could not be restored. The project was restored. If you had changed a model, please change it again.");
    public static string CopyNotRead => Say(
        "自動保存のうち、モデルの変更（英語名、トゥーンなど）のファイルを、今は読めないので、戻せませんでした。別のプログラムが使っているのかもしれません。作品は戻しています。自動保存は消さずに残します。FacetStageを開き直し、もう一度「戻す」を選ぶと、変更も戻ります。" + NotWanted,
        "The changes of models (English names, toons and so on) in the automatic copy cannot be read now and were not restored. Another program may be using the file. The project was restored. The automatic copy is kept. Start FacetStage again and choose \"Restore\" once more, and the changes come back too. " + NotWanted);
    public static string CopyMissing => Say(
        "自動保存のうち、モデルの変更（英語名、トゥーンなど）のファイルがなくなっているので、戻せませんでした。作品は戻しています。モデルを変えていたら、もう一度変えてください。",
        "The file with the changes of models (English names, toons and so on) is missing from the automatic copy, so they could not be restored. The project was restored. If you had changed a model, please change it again.");

    public static string BoneName(string bone) => Say($"ボーン「{bone}」の英語名", $"English name of the bone \"{bone}\"");

    public static string MorphName(string morph) => Say($"表情「{morph}」の英語名", $"English name of the facial expression \"{morph}\"");

    public static string FrameName(string frame) => Say($"区分「{frame}」の英語名", $"English name of the division \"{frame}\"");

    /// <summary>For the English window alone; in the Japanese one the file format itself says which of these it is.</summary>
    /// <param name="room">How many bytes there are; null when there is no limit.</param>
    public static string NameRefused(string what, string text, int? room) => Say("",
        $"\"{text}\" cannot be the {what}. It must have one line and only letters that the file can have{(room is { } most ? $", and at most {most} bytes, of which a Japanese letter needs two" : "")}.");

    public static string ToonNotUsed(int index) => Say($"トゥーン{index + 1:00}を使う材質が、このモデルにありません。", $"This model has no material that uses toon {index + 1:00}.");

    public static string AnotherModel(string file) => Say($"「{file}」は、元と違うモデルになっています。作品のモデルは替えていません。", $"\"{file}\" is a different model than the original. The model of the project was not replaced.");

    public static string OriginalNotRead(string file) => Say(
        $"元のモデル「{file}」を読めないので、保存できません。ファイルが元の場所にあることを確かめて、もう一度保存してください。変更はそのまま残っています。",
        $"The original model \"{file}\" cannot be read, so it cannot be saved. Please make sure that the file is where it was, and save again. Your changes are still there.");

    public static string IsUsed(string file) => Say(
        $"「{file}」は、この作品が使っているファイルか、「元に戻す」で戻るファイルなので、上書きできません。別の名前にしてください。",
        $"\"{file}\" is used by this project, or would be used after \"undo\", so it cannot be overwritten. Please choose another name.");

    public static string HasAnotherModel(string file, string model) => Say(
        $"「{file}」には、この作品のモデル「{model}」の変更を保存してあるので、上書きできません。別の名前にしてください。",
        $"\"{file}\" has the saved changes of the model \"{model}\" of this project, so it cannot be overwritten. Please choose another name.");

    public static string WrongEnding(string ending) => Say($"このモデルは「{ending}」の名前で保存してください。", $"Please save this model with a name that ends in \"{ending}\".");

    public static string PictureNotCopied(string name) => Say($"絵「{name}」をコピーできませんでした。", $"The picture \"{name}\" could not be copied. ");

    public static string NotFitting(string model) => Say(
        $"モデル「{model}」の変更（英語名、トゥーンなど）は、モデルのファイルが変わったか見つからないので、戻せませんでした。作品は戻しています。自動保存は消さずに残します。モデルのファイルを元に戻してからFacetStageを開き直し、もう一度「戻す」を選ぶと、変更も戻ります。{NotWanted}",
        $"The changes of the model \"{model}\" (English names, toons and so on) could not be restored, as its file has changed or was not found. The project was restored. The automatic copy is kept. Put the model file back, start FacetStage again and choose \"Restore\" once more, and the changes come back too. {NotWanted}");

    public static string NeverFitting(string model) => Say(
        $"モデル「{model}」の変更（英語名、トゥーンなど）は、作品のモデルに合わないので、戻せませんでした。作品は戻しています。もう一度変えてください。",
        $"The changes of the model \"{model}\" (English names, toons and so on) do not fit the model of the project and could not be restored. The project was restored. Please make the changes again.");
}
