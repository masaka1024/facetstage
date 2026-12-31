using System.Globalization;

namespace FacetStage.Motions;

/// <summary>The folders for the recordings of the rest of MMD.</summary>
internal static class RestFolders
{
    /// <returns>For each recording whether its folder was written; false for one that is recorded already.</returns>
    public static List<(OutputRecipe Recipe, bool IsWritten)> Write(Folders folders) => RecordingFolders.Write(Set(RestParts.Write), folders);

    /// <returns>Null when done, else why not.</returns>
    public static string? Restore(Folders folders, string name) => RecordingFolders.Restore(Set(_ => { }), folders, name);

    private static RecordingSet Set(Action<string> writeParts) =>
        new(RestRecipes.All, RestScenes.Create, RestScenes.Inputs, writeParts, RestScenes.IsInput, RestTexts.List, RestTexts.ToLookAt);
}

/// <summary>The texts for all of these recordings.</summary>
internal static class RestTexts
{
    public static string List()
    {
        var all = RestRecipes.All;
        var starts = all.Where(r => r.Start is not null).ToList();
        var rows = all.Select((r, i) => string.Create(CultureInfo.InvariantCulture,
            $"| {i + 1} | `{r.Name}` | {r.Steps.Length} | {r.Expected.Count()} | {Front(r)} | {(r.IsTimed ? $"{r.Minutes:0.0}" : "―")} | {(r.Start is null ? "" : $"**起動し直す**（{starts.IndexOf(r) + 1}回目）")} | {string.Join("、", new[] { r.IsTrial ? "試し" : "", r.IsArmed ? "記録の仕掛けを入れて起動" : "", r.Disturbs.Length > 0 ? "**画面に出る**" : "" }.Where(n => n.Length > 0))} |"));
        string Minutes(string name) => Math.Ceiling(all.Single(r => r.Name == name).Minutes).ToString("0", CultureInfo.InvariantCulture);
        static int Front(OutputRecipe recipe) => recipe.Steps.Sum(s => s.ComesToFront);
        var disturbing = all.Where(r => r.Disturbs.Length > 0).Select(r => $"| `{r.Name}` | {string.Join("、", r.Disturbs)} | {string.Join("、", r.Steps.Index().Where(s => s.Item.Disturbs is not null).Select(s => s.Index + 1))} |");
        var answers = RestRecipes.Questions.Select(q => $"| {q.Key} | {q.Value} | {string.Join("、", all.Where(r => r.Steps.Any(s => s.Answers.Any(a => a.Question == q.Key))).Select(r => $"`{r.Name}`"))} |");
        return $"""
            # 残りの働きの記録: 一覧

            `tools\motions` が書き出した物（`dotnet run --project tools\motions -- rest`）。直すときはプログラムを直して書き出し直す。記録した物が1つでもあるフォルダーには、`手順.md` も含めて何も書かない。

            記録 {all.Length} 個、MMDの起動 {starts.Count + 1} 回（`kept` は2回起動する）。下の表の分は、段階4と同じ操作（開く、保存、画像、動画、窓の写真）に、段階4と同じ秒数を当てた見込みで、合わせて約 {all.Where(r => r.IsTimed).Sum(r => r.Minutes):0} 分。段階4では、見込み約57分の12個が、道具の直しも入れて約51分だった。似た記録がまだない物は「―」で、見込みを書かない。

            ## 利用者に伝えること

            ### 録る間は、このPCを使えない

            - **どの記録でも、MMDが作品を開く、保存する、絵や動画を書き出す、設定の窓を出すたびに、MMDが前へ出うる。** 目安は、全部で約 {all.Sum(Front) + starts.Count + 1} 回（下の表の「前に出る回数」と、起動 {starts.Count + 1} 回の合計）。1分に何回も出るので、合間に別の仕事はできない。
            - その間に打った文字やEnterは、MMDの窓に入ることがある。打ちかけの文字が失われ、記録も壊れる（作品の値が変わる、窓の答えが変わる）。
            - だから、**1つの記録の間は、キーボードとマウスにさわらない。** 休むときや使いたいときは、記録と記録の間で区切る。下の表の1行が1つの区切り。
            - **かかる時間は、全部ではまだ分からない。** 約 {all.Where(r => r.IsTimed).Sum(r => r.Minutes):0} 分は、見込みのある {all.Count(r => r.IsTimed)} 個だけの合計で、{string.Join("、", all.Where(r => !r.IsTimed).Select(r => $"`{r.Name}`"))} の {all.Count(r => !r.IsTimed)} 個は入っていない。
            - **始める前に、画面が消える時間、自動のロック、スリープの設定を見てもらう。** 長い記録では、`lips` が約 {Minutes(RestRecipes.Lips)} 分、`noise` が約 {Minutes(RestRecipes.Noise)} 分、PCにさわれない。その間に画面が消える、ロックがかかる、スリープに入ると、写真が撮れず、記録が止まりうる。これより短ければ、録る間だけ長くするか切ってもらい、終わったら戻してもらう。設定は使う人が変える。こちらでは変えない。
            - こちらからマウスは動かさない。キーは、MMDの窓だけへ知らせとして送る。

            ### 音

            曲の音は出ない。曲（WAV）はどの作品にもなく、動画に曲を入れず、`.vsq` はMMDでは音にならない。ただし、**MMDが問いや知らせの窓を出すとき、Windowsの知らせの音が鳴るかもしれない**（鳴るかは、まだ確かめていない）。気になるときは、始める前にPCの音を消してもらう。

            ### 画面に出る物

            全部の記録で、MMDの窓（モデルと作品が映る）と、開く、保存、設定の窓が出る。そのほかに、次の物が出る。許可がない物は、記録ごと行わない（`省いた物.txt` には書かない）。

            | 記録 | 画面に出ること | 操作の番号 |
            |---|---|---|
            {string.Join("\n", disturbing)}

            - 全画面（`windows_full`）では、6回、MMDの絵が画面いっぱいになり、ほかの窓が隠れる。使うのは記録用の写し（Vulkan版）で、MMDの全画面の求めを、画面いっぱいの枠のない窓に変える（`tools\recorder\bridge.cpp`）。**画面の解像度は変えない作り。** そのため、解像度、窓の大きさ、最前列は、元のMMDの答えにならない。元のMMDの全画面は、解像度を変えるおそれがあるので録らない。2台目の画面があるとき、どちらに出るかは分からない。
            - 別窓の最前列（`windows`、`kept`）の間は、別窓がほかの窓の上に出たままになる。
            - 再生（`rate60`）は、10秒の再生が4回、MMDの窓の中で動く。

            ### 途中で止めたいとき

            - **まず、この会話の停止のボタンを押す。** それまで動いていた1つの操作が終わってから止まることがある。「止めて」と書いてもよいが、打った文字がMMDの窓に入ることがあるので、ボタンの後にする。
            - 全画面で会話が見えないときは、先にEscを押す。だめならAlt+Enter。
            - 待てないときは、MMDの窓を右上の×で閉じてよい。設定の窓やファイルの窓が開いている間は、×が効かないかもしれない。そのときは、先にその窓をキャンセルする。保存を聞かれたら、保存しない。失われるのは、記録用の写しで録りかけの記録だけ。
            - PCの再起動は要らない。元のMMDとその設定は、記録では使わず、変えない。

            ## 途中で止まったとき（止めてと言われたとき、道具が止まったとき）

            上から順に、全部行う。済んでいる物は、見て確かめるだけでよい。

            1. 出ている窓があれば、文を `観察.md` に写し、キャンセルする。知らない問いにOKを押さない。
            2. 全画面なら戻す（Esc、Alt+Enter、`Push-Menu 290`）。
            3. 別窓の最前列（281）を切り、別窓を閉じる（`Close-Window`）。
            4. `noise` か `rate60` の途中なら、`record.now` を `MMD_記録用` から消し、`record.ini` を `arm=0` に戻す。
            5. `Stop-Mmd` でMMDを閉じる。閉じないときだけ、自分が起動したプロセスを番号で止める。
            6. **MMDが閉じた後で** `Restore-Settings`。`mmconfig.ini` のハッシュが初めと同じことを見る。
            7. 録りかけの記録は、「1つ終わるごとに」の5のとおりに消して、初めから録り直す。

            ## 始める前

            1. PCを使う人の許可を得る。MMDが1つも動いていないことを見る。
            2. 使うのは `testdata\MMD_記録用\MikuMikuDance.exe` だけ。`record.ini` は、`noise` と `rate60` の間だけ書き換え、ほかでは `arm=0`。
            3. 元のMMD、Vulkan版、`確認用`、`MMD_記録用` のハッシュを取り、終わりに比べる。
            4. `Backup-Settings` で `Data\mmconfig.ini` を1度だけ写す（写しは `testdata\記録の作業`。2回目からは、初めの写しを残す）。
            5. **MMDを起動する前には、毎回 `Restore-Settings`** で `mmconfig.ini` を戻す。`kept` の2回目の起動だけは戻さない。MMDは閉じるときに設定を書くので、必ず閉じた後に戻す。
            6. 全部終わったら `Restore-Settings` をして、`mmconfig.ini` のハッシュが初めと同じことを見る。

            「試し」（`look`、`lips`）の後で一度止まり、点検してから残りへ進む。

            | 番 | 名前 | 操作 | できる物 | 前に出る回数（目安） | 分 | 起動 | |
            |---|---|---|---|---|---|---|---|
            {string.Join("\n", rows)}

            起動し直すわけ:

            {string.Join("\n", starts.Select((r, i) => $"{i + 1}. `{r.Name}` の前: {r.Start}。"))}

            ## どの確かめることを、どの記録で

            | 問い | 確かめること | 記録 |
            |---|---|---|
            {string.Join("\n", answers)}

            ## 共通の操作

            PowerShellで `. tools\mmd_window.ps1` と読み込んでから、下の名前で呼ぶ。`Start-Mmd` が言うプロセスの番号を、次の呼び出しから `. tools\mmd_window.ps1 -Id （番号）` と渡す。本物のマウスとキーは使わず、窓への知らせだけで動かす。記録用の写しのMMDだけに触る。できないときは理由を言って止まる。

            | すること | やり方 |
            |---|---|
            | 起動、終了 | `Start-Mmd`、`Stop-Mmd`（保存は聞かれてもしない。知らない問いが出たら、答えずに止まる。英語の問いも知らない） |
            | 開く | `Open-Project （.pmmの完全な場所）`（205） |
            | 名前を付けて保存、モーション保存、画像、拡張モデル保存 | `Save-By 208`、`210`、`276`、`263` に、完全な場所 |
            | 動画 | `Save-Film （場所） （初め） （終わり） （毎秒）`（223）。圧縮は「未圧縮」、曲なし |
            | メニューを選ぶ、印を付ける | `Push-Menu 287`、`Set-Mark 287 $true`。灰色なら止まる |
            | メニューの全部の文字と印 | `Save-Menu （場所）`。`*` は印、「灰色」は選べない |
            | 全部の窓の文字、番号、場所、大きさ、最前列 | `Save-Windows （場所）`。1行目が画面の拡大率。数は画面の画素で、MMDの数はこれを拡大率で割った物 |
            | 「窓の写真と、窓の全部の文字…を残す」 | `Save-Photo （.png） （窓の名前の一部）` と `Save-Windows （.txt）`。メニューから開く窓は `Read-Item （番号） （拡張子なしの場所）`（続けて使うときは `-Keep`） |
            | 全画面の写真 | `Save-Screen （場所）`。画面をそのまま写すので、MMDが前にないと撮らない |
            | 窓の部品 | `Set-Field （番号） （文字）`、`Click-Control （番号）`、`Select-Item （番号） （名前）`、`Press-Button 1`（OK）、`2`（キャンセル） |
            | 開いているファイルの窓に、書き出す場所を打つ | `Give-File （場所） -New`（もうある名前は断る） |
            | フレームへ移る、モデルを選ぶ | `Set-Frame 100`（すぐ次へ進むときは `-Quick`）、`Set-Model '口と目*'` |
            | キーを送る | `Send-Key 27`（Esc）、`Send-Key 80`（P）、`Send-Key 13 -Alt`（Alt+Enter） |
            | 窓の大きさを変える | `Set-WindowSize （窓の名前） 800 800` |
            | 別窓を閉じる | `Close-Window （別窓の名前）`。右上の×と同じ知らせ。本体には使えない |
            | CPUの使い方 | `Measure-Load （.txt） （名前） 5` |
            | 気付いたこと | `Write-Note （記録のフォルダー） （文）` |

            **段階4で実際のMMDに使えたのは、起動、終了、開く、保存、画像、動画、出力サイズ、フレーム、モデル、印、窓の写真。ほかは、まだ実際のMMDで試していない**（`mmd_window.ps1` の初めに書いてある）。

            - `Open-Project` が知らない問いで止まったときは、問いは開いたまま。文を `観察.md` に写し、`Save-Windows` でボタンの番号を見て、保存しない方を `Press-Button` で選び、ファイルの窓が出たら `Give-File （.pmmの完全な場所）` で続ける。選んでよい物が分からなければ、キャンセルして止まる。
            - `Stop-Mmd` が知らない問いで止まったとき（`extend` でモデルを変えた後など）も、問いは開いたまま。文を `観察.md` に写し、`Save-Windows` でボタンの番号を見て、保存せずに閉じる方を `Press-Button` で選ぶ。MMDが閉じたことを見て、まだ動いていれば `Stop-Mmd` をもう1度呼ぶ。選んでよい物が分からなければ、キャンセルして止まる。
            - 窓を開いたままにしない。次の操作の前に、閉じたことを確かめる。
            - 部品の番号は、まだ見ていない窓では分からない。先に `Save-Windows` で読んでから使う。
            - MMDが答えなくなったら、`Stop-Mmd` を試し、だめなら、自分が起動したプロセスだけを番号で止める。

            ## 1つ終わるごとに

            1. `観察.md` に、尋ねられた文、手順と違ったこと、書くように言われた物を残す。
            2. 作れなかった物は `省いた物.txt`（UTF-8）に、1行に1つ `ファイル名: 理由` と書く。
            3. テスト `Recordings_AreComplete`（`RestRecordingTests`）を走らせる。まだ録っていない記録は「飛ばした」になる。**MMDを閉じる前に走らせ、足りない物はその場で録り直す。**
            4. テストが「おかしい」と言う物を見て、それがMMDの本当の働きなら、`確かめた物.txt` に同じ形で、見た理由を書く。
            5. やり直すときは、そのフォルダーの `before…`、`手順.md` と、`モデル` の `edited.…` と `toon_stripes.bmp` 以外を消す。`before…` をMMDが上書きしたら、`dotnet run --project tools\motions -- rest --before （名前）` で戻す。

            ## 部品（全部、自分で作った物）

            歌は、VOCALOID2の形（`.vsq`）で書いた、音のない楽譜。中身は `{OutputParts.Folder}\{RestParts.SongList}`。**この形をMMDが読めるかは、`lips` で初めて分かる。**

            | 歌 | 音の数 |
            |---|---|
            {string.Join("\n", LipSongs.All.Select(s => $"| `{s.File}` | {s.Song.Tracks.Sum(t => t.Length)} |"))}

            モデル: `{RestParts.Lips}`、`{RestParts.LipsTwo}`（表情でブロックが上がる）、`{RestParts.Bodies}`（剛体の見本）、`noise_….pmx`（揺れる物。名前だけが違う同じ物）、`{RestParts.Box}`、`{RestParts.Pendulum}`、`{RestParts.Pointer}`、`{RestParts.Floor}`（市松の床）。アクセサリ: `{RestParts.FloorAccessory}`、`{RestParts.RedBoard}`。絵: `{RestParts.Checker}`、`{RestParts.Grid}`。初音ミクは、`MMD_記録用` の中の物を、写さずに使う。

            """.ReplaceLineEndings("\n");
    }

    private const string NotDecided = """

        ## 記録しない事、この記録では決まらない事

        - **別窓の縁を手で引いたときの、絵の形の保ち方**（windows-1）: 記録しない。利用者のマウスを取る記録になり、分かることが1つだけなので。FacetStageは、計画で決めた形で作る。
        - **元のMMDの全画面の、解像度、窓の大きさ、最前列**（windows-4）: 記録用の写しはVulkan版で、全画面を枠のない窓に変えるので、答えにならない。元のMMDで録ると利用者の画面の解像度が変わるおそれがあり、FacetStageは解像度を変えない作りなので、録らない。分かるのは、出る物、効くキー、MMDが求めた大きさ（`VulkanBridge.txt`）。縦横の比（windows-6）は、枠のない窓の影響を受けうる。
        - **ミップマップが、起動し直せば効くのか**（look-3）: 作品を開き直しても絵が変わらないとき、起動し直せば変わるのかは決まらない。そのときは、`kept` の2回目の起動（ミップマップは切ったまま）で `look` の `before_2.pmm` を開き、画像を1枚足せば分かる。
        - **ノイズの2回が違ったとき、いつも違うのか**（noise-2）: 書き出すまでに待った時間で、乱数の進みが変わるのかもしれない。違っても「毎回同じではない」としか言えず、待つ時間まで同じなら同じになるかは決まらない。同じだったときは、待つ時間が少し違っても同じと言える。
        - **省エネモードで、動かした直後のfpsの文字**（look-4）: 写真を撮るまでに少し時間がかかるので、違いが出なくても「変わらない」とは言えない。
        - **絵の大きさの数**: 窓の大きさは画面の画素で残る。拡大率125%では、MMDの数はその0.8倍（`窓_….txt` の1行目に拡大率がある）。

        """;

    public static string ToLookAt() => "# 見る点\n\n記録した後で、何から何が分かるか。\n" + string.Concat(RestRecipes.Questions.Select(q =>
        $"\n## {q.Key} {q.Value}\n\n" + string.Concat(RestRecipes.All.SelectMany(r => r.Steps.Index().SelectMany(s => s.Item.Answers.Where(a => a.Question == q.Key)
            .Select(a => $"- `{r.Name}` の操作{s.Index + 1}{(s.Item.Files.Length > 0 ? $"（{string.Join("、", s.Item.Files.Take(3).Select(f => $"`{f.Name}`"))}{(s.Item.Files.Length > 3 ? " など" : "")}）" : "")}: {a.Look}\n")))))) + NotDecided.ReplaceLineEndings("\n");
}
