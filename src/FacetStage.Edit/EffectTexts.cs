using static FacetStage.Edit.Speech;

namespace FacetStage.Edit;

/// <summary>What the edits of the effects say when they are refused, in one place like the texts of the window, which this part cannot see.</summary>
internal static class EffectTexts
{
    private static string Unchanged => Say("割り当ては変えていません。", " The assignment was not changed.");

    public static string NoObject => Say("選んだモデルかアクセサリが、作品にありません。" + Unchanged, "The selected model or accessory is not in the project." + Unchanged);
    public static string NoTab => Say("選んだタブが、作品にありません。オフスクリーンのタブは、そのエフェクトを外すとなくなります。" + Unchanged, "The selected tab is not in the project. An offscreen tab goes away when its effect is removed." + Unchanged);
    public static string DefaultOfTarget => Say(
        "オフスクリーンの(default)は、エフェクトの中で決まっているので、変えられません。モデルかアクセサリを選んで割り当ててください。" + Unchanged,
        "The (default) of an offscreen tab is set within the effect and cannot be changed. Please select a model or an accessory." + Unchanged);
    public static string DefaultWithoutFile => Say("(default)にするエフェクトのファイルがありません。" + Unchanged, "There is no effect file for (default)." + Unchanged);
    public static string MmdFolderNotKnown => Say(
        "エフェクトの場所がMMDのフォルダーから書いてありますが、そのフォルダーが分かりません。MMDのフォルダーを指定してから、もう一度保存してください。",
        "The places of effects are given from the folder of MMD, but that folder is not known. Please choose the MMD folder and save again.");
    public static string NoList => Say("エフェクトの割り当て（.emm）ではありません", "This is not an effect assignment (.emm)");
    public static string NothingToApply => Say("このファイルには、エフェクトの割り当てがありません。" + Unchanged, "This file has no effect assignments." + Unchanged);

    public static string Compiled(string file) => Say(
        $"「{file}」は、DirectX 9専用に変換してあるエフェクト（.fxo）です。FacetStageでは使えません。元の「.fx」のファイルを選んでください。{Unchanged}",
        $"\"{file}\" is an effect that was compiled for DirectX 9 only (.fxo). FacetStage cannot use it. Please choose the original \".fx\" file.{Unchanged}");

    public static string NoEffect(string file) => Say($"「{file}」は、エフェクトのファイル（.fx、.fxsub、.fxm）ではありません。{Unchanged}", $"\"{file}\" is not an effect file (.fx, .fxsub, .fxm).{Unchanged}");

    public static string NoVertices(string file) => Say($"「{file}」には頂点がないので、エフェクトを割り当てられません。{Unchanged}", $"\"{file}\" has no vertices, so no effect can be assigned to it.{Unchanged}");

    /// <summary>The others of the same edit have got it.</summary>
    public static string LeftOut(IReadOnlyList<string> files) => Say(
        $"頂点がないので、エフェクトを割り当てられない物は、変えていません（{string.Join("、", files.Take(5).Select(f => $"「{f}」"))}{(files.Count > 5 ? $"など{files.Count}個" : "")}）。",
        $"Objects without vertices cannot have an effect and were not changed: {string.Join(", ", files.Take(5).Select(f => $"\"{f}\""))}{(files.Count > 5 ? $" and others ({files.Count} in all)" : "")}.");

    public static string NoMaterial(int material, int count) => Say($"材質の番号 {material} はありません（材質は{count}個）。{Unchanged}", $"There is no material number {material} (the model has {count}).{Unchanged}");

    public static string MaterialsLeftOut(int[] materials, int count) => Say(
        $"ファイルにある材質の番号 {string.Join("、", materials.Take(5))}{(materials.Length > 5 ? $" など{materials.Length}個" : "")} は、このモデルにないので使いませんでした（材質は{count}個）。",
        $"Material numbers of the file that this model does not have were left out: {string.Join(", ", materials.Take(5))}{(materials.Length > 5 ? $" and others ({materials.Length} in all)" : "")} (the model has {count} materials).");

    /// <summary>One of several lines of a file; the others count.</summary>
    public static string LineLeftOut(EditException refusal) => Say(
        "割り当てのうち1行を使いませんでした。" + refusal.Message.Replace(Unchanged, "", StringComparison.Ordinal),
        "One line of the assignment was not used. " + refusal.Message.Replace(Unchanged, "", StringComparison.Ordinal));

    public static string Foreign(string file) => Say(
        $"「{file}」は、ネットワークの場所（\\\\で始まる場所）にあります。安全のため、作品からはこの場所のファイルを開きません。このPCにコピーするか、共有フォルダーにドライブ文字を割り当てて、そこから選んでください。{Unchanged}",
        $"\"{file}\" is on a network place (one that begins with \\\\). For safety, a project does not open files there. Please copy it to this PC, or give the shared folder a drive letter and choose it from there.{Unchanged}");

    public static string BadPlace(string file, string reason) => Say($"「{file}」は使えません。{reason}{Unchanged}", $"\"{file}\" cannot be used. {Details(reason)}{Unchanged}");

    public static string NotWritable(string file, string letter) => Say(
        $"「{file}」には、MMDのファイルに書けない文字「{letter}」があります。フォルダーかファイルの名前を変えるか、別の場所に置いてください。{Unchanged}",
        $"\"{file}\" has the letter \"{letter}\", which cannot be written into files of MMD. Please rename the folder or the file, or put it somewhere else.{Unchanged}");
}
