using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FacetStage.Motions;

/// <summary>
/// Writes a folder for each recording of MMD's editing: before.pmm, the files it opens, and 手順.md; and 一覧.md for all. A folder that holds anything of the
/// recording itself is left as it is, instructions too: they say what was done.
/// </summary>
internal static class EditFiles
{
    /// <summary>The folder for our own model, beside those of the recordings.</summary>
    public const string Parts = "部品";

    private const string Before = "before.pmm", Steps = "手順.md";

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <returns>For each recording whether its folder was written; false for one that is recorded already.</returns>
    public static List<(EditRecipe Recipe, bool IsWritten)> Write(Folders folders)
    {
        var names = Path.Combine(folders.Out, Parts, NamesModel.File);
        WriteModel(folders.Out, names);
        var scenes = EditScenes.Create(folders, names).ToDictionary(s => s.Name);
        var projects = scenes.ToDictionary(s => s.Key, s => s.Value.Write());
        var done = EditRecipes.All.Select(r => (r, WriteRecipe(r))).ToList();
        File.WriteAllText(Path.Combine(folders.Out, "一覧.md"), List(), Utf8);
        return done;

        bool WriteRecipe(EditRecipe recipe)
        {
            var (scene, folder) = (scenes[recipe.Scene], Path.Combine(folders.Out, recipe.Name));
            if (IsRecorded(recipe, folder))
            {
                return false;
            }

            var inputs = recipe.Inputs.Select(i => scene.Inputs.Single(s => s.Name == i)).Append((Before, projects[recipe.Scene]));
            Directory.CreateDirectory(folder);
            foreach (var (name, bytes) in inputs)
            {
                File.WriteAllBytes(Path.Combine(folder, name), bytes);
            }

            File.WriteAllText(Path.Combine(folder, Steps), recipe.Write(scene, HashOf(projects[recipe.Scene])), Utf8);
            return true;
        }
    }

    private static void WriteModel(string output, string path)
    {
        var bytes = NamesModel.Write();
        if (File.Exists(path) && !IsSame(path, bytes)
            && EditRecipes.All.FirstOrDefault(r => (r.Name == "model_add" || r.Scene == EditScenes.Names) && IsRecorded(r, Path.Combine(output, r.Name))) is { } recorded)
        {
            throw new IOException($"「{path}」が変わりますが、それを使った記録「{recorded.Name}」がもうあります。その記録を別の場所へ移してから、やり直してください。");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Writes before.pmm of a recording again, in case MMD saved over it, but never other bytes than those it was recorded from.</summary>
    /// <returns>Null when done, else why not.</returns>
    public static string? Restore(Folders folders, string name)
    {
        var folder = Path.Combine(folders.Out, name);
        if (EditRecipes.All.FirstOrDefault(r => r.Name == name) is not { } recipe || !File.Exists(Path.Combine(folder, Steps)))
        {
            return $"記録「{name}」がありません。";
        }

        var project = EditScenes.Create(folders, Path.Combine(folders.Out, Parts, NamesModel.File)).Single(s => s.Name == recipe.Scene).Write();
        if (!File.ReadAllText(Path.Combine(folder, Steps)).Contains(HashOf(project), StringComparison.Ordinal))
        {
            return $"「{name}」は、今の作り方とは違う before.pmm から始まっています。書き直しませんでした。";
        }

        File.WriteAllBytes(Path.Combine(folder, Before), project);
        return null;
    }

    /// <summary>Whether there is anything that was not written here.</summary>
    private static bool IsRecorded(EditRecipe recipe, string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).Except([Before, Steps, .. recipe.Inputs]).Any();

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsSame(string path, byte[] bytes) => File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);

    private static string List()
    {
        var all = EditRecipes.All;
        var controls = all.Count(r => r.Name.StartsWith("control_", StringComparison.Ordinal));
        var rows = all.Select((r, i) => string.Create(CultureInfo.InvariantCulture,
            $"| {i + 1} | `{r.Name}` | {r.Scene} | {(r.Scene is EditScenes.Stage or EditScenes.Empty ? "カメラ" : "モデル")} | {r.Saves.Count()}{(r.MoreSaves > 0 ? $"＋約{r.MoreSaves}" : "")} | {r.Minutes:0.0} | {(r.IsTrial ? "試し" : "")} |"));
        return $"""
            # MMDの編集の記録: 一覧

            `tools\motions` が書き出した物（`dotnet run --project tools\motions -- edit`）。直すときはプログラムを直して書き出し直す。記録した物（after、VMD、`観察.md` など）が1つでもあるフォルダーには、`手順.md` も含めて何も書かない。

            操作の記録 {all.Length - controls} 個と、何もしないで保存する記録 {controls} 個。MMDの中で合わせて約 {all.Sum(r => r.Minutes):0} 分（うち試し {all.Where(r => r.IsTrial).Sum(r => r.Minutes):0} 分）。まだ1つも録っていない推測で、開くのに40秒、1つの操作に12秒、保存1回に20秒とした。

            ## 始める前

            - PCを使う人の許可を得る。MMDが1つも動いていないことを見る。
            - 使うのは `testdata\MMD_記録用\MikuMikuDance.exe` だけ。`record.ini` が `arm=0` であることを見る。
            - 元のMMD、Vulkan版、`確認用`、`MMD_記録用` のハッシュを、前と後で比べる（`tools\record.ps1` の記録と同じやり方）。`reference_edit` の `before.pmm` も入れる。
            - MMDの窓を最大にする。日本語入力はオフ、NumLockはオン。
            - **`Ctrl+S` と「上書き保存」は使わない。** `before.pmm` が書き換わる。書き換えたら、`dotnet run --project tools\motions -- edit --before <名前>` で、その記録の始まりと同じバイトに戻す（ほかのファイルは触らない）。

            ## 順番

            上から順に行う。`new_project` の前だけMMDを起動し直す。同じ「作品」の中では、MMDを閉じずに「開く」で次の `before.pmm` を開く。モデルの編集とカメラモードの切り替えは、作品のファイルに入っているので手では要らない。
            「試し」の後で一度止まり、下の「試しの後に決めること」を見る。

            | 番 | 名前 | 作品 | モード | 保存 | 分 | |
            |---|---|---|---|---|---|---|
            {string.Join("\n", rows)}

            ## 共通の操作

            | すること | やり方 | 確かさ |
            |---|---|---|
            | 開く | ファイルメニューの「開く」に `before.pmm` の完全な場所を打つ。1つ目はMMDの起動のときに渡してもよい | 起動のときに渡すほうは段階2で実績あり |
            | 保存 | ファイルメニューの「名前を付けて保存」に、`手順.md` のあるフォルダーと名前を完全な場所で打つ。`.emm` も一緒にできる（残してよい） | 項目の名前は画面で確かめる |
            | 次の作品を開くとき | 「保存しますか」と聞かれたら、保存しない | 聞かれるかは未確認。最初の1回で書く |
            | フレームへ移る | フレーム操作の数の欄に打ってEnter | Enterで登録もされないか、最初の1回で見る |
            | 枠を開く | フレーム窓の枠の名前の左の印を押す。名前を押すと、枠の中の全ボーンの選択になる | 名前のほうは説明書（5.21） |
            | ボーンを選ぶ | フレーム窓のボーン名を押す。押すたびに選択が入れ替わる | 説明書（5.21） |
            | キーを選ぶ | 印を押す。`Shift`を押しながらで追加と解除 | 説明書（2.01、6.20） |
            | キーのドラッグ | 赤い印を左ボタンで押し、分けて動かし、離す | 説明書（2012/08/15の版）。開始に要る画素は未確認 |
            | 元に戻す | `Ctrl+Z`。効かなければ編集メニューの項目 | 未確認。`undo_steps` で決まる |
            | 自動設定、線形補間、軸の「すべて」 | 補間曲線の欄 | 説明書（7.10、7.11） |
            | 「外」「物理」「登録」 | モデル操作、ボーン操作の欄 | 説明書（9.00、9.05） |
            | メニューの項目 | 「編集」メニューの「数値入力」「角度0化」、「表情」の2項目、「背景」のアクセサリ編集は説明書にある | ほかの項目がどのメニューにあるかは推測。違えば `観察.md` に書いて、あった所で行う |
            | 画素の数え方 | マウスを送るプログラムの画素。窓の大きさ、絵の左上と右下、Windowsの拡大率を1回 `観察.md` に書く。ドラッグは5回以上に分け、1回ごとに30ミリ秒待つ | |

            作品のファイルに入らず、MMDの中に残る物: 補間曲線の自動設定、「物理」ボタン、global／local、曲線の軸、コピーした中身。`手順.md` が変えた物は、終わったら戻す。コピーした中身は、そのつど作り直す。

            ## 1つ終わるごとに

            1. `観察.md` に、尋ねられた文、手順と違ったこと、書くように言われた物を残す（何もなければ作らない）。
            2. `dotnet run --project src\FacetStage.Compare -- pmm <フォルダー>\before.pmm <フォルダー>\after.pmm` で、違いが「うまくいったとき」に合うか見る。続きのファイル（after_2 など）は、手順でその直前にある保存と比べる。直前が `after_undo.pmm` ならそれと比べる（戻せていてもいなくても、それが始まりの状態）。その後で `Ctrl+Y` を押す手順では `after.pmm` と比べ、やり直せなかったときは `観察.md` に書いて `after_undo.pmm` と比べる。
            3. 同じ作品の `control_…` にも出る違いは、操作の結果ではない。
            4. 手順にある保存を1つでも作らなかったら、そのフォルダーの `省いた物.txt`（UTF-8）に、1行に1つ `after_3.pmm: 理由` と書く。書かないと、テストは記録がそろっていないと見て読まない。`手順.md` の予想より項目が多ければ、番号を飛ばさずに続ける。
            5. うまくいかなかった物をやり直すときは、そのフォルダーの `after*.pmm`、`保存した物.vmd`／`.vpd`、`.emm`、`観察.md`、`省いた物.txt` を消す。前の物が残ると、MMDが上書きを尋ね、古い覚え書きも混ざる。

            ## 試しの後に決めること

            - `control_bones` で、選択中のキーとボーン、フレーム、登録していない値が保たれなかったら: 残りの記録の「開いた直後の状態」を手で作る手間が増える（1個あたり1～2分）。まず作品の作り方を直せないか考える。
            - `pose_numbers` で旗の意味が逆だったら: `EditState.cs` の `Pose` を直して書き出し直す。
            - 開いた枠が「ＩＫ、体(上)、体(下)」でなければ: `EditState.cs` の `Open` の並びの推測が違う。
            - `paste` で元に戻せなければ: `after_undo` は省いてよい（`undo_steps` だけ行い、ほかは `省いた物.txt` に書く）。

            ## 調べない物（分かっているか、答えが要らない物）

            - 物理演算中の登録は、その瞬間の形で登録される（説明書9.00）。毎回違うので記録しても比べられない。
            - ShiftとCtrlで印の量が10倍と0.1倍（説明書5.21、5.07）。カメラのドラッグだけ `mouse_camera` で見る。
            - 視野角、描画の設定、再生の範囲などが、PMMのどこに入るか（`PMMの形式.md` の「再生の設定」と段階2の記録）。
            - 「表情」のほかの欄の登録、「リップ・目・まゆの全削除」、ボーンの「初期化」と「全て選択」、角度0化: 名前のとおりの働きで、同じ部品の別の入口。
            - 別の作品へのペースト、600,000フレームを超える操作: MMDをまねず、断る。
            - 何回まで元に戻せるか: FacetStageは回数を限らないので、答えが要らない。
            - 自動設定がオフのときのカメラの登録: 新しいキーは線形、上書きは前の曲線のまま（説明書7.10、7.11）。
            - 「ろ」でのモデルの切り替え: 説明書9.23にある。
            - カメラの曲線の軸ごとの編集: ボーンと同じ部品で、並びは分かっている。
            - MMDのフォルダーの外にある、cp932で書けない場所のモデル。FacetStageは断ると決めてある。
            """.ReplaceLineEndings("\n") + "\n";
    }
}
