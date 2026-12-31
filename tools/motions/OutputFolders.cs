using System.Globalization;
using System.Runtime.Versioning;

namespace FacetStage.Motions;

/// <summary>The folders for the recordings of films, pictures, backgrounds and effects.</summary>
internal static class OutputFolders
{
    /// <returns>For each recording whether its folder was written; false for one that is recorded already.</returns>
    [SupportedOSPlatform("windows7.0")]
    public static List<(OutputRecipe Recipe, bool IsWritten)> Write(Folders folders) => RecordingFolders.Write(Set(OutputParts.Write), folders);

    /// <returns>Null when done, else why not.</returns>
    public static string? Restore(Folders folders, string name) => RecordingFolders.Restore(Set(_ => { }), folders, name);

    private static RecordingSet Set(Action<string> writeParts) => new(
        OutputRecipes.All, OutputScenes.Create, OutputScenes.Inputs, writeParts,
        (name, file) => name == OutputRecipes.Emd && (OutputScenes.EffectsForEmd.Any(e => e.Path == file) || OutputScenes.ModelsForEmd.Contains(file)),
        OutputTexts.List, OutputTexts.ToLookAt);
}

/// <summary>The texts for all recordings of films, pictures, backgrounds and effects together.</summary>
internal static class OutputTexts
{
    public static string List()
    {
        var all = OutputRecipes.All;
        var trials = all.Where(r => r.IsTrial).ToList();
        var starts = all.Where(r => r.Start is not null).ToList();
        var reasons = starts.Select((r, i) => $"{i + 1}. `{r.Name}` の前: {r.Start}。");
        var rows = all.Select((r, i) => string.Create(CultureInfo.InvariantCulture,
            $"| {i + 1} | `{r.Name}` | {r.Steps.Count(s => s.Opens is not null)} | {r.Expected.Count()} | {r.Minutes:0.0} | {(r.Start is null ? "" : $"**起動し直す**（{starts.IndexOf(r) + 1}回目）")} | {string.Join("、", new[] { r.IsTrial ? "試し" : "", r.IsArmed ? "記録の仕掛けを入れて起動" : "", r.NeedsMouse ? "本物のマウス" : "" }.Where(n => n.Length > 0))} |"));
        var answers = OutputRecipes.Questions.Select(q =>
            $"| {q.Key} | {q.Value} | {string.Join("、", all.Where(r => r.Steps.Any(s => s.Answers.Any(a => a.Question == q.Key))).Select(r => $"`{r.Name}`"))} |");
        var films = OutputParts.Films.Select(f =>
            $"| `{f.File}` | {f.Width}x{f.Height} | {f.Rate} | {f.Count} | {(f.Bits == 0 ? "Microsoft Video 1" : $"圧縮なし・{f.Bits}ビット")}{(f.Sound ? "、1秒ごとの音" : "")} |");
        return $"""
            # 動画、画像、背景、エフェクトの記録: 一覧

            `tools\motions` が書き出した物（`dotnet run --project tools\motions -- output`）。直すときはプログラムを直して書き出し直す。記録した物が1つでもあるフォルダーには、`手順.md` も含めて何も書かない。

            記録 {all.Length} 個、MMDの起動 {starts.Count} 回。MMDの中で合わせて約 {all.Sum(r => r.Minutes):0} 分（うち試し約 {trials.Sum(r => r.Minutes):0} 分）。まだ1つも録っていない推測で、窓の操作をプログラムから送る場合の時間（割当の窓は、1回の呼び出しに5秒と、行を読んで確かめる時間を入れた）。

            ## 始める前

            - PCを使う人の許可を得る。MMDが1つも動いていないことを見る。
            - 使うのは `testdata\MMD_記録用\MikuMikuDance.exe` だけ。`record.ini` は、`film` の間だけ書き換え、ほかでは `arm=0`。
            - 元のMMD、Vulkan版、`確認用`、`MMD_記録用` のハッシュを、前と後で比べる（`tools\record.ps1` の記録と同じやり方）。`reference_output` の `before*` と `部品` も入れる。MMDの設定のファイルが変わるのは、段階3と同じく記録用の写しの中だけ。
            - 空きが2GB以上あることを見る。動画は1枚が約0.5MBで、全部で約0.6GB（ほかに、Escで止める動画が、止まらなければ0.3GB）。
            - アンチエイリアスは、開いたときのまま変えない。入っているかどうかを `観察.md` に1回書く。
            - 動画を再生する音は出ない。`film` と `backdrop_time` は曲を書き込むだけで、鳴らさない。再生のボタンは押さない。
            - **`Ctrl+S` と「上書き保存」は使わない。** 書き換えたら、`dotnet run --project tools\motions -- output --before <名前>` で、その記録の始まりのファイルを同じバイトに戻す。

            ## 順番

            上から順に行う。**順番を変えない**: 「まだ1度も読んでいないとき」を見る物は、起動してすぐに行う。下の表の「起動し直す」の所でMMDを閉じて起動し直し、ほかは「開く」で続ける。1つをやり直すとき、それが起動の後の初めの物なら、やはり起動し直す。
            「試し」{trials.Count}つの後で一度止まり、下の「試しの後に決めること」を見る。

            {string.Join("\n", reasons)}

            | 番 | 名前 | 開く作品 | できる物 | 分 | 起動 | |
            |---|---|---|---|---|---|---|
            {string.Join("\n", rows)}

            ## どの問いを、どの記録で

            | 問い | 確かめること | 記録 |
            |---|---|---|
            {string.Join("\n", answers)}

            ## 共通の操作

            番号は、段階1～3の記録で使った物（`tools\record.ps1` と `reference_window\メニュー.txt`）。

            | すること | やり方 |
            |---|---|
            | 開く | ファイルメニューの「開く」（205）に、`.pmm` の完全な場所を打つ。保存するか聞かれたら、しない |
            | 保存 | 「名前を付けて保存」（208）に、完全な場所を打つ。`.emm` は、エフェクトの割り当てがあれば一緒にできる |
            | 動画 | 「AVIファイルに出力」（223）。ファイル名を打つと「AVI出力設定」が出る。開始 609、終了 610、毎秒の枚数 611、曲を入れる印 614、圧縮の一覧 628、OK 1。**6つとも、毎回入れ直す**。圧縮なし・32ビットは、一覧の「未圧縮」（番号5のことも4のこともあるので、名前で選ぶ） |
            | 画像 | 「画像ファイルに出力」（276）。種類の一覧から、名前の拡張子と同じ物を選ぶ |
            | 出力サイズ | 212。幅 621、高さ 622 |
            | 背景 | 背景AVIファイル読込 213、背景画像ファイル読込 232、背景AVI表示 216、背景画像表示 233、背景黒化 282 |
            | 表示 | 情報表示 211、座標軸表示 215、地面影表示 221 |
            | 画面取り込み | OFF 243、モード１ 244、モード２ 245、モード３ 246 |
            | エフェクト割当 | 40005。エフェクト使用（40006）は入ったままにする |
            | フレームへ移る | フレーム操作の数の欄（417）に打ってEnter |
            | モデルを選ぶ | モデル操作の一覧（436） |

            - 窓と絵の大きさは、Windowsに窓の場所を尋ねて測る（段階3で部品の番号と場所を書き出したのと同じやり方）。目で測らない。
            - 入り切りの項目は、押すたびに入れ替わる。押した後に、印（チェック）を読んで確かめる。
            - 動画は、大きさが増えなくなり、窓が元に戻ってから次へ進む。
            - 窓の言葉が手順と違うときは、画面の言葉が正しい。`観察.md` に書く。

            ## 割当の窓の操作

            `powershell -ExecutionPolicy Bypass -File tools\effect_window.ps1 -Id （MMDのプロセスの番号） …`。マウスもキーも使わず、記録用の写しのMMDだけに触る。先に「エフェクト割当」（40005）で窓を開いておく。`assign_look`、`assign`、`emd` の記録で使った。

            | すること | 足す物 |
            |---|---|
            | 窓にある物を全部読む | `-Tree` |
            | タブ、行、上のメニュー、右クリックのメニューを読む | `-Tabs`、`-Rows`、`-Bar`、`-Menu` |
            | タブを前に出す | `-Tab MapZ`。同じ名前のタブが2つあれば（`assign` の MapA）、左を0から数えた番号で `-Tab '#3'` |
            | 行を選ぶ | `-Select box.pmd`、2つなら `-Select 'box.pmd,box_2.pmd'`、同じ名前が2つあれば `-Rows` で読んだ番号で `-Select '#4'` |
            | ボタンを押す | `-Press ファイル選択` |
            | 印を付ける、外す | `-Check on`、`-Check off` |
            | 上のメニューから選ぶ | `-ChooseBar サブセット展開`（行が増えたのを確かめる）、`-ChooseBar default設定でリセット`（「編集」の項目はどれも、選んだ行の言葉が変わったのを確かめる）、`-ChooseBar 設定を保存`（行を選ばない項目） |
            | 右クリックのメニューから選ぶ | `-Choose` に同じ言葉。画面の拡大率が100%でないと別の行に当たり、`FAILED:` で止まる（行は選び直され、何も変わらない）ので、ふつうは「編集」のメニューの同じ項目を `-ChooseBar` で選ぶ |
            | その後に出るファイルの窓に答える | `-File （完全な場所）`。前の呼び出しが窓を開いたまま止まったときは、これだけで呼ぶ |
            | 読んだ物を残す | `-Out （ファイル）` |

            - 1回の呼び出しで、選ぶ、押す、答える、読む、の順に全部できる。
            - できなかったときは `FAILED:` と、足りなかった物を言って、そこで止まる（終わりの番号は1）。続きは行わない。
            - 頼んだ変化が見えたときだけ、できたと言う。ファイルの窓、選んだ行のエフェクトの名前、保存したファイル、行の言葉か数を見る。もう同じ状態だったときも `FAILED:` になるので、`-Rows` で見る。
            - ほかの窓が開いているか、割当の窓がふさがっているときは、始めない。
            - 右クリックの項目の番号が、OKやキャンセルやボタンの番号と重なるときは、送らずに止まる。そのときは手で選ぶ。
            - 呼び出しには、時間の限り（2分）を付ける。
            - 右クリックのメニューが出ないときは、`-MenuByButton` を足す（右ボタンの知らせを、窓にだけ送る。マウスは動かない）。

            ## 1つ終わるごとに

            1. `観察.md` に、尋ねられた文、手順と違ったこと、書くように言われた物を残す（何もなければ作らない）。
            2. 作れなかった物は `省いた物.txt`（UTF-8）に、1行に1つ `ファイル名: 理由` と書く。
            3. テスト `Recordings_AreComplete` を走らせる。まだ録っていない記録は、名前を出して「飛ばした」になる。録った記録は、物がそろっているか、大きさ、速さ、枚数、帯と升目が読めるか、違うはずの物が同じになっていないか、保存した作品が変えた所だけ変わっているか、始まりのファイルと部品が変わっていないかを見る。**MMDを閉じる前に走らせ、足りない物はその場で録り直す。**
            4. テストが「おかしい」と言う物を見て、それがMMDの本当の働きだと分かったら、`確かめた物.txt` に、同じ形で、見た理由を書く。録り直しは要らない。
            5. やり直すときは、そのフォルダーの、`before…`、`手順.md`、`モデル` 以外を消す（`emd` では、`モデル` の中の `.emd` も消す）。

            ## 試しの後に決めること

            - `film` で圧縮の一覧に24ビットがなければ、`film_24bit.avi` を省く。並びが前と違えば、ほかの記録でも、番号ではなく名前で選ぶ。
            - `film` の帯が読めなければ（端が赤紫と緑でない）、エフェクトを直してから、`film` をやり直し、`picture` へ進む。
            - `backdrop` で、読んだ直後のX、Yが0でないか、大きさが1でなければ、絵が画面から出ているかを見る。出ているか、1がふつうの大きさでないなら、`OutputScenes.cs` の `Usual`（`backdrop_place` の1つ目、`backdrop_time`、`capture3`、`backdrop_ray`、`backdrop_mouse` の動画と、`capture3_none` の画像）、`Small`、`Placed`（`backdrop_place` の残り）を直して書き出し直す。試しの記録には影響しない。
            - `assign_look` で `FAILED:` が出た操作は、`tools\effect_window.ps1` を直してから、`assign` へ進む。項目やボタンの言葉が手順と違えば、読んだ言葉を使う。`.emd` の保存の言葉も、ここで決める。
            - `backdrop` で、背景の画像を表示すると動画の印が切れるなら、`backdrop_place` の「切る」操作は要らない。
            - Microsoft Video 1 か32ビットの動画が開けなければ、FacetStageで開けても「MMDでは開けない」と書くだけで、ほかの圧縮は試さない。

            ## 部品（全部、自分で作った物）

            | 動画 | 大きさ | 毎秒 | 枚数 | 中身 |
            |---|---|---|---|---|
            {string.Join("\n", films)}

            画像: `{OutputParts.Bmp}`（{OutputParts.BmpWidth}x{OutputParts.BmpHeight}、番号{OutputParts.BmpNumber}）、`{OutputParts.JpegPicture}`（{OutputParts.JpegWidth}x{OutputParts.JpegHeight}、番号{OutputParts.JpegNumber}）、`{OutputParts.Png}`（{OutputParts.PngWidth}x{OutputParts.PngHeight}、番号{OutputParts.PngNumber}、右の4列に透明度）。

            - 升目: 横8列、縦6段。四隅は、左上が赤、右上が緑、左下が青、右下が黄。升の中の小さい数は、列と段（0から）。
            - 番号の印: 上から2段目と5段目の、まん中の4列。左から赤紫、白か黒が8つ（白が1、左が大きい桁）、水色。
            - 時刻の帯: 左からTIME、ELAPSEDTIME。上の段は何も付けない物、下の段は `SyncInEditMode`。24こまで、赤紫、マイナスの印、21桁（左が大きい桁）、緑。TIMEは1万倍、ELAPSEDTIMEは10万倍の数。21桁が全部白（209.7151秒、20.97151秒）のときは、「それ以上」の意味（編集中の上の段は、起動からの時間なので、そうなりうる）。
            - 指針: フレーム × 0.4 だけ右へ動く。下の3つの印は、フレーム0、30、60の場所。

            ## 調べない物

            - 動画の圧縮の設定の窓（ほかの会社の部品の窓）。FacetStageは、その部品の窓をそのまま開く。
            - 600枚を超える長い動画と、2GBを超える動画。FacetStageの書き出しは、自分のテストがある。
            - 立体視の書き出し。
            - 背景の動画の、音の再生。鳴らさないと決めてあり、書き出しに入るかだけを `backdrop_time` で見る。
            """.ReplaceLineEndings("\n") + "\n";
    }

    public static string ToLookAt() => """
        # 見る点: 絵や数に残らず、MMDの窓を見ないと分からない物

        記録のついでに見て、写真と言葉を残す。**見たままの言葉を書く**（推測で直さない）。絵や文をMMDやMMEのファイルから取り出すことはしない。

        ## 「AVI出力設定」の窓（`film` のとき）

        - 項目の並びと言葉、初めの値（毎秒の枚数、開始、終了、曲、圧縮）。作品の再生の範囲を変えてあると、開始と終了の初めの値も変わるか。
        - 2回目に開いたとき、前に入れた値が残っているか、初めに戻るか。
        - 圧縮の一覧を選び変えたとき、使えなくなる（灰色の）項目があるか。
        - 書き出しの間、窓に何が出るか（進み具合、残りの枚数）。
        - 終わったとき、知らせが出るか。フレームは、書き出しの前の所に戻るか。

        ## 「画像ファイルに出力」の窓（`picture` のとき）

        - ファイルの種類の一覧の言葉と並び、初めに選ばれている物。
        - 名前に拡張子を付けないとき、付け足されるか。
        - 同じ名前があるとき、尋ねられるか。

        ## 背景（`backdrop` と `backdrop_mouse` のとき）

        - 背景メニューの、項目の並びと、入り切りの印。読み込んでいないとき、「表示」の項目は灰色か。
        - 読み込んだ直後に「表示」の印が付くか。動画と画像の両方に印を付けられるか。
        - 読めないファイルを選んだときの文。
        - 絵の右下の印の上で、`Shift` か `Ctrl` を押したとき、印の形や色が変わるか。
        - 位置を動かすのは、どの印か（矢印か、虫眼鏡の横への動きか）。左右と上下が別の印か。
        - ドラッグの間、絵がすぐに動くか、離したときに動くか。限りの所で止まるか。
        - 位置と大きさを、数で入れる窓があるか。元に戻す（初めの値にする）項目があるか。

        ## 「エフェクト割当」の窓（`assign_look` と `assign` のとき）

        - タブの並びと名前。オフスクリーンのタブの上に、説明の文（Description）が出るか。
        - 行の並び。(default) の行の場所。モデルとアクセサリのどちらが先か。右の列の言葉（`none`、`(hide)`、`main_default` など）。
        - 自動で付いた物と、手で指定した物で、色や字の形が違うか。
        - 上のメニューと、右クリックのメニューの全部の項目。どの行で灰色になるか（(default)、材質、ray.x）。
        - `.emd` の保存と読込の項目の言葉と、ファイルの名前の初めの値（モデルと同じ名前か）。
        - 材質の行の言葉（番号だけか、材質の名前も出るか）。1つの材質を変えたとき、全体の行の言葉が変わるか。
        - 行を2つ以上選べるか。選んで指定すると、全部に効くか。
        - OKとキャンセルがあるか。キャンセルで、変えた物が戻るか。
        - ファイルを窓へドラッグしたときに割り当たるか。

        ## 新しいモデルを読んだとき（`emd_beside` のとき）

        - 横に `.emd` や `.fx` があるとき、何か尋ねられるか、文が出るか。
        """.ReplaceLineEndings("\n") + "\n";
}
