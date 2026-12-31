using System.Globalization;
using System.Text;

namespace FacetStage.Motions;

/// <summary>Which of our grid pictures must be in a recording: known by their numbers, below 200 for films.</summary>
internal enum GridKind
{
    /// <summary>Not known before, or not of interest.</summary>
    NotAsked,
    None,
    Film,
    Picture,
    Either,
}

/// <summary>A film or a play that the recorder must have seen from its first to its last frame.</summary>
/// <param name="Model">The file of a model that is in it.</param>
/// <param name="Least">How many pictures it must have at least, and <paramref name="Most"/> at most: they tell the rate at which MMD played.</param>
internal sealed record MotionRun(string Model, int Last, int Least, int Most = int.MaxValue);

/// <summary>A file that MMD, MME or the person who records leaves in the folder of a recording.</summary>
/// <param name="Name">With the extension; below the folder of the recording.</param>
internal sealed record OutputFile(string Name)
{
    /// <summary>Of a picture or a film; 0 when that is not known before.</summary>
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>Pictures in a second that were asked for, for a film.</summary>
    public int Rate { get; init; }

    /// <summary>The frames that a film was asked for.</summary>
    public int First { get; init; }
    public int Last { get; init; }

    /// <summary>How many pictures MMD gives for these: all that begin before the frame behind the last one.</summary>
    public int Count => (((Last - First + 1) * Rate) + 29) / 30;

    /// <summary>Whether a film must have a sound; null when that is what the recording asks.</summary>
    public bool? HasSound { get; init; }

    /// <summary>TIME and ELAPSEDTIME must be readable, or the effects did not work.</summary>
    public bool HasTimes { get; init; }

    public GridKind Grid { get; init; }

    /// <summary>The grid is that behind the board of "capture3", not that on it.</summary>
    public bool HasBoard { get; init; }

    /// <summary>Files of the same recording that would be the same if a step had been left out.</summary>
    public string[] Unlike { get; init; } = [];

    /// <summary>What must stand in a text or an assignment; of a project, names of models, accessories and backgrounds.</summary>
    public string[] Mentions { get; init; } = [];

    /// <summary>For a project that MMD saves: the one that was opened, which has the same models and accessories. Null when it has others.</summary>
    public string? Start { get; init; }

    /// <summary>For a project that MMD saves after it has written the model with 拡張モデル保存: the file of that model, below the folder of the recording. MMD goes on with it, in place of the one in <see cref="Start"/>.</summary>
    public string? Switched { get; init; }

    /// <summary>For a project that MMD saves: the one before it, that which was opened or the last that was saved.</summary>
    public string? Against { get; init; }

    /// <summary>In what it must differ from <see cref="Against"/>, as the texts of PmmCompare begin; empty when it must be the same. Null when that is not known.</summary>
    public string[]? Changes { get; init; }

    /// <summary>In what else it may differ.</summary>
    public string[] MayChange { get; init; } = [];

    /// <summary>A file of the same recording that must be the same, or a mark was not put back.</summary>
    public string? Like { get; init; }

    /// <summary>A photo of a window: it must show something.</summary>
    public bool IsPhoto { get; init; }

    /// <summary>For a project: how many keys of the face it must have behind the frame 0, where every row has one anyway; for the record of the recorder: how many frames.</summary>
    public int Least { get; init; }

    /// <summary>For a project that got the keys of a song: between which frames its last key of a lip must be. Another song ends elsewhere.</summary>
    public (int First, int Last)? LipsEnd { get; init; }

    /// <summary>For a motion: the project that was saved in the same state. It must have the same keys of the face, each row shifted alike.</summary>
    public string? KeysOf { get; init; }

    /// <summary>For the motion of the recorder: what it must have seen, in this order. Others may stand between them.</summary>
    public MotionRun[] Runs { get; init; } = [];

    /// <summary>Two of these files one after the other may be the same.</summary>
    public bool MayRepeat { get; init; }

    /// <summary>Whatever is there is right, be it whole or not.</summary>
    public bool IsFree { get; init; }

    /// <summary>The extension.</summary>
    public string Kind => Path.GetExtension(Name).ToLowerInvariant();
}

/// <summary>One thing to do.</summary>
/// <param name="Text">What to do.</param>
/// <param name="Files">What is there afterwards.</param>
internal sealed record OutputStep(string Text, params OutputFile[] Files)
{
    /// <summary>Which questions it answers (numbers of <see cref="OutputRecipes.Questions"/>), and what one has to look at in the files for that.</summary>
    public (string Question, string Look)[] Answers { get; init; } = [];

    /// <summary>The project that is opened, without the extension.</summary>
    public string? Opens { get; init; }

    /// <summary>What the user sees or hears of it beside MMD's own window, so that it needs a permission of its own; null for nothing.</summary>
    public string? Disturbs { get; init; }

    /// <summary>How often MMD may come to the front: about once for each dialog. Null when the project and the files tell.</summary>
    public int? Dialogs { get; init; }

    public int ComesToFront => Dialogs ?? ((Opens is null ? 0 : 1) + Files.Sum(f => f.IsPhoto || f.Kind == ".txt" || f.Name.StartsWith(@"run\", StringComparison.Ordinal) ? 0 : f.Kind == ".avi" ? 2 : 1));

    /// <summary>Guessed. A film counts by its pictures.</summary>
    public double Seconds { get; init; } = 8;
}

/// <summary>One recording: a folder with the projects that MMD opens, the instructions, and later what MMD made.</summary>
internal sealed record OutputRecipe(string Name, string Purpose, OutputStep[] Steps)
{
    public bool IsTrial { get; init; }

    /// <summary>MMD has to be started anew with record.ini, so that the recorder writes down the motion.</summary>
    public bool IsArmed { get; init; }

    /// <summary>Why MMD has to be started anew for it; null when it goes on in the one that runs.</summary>
    public string? Start { get; init; }

    /// <summary>The questions that the steps name.</summary>
    public IReadOnlyDictionary<string, string> Questions { get; init; } = OutputRecipes.Questions;

    /// <summary>What <see cref="OutputStep.Disturbs"/> of the steps says.</summary>
    public string[] Disturbs => [.. Steps.Select(s => s.Disturbs).OfType<string>().Distinct()];

    /// <summary>The mouse must really be moved, so messages are not enough.</summary>
    public bool NeedsMouse { get; init; }

    /// <summary>What tells that all went well.</summary>
    public required string Worked { get; init; }

    public IEnumerable<OutputFile> Expected => Steps.SelectMany(s => s.Files);

    /// <summary>False when nothing like it was ever recorded, so that a time would only be made up.</summary>
    public bool IsTimed { get; init; } = true;

    public double Minutes => Steps.Sum(s => s.Seconds) / 60;

    /// <param name="hash">SHA-256 of a file of the folder.</param>
    public string Write(IReadOnlyList<OutputProject> projects, Func<string, string> hash, IEnumerable<string> inputs)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"# {Name}\n\n{Purpose}\n\n{(IsTimed ? $"目安 {Minutes:0.0} 分" : "時間の目安はない（似た記録がまだない）")}。言葉と、窓の部品の番号は、1つ上のフォルダーの `一覧.md` の「共通の操作」。「※」は、まだ誰も見ていない名前や場所。画面の言葉を読み、違えば `観察.md` に書く。\n");
        if (Start is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n**MMDを起動し直す記録。** 動いているMMDを閉じてから始める。わけ: {Start}。\n");
        }

        if (Disturbs.Length > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n**【使う人の画面に出る記録: {string.Join("、", Disturbs)}】** この許可があるときだけ行う。該当する操作には【】の印がある。\n");
        }

        if (IsArmed)
        {
            text.Append("\n起動の前に、`MMD_記録用\\record.ini` を次の3行にする（`out` はこのフォルダーの `run`、完全な場所で）。終わったら `arm=0` に戻す。\n\n```\narm=1\nmode=motion\nout=（このフォルダー）\\run\n```\n");
        }

        text.Append("\n## 開く物\n\n");
        foreach (var project in projects)
        {
            text.Append(CultureInfo.InvariantCulture, $"- `{project.File}.pmm`{(project.Emm is null ? "" : $"（`{project.File}.emm` も自動で読まれる）")}: {project.Notes}\n");
        }

        text.Append("\n違って見えるときは、進めずに `観察.md` に書く。\n\n## 操作\n\n");
        foreach (var (i, step) in Steps.Index())
        {
            text.Append(CultureInfo.InvariantCulture, $"{i + 1}. {(step.Disturbs is null ? "" : $"【{step.Disturbs}】")}{step.Text}。\n");
            if (step.Files.Length > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"   - できる物: {string.Join("、", step.Files.Select(f => $"`{f.Name}`"))}\n");
            }

            foreach (var file in step.Files.Where(f => f.Changes is not null))
            {
                text.Append(CultureInfo.InvariantCulture, $"   - `{file.Against}.pmm` との違い（テストが見る）: {(file.Changes!.Length > 0 ? string.Join("、", file.Changes) : "なし")}{(file.MayChange.Length > 0 ? $"。変わってもよい: {string.Join("、", file.MayChange)}" : "")}\n");
            }

            foreach (var (question, look) in step.Answers)
            {
                text.Append(CultureInfo.InvariantCulture, $"   - 問い{question}「{Questions[question]}」: {look}\n");
            }
        }

        text.Append(CultureInfo.InvariantCulture, $"\n## うまくいったとき\n\n{Worked}\n\n作れなかった物は、`省いた物.txt`（UTF-8）に、1行に1つ `ファイル名: 理由` と書く。書かないと、テストは失敗する。\n\nテストが「おかしい」と言う物を、見て、それがMMDの本当の働きだと分かったときは、同じ形で `確かめた物.txt` に、見た理由を書く（録り直さなくてよい）。\n");
        text.Append("\n## 始まりのファイル（SHA-256）\n\n");
        text.Append(CultureInfo.InvariantCulture, $"- {OutputParts.HashesFromRecording} {hash(OutputParts.HashesFromRecording)}\n");
        foreach (var file in projects.SelectMany(p => p.Emm is null ? new[] { p.File + ".pmm" } : [p.File + ".pmm", p.File + ".emm"]).Concat(inputs))
        {
            text.Append(CultureInfo.InvariantCulture, $"- {file} {hash(file)}\n");
        }

        return text.ToString();
    }
}
