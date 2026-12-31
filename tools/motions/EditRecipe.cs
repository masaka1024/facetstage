using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FacetStage.Motions;

/// <summary>One recording of MMD's editing, as the person who makes it has to know it.</summary>
/// <param name="Name">Of its folder.</param>
/// <param name="Scene">The <see cref="EditScene"/> it starts from.</param>
/// <param name="Question">What the recording answers.</param>
/// <param name="Steps">Each is one thing to do. "[after]" is a place to save, and "[undo]" is Ctrl+Z and a save. "※" stands behind what was never seen on the screen.</param>
/// <param name="Worked">What one sees when it worked.</param>
internal sealed record EditRecipe(string Name, string Scene, string Question, string[] Steps, string Worked)
{
    /// <summary>The other files that it opens, which stand in its folder.</summary>
    public string[] Inputs { get; init; } = [];

    /// <summary>The other files that MMD writes.</summary>
    public string[] Results { get; init; } = [];

    /// <summary>How many further projects the steps have saved, after_2 and so on. A guess where it depends on what MMD shows: what does not exist is then stated in the folder.</summary>
    public int MoreSaves { get; init; }

    /// <summary>Starts from MMD as it opens and not from before.pmm, which is there for comparing only.</summary>
    public bool IsFresh { get; init; }

    public bool IsTrial { get; init; }

    /// <summary>Which files of MMD's must be there at the end, "after" among them.</summary>
    public IEnumerable<string> Saves => Steps.SelectMany(s => Regex.Matches(s, @"\[(after\w*|undo)\]")).Select(m => m.Groups[1].Value is "undo" ? "after_undo" : m.Groups[1].Value);

    /// <summary>All files that a complete recording has, before.pmm apart.</summary>
    public IEnumerable<string> Expected => Saves.Concat(Enumerable.Range(2, MoreSaves).Select(n => $"after_{n}")).Select(s => s + ".pmm").Concat(Results);

    // GUESSED, from what the desktop control of stage 2 took: nobody has made one of these yet.
    private const double Opening = 40, Step = 12, Saving = 20;

    public double Minutes => (Opening + (Steps.Length * Step) + (Saves.Count() * Saving) + (MoreSaves * (Step + Saving))) / 60;

    /// <param name="hash">Of before.pmm, SHA-256.</param>
    public string Write(EditScene scene, string hash)
    {
        var text = new StringBuilder();
        text.Append(string.Create(CultureInfo.InvariantCulture, $"""
            # {Name}

            **問い:** {Question}

            目安 {Minutes:0.0} 分。画面の言葉と共通の決まりは、1つ上のフォルダーの `一覧.md` の「共通の操作」。「※」は、画面でまだ確かめていない名前や場所。

            ## 開く物

            {(IsFresh ? "何も開かない。MMDを閉じ、ファイルを渡さずに起動し直す。`before.pmm` は、後で比べるためだけにある。" : Opened(scene))}

            ## 操作


            """).ReplaceLineEndings("\n"));
        foreach (var (i, step) in Steps.Index())
        {
            var line = Regex.Replace(step, @"\[(after\w*)\]", "「名前を付けて保存」で、このフォルダーに `$1.pmm` として保存")
                .Replace("[undo]", "`Ctrl+Z` を1回押し、画面が戻ったかを見て、`after_undo.pmm` に保存");
            text.Append(CultureInfo.InvariantCulture, $"{i + 1}. {line}。\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"\n## うまくいったとき\n\n{Worked}\n\nできる物（全部そろえる。作らなかった物は、`省いた物.txt` に理由を書く）: {string.Join("、", Expected.Select(e => $"`{e}`"))}\n");
        text.Append(CultureInfo.InvariantCulture, $"\n## before.pmm の中身（{Scene}）\n\nSHA-256: {hash}\n\n{scene.Notes.ReplaceLineEndings("\n")}\n");
        return text.ToString();
    }

    private static string Opened(EditScene scene) => $"""
        このフォルダーの `before.pmm`（記録用の写し `testdata\MMD_記録用` のMMDで）。

        ## 開いた直後に見えるはずの状態

        {string.Join("\n", EditState.Describe(scene.Document).Select(l => $"- {l}"))}

        違うときは、`観察.md` に書いてから、手でこの状態にする（値まで同じにはしなくてよい）。
        """;
}
