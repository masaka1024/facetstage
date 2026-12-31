using System.Globalization;
using static FacetStage.Motions.OutputScenes;

namespace FacetStage.Motions;

/// <summary>All recordings of how MMD writes films and pictures, shows backgrounds, and how MME assigns effects, in the order of work: the trials first, and what asks for "never before" first after a start of MMD.</summary>
internal static class OutputRecipes
{
    public const string Film = "film", Picture = "picture", Backdrop = "backdrop", BackdropPlace = "backdrop_place", BackdropTime = "backdrop_time", Capture3 = "capture3", Capture3None = "capture3_none",
        BackdropRay = "backdrop_ray", BackdropMouse = "backdrop_mouse", AssignLook = "assign_look", Assign = "assign", Emd = "emd", EmdBeside = "emd_beside";

    private const string FilmChanged = "設定 背景AVI", PictureChanged = "設定 背景画像", SizeChanged = "画面 大きさ";

    /// <summary>What the plan wants to know, by numbers that the steps name.</summary>
    public static readonly IReadOnlyDictionary<string, string> Questions = new Dictionary<string, string>
    {
        ["動画1"] = "出力の窓にある項目と初めの値",
        ["動画2"] = "毎秒30枚と60枚",
        ["動画3"] = "開始0と途中から",
        ["動画4"] = "開始と終了の扱い",
        ["動画5"] = "曲のあるなし",
        ["動画6"] = "座標軸、情報表示、ボーンの印が入るか",
        ["動画7"] = "透明度が入るか",
        ["動画8"] = "60枚のときの揺れ",
        ["動画9"] = "エフェクトのTIMEとELAPSEDTIME（最初の1枚も）",
        ["画像1"] = "選べる形式",
        ["画像2"] = "出力サイズが窓と違うとき",
        ["画像3"] = "ボーンの印、座標軸が入るか",
        ["画像4"] = "透明度",
        ["背景1"] = "動画と画像の位置と大きさの数の意味",
        ["背景2"] = "出力サイズを変えたとき",
        ["背景3"] = "縦横比が違う絵",
        ["背景4"] = "黒い背景、地面影、アクセサリとの重なり",
        ["背景5"] = "両方を表示したとき",
        ["背景6"] = "読み込んだ直後の値",
        ["背景7"] = "虫眼鏡などでの動かし方",
        ["時刻1"] = "毎秒24枚と60枚の動画",
        ["時刻2"] = "作品より短い動画",
        ["時刻3"] = "編集中のフレーム移動",
        ["時刻4"] = "背景の動画の音",
        ["取込1"] = "モード3で画面に映る物",
        ["取込2"] = "動画がないとき、表示を切ったとき",
        ["ray1"] = "ray-mmdの作品での背景",
        ["割当1"] = "割当の窓の並び、タブの順番と名前",
        ["割当2"] = "材質の展開、右クリックの項目",
        ["割当3"] = "ファイルの指定、解除、非表示、リセット、材質だけの指定の後の.emm",
        ["割当4"] = "default行の変更の後の.emm",
        ["emd1"] = "保存した.emdの中身: 全体の指定",
        ["emd2"] = "保存した.emdの中身: 材質の指定",
        ["emd3"] = "保存した.emdの中身: 非表示",
        ["emd4"] = "保存した.emdの中身: オフスクリーンあり",
        ["emd5"] = "同じ名前の.emdと.fxの両方があるとき",
        ["emd6"] = "相対パスの基準",
    };

    public static readonly OutputRecipe[] All =
    [
        .. new[] { InFilm(), InBackdrop(), InAssignLook(), InPicture(), InPlace(), InTime(), InCapture(), InRay(), InAssign(), InEmd(), InCaptureNone(), InEmdBeside(), InMouse() }
            .Select(r => r with { Steps = Linked(r.Steps) }),
    ];

    /// <summary>Tells each project and assignment that is saved what came before it.</summary>
    internal static OutputStep[] Linked(OutputStep[] steps)
    {
        var (start, last) = ("before", "before");
        var others = new Dictionary<string, string>();
        return [.. steps.Select(step =>
        {
            if (step.Opens is { } opens)
            {
                (start, last) = (opens, opens);
                others.Clear();
            }

            return step with { Files = [.. step.Files.Select(Link)] };
        })];

        OutputFile Link(OutputFile file)
        {
            if (file.Kind == ".pmm")
            {
                var linked = file with { Start = file.Changes is null ? null : start, Against = last };
                last = Path.GetFileNameWithoutExtension(file.Name);
                return linked;
            }

            if (file.Kind is not (".emm" or ".emd"))
            {
                return file;
            }

            var before = others.GetValueOrDefault(file.Kind);
            others[file.Kind] = file.Name;
            return before is null || file.MayRepeat ? file : file with { Unlike = [.. file.Unlike, before] };
        }
    }

    internal static OutputStep With(this OutputStep step, Func<OutputFile, OutputFile> change) => step with { Files = [.. step.Files.Select(change)] };

    /// <summary>What must be in the picture or film, and which others it must not be the same as.</summary>
    private static OutputStep Sees(this OutputStep step, GridKind grid, params string[] unlike) => step.With(f => f with { Grid = grid, Unlike = unlike });

    private static OutputStep Mentions(this OutputStep step, params string[] mentions) => step.With(f => f with { Mentions = mentions });

    /// <summary>One film: every setting of the dialog is said.</summary>
    /// <param name="change">What to do before.</param>
    internal static OutputStep Write(string file, int rate, int first, int last, string change = "", bool? sound = false, int width = Width, int height = Height, string codec = "圧縮なし・32ビット") =>
        new((change.Length > 0 ? change + "。それから、" : "") + $"「AVIファイルに出力」で `{file}` を書き出す。毎秒 {rate}、開始 {first}、終了 {last}、圧縮は「{codec}」、曲は{(sound == false ? "入れない" : "入れる")}",
            new OutputFile(file) { Width = width, Height = height, Rate = rate, First = first, Last = last, HasSound = sound }) { Seconds = 14 + ((last - first) * rate / 30.0 / 10) + (change.Length > 0 ? 5 : 0) };

    /// <summary>The picture that MMD shows, as a file.</summary>
    internal static OutputStep Shoot(string file, string change = "", int width = Width, int height = Height) =>
        new((change.Length > 0 ? change + "。それから、" : "") + $"「画像ファイルに出力」で `{file}` に保存する", new OutputFile(file) { Width = width, Height = height }) { Seconds = 9 + (change.Length > 0 ? 4 : 0) };

    /// <summary>MMD saves the project.</summary>
    /// <param name="changes">In what it must differ from the one before.</param>
    internal static OutputStep Save(string file, string change, params string[] changes) =>
        new($"{change}。それから、「名前を付けて保存」で `{file}.pmm` に保存する", new OutputFile(file + ".pmm") { Changes = changes }) { Seconds = 16 };

    internal static OutputStep OrChanges(this OutputStep step, params string[] changes) => step.With(f => f with { MayChange = changes });

    /// <summary>MMD saves the project, which must not have changed, and MME the assignments with it.</summary>
    /// <param name="mentions">What must stand in the assignments.</param>
    private static OutputStep SaveEffects(string file, string change, params string[] mentions) =>
        new($"{change}。それから、「名前を付けて保存」で `{file}.pmm` に保存する", new OutputFile(file + ".pmm") { Changes = [] }, new OutputFile(file + ".emm") { Mentions = mentions }) { Seconds = 28 };

    /// <summary>How the script is called, as it stands in the steps.</summary>
    private static string Call(string arguments) => $"（`{arguments}`）";

    internal static OutputStep Do(string text, double seconds = 5) => new(text) { Seconds = seconds };

    internal static OutputStep Open(string file, bool isFirst = false) => new($"`{file}.pmm` を開く{(isFirst ? "" : "（前の作品は保存しない）")}") { Seconds = isFirst ? 30 : 15, Opens = file };

    /// <param name="what">Of the window, as part of the names of the files.</param>
    internal static OutputStep Look(string text, string what) => new(
        $"{text}。窓の写真と、窓の全部の文字、番号、入り切り、一覧の中身を残す", new OutputFile($"窓_{what}.png"), new OutputFile($"窓_{what}.txt")) { Seconds = 15 };

    internal static OutputStep AndThen(this OutputStep step, string text) => step with { Text = $"{step.Text}。{text}" };

    internal static OutputStep Answer(this OutputStep step, params (string, string)[] answers) => step with { Answers = answers };

    private static OutputRecipe InFilm()
    {
        const string StandStill = "フレーム0で、おもりが止まって見えてから5秒待つ";
        OutputStep[] steps =
        [
            Open("before", isFirst: true),
            Look("「AVIファイルに出力」を選び、ファイル名に `film_30.avi` を入れて進め、「AVI出力設定」の窓を開く。まだ何も変えない", "AVI出力設定")
                .Answer(("動画1", "`窓_AVI出力設定.txt` に、項目の言葉と初めの値。圧縮の一覧は、並びの番号と名前を全部")),
            Write("film_30.avi", 30, 0, Last, "窓を「キャンセル」で閉じ、開いたままにしない。フレーム0で、おもりが止まって見えてから5秒待つ").Answer(
                ("動画2", "`film_30.avi` の1枚目からの指針と帯。1枚ごとに1フレーム進むか"),
                ("動画4", $"`film_30.avi` の枚数（61なら両方のフレームを含む）。1枚目の指針が0、最後が{Last}の場所か"),
                ("動画5", "`film_30.avi` に音の流れがないか"),
                ("動画7", "`film_30.avi` の4番目のバイト。背景、体、輪郭でいくつか"),
                ("動画9", "`film_30.avi` の帯。1枚目のELAPSEDTIMEがいくつで、2枚目から3333（1/30秒）か")),
            Write("film_60.avi", 60, 0, Last, StandStill).Answer(
                ("動画2", "`film_60.avi` の枚数（121か、120か、122か）と、2枚目の指針がフレーム0.5にあるか"),
                ("動画8", "`film_60.avi` のおもりの場所と、`run\\motion.bin` の「揺れ」のボーン。`film_30.avi` と同じ時刻で比べる（どの動画も、おもりが止まった所から始まり、支えのキーだけで揺れる）"),
                ("動画9", "`film_60.avi` の帯。TIMEが1枚ごとに167ずつ進み、ELAPSEDTIMEが1667か。1枚目も")),
            Write("film_30_mid.avi", 30, 20, 40, StandStill).Answer(
                ("動画3", "`film_30_mid.avi` の1枚目の指針（フレーム20か）と、TIMEの帯（6667なら作品の時刻、0なら動画の時刻）"),
                ("動画8", "`film_30_mid.avi` の1枚目のおもり。`film_30.avi` の21枚目と同じ（揺れた所）か、真下（止まった所）か")),
            Write("film_60_mid.avi", 60, 20, 40, StandStill).Answer(("動画4", "`film_60_mid.avi` の枚数と、最後の1枚の指針")),
            Write("film_sound.avi", 30, 0, Last, sound: true).Answer(("動画5", "`film_sound.avi` の音の長さ。曲は1.5秒しかなく（動画は約2秒）、0秒と1秒に短い音がある。残りは無音か、短いままか。最初の音が何枚目に当たるか")),
            Write("film_sound_mid.avi", 30, 20, 40, sound: null).Answer(("動画5", "`film_sound_mid.avi` に音の流れがあるか（説明書では、開始が0のときだけ）。あれば、短い音はどこか。作品の時刻なら約0.33秒後（1秒の音）、曲の始めからなら0秒")),
            Write("film_first.avi", 30, 0, 2, "フレーム操作の欄に40を打ってEnterを押し、指針が右へ動くのを見る").Answer(
                ("動画9", "`film_first.avi` の1枚目の帯。直前にフレーム40を見ていたことが、TIMEかELAPSEDTIME（マイナスの印も）に出るか"),
                ("動画3", "`film_first.avi` の1枚目に、フレーム40の絵が混ざるか")),
            Write("film_one.avi", 30, 10, 10, "フレーム0に戻る").Answer(("動画4", "開始と終了が同じとき。`film_one.avi` の枚数（断られたら、その文を `観察.md` へ）")),
            Write("film_24.avi", 24, 0, 30).Answer(("動画4", "`film_24.avi` の枚数（25か）と、2枚目の指針（1.25か）。割り切れない速さの数え方")),
            Write("film_24bit.avi", 30, 0, 1, codec: "圧縮なし・24ビット（一覧にそう読める物がなければ省く）").Answer(("動画7", "`film_24bit.avi` の1枚分のバイト数。一覧の言葉と中身が合うか")),
            Write("film_black.avi", 30, 0, 1, "背景メニューの「背景黒化」を入れる").Answer(("動画7", "`film_black.avi` の背景と、輪郭のまわりの4番目のバイト。`film_30.avi` と比べる")).Sees(GridKind.NotAsked, "film_30.avi"),
            Write("film_info.avi", 30, 0, 1, "「背景黒化」を切る。表示メニューの「情報表示」を入れる").Answer(("動画6", "`film_info.avi` の左上に文字があるか（`film_30.avi` の同じ枚と違う画素）")).Sees(GridKind.NotAsked, "film_30.avi"),
            Write("film_axes.avi", 30, 0, 1, "「情報表示」を切り、「座標軸表示」を入れる").Answer(("動画6", "`film_axes.avi` に軸と床の線があるか")).Sees(GridKind.NotAsked, "film_30.avi"),
            Write("film_bones.avi", 30, 0, 1, "「座標軸表示」を切る。モデル操作の一覧で「指針」を選び、画面にボーンの印が出たのを見る").Answer(("動画6", "`film_bones.avi` にボーンの印があるか")).Sees(GridKind.NotAsked, "film_30.avi"),
            new("一覧で「ｶﾒﾗ･照明･ｱｸｾｻﾘ」に戻す。「AVIファイルに出力」で `film_refused.avi` と打ち、「AVI出力設定」で、開始 40・終了 20 と、開始 40・終了 39（0枚になる）を順に試す。OKの後の文を写して閉じる。書き出しが始まったら、それを書き、できた動画の枚数も書く", new OutputFile("窓_断り.txt"))
            {
                Seconds = 40, Answers = [("動画4", "`窓_断り.txt` に、開始が終了より後のときと、0枚になるときの、文と、何が起きたか")],
            },
            (Write("film_cancel.avi", 60, 0, 300) with { Seconds = 20 }).With(f => f with { IsFree = true }).AndThen("始まって3秒ほどでEscを送り、止まるまで待つ。窓に出た物と文を `観察.md` に書く。ファイルが残らなければ省く")
                .Answer(("動画4", "`film_cancel.avi` が残るか、そこまでの絵が読めるか")),
            new("`MMD_記録用` に空の `record.now` を置き、`run\\done.txt` ができるのを待つ。MMDを閉じ、`record.ini` を `arm=0` に戻す", new OutputFile(@"run\motion.bin"), new OutputFile(@"run\done.txt"))
            {
                Seconds = 20, Answers = [("動画8", "`run\\motion.bin` の時刻。書き出した順に並び、時刻が戻った所が次の動画の始まり")],
            },
        ];
        return new(Film,
            "動画の書き出しの全部を、1つの作品で確かめる。絵の上の白黒の帯がTIME（左）とELAPSEDTIME（右）を、下の指針がフレームを、右のおもりが揺れを、数として教える。上の段の帯は何も付けない物、下の段は `SyncInEditMode` を付けた物。おもりは、止まっている支えの真下に下がり、フレーム6から11と、26から31で支えが動くときだけ揺れる。",
            [.. steps.Select(s => s.With(f => f with { HasTimes = f.Kind == ".avi" && !f.IsFree && f.Name != "film_info.avi" }))])
        {
            IsTrial = true, IsArmed = true, Start = "動きを記録する仕掛けを入れる",
            Worked = "動画15本と、窓の写しがあり、どの絵にも帯が4本ある（`film_info.avi` では文字が重なる）。帯の左端は赤紫、右端は緑。`done.txt` に `failures=0`。",
        };
    }

    private static OutputStep ViewSize() =>
        new("MMDの窓と、その中で絵が出ている所の、画面での大きさ（画素）を測って書く。出力サイズの値も書く", new OutputFile("窓_絵の大きさ.txt")) { Seconds = 10 };

    private static OutputRecipe InBackdrop() => new(Backdrop,
        $"背景を手で読み込み、読んだ直後の値と、重なり方を見る。絵の升目は8列6段で、升ごとに色が違うので、一部しか見えなくても、場所と大きさと裏返りを計算できる。四隅は左上から赤、緑、青、黄。まん中の数と、2本の白黒の印が、絵の番号（画像は{OutputParts.BmpNumber}から、動画は0から）。",
        [
            Open("before", isFirst: true),
            ViewSize().Answer(("背景1", "`窓_絵の大きさ.txt`。XとYが、出力の画素でなく、窓の画素で数えられているかを、後で確かめるため")),
            Shoot("pic_none.bmp").Sees(GridKind.None).Answer(("背景4", "`pic_none.bmp` は、ほかの絵と比べるための、背景なしの絵")),
            Save("after", $"「背景AVIファイル読込」で `部品\\{OutputParts.Film30.File}` を選ぶ。何か尋ねられたら、文と初めの値を `観察.md` に書き、そのまま進める", FilmChanged).Mentions(OutputParts.Film30.File).Answer(
                ("背景6", "`after.pmm` の背景AVIの、X、Y、大きさ、使用。`観察.md` に、表示の印が付いたか")),
            Shoot("pic_film.bmp").Sees(GridKind.Film, "pic_none.bmp").Answer(("背景1", "`pic_film.bmp` の升目の場所と大きさ。`after.pmm` の数と合わせて読む"), ("背景4", "`pic_film.bmp` を `pic_none.bmp` と比べ、地面影が背景の上に出るか、青い板（モデルより前に描く）と赤い板が背景に隠れないか")),
            Shoot("pic_film_black.bmp", "「背景黒化」を入れる").Sees(GridKind.NotAsked, "pic_none.bmp").Answer(("背景4", "`pic_film_black.bmp` で、動画が残るか、黒く隠れるか。地面影はどうか")),
            Shoot("pic_black.bmp", "「背景AVI表示」を切る").Sees(GridKind.None, "pic_none.bmp").Answer(("背景4", "`pic_black.bmp` は、背景なしで黒いときの絵。`pic_film_black.bmp` と比べる")),
            Save("after_2", $"「背景黒化」を切る。「背景画像ファイル読込」で `部品\\{OutputParts.Bmp}` を選ぶ", PictureChanged).OrChanges(FilmChanged).Mentions(OutputParts.Bmp).Answer(("背景6", "`after_2.pmm` の背景画像の、X、Y、大きさ、使用。動画の使用の印が変わらないか")),
            Shoot("pic_picture.bmp").Sees(GridKind.Picture, "pic_none.bmp", "pic_film.bmp").Answer(("背景1", "`pic_picture.bmp` の升目の場所と大きさ")),
            Shoot("pic_picture_black.bmp", "「背景黒化」を入れる").Sees(GridKind.NotAsked, "pic_none.bmp").Answer(("背景4", "`pic_picture_black.bmp` で、画像が残るか、黒く隠れるか。動画のとき（`pic_film_black.bmp`）と同じか")),
            Shoot("pic_both.bmp", "「背景黒化」を切り、「背景AVI表示」を入れる（「背景画像表示」も入のまま。どちらかが勝手に切れたら `観察.md` に書く）").Sees(GridKind.Either, "pic_none.bmp").Answer(("背景5", "`pic_both.bmp` の番号。0なら動画が前、201なら画像が前")),
            Shoot("pic_both_large.bmp", "「出力サイズ」を 960 と 540 にする", 960, 540).Sees(GridKind.Either).Answer(("背景2", "`pic_both_large.bmp` の升目が、`pic_both.bmp` のちょうど2倍か、同じ画素の大きさのままか")),
            Shoot("pic_film_square.bmp", "「出力サイズ」を 480 と 480 にし、「背景画像表示」を切る", 480, 480).Sees(GridKind.Film).Answer(("背景2", "`pic_film_square.bmp` で、大きさが幅と高さのどちらに合うか")),
            Save("after_3", "「背景AVI表示」を切り、「背景画像表示」を入れてから、「背景画像ファイル読込」で `部品\\" + OutputParts.Bmp + "` を読み直す", SizeChanged).OrChanges(FilmChanged, PictureChanged).Mentions(OutputParts.Bmp).Answer(("背景6", "`after_3.pmm` の背景画像の数が、出力サイズ（480x480）によって変わるか")),
            Shoot("pic_picture_square.bmp", "", 480, 480).Sees(GridKind.Picture, "pic_film_square.bmp").Answer(("背景2", "`pic_picture_square.bmp` の升目")),
            Save("after_4", $"「出力サイズ」を {Width} と {Height} に戻す。「背景画像ファイル読込」で `部品\\{OutputParts.JpegPicture}`（4:3）を選ぶ", SizeChanged, PictureChanged).Mentions(OutputParts.JpegPicture).Answer(("背景3", "`after_4.pmm` の背景画像の数"), ("背景6", "`after_4.pmm`。前の画像を動かした値が残らず、読み込むたびに決め直すか")),
            Shoot("pic_picture_4x3.bmp").Sees(GridKind.Picture, "pic_picture.bmp").Answer(("背景3", "`pic_picture_4x3.bmp` の1升が正方形か（引き伸ばされていないか）。黄色い角などが切れているか")),
            Save("after_5", $"「背景画像ファイル読込」で `部品\\{OutputParts.Png}`（640x360、右半分が半透明と透明）を選ぶ", PictureChanged).Mentions(OutputParts.Png).Answer(("背景6", "`after_5.pmm` の背景画像の数。画素数が2倍の絵で、大きさの数が変わるか")),
            Shoot("pic_picture_opacity.bmp").Sees(GridKind.Picture, "pic_picture_4x3.bmp", "pic_none.bmp").Answer(("背景1", "`pic_picture_opacity.bmp` の右から4列が、下の白と混ざるか、透明度を無視するか")),
            Save("after_6", $"「背景画像表示」を切り、「背景AVI表示」を入れる。「背景AVIファイル読込」で `部品\\{OutputParts.FilmShort.File}`（4:3）を選ぶ", FilmChanged, PictureChanged).Mentions(OutputParts.FilmShort.File).Answer(("背景6", "`after_6.pmm` の背景AVIの数")),
            Shoot("pic_film_4x3.bmp").Sees(GridKind.Film, "pic_film.bmp").Answer(("背景3", "`pic_film_4x3.bmp` の1升が正方形か")),
            Shoot("pic_film_32bit.bmp", $"「背景AVIファイル読込」で `部品\\{OutputParts.Film32.File}` を選ぶ").Sees(GridKind.Film, "pic_film_4x3.bmp").Answer(("背景1", "`pic_film_32bit.bmp` で、32ビットの動画が開けるか、右から4列の透明度を使うか")),
            Shoot("pic_film_video1.bmp", $"「背景AVIファイル読込」で `部品\\{OutputParts.FilmVideo1.File}` を選ぶ（開けなければ、文を `観察.md` に書いて省く）").Sees(GridKind.Film, "pic_film_32bit.bmp").Answer(("背景1", "`pic_film_video1.bmp` で、Microsoft Video 1 の動画が開けるか、上下が正しいか")),
        ])
    {
        IsTrial = true, Start = "背景の動画も画像も、`.emm` のある作品も、まだ1度も読んでいない所から始める",
        Worked = "背景の絵に升目が見え、左上が赤。`after` から `after_6` までがある。",
    };

    private static OutputRecipe InPicture() => new(Picture,
        "画像の書き出し。作品は film と同じで、フレーム30に立ち、指針だけが登録していない場所（フレーム40に当たる）にある。",
        [.. new[]
        {
            Open("before", isFirst: true),
            Look("「画像ファイルに出力」を選び、ファイルの種類の一覧を開く", "画像ファイルに出力").Answer(("画像1", "`窓_画像ファイルに出力.txt` に、種類の一覧の全部と、初めの種類")),
            Shoot("pic.bmp", "開いたままの窓で続ける").Answer(
                ("画像4", "`pic.bmp` の1画素のビット数。32なら、背景の透明度"),
                ("画像3", "`pic.bmp` は、印のない絵。指針が登録していない場所にあるか（登録した場所なら、書き出すときに読み直している）")),
            Shoot("pic.jpg").Answer(("画像1", "`pic.jpg` が本当にJPEGか、`pic.bmp` とどれだけ違うか（質）")),
            Shoot("pic.png", "種類の一覧にPNGがなければ、ファイル名に `pic.png` と打って試す。できなければ省く").Answer(("画像1", "`pic.png` の中身が、名前どおりPNGか"), ("画像4", "`pic.png` に透明度があるか")),
            Shoot("pic_large.bmp", "「出力サイズ」を 2560 と 1440 にする（MMDの窓の絵より大きい）。エラーが出たら、文を書いて省く", 2560, 1440).Answer(("画像2", "`pic_large.bmp` の大きさと、中身が全部描かれているか。帯の太さも一緒に大きくなるか")),
            Shoot("pic_small.bmp", "「出力サイズ」を 160 と 120 にする", 160, 120).Answer(("画像2", "`pic_small.bmp` の大きさ。縦横の比が違うとき、上下と左右のどちらを広げるか")),
            Shoot("pic_info.bmp", $"「出力サイズ」を {Width} と {Height} に戻す。「情報表示」を入れる").Answer(("画像3", "`pic_info.bmp` を `pic.bmp` と比べる")).Sees(GridKind.NotAsked, "pic.bmp"),
            Shoot("pic_axes.bmp", "「情報表示」を切り、「座標軸表示」を入れる").Answer(("画像3", "`pic_axes.bmp` を `pic.bmp` と比べる")).Sees(GridKind.NotAsked, "pic.bmp"),
            Shoot("pic_bones.bmp", "「座標軸表示」を切る。モデル操作の一覧で「指針」を選ぶ").Answer(("画像3", "`pic_bones.bmp` を `pic.bmp` と比べる")).Sees(GridKind.NotAsked, "pic.bmp"),
            Shoot("pic_black.bmp", "一覧で「ｶﾒﾗ･照明･ｱｸｾｻﾘ」に戻す。「背景黒化」を入れる").Answer(("画像4", "`pic_black.bmp` の背景の透明度")).Sees(GridKind.NotAsked, "pic.bmp"),
            Do("「背景黒化」を切る"),
        }.Select(s => s.With(f => f with { HasTimes = f.Width > 0 && f.Name != "pic_info.bmp" }))])
    {
        Start = "保存する窓の、種類の一覧の初めの値を見る（ほかの画像を保存した後では、前の種類が残るかもしれない）。試しの後の始まりでもある",
        Worked = "絵がそろい、`pic.bmp` の指針が、まん中の印より右にある。",
    };

    private static OutputRecipe InPlace() => new(BackdropPlace,
        "決めた数を入れた作品を開き、背景がどこに、どの大きさで出るかを測る。動画と画像を別々に写すので、1回開くと2組の答えが取れる。",
        [
            .. Placed.SelectMany((p, i) =>
            {
                var (file, number) = (i == 0 ? "before" : $"before_{i + 1}", i + 1);
                string Say((int X, int Y, float Size) at) => string.Create(CultureInfo.InvariantCulture, $"X {at.X}、Y {at.Y}、大きさ {at.Size}");
                return (OutputStep[])
                [
                    Open(file, isFirst: i == 0),
                    .. i == 0 ? new[] { ViewSize().Answer(("背景1", "`窓_絵の大きさ.txt`。backdrop のときと同じ大きさか")) } : [],
                    Shoot($"pic_{number}_film.bmp", "「背景画像表示」を切る").Answer(("背景1", $"`pic_{number}_film.bmp` の升目の場所と大きさ（{Say(p.Film)}）")).Sees(GridKind.Film, Before("film")),
                    Shoot($"pic_{number}_picture.bmp", "「背景AVI表示」を切り、「背景画像表示」を入れる").Answer(("背景1", $"`pic_{number}_picture.bmp` の升目の場所と大きさ（{Say(p.Picture)}）")).Sees(GridKind.Picture, Before("picture")),
                ];

                string[] Before(string kind) => i == 0 ? [] : [$"pic_{i}_{kind}.bmp"];
            }),
            Shoot($"pic_{Placed.Length}_picture_large.bmp", "続けて、「出力サイズ」を 960 と 540 にする", 960, 540).Sees(GridKind.Picture).Answer(("背景2", $"`pic_{Placed.Length}_picture_large.bmp` で、X 100、Y 60 のずれも2倍になるか")),
            Save("after", $"「出力サイズ」を {Width} と {Height} に戻し、「背景AVI表示」も入れて、開いたときと同じにする").Answer(("背景1", "`after.pmm` の数が、開く前と同じか（MMDが勝手に直していないか）")),
        ])
    {
        Worked = "6つの作品から2枚ずつと、大きい1枚。絵が画面の外に出て升目が見えないときは、`観察.md` に書く。",
    };

    private static OutputRecipe InTime() => new(BackdropTime,
        "背景の動画の何枚目が、作品のどのフレームで出るか。絵の番号は背景の白黒の印から、フレームは下の指針から読む。初めの3枚は、書き出しの癖と分けるため、途中からの書き出しと編集中の絵でも確かめる。",
        [
            .. new[] { OutputParts.Film24, OutputParts.Film60, OutputParts.FilmShort }.SelectMany((f, i) =>
            {
                var name = i switch { 0 => "24", 1 => "60", _ => "short" };
                var question = i == 2 ? "時刻2" : "時刻1";
                OutputStep[] steps =
                [
                    Open(i == 0 ? "before" : $"before_{i + 1}", isFirst: i == 0),
                    Write($"time_{name}_at30.avi", 30, 0, Last).Answer((question, $"`time_{name}_at30.avi` の、枚ごとの背景の番号と指針。" + (i == 2 ? "動画の終わり（30枚、1秒）の後は、最後の絵が残るか、消えるか、初めに戻るか" : "番号 = 切り捨て（秒×毎秒の枚数）か、四捨五入か"))).Sees(GridKind.Film),
                    Write($"time_{name}_at60.avi", 60, 0, Last).Answer((question, $"`time_{name}_at60.avi` で、フレームの間（0.5）の枚の番号")).Sees(GridKind.Film),
                    Write($"time_{name}_mid.avi", 30, i == 2 ? 40 : 20, i == 2 ? 50 : 40).Answer((question, $"`time_{name}_mid.avi` の1枚目の番号が、作品の時刻のものか、動画の始めからか")).Sees(i == 2 ? GridKind.NotAsked : GridKind.Film),
                    Shoot($"pic_{name}_7.bmp", "フレーム操作の欄に7を打ってEnter").Answer(("時刻3", $"`pic_{name}_7.bmp` の番号。書き出した動画のフレーム7と同じか")).Sees(GridKind.Film),
                    Shoot($"pic_{name}_45.bmp", "同じように45へ移る").Answer(("時刻3", $"`pic_{name}_45.bmp` の番号")).Sees(i == 2 ? GridKind.NotAsked : GridKind.Film, $"pic_{name}_7.bmp"),
                    Shoot($"pic_{name}_3.bmp", "同じように3へ戻る").Answer(("時刻3", $"`pic_{name}_3.bmp` の番号。後ろへ戻ったときも合うか")).Sees(GridKind.Film, $"pic_{name}_45.bmp", $"pic_{name}_7.bmp"),
                ];
                return i == 0
                    ? [.. steps, Write("time_24_sound.avi", 30, 0, 30, "フレーム0に戻る。「AVI出力設定」で、曲を入れる印を付けられるなら付ける（作品には曲がない）", sound: null).Sees(GridKind.Film).Answer(("時刻4", "`time_24_sound.avi` に音の流れがあるか。背景の動画には1秒ごとの音がある。印を付けられなければ、そう `観察.md` に書く"))]
                    : steps;
            }),
        ])
    {
        Worked = "どの絵でも、背景の印と指針の両方が見える。",
    };

    private static OutputRecipe InCapture() => new(Capture3,
        "画面取り込みのモード3（背景AVI）で、`screen.bmp` を使う板に何が映るか。板はまん中にあり、背景にも同じ升目があるので、板の中だけを切り取って読む。",
        [.. new[]
        {
            Open("before", isFirst: true),
            Write("capture3_film.avi", 30, 10, 14).Answer(("取込1", "`capture3_film.avi` の、板の中の番号と、背景の番号。同じ枚か、1つ前か。板の中の升目が、絵の全体か、一部か")).Sees(GridKind.Film),
            Write("capture3_hidden.avi", 30, 10, 14, "「背景AVI表示」を切る").Answer(("取込2", "`capture3_hidden.avi` の板。動画が映ったままか、黒か、白か")).Sees(GridKind.None, "capture3_film.avi"),
            Write("capture3_with_picture.avi", 30, 10, 14, "「背景画像表示」を入れる").Answer(("取込2", "`capture3_with_picture.avi` の板に、背景の画像（番号201）が映るか")).Sees(GridKind.Picture, "capture3_hidden.avi", "capture3_film.avi"),
            Write("capture1_film.avi", 30, 10, 14, "「背景画像表示」を切り、「背景AVI表示」を入れる。「ON･モード１(全画面)」にする").Answer(("取込1", "`capture1_film.avi`。モード1では、背景の動画も画面として映るか。比べるため")).Sees(GridKind.Film, "capture3_film.avi"),
        }.Select(s => s.With(f => f with { HasBoard = true }))])
    {
        Worked = "4本の動画。初めの1本では、板の中にも升目がある。",
    };

    private static OutputRecipe InCaptureNone() => new(Capture3None,
        "capture3 の続き。**MMDを起動してから、背景の動画を1度も読んでいないときだけ**答えになる。起動して、いちばん初めに行う。",
        [
            Open("before", isFirst: true),
            Write("capture3_no_film.avi", 30, 10, 14).Sees(GridKind.Picture).With(f => f with { HasBoard = true }).Answer(("取込2", "`capture3_no_film.avi`。動画を1度も読んでいないとき、板は何色か")),
        ])
    {
        Start = "背景の動画を1度も読んでいない所で、板の色を見る。次の `emd_beside` も、`.emm` のある作品をまだ1つも開いていない所から始める",
        Worked = "1本の動画。背景には画像（番号201）の升目がある。",
    };

    private static OutputRecipe InRay() => new(BackdropRay,
        "ray-mmdの作品で、背景が見えるか、どこに混ざるか。前の絵をためるので、1枚の画像ではなく、短い動画の最後の1枚で比べる。",
        [
            .. new[] { ("before_2", "nosky"), ("before", "sky") }.SelectMany((p, i) => new[]
            {
                Open(p.Item1, isFirst: i == 0) with { Seconds = 45 },
                Write($"ray_{p.Item2}_film.avi", 30, 0, 5, "「背景画像表示」を切る").Answer(("ray1", $"`ray_{p.Item2}_film.avi` の最後の1枚。升目が見えるか、明るさや色が変わるか")),
                Write($"ray_{p.Item2}_picture.avi", 30, 0, 5, "「背景AVI表示」を切り、「背景画像表示」を入れる").Answer(("ray1", $"`ray_{p.Item2}_picture.avi` の最後の1枚")),
                Write($"ray_{p.Item2}_none.avi", 30, 0, 5, "「背景画像表示」を切る").Answer(("ray1", $"`ray_{p.Item2}_none.avi`。背景なしの絵。違う画素が、背景の見える所")).Sees(GridKind.None, i == 0 ? [] : ["ray_nosky_none.avi"]),
            }),
        ])
    {
        Worked = "6本の動画。開いたとき、足りないファイルの知らせが出ない。",
    };

    /// <summary>Two tabs have the name MapA, so the left one is asked for by its number.</summary>
    private const string LeftMapA = "'#3'";

    private static OutputRecipe InAssignLook()
    {
        const string select = "-Select " + OutputParts.Box;
        static OutputStep Text(string what, string text, string arguments, params string[] mentions) =>
            new($"{text}{Call(arguments + $" -Out 窓_{what}.txt")}", new OutputFile($"窓_{what}.txt") { Mentions = mentions }) { Seconds = 15 };
        return new(AssignLook,
            "エフェクト割当の窓を、`tools\\effect_window.ps1` で読めるか、動かせるかの試し。`assign` と同じ作品で、何も保存しない。`FAILED:` で終わったら、その文を残し、別の方法で無理に進めない（台本を直してから、もう1度行う）。",
            [
                Open("before", isFirst: true),
                new("「エフェクト割当」（40005）を選び、窓の写真を撮る", new OutputFile("窓_エフェクト割当.png")) { Seconds = 15, Answers = [("割当1", "`窓_エフェクト割当.png` は、文字で読めない物（色、字の形）のため")] },
                Text("木", "窓にある物を全部書き出す", "-Tree", OutputParts.Box).Answer(("割当1", "`窓_木.txt` に、窓の部品、番号、できる操作。下のボタンの言葉も")),
                Text("行", "初めのタブの行、全部のタブの名前、上のメニューの項目を書き出す（メニューが読めないと言われたら、`-Bar` を外す）", "-Tabs -Rows -Bar", OutputParts.Box, OutputParts.BoxAgain, "MapZ", "MapM", "MapA")
                    .Answer(("割当1", "`窓_行.txt` に、左からのタブの名前と、行の順番と言葉。名前の順ならMapAが、持ち主の順ならMapZが先"), ("割当2", "`窓_行.txt` のメニューの項目。`.emd` の保存と読込が、ここか右クリックか")),
                .. new[] { ("MapZ", "MapZ"), ("MapM", "MapM"), ("MapA", LeftMapA) }.Select(t => Text("行_" + t.Item1, $"タブ {t.Item1} の行を書き出す{(t.Item1 == "MapA" ? "（2つあるうちの左）" : "")}", $"-Tab {t.Item2} -Rows", OutputParts.Box).Answer(("割当1", $"`窓_行_{t.Item1}.txt` の行と、右の列の言葉"))),
                Text("選んだ", $"初めのタブ Main に戻し、`{OutputParts.Box}` の行を選ぶ", $"-Tab Main {select} -Rows", "chosen: " + OutputParts.Box).Answer(("割当1", "`窓_選んだ.txt` で、その行だけに `chosen` があるか。印（`check=`）が読めるか")),
                Text("右クリック", "右クリックのメニューを開いて読み、閉じる（出なければ `-MenuByButton` を足してもう1度。どちらで出たかを `観察.md` に書く。「別の行に当たった」という `FAILED:` なら、画面の拡大率を100%にして行うか、上の「編集」の同じ項目で済ませてそう書く）", $"{select} -Menu", "item").Answer(("割当2", "`窓_右クリック.txt` に、項目の言葉と順番、灰色の物")),
                Text("割り当てた", $"`{OutputParts.Box}` に `部品\\red.fx` を指定する。ボタンの言葉は `窓_木.txt` で読んだ物", $"{select} -Press ファイル選択 -File （部品の完全な場所）\\red.fx -Rows", "red.fx").Answer(("割当3", "`窓_割り当てた.txt` の右の列が `red.fx` になるか")),
                Text("展開", "材質の行を開く", $"{select} -ChooseBar サブセット展開 -Rows", "red.fx").With(f => f with { Unlike = ["窓_割り当てた.txt"] }).Answer(("割当2", "`窓_展開.txt` に、材質の行の言葉、番号が0からか1からか")),
                Text("別のタブ", "材質の行を開いたまま、左のタブ MapA に移り、そこの行だけに `部品\\yellow.fx` を指定する", $"-Tab {LeftMapA} {select} -Press ファイル選択 -File （部品の完全な場所）\\yellow.fx -Rows", "yellow.fx", "list: ").With(f => f with { Unlike = ["窓_展開.txt"] })
                    .Answer(("割当1", "`窓_別のタブ.txt` の `list:` の行。`another window` なら、タブごとに一覧の窓が別、`the same window` なら1つを使い回す。材質の行が、このタブにも開いているか。`yellow.fx` が、このタブの行に付いたか")),
                Text("印を外した", $"初めのタブに戻り、`{OutputParts.Box}` の印（チェックボックス※）を外す。説明書の更新履歴には、表示と非表示をこれで操作するとある", $"-Tab Main {select} -Check off -Rows", "check=Off").Answer(("割当3", "`窓_印を外した.txt` で、非表示がどう書かれるか。材質の行も変わるか。別のタブで指定した `yellow.fx` が、こちらに混ざっていないか")),
                Text("戻した", "印を付け直し、指定を解除する。続けて、割当の窓を閉じる。作品は保存しない", $"{select} -Check on -Press 解除 -Rows", OutputParts.Box).With(f => f with { Unlike = ["窓_割り当てた.txt", "窓_印を外した.txt"] }).Answer(("割当3", "`窓_戻した.txt` の右の列")),
            ])
        {
            IsTrial = true,
            Worked = "どの文字のファイルにも `FAILED:` がない。`窓_割り当てた.txt` に `red.fx`、`窓_右クリック.txt` に `サブセット展開` がある。",
        };
    }

    private static OutputRecipe InAssign()
    {
        const string box = "-Select " + OutputParts.Box, press = "-Press ファイル選択 -File （部品の完全な場所）\\", reset = "-ChooseBar default設定でリセット";
        return new(Assign,
            "エフェクト割当の窓。1つ変えるたびに作品を保存し、自動でできる `.emm` を、直前の物と比べる。窓は開いたままでよい。**材質の番号は0から**。操作は `tools\\effect_window.ps1` で行い、ボタンや項目の言葉は `assign_look` で読んだ物に置き換える。どの操作にも `-Rows` を足して、行が変わったのを見てから保存する。",
            [
                Open("before", isFirst: true),
                SaveEffects("after", "「エフェクト割当」（40005）を開く。何も変えない", OutputParts.Box).Answer(("割当3", "`after.emm`。MMEが自分で書くときの、オフスクリーンのタブの中身。比べる元")),
                SaveEffects("after_2", $"初めのタブで `{OutputParts.Box}` の全体に `部品\\red.fx` を指定する{Call($"{box} {press}red.fx")}", "red.fx").Answer(("割当3", "`after_2.emm` に増えた行（全体の指定）")),
                SaveEffects("after_3", $"`{OutputParts.Box}` の行を「サブセット展開」し{Call($"{box} -ChooseBar サブセット展開 -Rows")}、3つ目の材質（番号2）に `部品\\green.fx` を指定する{Call($"-Select '#行の番号' {press}green.fx")}", "red.fx", "green.fx").Answer(("割当3", "`after_3.emm` の材質の行")),
                Shoot("pic_part.bmp").Answer(("割当3", "`pic_part.bmp` で、左から3つ目だけが緑、ほかは赤か")),
                SaveEffects("after_4", $"5つ目の材質（番号4）の印（チェックボックス。場所は行の左※）を外し、非表示にする{Call("-Select '#行の番号' -Check off")}", "red.fx", "green.fx").Answer(("割当3", "`after_4.emm` の、材質の非表示の行")),
                SaveEffects("after_5", $"`{OutputParts.Box}` の全体の行の印を外し、非表示にする{Call($"{box} -Check off")}").Answer(("割当3", "`after_5.emm`。全体の非表示で、`red.fx` の行と材質の行が残るか")),
                SaveEffects("after_6", $"同じ行の印を付け、また表示する{Call($"{box} -Check on")}").Answer(("割当3", "`after_6.emm` が `after_4.emm` に戻るか。材質4の非表示も戻るか")),
                SaveEffects("after_7", $"`{OutputParts.Box}` の全体の行を「解除」する{Call($"{box} -Press 解除")}").Answer(("割当3", "`after_7.emm`。全体の行が `none` になるか、消えるか。材質の行はどうなるか")),
                Shoot("pic_removed.bmp").Sees(GridKind.NotAsked, "pic_part.bmp").Answer(("割当3", "`pic_removed.bmp` で、3つ目の材質が緑のままか")),
                SaveEffects("after_8", $"同じ行を「default設定でリセット」{Call($"{box} {reset}")}。行はもう (none) なので、言葉が変わらず `FAILED:` と出るが、送られている。`-Rows` で見て続ける").Answer(("割当3", "`after_8.emm`。材質の行も消えるか")),
                SaveEffects("after_9", $"「(default)」の行に `部品\\blue.fx` を指定する{Call($"-Select '(default)' {press}blue.fx")}", "blue.fx").Answer(("割当4", "`after_9.emm`。`Default` の行のほかに、もう読んであるモデルの行も変わるか")),
                Shoot("pic_default.bmp").Answer(("割当4", "`pic_default.bmp` で、箱2つと初音ミクのどれが青いか")),
                SaveEffects("after_10", $"`{OutputParts.BoxAgain}` の行を「default設定でリセット」{Call($"-Select {OutputParts.BoxAgain} {reset}")}", "blue.fx").Answer(("割当4", "`after_10.emm`。リセットした物に `blue.fx` の行ができるか、行がなくなるか")),
                SaveEffects("after_11", $"2つあるうちの左のタブ MapA で、`{OutputParts.Box}` に `部品\\yellow.fx` を指定する{Call($"-Tab {LeftMapA} {box} {press}yellow.fx")}", "yellow.fx").Answer(("割当3", "`after_11.emm` の、持ち主（`Owner`）が物だけの MapA の下")),
                SaveEffects("after_12", $"左のタブ MapA で、`{OutputParts.Box}` を「default設定でリセット」{Call($"-Tab {LeftMapA} {box} {reset}")}。続けて、タブ MapZ で `{OutputParts.Box}` を非表示にする{Call($"-Tab MapZ {box} -Check off")}", "blue.fx").Answer(("割当3", "`after_12.emm`。オフスクリーンでは、リセットでエフェクトの `DefaultEffect` に戻るか。非表示の行")),
                new($"「ファイル」の「設定を保存」で `assign_saved.emm` に保存する{Call("-ChooseBar 設定を保存 -File （このフォルダーの完全な場所）\\assign_saved.emm")}", new OutputFile("assign_saved.emm") { MayRepeat = true, Mentions = ["blue.fx"] })
                    { Answers = [("割当3", "`assign_saved.emm` が、自動で保存された `after_12.emm` と同じか（場所の書き方も）")], Seconds = 25 },
            ])
        {
            Worked = "`after` から `after_12` まで、`.pmm` と `.emm` が組である。",
        };
    }

    private static OutputRecipe InEmd()
    {
        const string box = "-Select " + OutputParts.Box, press = "-Press ファイル選択 -File （部品の完全な場所）\\";
        const string Emd = "モデル1つ分の割り当てを保存する（行を選び、「ファイル」の「モデル単位で設定保存」。`-ChooseBar モデル単位で設定保存 -File （書く場所）`）";
        static OutputFile[] One(string name, params string[] mentions) => [new(name) { Mentions = mentions }];
        return new(OutputRecipes.Emd,
            $"モデル1つ分の割り当て `.emd` を、MMEに書かせて読む。モデルは、この記録の `{Models}` フォルダーにあり、そこにも `.emd` を書く（最後の2つは `emd_beside` で使う）。操作は `tools\\effect_window.ps1` で行う: 行を選び、`-ChooseBar` に項目の言葉、`-File` に書く場所。",
            [
                Open("before", isFirst: true),
                new($"割当の窓を開き、`{OutputParts.Box}` に何も指定しないまま、`emd_none.emd` へ{Emd}", One("emd_none.emd")) { Seconds = 30, Answers = [("emd1", "`emd_none.emd`。何も指定がないときの骨組みと、オフスクリーンのタブ（MapZ、MapM）の行があるか")] },
                new($"`{OutputParts.Box}` の全体に `部品\\green.fx` を指定し{Call($"{box} {press}green.fx")}、`emd_whole.emd` へ保存する", One("emd_whole.emd", "green.fx")) { Seconds = 35, Answers = [("emd1", "`emd_whole.emd` を `emd_none.emd` と比べる")] },
                new($"「サブセット展開」し、材質の番号2に `部品\\red.fx` を指定し、`emd_part.emd` へ保存する", One("emd_part.emd", "green.fx", "red.fx")) { Seconds = 45, Answers = [("emd2", "`emd_part.emd` の材質の行。番号が0からか")] },
                new($"材質の番号4の印を外して非表示にし{Call("-Select '#行の番号' -Check off")}、`emd_part_hidden.emd` へ保存する", One("emd_part_hidden.emd", "green.fx", "red.fx")) { Seconds = 35, Answers = [("emd3", "`emd_part_hidden.emd` の材質の非表示の行")] },
                new($"全体の印を外して非表示にし{Call($"{box} -Check off")}、`emd_hidden.emd` へ保存する。それから、また印を付ける", One("emd_hidden.emd")) { Seconds = 40, Answers = [("emd3", "`emd_hidden.emd`。指定も残るか")] },
                new($"タブ MapZ で、`{OutputParts.Box}` に `部品\\yellow.fx` を指定し{Call($"-Tab MapZ {box} {press}yellow.fx")}、`emd_offscreen.emd` へ保存する", One("emd_offscreen.emd")) { Seconds = 35, Answers = [("emd4", "`emd_offscreen.emd` に、ほかの物が持つタブの指定が入るか。持ち主がどう書かれるか")] },
                new($"初めのタブで、`{OutputParts.Box}` の全体に `部品\\own_target.fx` を指定する（タブ MapOwn が増える）。`emd_owner.emd` へ保存する", One("emd_owner.emd", "own_target.fx")) { Seconds = 40, Answers = [("emd4", "`emd_owner.emd`。モデル自身が持つタブの、持ち主と中身の書き方")] },
                new("初めのタブで `tabs_first.x` の行を選び、`emd_accessory.emd` へ保存する", One("emd_accessory.emd")) { Seconds = 25, Answers = [("emd1", "`emd_accessory.emd`。アクセサリでも書き方が同じか")] },
                new($"`{OutputParts.Box}` の全体に `{Models}\\beside.fx`、材質0に `{Models}\\below\\below.fx`、材質1に `部品\\green.fx`、材質2に `MMD_記録用\\ray-mmd\\Shadow\\PSSM1.fx` を指定する。`emd_paths.emd` へ保存する", One("emd_paths.emd", "beside.fx", "below.fx", "green.fx", "PSSM1.fx"))
                    { Seconds = 80, Answers = [("emd6", "`emd_paths.emd`。モデルの横、その下、別の所、MMDのフォルダーの中のエフェクトが、それぞれ相対か、完全な場所か。相対なら、どこから数えているか")] },
                new($"指定を変えずに、`{Models}\\beside_paths.emd` へも保存する", new OutputFile($@"{Models}\beside_paths.emd") { MayRepeat = true, Mentions = ["beside.fx", "below.fx", "green.fx", "PSSM1.fx"] }) { Seconds = 25, Answers = [("emd6", $"`{Models}\\beside_paths.emd` が `emd_paths.emd` と同じか。違えば、`.emd` の場所が基準")] },
                SaveEffects("after", "指定を変えない", "beside.fx", "below.fx", "green.fx", "PSSM1.fx").Answer(("emd6", "`after.emm`。同じ4つの場所を、`.emm` がどう書くか")),
                new($"`Sky with box.pmx`（MMDのフォルダーの中のモデル）の全体に、同じフォルダーの `Sky with lighting.fx` を指定し、`emd_inside_beside.emd` へ保存する", One("emd_inside_beside.emd", "Sky with lighting.fx")) { Seconds = 40, Answers = [("emd6", "`emd_inside_beside.emd`。モデルもMMDのフォルダーの中にあるとき")] },
                new($"同じモデルに `ray-mmd\\Main\\main.fx` を指定し、`emd_inside_other.emd` へ保存する", One("emd_inside_other.emd", "main.fx")) { Seconds = 35, Answers = [("emd6", "`emd_inside_other.emd`。モデルの基準なら `..\\..\\`、MMDの基準なら `ray-mmd\\`")] },
                new($"同じモデルに `部品\\green.fx` を指定し、`emd_inside_outside.emd` へ保存する", One("emd_inside_outside.emd", "green.fx")) { Seconds = 35, Answers = [("emd6", "`emd_inside_outside.emd`。MMDのフォルダーの外の書き方")] },
                Open("before"),
                new($"（前の指定が残らないように、開き直した作品で）`{OutputParts.Box}` の全体に `部品\\green.fx`、材質5に `部品\\yellow.fx` を指定する。`{Models}\\{OnlyEmd}.emd` と `{Models}\\{Both}.emd` へ、2回保存する",
                    new OutputFile($@"{Models}\{OnlyEmd}.emd") { Mentions = ["green.fx", "yellow.fx"] }, new OutputFile($@"{Models}\{Both}.emd") { MayRepeat = true, Mentions = ["green.fx", "yellow.fx"] })
                    { Seconds = 80, Answers = [("emd5", $"この2つの `.emd`（`{Models}\\{OnlyEmd}.emd` と `{Models}\\{Both}.emd`）を、次の `emd_beside` で使う。モデルの写しなので、中身は同じ")] },
            ])
        {
            Worked = $"`.emd` が、この記録のフォルダーに12個、`{Models}` に3個ある。",
        };
    }

    private static OutputRecipe InEmdBeside()
    {
        var named = string.Join("、", Named.Select(n => $"`{n}.pmd`"));
        string[] all = [.. Named.Select(n => n + ".pmd")];
        return new(EmdBeside,
            $"モデルの横に、同じ名前の `.emd` と `.fx` があるとき、どちらが勝つかを色で見る。**`emd` を録り終えてから**（モデルと `.emd` は `emd\\{Models}` にある）。色は、`.fx` が青、`.emd` が緑（6つ目の材質だけ黄）、(default) が赤、`before_3.emm` が赤紫。初めの作品は、`.emm` のある作品をまだ開いていないMMDで開く。",
            [
                Open("before", isFirst: true),
                Shoot("pic_named.bmp").Answer(("emd5", "`pic_named.bmp`。`.emm` のない作品を開いたときも、横のファイルが自動で付くか。段は下から `only_fx`、`only_emd`、`both`、`neither`")),
                SaveEffects("after", "何も変えない", all).Answer(("emd5", "`after.emm` の行")),
                Open("before_2"),
                new($"モデル操作の「読込」で、`emd\\{Models}` の {named} を、この順に1つずつ読み込む（モデル情報の窓が出たら閉じる）。割当の窓の行を書き出す{Call("-Rows -Out 窓_行.txt")}。それから、「名前を付けて保存」で `after_2.pmm` に保存する",
                    new OutputFile("after_2.pmm") { Mentions = all }, new OutputFile("after_2.emm") { Mentions = [.. all, "red.fx"] }, new OutputFile("窓_行.txt") { Mentions = all })
                    { Seconds = 80, Answers = [("emd5", "`after_2.emm`。`only_fx` が `only_fx.fx`、`only_emd` が緑の行、`both` がどちらか、`neither` が (default) の赤か。`main_default` のタブは別に見る")] },
                Open("before_3"),
                Shoot("pic_named_emm.bmp").Sees(GridKind.NotAsked, "pic_named.bmp").Answer(("emd5", "`pic_named_emm.bmp`。4つとも赤紫なら、`.emm` が横のファイルより強い")),
                SaveEffects("after_3", $"2段目（`only_emd`）、3段目（`both`）、1段目（`only_fx`）の行を順に「default設定でリセット」{Call("-Select only_emd.pmd -ChooseBar default設定でリセット")}", "magenta.fx").Answer(("emd5", "`after_3.emm`。リセットが、`.emd`、`.fx`、default の順に探すか")),
            ])
        {
            Worked = "写真2枚と、`after` から `after_3`。初めの1枚で、`only_emd` か `only_fx` に色が付いていれば、横のファイルが自動で読まれている。",
        };
    }

    private static OutputRecipe InMouse() => new(BackdropMouse,
        "**本物のマウスが要る。** 絵の右下にある印（十字の矢印と虫眼鏡）で、背景を動かす。説明書では、`Shift`＋虫眼鏡が動画、`Ctrl`＋虫眼鏡が画像の大きさ。矢印でも同じ組み合わせで位置が変わると見ている※。ドラッグの始めと終わりの画素を `観察.md` に書く。",
        [
            Open("before", isFirst: true),
            Save("after", "`Shift` を押しながら、虫眼鏡を上へ50画素ドラッグする", FilmChanged).Answer(("背景7", "`after.pmm` の背景AVIの大きさ（1から）。1画素あたりいくつか、足すのか掛けるのか")),
            Save("after_2", "同じことを、もう1回上へ50画素", FilmChanged).Answer(("背景7", "`after_2.pmm`。増え方が同じ数か、同じ割合か")),
            Save("after_3", "`Shift` を押しながら、虫眼鏡を下へ300画素ドラッグする", FilmChanged).Answer(("背景7", "`after_3.pmm`。小ささの限りと、虫眼鏡で位置も変わるか（どこを中心に縮むか）")),
            Save("after_4", "`Ctrl` を押しながら、虫眼鏡を上へ50画素", PictureChanged).Answer(("背景7", "`after_4.pmm` の背景画像の大きさ（0.5から）")),
            Save("after_5", "`Shift` を押しながら、横と縦の矢印の印を、それぞれ右へ40、上へ30画素ドラッグする", FilmChanged).Answer(("背景7", "`after_5.pmm` の背景AVIのXとY。1画素あたりいくつか、上がプラスか")),
            Save("after_6", "`Ctrl` を押しながら、同じことをする", PictureChanged).Answer(("背景7", "`after_6.pmm` の背景画像のXとY")),
        ])
    {
        NeedsMouse = true,
        Worked = "保存するたびに、動画か画像のどちらか1つだけの数が変わる。",
    };
}
