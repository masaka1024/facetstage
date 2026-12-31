using static FacetStage.Edit.Speech;

namespace FacetStage.Viewer;

/// <content>ベイク: the swing of physics as keys.</content>
internal static partial class Texts
{
    /// <summary>Stands in the names of the files.</summary>
    public static string Baked => Say("ベイク", "baked");

    // The window with the settings
    public static string BakeTitle => Say("物理演算のベイク", "bake the physics");
    public static string BakeAbout => Say(
        "揺れをキーにした、渡すためのファイルを作ります。受け取ったPCでも同じ揺れになります。開いている作品は変わりません。",
        "This makes files to hand over, with the swing as keys, so that it is the same on every PC. The open project does not change.");
    public static string BakeModels => Say("ベイクするモデル", "models to bake");
    public static string BakeLast => Say("終わりのフレーム", "last frame");
    public static string BakeOutputs => Say("出す物", "output");
    public static string BakeProject => Say("ベイクした作品（PMM）", "baked project (PMM)");
    public static string BakeMotions => Say("モーション（VMD）。モデルごとに1つ", "motions (VMD), one for each model");
    public static string BakeSwingOnly => Say("揺れだけ", "only the swing");
    public static string BakeEverything => Say("体の動きと表情も全部", "also all of the body and the face");
    public static string BakeNotes => Say("知っておくこと", "good to know");
    public static string BakeStart => Say("始める", "Start");
    public static string BakeLooks => Say("調べています…", "Looking at the project…");

    public static string BakeSwings(int bones) => Say($"揺れるボーン {bones}本", $"{bones} swinging {(bones == 1 ? "bone" : "bones")}");
    public static string BakeLastKey(int frame) => Say($"作品の最後のキーは {frame} です。", $"The last key of the project is at {frame}.");

    // The windows for the places
    public static string SaveBakedTitle => Say("ベイクした作品を保存", "save the baked project");
    public static string BakeFolderTitle => Say("モーション（VMD）を入れるフォルダー", "Folder for the motions (VMD)");

    /// <param name="files">All of them, without their folder.</param>
    public static string AskBakeOverwriting(IEnumerable<string> files) => Say(
        $"次のファイルは、もうあります。上書きしますか？{Lines(files.Select(WithMeaning))}",
        $"These files exist already. Overwrite them?{Lines(files.Select(WithMeaning))}");

    // While it is calculated, and after that
    public static string BakeRuns => Say("ベイク中", "baking");
    public static string BakeCancelled => Say("ベイクを中止しました。ファイルは書いていません。", "Baking was cancelled. No file was written.");
    public static string NotBaked => Say("ベイクできませんでした。", "Baking did not succeed.");
    public static string BakedInPart => Say("ベイクしたファイルの一部しか書けませんでした。", "Only a part of the baked files could be written.");

    /// <param name="count">Of the frames that are calculated and those that are compared with them, together.</param>
    public static string BakeState(int done, int count, TimeSpan elapsed, TimeSpan? remaining)
    {
        var frames = count / 2;
        var work = done >= count ? Say("ファイルに書いています…", "Writing the files…")
            : done < frames ? Say($"揺れを計算しています: {done} / {frames}フレーム", $"Calculating the swing: frame {done} of {frames}")
            : Say($"できた動きを確かめています: {done - frames} / {frames}フレーム", $"Checking the result: frame {done - frames} of {frames}");
        var left = done >= count ? null : remaining is { } time ? Clock(TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds))) : "";
        return $"{work}{Break}{Say("過ぎた時間", "Time passed")}: {Clock(elapsed)}{(left is null ? "" : Break + (left.Length == 0 ? RemainingUnknown : Say($"残り時間: 約{left}", $"Time left: about {left}")))}";
    }

    /// <param name="files">Without their folder.</param>
    /// <param name="warnings">Whole sentences. They come first, as nobody may miss them.</param>
    public static string BakeIsDone(IReadOnlyCollection<string> files, IReadOnlyCollection<string> warnings) => Say(
        $"ベイクしました。動きを直すときは、元の作品を直して、もう一度ベイクしてください。{BakeWarnings(warnings)}{Break}{Break}書いたファイル:{Lines(files.Select(WithMeaning))}",
        $"Baking is finished. To change a motion, please change the original project and bake again.{BakeWarnings(warnings)}{Break}{Break}Files written:{Lines(files.Select(WithMeaning))}");

    /// <param name="files">Those that are new all the same, without their folder.</param>
    public static string BakeHasFailed(string error, IReadOnlyCollection<string> files, IReadOnlyCollection<string> warnings) => error + BakeWarnings(warnings) + (files.Count == 0 ? "" : Say(
        $"{Break}{Break}次のファイルは、もう新しい物になっています。{Lines(files.Select(WithMeaning))}", $"{Break}{Break}These files are the new ones already:{Lines(files.Select(WithMeaning))}"));

    private static string BakeWarnings(IReadOnlyCollection<string> warnings) => warnings.Count == 0 ? "" : $"{Break}{Break}{Say("気をつけること:", "Please note:")}{Lines(warnings.Select(Details))}";

    /// <summary>The user has not asked for this one.</summary>
    private static string WithMeaning(string file) => Path.GetExtension(file).Equals(".emm", StringComparison.OrdinalIgnoreCase) ? Say($"{file}（エフェクトの割り当て）", $"{file} (effect assignment)") : file;

    // Why a model cannot be chosen
    public static string BakeWithoutFile => Say("モデルのファイルが見つからないので、どのボーンが物理で動くのか分かりません。", "The file of the model was not found, so nobody knows which bones are moved by physics.");
    public static string BakeWithoutSwing => Say("物理で動くボーンがありません。", "It has no bones that are moved by physics.");
    public static string BakeWithoutPlace => Say(
        "物理で動くボーンが作品に入っていないので、キーを打つ場所がありません。モデルを作品に入れ直すと、選べることがあります。",
        "The bones that physics moves are not in the project, so there is no place for their keys. It may help to load the model into the project again.");

    // Why it cannot be done
    public static string BakeWithoutPhysics => Say(
        "物理演算が「演算しない」になっているので、揺れを計算できません。メニューの「物理演算」で「常に演算」か「オン/オフモード」を選んでから、もう一度ベイクしてください。",
        "Physics is set to \"no calculation\", so there is no swing to bake. Please choose \"anytime\" or \"on/off mode\" in the menu \"physical operation\" and bake again.");
    public static string BakeAgain => Say(
        "ベイク済みの作品です。揺れはもうキーになっているので、計算し直せません。動きを直すときは、元の作品を直して、もう一度ベイクしてください。",
        "This project is baked already. Its swing is in the keys and is not calculated any more. To change a motion, please change the original project and bake that again.");
    public static string BakeWithoutModels => Say(
        "ベイクできるモデルがありません。物理で動くボーンのあるモデルを、作品に入れてください。モデルのファイルが見つからないときは、元の場所に戻してから、作品を開き直してください。",
        "There is no model that can be baked. Please load a model with bones that are moved by physics. If the file of a model was not found, put it back into its place and open the project again.");
    public static string BakeChoosesNoModel => Say("ベイクするモデルを、1つ以上選んでください。", "Please choose at least one model to bake.");
    public static string BakeWritesNothing => Say("出す物を選んでください。ベイクした作品（PMM）と、モーション（VMD）があります。", "Please choose what to write: the baked project (PMM), motions (VMD) or both.");
    public static string BakeNeedsPmm => Say("ベイクした作品の名前は、最後を「.pmm」にしてください。", "The name of the baked project has to end with \".pmm\".");

    /// <param name="why">One of those above.</param>
    public static string BakeNotThis(string model, string why) => Say($"モデル「{model}」はベイクできません。{why}このモデルを外してください。", $"The model \"{model}\" cannot be baked. {why} Please leave it out.");

    public static string BakeFramesOutside(int most) => Say($"終わりのフレームには、0から{most}までの番号を指定してください。", $"Please give a last frame from 0 to {most}.");

    public static string BakeNoFolder(string folder) => Say($"モーションを書くフォルダー「{folder}」がありません。今あるフォルダーを選んでください。", $"The folder \"{folder}\" for the motions does not exist. Please choose one that does.");

    public static string BakeOverProject(string file) => Say(
        $"「{file}」は、開いている作品か、その作品が使うファイルです。元の作品を残すため、別の名前か、別のフォルダーにしてください。",
        $"\"{file}\" is the open project or a file that it uses. To keep the original, please choose another name or another folder.");

    /// <param name="models">Their motions are too large.</param>
    /// <param name="most">In bytes.</param>
    public static string BakeMotionTooLarge(IReadOnlyCollection<string> models, long bytes, long most) => Say(
        $"モーション（VMD）が大きくなりすぎます。いちばん大きい物は約{SizeText(bytes)}になり、読み込めるのは約{SizeText(most)}までです。大きすぎるモデル: {QuotedAll(models.Take(NamesAtMost))}{AndMore(models.Count)}。モーションの代わりに、ベイクした作品（PMM）で渡してください。終わりのフレームを前にすると、モーションでも書けます。",
        $"The motions (VMD) would be too large. The largest would have about {SizeText(bytes)}, but only about {SizeText(most)} can be loaded. Too large: {QuotedAll(models.Take(NamesAtMost))}{AndMore(models.Count)}. Please hand over the baked project (PMM) instead of the motions, or choose an earlier last frame.");

    public static string BakeProjectTooLarge(long bytes, long most) => Say(
        $"ベイクした作品（PMM）が大きくなりすぎます。約{SizeText(bytes)}になり、開けるのは約{SizeText(most)}までです。終わりのフレームを前にするか、モデルを減らしてください。",
        $"The baked project (PMM) would be too large. It would have about {SizeText(bytes)}, but only about {SizeText(most)} can be opened. Please choose an earlier last frame or fewer models.");

    public static string BakeNeedsMemory(long bytes, long most) => Say(
        $"作品が長すぎて、メモリーが足りなくなるおそれがあります。揺れだけで約{SizeText(bytes)}を使いますが、ベイクできるのは約{SizeText(most)}までです。終わりのフレームを前にするか、モデルを減らしてください。",
        $"The project is so long that the memory may run out. The swing alone needs about {SizeText(bytes)}, but only about {SizeText(most)} can be baked. Please choose an earlier last frame or fewer models.");

    // What is good to know before
    public static string BakeGoesOn(int last, int end) => Say(
        $"作品はフレーム {end} まで続きますが、フレーム {last} より後は、ベイクしたモデルは揺れません。最後まで揺らすには、終わりのフレームを {end} にしてください。",
        $"The project goes on to frame {end}, but the baked models do not swing after frame {last}. To bake all of it, choose {end} as the last frame.");
    public static string BakeOthersChange => Say(
        "ベイクしないモデルの揺れは、ベイクする前と変わることがあります。全部のモデルを同じ揺れで渡すときは、全部を選んでください。",
        "The swing of the models that are not baked can differ from before. To hand over all models with the same swing, please choose all of them.");

    /// <param name="project">By so many bytes the baked project is larger; null when it is not written.</param>
    /// <param name="motions">So many bytes all motions have together; null when they are not written.</param>
    public static string BakeSize(long? project, long? motions) => Say(
        $"キーが増えるので、ファイルが大きくなります。{(project is { } added ? $"作品（PMM）は約{SizeText(added)}増えます。" : "")}{(motions is { } all ? $"モーション（VMD）は、合わせて約{SizeText(all)}です。" : "")}",
        $"The many keys make the files larger.{(project is not null ? $" The project (PMM) grows by about {SizeText(project.Value)}." : "")}{(motions is not null ? $" The motions (VMD) have about {SizeText(motions.Value)} together." : "")}");

    public static string BakeBonesNotInProject(string model, IReadOnlyCollection<string> bones) => Say(
        $"モデル「{model}」に、物理で動くのに、作品に入っていないボーンが{bones.Count}本あります。キーを打つ場所がないので、このボーンの揺れは残りません。モデルを作品に入れ直すと、直ることがあります。{QuotedAll(bones.Take(NamesAtMost))}{AndMore(bones.Count)}",
        $"In the model \"{model}\" physics moves {bones.Count} {(bones.Count == 1 ? "bone" : "bones")} that the project does not have. There is no place for keys, so this swing is lost. It may help to load the model into the project again. {QuotedAll(bones.Take(NamesAtMost))}{AndMore(bones.Count)}");

    public static string BakeParentsStay(IReadOnlyCollection<string> models) => Say(
        $"外部親は、モーション（VMD）に入りません。作品（PMM）で渡すと伝わります。{QuotedAll(models.Take(NamesAtMost))}{AndMore(models.Count)}",
        $"Outside parents are not in a motion (VMD). When you hand over the project (PMM), they arrive. {QuotedAll(models.Take(NamesAtMost))}{AndMore(models.Count)}");

    /// <param name="notes">Whole sentences.</param>
    public static string BakeMotionNotes(string model, IEnumerable<string> notes) => Say($"モデル「{model}」のモーション: {string.Concat(notes)}", $"Motion of the model \"{model}\": {string.Join(' ', notes)}");

    // What went wrong
    public static string BakeIsThere(IReadOnlyCollection<string> files) => Say(
        $"同じ名前のファイルが、もうあります。{QuotedAll(files.Take(NamesAtMost))}{AndMore(files.Count)}　置き換えないので、何も書いていません。",
        $"There are files with the same names already: {QuotedAll(files.Take(NamesAtMost))}{AndMore(files.Count)}. They are not replaced, so nothing was written.");

    public static string BakeNameIsTaken(string file) => Say(
        $"ベイクの間に、「{file}」という別のファイルができていました。そのファイルは残し、ベイクした物はその名前で書いていません。別の名前で、もう一度ベイクしてください。",
        $"Another file \"{file}\" appeared while baking. It was kept, and nothing was written with this name. Please bake again with another name.");

    public static string BakeChangedMeanwhile(string file) => Say(
        $"ベイクの間に、「{file}」の中身が変わりました。変わったファイルは残し、ベイクした物はその名前で書いていません。もう一度ベイクするか、別の名前にしてください。",
        $"\"{file}\" was changed while baking. The changed file was kept, and nothing was written with this name. Please bake again or choose another name.");

    /// <param name="reason">A whole sentence.</param>
    public static string BakeListNotWritten(string file, string reason) => Say(
        $"エフェクトの割り当て「{file}」を書けなかったので、ベイクした作品も残していません。何も書いていません。{reason}",
        $"The effect assignment \"{file}\" could not be written, so the baked project was not kept either. Nothing was written. {reason}");

    /// <summary>All is well but for this.</summary>
    public static string BakeFolderStays(string folder) => Say(
        $"途中で使ったフォルダー「{folder}」を消せませんでした。もう使わないので、消してかまいません。",
        $"The folder \"{folder}\", which was only needed meanwhile, could not be deleted. It is of no use any more, and you can delete it.");

    public static string BakeNotWritten(string file, string reason) => Say($"「{file}」を書けませんでした。{reason}", $"\"{file}\" could not be written. {Details(reason)}");

    public static string BakeWithoutMemory => Say(
        "メモリーが足りないため、ベイクできませんでした。終わりのフレームを前にするか、モデルを減らすか、ほかのソフトを閉じてから、もう一度試してください。",
        "There was not enough memory to bake. Please choose an earlier last frame or fewer models, or close other programs, and try again.");

    // When something baked comes in
    public static string IsBaked => Say("ベイク済みです。体の動きを直しても、揺れは付いてきません。", "This project is baked. When you change the motion of the body, the swing does not follow it.");
    public static string AskOnOffMode => Say("物理演算を「オン/オフモード」へ替えますか？", "Set physics to \"on/off mode\"?");
    public static string MarksDoNotCount => Say(
        "このモーションのキーには、物理演算を使わずにキーのとおりに動かす印が付いています。作品は今「常に演算」なので、このままではその印が効かず、揺れを計算し直します。",
        "This motion has keys that are to be used instead of the calculated swing. The project is set to \"anytime\", where such keys do not count, so the swing would be calculated again.");
    public static string OtherMarksCountToo => Say(
        "替えると、ほかのモデルにある同じ印のキーも効くようになり、そのモデルの揺れが変わることがあります。",
        "If you set it, such keys of the other models count too, and the swing of these models can change.");
    public static string SetOnOffAndLoad => Say("替えて読み込む", "Set it and load");
    public static string LoadWithoutOnOff => Say("替えずに読み込む", "Load only");

    /// <summary>Behind the first names: how many there are, when that is not all.</summary>
    private static string AndMore(int count) => count > NamesAtMost ? Say($"など、全部で{count}個", $" and others, {count} in all") : "";
}
