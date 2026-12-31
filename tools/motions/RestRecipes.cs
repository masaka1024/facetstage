using System.Globalization;
using static FacetStage.Motions.OutputRecipes;

namespace FacetStage.Motions;

/// <summary>What is recorded of the rest of MMD: ways to look, windows, lips, eyes, bodies, noise, changed models and English.</summary>
internal static class RestRecipes
{
    public const string Look = "look", Lips = "lips", Blink = "blink", Bodies = "bodies", Extend = "extend", Noise = "noise", Rate60 = "rate60", Windows = "windows", FullScreen = "windows_full",
        English = "english", Kept = "kept";

    /// <summary>What needs a permission of its own, as the user will see it.</summary>
    public const string OwnWindow = "別窓が出る", OnTop = "別窓がほかの窓の上に出たままになる", Whole = "画面いっぱいになる", Plays = "窓の中で、毎秒30枚、60枚、無制限の再生が動く";

    public static readonly IReadOnlyDictionary<string, string> Questions = new Dictionary<string, string>
    {
        ["look-1"] = "ワイヤーフレームで、モデル、アクセサリ、輪郭線、影、背景はどう見えるか",
        ["look-2"] = "ワイヤーフレームは、動画と画像に入るか",
        ["look-3"] = "ミップマップの切と入で、モデルとアクセサリの絵がどう変わるか。いつ効くか",
        ["look-4"] = "省エネモードで、止まっているときのfpsの表示",
        ["look-5"] = "ワイヤーフレーム、ミップマップ、省エネモードは、PMMに入るか。別の作品を開いても残るか",
        ["windows-1"] = "別窓の大きさの初めの値と、大きさを変えたときの絵の形（縁を手で引いたときの形は記録しない）",
        ["windows-2"] = "別窓の間、本体に何が残るか。閉じるとどうなるか",
        ["windows-3"] = "別窓最前列表示の働き",
        ["windows-4"] = "全画面で出る物",
        ["windows-5"] = "全画面で効くキー",
        ["windows-6"] = "縦横の比が違う作品は、別窓と全画面でどう出るか",
        ["windows-7"] = "別窓、最前列、全画面の状態は、PMMに入るか",
        ["lips-1"] = "リップシンクの窓の項目",
        ["lips-2"] = "1音ずつの「あいうえおん」と、ほかの音で、どの表情がどんな大きさになるか",
        ["lips-3"] = "音の切れ目、短い音、長い音のキーの形",
        ["lips-4"] = "速さの変化の後の時刻",
        ["lips-5"] = "開始のフレームと、前の小節の扱い",
        ["lips-6"] = "前からあるキーの扱い",
        ["lips-7"] = "表情が足りないモデル、表情がないモデル",
        ["lips-8"] = "時間シフトの窓、動くキー、範囲、0より前へずらしたとき",
        ["lips-9"] = "音の強さ、音量の変化、道が2つある歌",
        ["blink-1"] = "まばたきランダム登録の窓の項目",
        ["blink-2"] = "できたキーの形（閉じる、開くのフレーム数と大きさ）",
        ["blink-3"] = "間隔の広がり（600秒分）",
        ["blink-4"] = "開始のフレーム、前からあるキー、表情がないモデル",
        ["bodies-1"] = "剛体表示の形、色、線か面か",
        ["bodies-2"] = "ボーン追従、物理演算、位置合せの区別",
        ["bodies-3"] = "手前のモデルやアクセサリに隠れるか",
        ["bodies-4"] = "どのモデルの剛体が出るか。画像と動画とPMMに入るか",
        ["noise-1"] = "ノイズ0、10、50、100の揺れの大きさと速さ",
        ["noise-2"] = "同じ作品を2回書き出すと、同じ揺れになるか",
        ["noise-3"] = "ノイズのキーの間と、使わない区間",
        ["rate60-1"] = "窓を毎秒60枚にしたときの、揺れの遅れ",
        ["extend-1"] = "英語名編集の窓と、保存されたモデル",
        ["extend-2"] = "トゥーン変更の窓と、保存されたモデル",
        ["extend-3"] = "物理演算編集の窓の項目と、保存されたモデル",
        ["extend-4"] = "何も変えずに保存したとき、元と同じか",
        ["extend-5"] = "PMXで使えない項目",
        ["extend-6"] = "モデルの変更は、PMMに入るか。閉じるとき尋ねるか",
        ["english-1"] = "English Modeの、全部のメニューとパネルと窓",
        ["english-2"] = "ボーンと表情とモデルの名前",
        ["english-3"] = "切り替えでPMMが変わるか",
        ["kept-1"] = "起動し直しても残る設定",
    };

    /// <summary>The dialogs that open from a menu without touching the project, each with what must be selected before: some items are grey for other models, or for the camera.</summary>
    private static readonly (int Item, string Name, string From)[] Dialogs =
    [
        (259, "英語名編集", Pmd), (261, "トゥーン変更", Pmd), (262, "物理演算編集", Pmd), (253, "エッジ太さ", Pmd),
        (225, "リップ時間シフト", Lipped), (227, "まばたき", Lipped), (252, "表情大きさ補正", Lipped), (251, "位置角度補正", Lipped),
        (300, "数値入力", Camera), (242, "カメラ位置角度補正", Camera), (212, "出力サイズ", Camera), (248, "地面影色", Camera), (249, "アクセサリ編集", Camera), (288, "描画順", Camera), (289, "計算順", Camera),
        (266, "重力設定", Camera), (201, "バージョン情報", Camera),
    ];

    private const string Pmd = "pmd", Lipped = "lips", Camera = "camera";

    /// <summary>In the order of work. Whatever could spoil another recording comes after it, or in an MMD of its own.</summary>
    public static readonly OutputRecipe[] All = [.. new[]
    {
        InLook(), InLips(), InBlink(), InBodies(), InExtend(), InNoise(), InRate(), InWindows(), InFullScreen(), InEnglish(), InKept(),
    }.Select(r => r with { Questions = Questions, Steps = Linked(r.Steps) })];

    private const string Same = "変えていないので、違いはないはず。違いがあれば、それが答え";

    private static OutputStep LookAt(string text, string what) => OutputRecipes.Look(text, what).With(f => f.Kind == ".png" ? f with { IsPhoto = true } : f);

    private static OutputStep Photo(string file, string text) => new(text, new OutputFile(file) { IsPhoto = true }) { Seconds = 8 };

    private static OutputStep Asks(this OutputStep step, string disturbs) => step with { Disturbs = disturbs };

    private static OutputStep Unlike(this OutputStep step, params string[] others) => step.With(f => f.Kind is ".txt" or ".vmd" ? f : f with { Unlike = others });

    private static OutputStep Fronts(this OutputStep step, int dialogs) => step with { Dialogs = dialogs };

    /// <summary>MMD saves the project and then its keys of the face as a motion. Only the project tells the frames for sure: a motion counts from its first selected key.</summary>
    /// <param name="name">Of both files.</param>
    /// <param name="start">The project it began with, whose keys of the face it must not have any more.</param>
    /// <param name="changes">The rows of the face that must have changed.</param>
    private static OutputStep Keys(string name, string change, string start, int least, params string[] changes) => new(
        $"{change}。それから、「名前を付けて保存」（208）で `{name}.pmm` に、「表情フレームすべて選択」（220）と「モーションデータ保存」（210）で `{name}.vmd` に保存する",
        new OutputFile(name + ".pmm") { Changes = [.. changes.Select(c => "モデル1 " + c)], MayChange = ["モデル1", "画面", "設定", "カメラ 今の値"], Unlike = [start + ".pmm"], Least = least },
        new OutputFile(name + ".vmd") { KeysOf = name + ".pmm" }) { Seconds = 32, Dialogs = 3 };

    /// <param name="least">Keys of the face behind the frame 0: at least one for each note.</param>
    /// <param name="from">The frame at which the song begins, if it is not the frame 0.</param>
    /// <param name="chosen">What to do instead when the song is chosen already.</param>
    private static OutputStep Song(string song, string name, string start, int least, string where = "", int from = 0, string? chosen = null) =>
        Keys(name, chosen ?? $"{where}「vsqによるリップシンク」（224）で `..\\部品\\{song}` を選び、{(where.Contains("欄", StringComparison.Ordinal) ? "ほか" : "全部")}は窓の初めの値のまま、OKで登録する。出た文は `観察.md` に書く", start, least, "あ")
            .With(f => f.Kind == ".pmm" ? f with { LipsEnd = (LipSongs.End(song) - 60, LipSongs.End(song) + from + 180) } : f) with { Seconds = 46, Dialogs = 5 };

    /// <summary>Each song and shift must give other keys than all before it. Only the one that is done twice may not.</summary>
    private static OutputStep[] AllUnlike(OutputStep[] steps)
    {
        var before = new List<string>();
        return [.. steps.Select(s => s.With(f =>
        {
            var changed = f.Unlike.Length == 0 || f.Name == "vowels_again.pmm" ? f : f with { Unlike = [.. f.Unlike, .. before] };
            if (f.Unlike.Length > 0)
            {
                before.Add(f.Name);
            }

            return changed;
        }))];
    }

    private const string Refused = "断られたら、出た文を `観察.md` に書き、2つとも `省いた物.txt` に書く";

    private const string FirstKey = "MMDの `.vmd` は、一番前の選んだキーを0と数える（段階3の記録）。フレームは、いつも `.pmm` で読む";

    private static OutputRecipe InLook()
    {
        const int w = RestScenes.Wide, h = RestScenes.High;
        const string ToCamera = "モデル操作で「ｶﾒﾗ･照明･ｱｸｾｻﾘ」に戻す";
        return new(Look, "ワイヤーフレーム、ミップマップ、省エネモードの見え方と、書き出しに入るかを見る。",
        [
            Open("before_3", isFirst: true),
            Do("何も変えずに、`Save-Menu` で、全部のメニューの文字と印を残す") with { Files = [new OutputFile("メニュー_初め.txt")] },
            Open("before"),
            Shoot("wire_off.png", width: w, height: h),
            LookAt("ワイヤーフレーム表示（287）を入れる", "ワイヤー").Answer(("look-1", "窓の絵で、体、箱、赤い板、輪郭線、地面影、セルフシャドウ、背景の升目が、線か面か、消えるか。線の色は、面の色か1色か")),
            Shoot("wire_on.png", width: w, height: h).Unlike("wire_off.png").Answer(("look-2", "`wire_off.png` と同じなら、画像には入らない。テストが「同じ」と言ったら、それが答え。`確かめた物.txt` に書く"), ("look-1", "拡大して、線の太さと、隠れた線が見えるか")),
            Write("wire_on.avi", 30, 0, 4, width: w, height: h).Answer(("look-2", "動画の絵が、`wire_on.png` と `wire_off.png` のどちらと同じか")),
            Save("wire", "ワイヤーフレームは入ったままにする", []).OrChanges("画面").Answer(("look-5", Same)),
            Shoot("wire_no_edge.png", $"モデル操作で、箱のモデル（一覧の上から3つ目）を選び、エッジ太さ（253）の数を `観察.md` に書いて0にする。{ToCamera}", w, h).Unlike("wire_on.png").Answer(("look-1", "箱1、3、5の回りの線が減れば、輪郭線も線で描かれている。モデルを選んだままの画像は、太さによらず全部の輪郭線が消える（段階4の記録）ので、必ずカメラ編で撮る")),
            Shoot("wire_no_ground.png", $"箱のモデルを選び、エッジ太さを書いておいた数に戻す。{ToCamera}。地面影表示（221）だけを切る", w, h).Unlike("wire_on.png").Answer(("look-1", "床の影の線が減れば、地面影も線で描かれている")),
            Shoot("wire_no_self.png", "地面影を入れ直す。セルフシャドウ表示（279）だけを切る", w, h).Answer(("look-1", "`wire_on.png` と違う所は、セルフシャドウの分。同じなら、線にはセルフシャドウが付かない")),
            Shoot("wire_no_back.png", "セルフシャドウを入れ直す。背景画像表示（233）だけを切る", w, h).Unlike("wire_on.png").Answer(("look-1", "背景の升目は、面のまま出ていたか")),
            Shoot("wire_no_mme.png", "背景画像を入れ直す。カメラ編のまま、エフェクト使用（40006）だけを切る", w, h).Answer(("look-1", "`wire_on.png` と違えば、MMEが入ると線の描き方が変わる。FacetStageは切ったときに合わせる")),
            Shoot("wire_again.png", "エフェクト使用（40006）を入れ直す", w, h).With(f => f with { Like = "wire_on.png" }).Answer(("look-1", "`wire_on.png` と同じに戻れば、上の5枚の違いは、それぞれ切った物だけの分")),
            Open("before_2").AndThen("ワイヤーフレームの印（287）が残っているかを `観察.md` に書き、残っていれば切る").Answer(("look-5", "作品を開き直しても残れば、MMD全体の設定")),
            Shoot("mip_on.png", "ミップマップ（298）が入っているのを確かめる", w, h),
            Shoot("mip_off.png", "ミップマップ（298）を切る", w, h).Unlike("mip_on.png").Answer(("look-3", "遠くの細かい升目が、灰色からちらつく白黒になるのは、左（モデル）と右（アクセサリ）のどちらか。同じなら、読み直すまで効かない")),
            Save("mip", "切ったままにする", []).OrChanges("画面").Answer(("look-5", Same)),
            Open("before_2").AndThen("ミップマップの印（298）は切れたままか"),
            Shoot("mip_off_reopened.png", width: w, height: h).Unlike("mip_on.png").Answer(("look-3", "`mip_off.png` と違えば、読み込んだときの設定で絵の作り方が決まる。3枚とも同じなら、起動し直せば効くのかは、この記録では決まらない（そう書いて残す）")),
            Shoot("mip_on_again.png", "ミップマップを入れ直す", w, h).Answer(("look-3", "`mip_on.png` と同じに戻るか")),
            Open("before_3"),
            Photo("窓_省エネ切.png", "情報表示（211）の印と、絵の左上のfpsの文字があるのを確かめ、5秒さわらず、窓の写真を撮る"),
            new("`Measure-Load` で、さわらない5秒のCPUの使い方を、省エネモードが切と入で1回ずつ測る。入れるときは「省エネモード」（299）", new OutputFile("省エネ.txt")) { Seconds = 14, Answers = [("look-4", "どれだけ減るか。描く回数の目安")] },
            Photo("窓_省エネ入.png", "入れたまま5秒さわらず、窓の写真を撮る").Unlike("窓_省エネ切.png").Answer(("look-4", "絵の左上のfpsの文字。説明書では「--fps」")),
            Photo("窓_省エネ動いた後.png", "`Set-Frame 10 -Quick` でフレーム10へ移り、続けて同じ呼び出しで窓の写真を撮る").Answer(("look-4", "動かした直後のfpsの文字。写真までに0.1秒より長くかかるので、違いが出なくても「変わらない」とは言えない")),
            Save("energy", "フレーム0に戻し、省エネモードは入れたままにする", []).OrChanges("画面", "設定 タイムラインの状態", "設定 フレーム位置").Answer(("look-5", Same)),
            Do("省エネモードを切り、`Save-Menu` で印を残す。同じ作品なので、初めと同じになるはず") with { Files = [new OutputFile("メニュー_終わり.txt") { Like = "メニュー_初め.txt" }] },
        ])
        {
            IsTrial = true, Start = "初めの印を残すため。`mmconfig.ini` は戻してから",
            Worked = "`wire_off.png` に、ミク、箱6つ、赤い板、色の升目があり、`mip_on.png` に、奥へ伸びる市松の床が2枚ある。メニューの印が、終わりに初めと同じ。",
        };
    }

    private static OutputRecipe InLips() => new(Lips, "自作の歌（.vsq）から、MMDが口のキーをどう作るかを見る。歌の中身は `..\\部品\\歌の中身.txt`。音は鳴らない（.vsqは再生されない）。",
    AllUnlike([
        Open("before"),
        Do("「vsqによるリップシンク」（224）を選ぶ。初めに出る物が、ファイルの窓か設定の窓かを `観察.md` に書く。※", 8).Fronts(1),
        LookAt("`..\\部品\\lip_vowels.vsq` を選ぶ。登録の前に、出た窓を残す", "リップシンク").Fronts(1).Answer(("lips-1", "全部の項目と初めの値。道（トラック）を選ぶ物、開始のフレーム、大きさを決める物があるか")),
        Song("lip_vowels.vsq", "vowels", "before", 12, chosen: "操作3で開いた窓のまま、何も変えずにOKで登録する（224をもう1度選ばない）。出た文は `観察.md` に書く").Answer(("lips-2", "あいうえおんの、それぞれの表情の大きさ。ほかの表情にキーが付かないか"), ("lips-3", "15フレームの音の、初めと終わりのキーの位置。間を空けない音のつなぎ方"), ("lips-5", "歌の0が、どのフレームになるか。前の小節1つは60フレーム。" + FirstKey + "。`vowels.pmm` と `vowels.vmd` のフレームの差で、220がフレーム0のキーも選ぶかが分かる（差が0なら選んでいる）")),
        Open("before"), Song("lip_vowels.vsq", "vowels_again", "before", 12).Answer(("lips-2", "`vowels.pmm` と同じキーか（毎回同じ結果か）")),
        Open("before"), Song("lip_pre2.vsq", "pre2", "before", 13).Answer(("lips-5", "前の小節が2つのとき、初めのキーが `vowels.pmm` と同じか、60フレーム後ろか。最後に「あ」が1つ多い歌。" + FirstKey)),
        Open("before"), Song("lip_sounds.vsq", "sounds", "before", 100).Answer(("lips-2", "全部のかな、小さい字、ー、っ、息、かなと発音の記号が食い違う音。MMDはかなと記号のどちらを見るか")),
        Open("before"), Song("lip_lengths.vsq", "lengths", "before", 16).Answer(("lips-3", "1から300フレームの音の、開く、保つ、閉じるの長さ")),
        Open("before"), Song("lip_gaps.vsq", "gaps", "before", 40).Answer(("lips-3", "切れ目が0から20フレームのとき、口が閉じるか。同じ音が続くとき")),
        Open("before"), Song("lip_tempo.vsq", "tempo", "before", 7).Answer(("lips-4", "`歌の中身.txt` のフレームとのずれ。丸め方。" + FirstKey)),
        Open("before"), Song("lip_dynamics.vsq", "dynamics", "before", 6).Answer(("lips-9", "音の強さ0から127と、音量の曲線で、大きさが変わるか")),
        Open("before"), Do("224で `lip_tracks.vsq` を選んだところで、道を選ぶ物があるかを `観察.md` に書き、「キャンセル」する。窓が出ずに登録されたら、そう書く（次の操作で開き直す）", 10).Fronts(2),
        Open("before"), Song("lip_tracks.vsq", "tracks", "before", 2).Answer(("lips-9", "1つ目（あ、う）だけか、2つ目（い、お）も入るか")),
        Open("before_2"), Song("lip_vowels.vsq", "from_100", "before_2", 12, "フレーム100に立っているのを確かめ、", from: 100).Answer(("lips-5", "`vowels.pmm` より100フレーム後ろなら、開始は今のフレーム。`vowels.pmm` と同じだとテストが言い、フレーム100に立っていたのが確かなら、開始は今のフレームによらない（`確かめた物.txt` に書く）。" + FirstKey)),
        Open("before"), Song("lip_vowels.vsq", "start_50", "before", 12, "窓に開始のフレームの欄があれば、50にして登録する。欄がなければ、2つとも `省いた物.txt` に「欄がない」と書いて飛ばす。", from: 50).Answer(("lips-5", "欄の数が、歌の0か、最初の音か、ファイルの始まりか")),
        Open("before_3"), Song("lip_vowels.vsq", "over_keys", "before_3", 12).Answer(("lips-6", "先にあったキー（あ0、35、2000、い62、う100、にやり40、まばたき40）が、残る、消える、歌の範囲だけ消える、のどれか")).With(f => f with { LipsEnd = f.LipsEnd is null ? null : (LipSongs.End("lip_vowels.vsq") - 60, 2000) }),
        Song("lip_tracks.vsq", "second_song", "before_3", 2, "作品を開き直さずに、").With(f => f with { LipsEnd = null }).Answer(("lips-6", "1つ目の歌のキーが、2つ目の歌（95フレームまで）の範囲だけ替わるか、全部替わるか、重なるか")),
        Open("before_4"), Song("lip_vowels.vsq", "two_morphs", "before_4", 0).With(f => f with { LipsEnd = null }).Answer(("lips-7", "あ、い だけのモデル。出た文と、付いたキー。登録を断られたら、2つとも `省いた物.txt` に文を書く。断られずに何も付かなければ、テストが「同じ」と言うので、`確かめた物.txt` に書く")),
        Open("before_5"), Do("「vsqによるリップシンク」（224）が灰色か、選べれば `lip_vowels.vsq` で何が出るかを `観察.md` に書く", 15).Fronts(2).Answer(("lips-7", "表情が1つもないモデル")),
        Open("before_6"), Song("lip_vowels.vsq", "miku", "before_6", 5).Answer(("lips-7", "「ん」がない初音ミク。ほかの表情で代わりをするか")),
        Do("モデル操作で「ｶﾒﾗ･照明･ｱｸｾｻﾘ」を選び、224が灰色かを `観察.md` に書く。灰色でなくても選ばない（古い版で落ちたと説明書にある）").Answer(("lips-1", "カメラ編で使えるか")),
        Open("before_7"),
        LookAt("「リップフレーム時間シフト」（225）を選ぶ", "時間シフト").Fronts(1).Answer(("lips-8", "項目、初めの値、単位（フレームか秒か）、打てる数の範囲")),
        Keys("shift_plus", "開いている窓に、10フレーム後ろへずらす値を入れてOK", "before_7", 5, "あ", "い", "ん").Fronts(4).Answer(("lips-8", "あ、い、ん が10後ろへ。0のキーはどうなるか。にやり と まばたき は動くか。" + FirstKey)),
        Open("before_7"), Keys("shift_minus", "225で、10フレーム前へずらす", "before_7", 1, "あ", "い", "ん").Fronts(5).Answer(("lips-8", "い（5）と あ（0）は、0に集まる、消える、断られる、のどれか。" + FirstKey)),
        Open("before_7"), Keys("shift_far", $"225で、1000フレーム前へずらす値を入れる。{Refused}", "before_7", 0, "あ", "い", "ん").Fronts(5).Answer(("lips-8", "全部のキーが0より前になるとき")),
        Open("before_7"), Keys("shift_huge", $"225で、100000フレーム後ろへずらす値を入れる。{Refused}", "before_7", 0, "あ", "い", "ん").Fronts(5).Answer(("lips-8", "後ろ側の限り。欄に入った数も `観察.md` に書く")),
        Open("before_7"), Keys("lips_deleted", "「リップフレーム全て削除」（226）を選ぶ。3行の問い（段階3の記録にある）にはOKで答える", "before_7", 0, "あ", "い", "ん").Fronts(4).Answer(("lips-8", "どの表情を「リップ」と見なすか。にやり が残るか。0のキーの値")),
    ]))
    {
        IsTrial = true,
        Worked = "`vowels.pmm` に、あ、い、う、え、お のキーがある。歌が開けないときは、そこで止める。`VsqSong.cs` の形が、MMDの読める物と違う。文と一緒に知らせ、直してから続ける。",
    };

    private static OutputRecipe InBlink() => new(Blink, "まばたきランダム登録が作るキーを、600秒分集める。",
    [
        Open("before"),
        LookAt("「まばたきランダム登録」（227）を選ぶ", "まばたき").Fronts(1).Answer(("blink-1", "全部の項目と初めの値。終わりのフレーム、間隔、強さを決める物があるか")),
        Keys("blink", $"開いている窓に、初めの値のままOK。終わりのフレームを尋ねられたら {RestScenes.BlinkLast}", "before", 100, "まばたき").Fronts(4).Answer(("blink-2", "1回のまばたきのキーの数、間、大きさ。まばたき のほかの目の表情に、キーが付かないか"), ("blink-3", "間隔の一番小さい物、大きい物、広がりの形。どこまで付くか（最後のキーの18000まで？）")),
        Open("before"), Keys("blink_again", "227を、同じ値で登録する", "before", 100, "まばたき").Unlike("before.pmm", "blink.pmm").Fronts(5).Answer(("blink-3", "`blink.pmm` と違うか（乱数は毎回違うか）。同じだとテストが言えば、毎回同じ")),
        Keys("blink_twice", "作品を開き直さずに、もう1回、227を同じ値で登録する", "before", 100, "まばたき").Unlike("before.pmm", "blink_again.pmm").Fronts(5).Answer(("blink-4", "前のまばたきが残って増えるか、置き換わるか")),
        Open("before_2"), Keys("blink_over_keys", "227を、同じ値で登録する", "before_2", 100, "まばたき").Fronts(5).Answer(("blink-4", "先にあった まばたき（0、50、200）、笑い（100）、ウィンク（120）のキー")),
        Open("before_4"), Keys("blink_from_100", "フレーム100に立っているのを確かめ、227を同じ値で登録する", "before_4", 100, "まばたき").Fronts(5).Answer(("blink-4", "100より前にキーが付くか。" + FirstKey)),
        Open("before_2"), Keys("eyes_deleted", "「目フレーム全て削除」（228）を選ぶ。問いにはOKで答える", "before_2", 0, "まばたき").Fronts(4).Answer(("blink-4", "どの表情を「目」と見なすか。笑い と ウィンク も消えるか")),
        Open("before_3"), Do("227が灰色か、選べば何が出るかを `観察.md` に書く", 10).Answer(("blink-4", "目の表情がないモデル")),
    ])
    {
        Worked = "`blink.pmm` の まばたき に、100個より多いキーがある。",
    };

    private static OutputRecipe InBodies()
    {
        const int w = RestScenes.Wide, h = RestScenes.High;
        return new(Bodies, "剛体表示の形、色、隠れ方を見る。",
        [
            Open("before"),
            Photo("窓_剛体なし.png", "剛体表示（264）が切れているのを確かめ、窓の写真を撮る"),
            Photo("窓_剛体.png", "剛体表示（264）を入れ、窓の写真を撮る").Unlike("窓_剛体なし.png").Answer(("bodies-1", "球、箱、カプセルが、線か面か。線の数と向き。グループ1から16の色"), ("bodies-2", "左から、ボーン追従、物理演算、位置合せの列の色の違い")),
            Shoot("bodies.png", width: w, height: h).Answer(("bodies-4", "画像に剛体が入っているか。モデルを選んだままの画像では輪郭線が消える（段階4の記録）ので、輪郭線の違いは数えない")),
            Write("bodies.avi", 30, 0, 4, width: w, height: h).Answer(("bodies-4", "動画に剛体が入っているか")),
            Save("bodies", "剛体表示は入れたままにする", []).OrChanges("画面", "カメラ 今の値").Answer(("bodies-4", "PMMに入るか。" + Same)),
            Photo("窓_剛体_常に演算.png", "常に演算（265）にして、2秒後に写真を撮る").Answer(("bodies-2", "物理が動いている間に、色や場所が変わるか")),
            Do("「演算しない」（272）に戻す。保存せずに次を開く"),
            Open("before_2").AndThen("剛体表示の印（264）が残っているかを `観察.md` に書き、切れていれば入れる"),
            Photo("窓_剛体_重なり.png", "「剛体の見本」を編集中のまま、窓の写真を撮る").Answer(("bodies-3", "手前の箱と赤い板の後ろで、剛体の線が消えるか、透けて出るか"), ("bodies-4", "右の振り子の剛体も出るか")),
            Photo("窓_剛体_振り子.png", "モデル操作で、振り子のモデルを選び、窓の写真を撮る").Unlike("窓_剛体_重なり.png").Answer(("bodies-4", "編集中のモデルだけの剛体が出るか")),
            Photo("窓_剛体_カメラ編.png", "モデル操作で「ｶﾒﾗ･照明･ｱｸｾｻﾘ」を選び、窓の写真を撮る").Answer(("bodies-4", "カメラ編での見え方")),
            Open("before_3"),
            Photo("窓_剛体_近く.png", "剛体表示が入っているのを確かめ、窓の写真を撮る").Answer(("bodies-1", "`窓_剛体.png` と比べ、線の太さと数は、近づいても同じか")),
            Do("剛体表示を切る"),
        ])
        {
            Worked = "`窓_剛体.png` で、上の3段と下の2段の全部に、剛体の形が見える。",
        };
    }

    private static OutputRecipe InExtend()
    {
        return new(Extend, "モデル拡張の4つの項目を、1つずつ試す。できたモデルと、元のモデルのバイトを後で比べる。元のモデルは書き換えない（MMDが上書きしたら、テストが知らせる）。",
        [
            Open("before", isFirst: true),
            LookAt("「拡張モデル保存」（263）を選ぶ。何か設定の窓が出れば残し、ファイルの窓なら、そのまま残す。**窓が出ずに保存されたら**（`モデル\\edited.pmd` の日時が変わる）、次の操作と、保存する残りの操作を全部やめ、省く。初音ミクの操作（26、27）を行うと、写しのモデルが上書きされる", "拡張保存").Fronts(1),
            Model(@"モデル\pmd_same.pmd", "開いたままのファイルの窓に、`Give-File （場所） -New` で名前を打って保存する（`-New` は、もうある名前を断る）").Answer(("extend-4", "`edited.pmd` とバイトまで同じか。英語名の章が足されるか")),
            LookAt("「英語名編集」（259）を選ぶ", "英語名").Fronts(1).Answer(("extend-1", "全部の項目。どの名前（モデル、説明、ボーン、表情、枠）を直せるか。長さの限り")),
            Model(@"モデル\pmd_name.pmd", $"ボーン「{SmallPmd.EditedBone}」の英語名を `head_e`、表情「{SmallPmd.EditedMorph}」を `blink_e`、モデル名を `edited_e` にしてOK。263で保存する").Unlike(@"モデル\pmd_same.pmd").Answer(("extend-1", "変わったバイト。空のままの名前は、空か、日本語の写しか")),
            Open("before"),
            Shoot("pmd_plain.png", "変える前の絵を残す"),
            LookAt("「ﾄｩｰﾝﾃｸｽﾁｬ変更」（261）を選ぶ", "トゥーン").Fronts(1).Answer(("extend-2", "10個のトゥーンの出し方。材質ごとの番号も変えられるか")),
            Shoot("pmd_toon.png", @"1番のトゥーンを `モデル\toon_stripes.bmp` にしてOK").Unlike("pmd_plain.png").Answer(("extend-2", "`pmd_plain.png` と比べ、体の箱（トゥーン1）だけ、縞の色になるか")),
            Model(@"モデル\pmd_toon.pmd", "263で保存する").Unlike(@"モデル\pmd_same.pmd").Answer(("extend-2", "名前だけが入るか、場所も入るか")),
            Open("before"),
            LookAt("「物理演算編集」（262）を選ぶ", "物理編集").Fronts(1).Answer(("extend-3", "全部の項目。剛体、ジョイントの一覧、足す、消す、複写")),
            LookAt($"剛体「{SmallPmd.EditedBody}」を選ぶ", "物理編集_剛体").Answer(("extend-3", "剛体1つの項目と、数の単位（角度は度か）。絵に剛体と、右下の操作の印が出るか")),
            LookAt("ジョイントを1つ選ぶ。ジョイントの面が別の窓やタブなら、そこを出す", "物理編集_ジョイント").Answer(("extend-3", "ジョイント1つの項目")),
            Model(@"モデル\pmd_body.pmd", $"剛体「{SmallPmd.EditedBody}」の質量を2にしてOK（登録 ※）。263で保存する").Unlike(@"モデル\pmd_same.pmd").Answer(("extend-3", "質量のほかに変わったバイト")),
            Model(@"モデル\pmd_body_more.pmd", $"続けて、同じ剛体の大きさを0.8、グループを3、ジョイントの回転の上限Xを30にして、263で保存する").Unlike(@"モデル\pmd_body.pmd").Answer(("extend-3", "それぞれの場所と単位")),
            Model(@"モデル\pmd_body_added.pmd", "続けて、剛体を1つ足し（できなければ `省いた物.txt`）、263で保存する").Unlike(@"モデル\pmd_body_more.pmd").Answer(("extend-3", "足した剛体の初めの値")),
            Save("after_edit", "モデルは変えたまま、保存したモデルには切り替えない", []).OrChanges("モデル1", "画面", "設定", "カメラ 今の値").With(f => f with { Switched = @"モデル\pmd_body_added.pmd" }).Answer(("extend-6", "PMMのモデルの場所が元のままか、変更が何か入るか")),
            Do("続けて質量を3に変え、保存せずに次の作品を開く。モデルの変更を捨てるかを尋ねられるかを `観察.md` に書く。知らない問いで `Open-Project` が止まったら、`一覧.md` の「共通の操作」のとおりに続ける").Answer(("extend-6", "尋ねる文")),
            Open("before_2"),
            LookAt("PMXを編集中のまま、「モデル拡張」の下の4つ（259、261、262、263）の灰色を `Save-Menu` と `Save-Windows` で見る", "PMX").Answer(("extend-5", "灰色か、選ぶと断られるか。どちらでもなければ下の3つを行う")),
            Model(@"モデル\pmx_same.pmx", "263が選べれば、変えずに保存する。選べなければ `省いた物.txt` に、理由「PMXでは灰色」などと書く").Answer(("extend-4", "PMXで保存できるか。できた物は `edited.pmx` と同じか")),
            Model(@"モデル\pmx_name.pmx", "259が選べれば、最初のボーンの英語名を `head_e` にして、263で保存する。選べなければ省く").Unlike(@"モデル\pmx_same.pmx").Answer(("extend-5", "PMXの英語名")),
            Model(@"モデル\pmx_body.pmx", $"262が選べれば、剛体「{RestParts.Swings[0].Bone}」の質量を2にして、263で保存する。選べなければ省く").Unlike(@"モデル\pmx_same.pmx").Answer(("extend-5", "PMXの剛体")),
            Open("before_3"),
            Model(@"モデル\miku_same.pmd", "263がファイルの窓を出すのを、操作2で見たときだけ行う。初音ミクを、変えずに263で、このフォルダーの `モデル` へ保存する（元のモデルのフォルダーには保存しない）").Answer(("extend-4", "配布されているPMDで、元と違うバイト")),
            Model(@"モデル\miku_name.pmd", "上と同じく、窓が出るときだけ。ボーン「頭」の英語名を `head_e` にして、263で、このフォルダーの `モデル` へ保存する。この後の `Stop-Mmd` が、モデルの変更について知らない問いで止まったら、`一覧.md` の「共通の操作」のとおりに続ける").Unlike(@"モデル\miku_same.pmd").Answer(("extend-1", "ほかの英語名が残るか")),
        ])
        {
            IsTimed = false, Start = "物理演算編集の窓は初めて開く物で、残った状態がほかの記録に響かないように",
            Worked = "`モデル` に `pmd_same.pmd` があり、`edited.pmd` は変わっていない。窓の写真に、3つの編集の窓がある。",
        };

        static OutputStep Model(string file, string text) => new(text, new OutputFile(file)) { Seconds = 30, Dialogs = 3 };
    }

    private static OutputRecipe InNoise()
    {
        var steps = new List<OutputStep> { new("起動した後で、情報を残す。重力設定の窓（266）を残し、「閉じる」で閉じる（「登録」と「閉じる」の2つのボタンがある。登録は押さない）", new OutputFile("窓_重力.png") { IsPhoto = true }, new OutputFile("窓_重力.txt")) { Seconds = 30, Dialogs = 1, Answers = [("noise-1", "項目と範囲")] } };
        foreach (var (i, (name, _, _)) in RestParts.NoiseLevels.Index())
        {
            var file = i == 0 ? "before" : $"before_{i + 1}";
            for (var run = 1; run <= 2; run++)
            {
                steps.Add(new OutputStep(string.Create(CultureInfo.InvariantCulture,
                    $"`{file}.pmm` を開き（1回ごとに開き直す）、フレーム0に立って3秒待ち、「AVIファイルに出力」で `run\\{name}_{run}.avi` を書き出す。毎秒30、開始0、終了{RestScenes.NoiseLast}、圧縮なし・32ビット、曲は入れない。約35MB。できたら、この `.avi` は消す（動きだけが要る）"))
                {
                    Opens = file, Seconds = 15 + 14 + 25, Dialogs = 3,
                    Answers = run == 1
                        ? [("noise-1", "静まった後の、おもりの角度と、上下のばねの伸びの広がり"), .. name == "keys" ? [("noise-3", "0から240で少しずつ増えるか、段になるか。360から480で止まるか")] : Array.Empty<(string, string)>()]
                        : [("noise-2", "1回目と、フレームごとに同じか、広がりだけが同じか。違えば、毎回同じではないとだけ言える。書き出すまでに待った時間で乱数の進みが変わるのかもしれず、待つ時間まで同じなら同じになるかは、この記録では決まらない")],
                });
            }
        }

        steps.Add(new("MMDを閉じる前に、`record.now` を `MMD_記録用` に置いて、記録を終える。`run\\done.txt` ができるまで待つ", new OutputFile(@"run\done.txt") { Least = 2 * RestParts.NoiseLevels.Length * (RestScenes.NoiseLast + 1) },
            new OutputFile(@"run\motion.bin") { Runs = [.. RestParts.NoiseLevels.SelectMany(l => Enumerable.Repeat(new MotionRun(RestParts.Noise(l.Name), RestScenes.NoiseLast, RestScenes.NoiseLast + 1), 2))] }) { Seconds = 10 });
        return new(Noise, "重力のノイズの揺れを、動きの記録（`run\\motion.bin`）に残す。動画は、記録を動かすためだけに書き出す。", [.. steps])
        {
            IsArmed = true, Start = "動きを記録する仕掛けは、起動のときに `record.ini` を読むため",
            Worked = "`run\\done.txt` が `failures=0` で、6つのモデルの名前（`noise_….pmx`）が2回ずつ、手順の順番で、0から600まで1フレームも欠けずに `motion.bin` にある（テストが見る）。",
        };
    }

    private static OutputRecipe InRate()
    {
        OutputStep Play(string limit, int item, string photo) => new OutputStep(
            $"{limit}（{item}）を選び、印が付いたのを確かめる。フレーム0に戻し、3秒待ち、「再生」（408、`Click-Control`）を押す。5秒後に窓の写真を撮り、止まるまで待つ（繰り返しの印があれば、先に外す）", new OutputFile(photo) { IsPhoto = true })
            { Seconds = 25, Disturbs = Plays, Answers = [("rate60-1", "`motion.bin` で、支えに対するおもりと、支えの子のボーンの遅れを、30と60で比べる。写真では、おもりと針の場所とfpsの文字")] };
        static MotionRun Run(int least, int most = int.MaxValue) => new(RestParts.Pendulum, RestScenes.Pushes[^1].Frame, least, most);

        return new(Rate60, "窓の中の再生を、毎秒30枚、60枚、無制限で動かし、おもりの遅れを動きの記録に残す。曲はなく、音は鳴らない。",
        [
            Open("before", isFirst: true),
            Play("30fps制限", 235, "窓_30.png"),
            Play("60fps制限", 236, "窓_60.png"),
            Play("fps無制限", 234, "窓_無制限.png"),
            Play("もう1度60fps制限", 236, "窓_60_2.png"),
            new("60fps制限のまま、`record.now` を `MMD_記録用` に置いて、記録を終える。`run\\done.txt` ができるまで待つ", new OutputFile(@"run\done.txt") { Least = 1500 },
                new OutputFile(@"run\motion.bin") { Runs = [Run(240, 360), Run(450, 720), Run(450), Run(450, 720)] }) { Seconds = 10 },
        ])
        {
            IsArmed = true, Start = "動きを記録する仕掛けのためと、`noise` の記録と分けるため",
            Worked = "`run\\done.txt` が `failures=0`。再生4回が、0から300まで、選んだ速さの枚数で `motion.bin` にある（30枚で約300、60枚で約600。テストが見る）。",
        };
    }

    private static OutputRecipe InWindows() => new(Windows, "別窓の大きさ、本体に残る物、閉じ方、最前列を見る。",
    [
        Open("before", isFirst: true),
        LookAt("別窓にする前の、全部の窓を残す", "前"),
        Do("`Save-Menu` で、初めのメニューの印を残す") with { Files = [new OutputFile("メニュー_初め.txt")] },
        LookAt("「別窓」（280）を選ぶ", "別窓").Asks(OwnWindow).Answer(("windows-1", "別窓の場所と「中」の大きさ。出力サイズ480x270と、画面の大きさのどちらに合うか。大きさは画面の画素で書いてあり、MMDの数は、`窓_別窓.txt` の1行目の拡大率で割った物（125%なら0.8倍）"), ("windows-2", "本体の部品と灰色が、`窓_前.txt` とどう違うか")),
        Photo("窓_別窓だけ.png", "別窓だけの写真を撮る（`Save-Photo` に別窓の名前を渡す ※）").Asks(OwnWindow).Answer(("windows-1", "絵の回りに余白があるか。情報や操作の印が、絵の上に出るか")),
        LookAt("別窓を、`Set-WindowSize` で800x800にする", "別窓_正方形").Asks(OwnWindow).Answer(("windows-1", "命令で変えたとき、形が保たれるか、余白が付くか。縁を手で引いたときの形は、マウスを使うので記録しない")),
        Save("own_window", "別窓のままにする", []).OrChanges("画面").Asks(OwnWindow).Answer(("windows-7", "PMMに入るか。" + Same)),
        LookAt("「別窓最前列表示」（281）を選ぶ", "最前列").Asks(OnTop).Answer(("windows-3", "「最前列」と書かれた窓が、別窓だけか")),
        Save("on_top", "最前列のままにする", []).OrChanges("画面").Asks(OnTop).Answer(("windows-7", Same)),
        Do("最前列（281）を切る。別窓の右上の×を押したのと同じ知らせを `Close-Window （別窓の名前）` で送って閉じる").Asks(OwnWindow),
        LookAt("本体と、280の印を残す", "閉じた後").Answer(("windows-2", "絵が本体に戻るか、280の印が切れるか")),
        Do("もう1度280を入れ、同じ項目（280）でもう1度切る。戻り方が×と同じかを `観察.md` に書く").Asks(OwnWindow).Answer(("windows-2", "2つの閉じ方の違い")),
        Open("before_2"), LookAt("「別窓」（280）を選ぶ", "別窓_4対3").Asks(OwnWindow).Answer(("windows-6", "480x360の作品の別窓の大きさ"), ("windows-1", "前に変えた大きさを覚えているか")),
        Open("before_3").AndThen("別窓は開いたままにする").Asks(OwnWindow), LookAt("別窓を開いたまま作品を替えた後の、全部の窓を残す", "別窓_縦長").Asks(OwnWindow).Answer(("windows-6", "270x480の作品。開いたまま替えると、別窓の形が変わるか")),
        Do("別窓を閉じる").Asks(OwnWindow),
        Open("before"), Do("`Save-Menu` で印を残す。初めと同じになるはず") with { Files = [new OutputFile("メニュー_終わり.txt") { Like = "メニュー_初め.txt" }] },
    ])
    {
        IsTimed = false, Start = "窓の形がほかの記録に残らないように",
        Worked = "`窓_別窓.txt` に、本体と別窓の2つの窓がある。終わりには、本体の窓だけになっている。",
    };

    private static OutputRecipe InFullScreen()
    {
        const string leave = "戻らないときは、順に、Esc（27）、Alt+Enter（`Send-Key 13 -Alt`）、`Push-Menu 290`、`Stop-Mmd` を試す。それでも戻らなければ、自分が起動したこのMMDのプロセスだけを止める";
        OutputStep Enter(string what) => LookAt("「フルスクリーン表示」（290）を選び、2秒待つ。写真は `Save-Screen`（MMDが前にあるときだけ撮れる）", what).Asks(Whole);
        OutputStep Leave(string how) => Do($"{how}。本体の窓が元の大きさに戻ったことを `Save-Windows` か目で確かめる。{leave}", 8).Asks(Whole);
        return new(FullScreen, "全画面で出る物、効くキー、比の違う作品を見る。全画面に6回入り、その間は画面がMMDの絵でふさがる。\n\n**使うのは記録用の写し（Vulkan版）で、全画面は元のMMDと違う。** この写しは、MMDが求めた全画面を、画面いっぱいの枠のない窓に変える（`tools\\recorder\\bridge.cpp` の `ForceWindowed`）。だから、**画面の解像度が変わるか、窓の大きさ、最前列は、元のMMDの答えにしない。** 答えにするのは、出る物と効くキー。縦横の比も、この作りの影響を受けうるので、そう断って使う。MMDが求めた大きさは `VulkanBridge.log` に残るので、写しを取る。",
        [
            Open("before", isFirst: true),
            LookAt("全画面にする前の、全部の窓を残す", "前"),
            Enter("全画面").Answer(("windows-4", "絵のほかに、情報の文字（作品では入れてある）、操作の印、メニュー、マウスの矢印が出るか。窓の大きさと「最前列」はVulkan版の物なので、答えにしない")),
            Leave("Esc（27）を送る").Answer(("windows-5", "Escで戻るか")),
            Save("full", "本体に戻っているのを確かめる", []).OrChanges("画面").Answer(("windows-7", Same)),
            Do("もう1度290で全画面にする").Asks(Whole),
            new OutputStep("全画面のまま、P（80）を送り、2秒後に `Save-Screen` で写真を撮る。もう1度Pを送って止める", new OutputFile("窓_全画面_P.png") { IsPhoto = true }) { Seconds = 10 }.Asks(Whole).Unlike("窓_全画面.png").Answer(("windows-5", "Pで再生と停止。2枚の写真で、初音ミクの場所が右へ動いたかを目で見る。fpsの文字だけでも絵は違うので、テストが「同じ」と言わなくても、Pが効いたとは言えない")),
            Leave("Escで戻る"),
            Do("Alt+Enter（`Send-Key 13 -Alt`）で入り、もう1度Alt+Enterで戻る").Asks(Whole).Answer(("windows-5", "Alt+Enterの両方の働き。送ったキーでは効かず、本物のキーでだけ効くかもしれない。そのときは `観察.md` に「確かめられない」と書く")),
            Do("全画面で、スペース（32）、右の矢印（39）、Enter（13）を1つずつ送り、何か起きるかを `観察.md` に書き、Escで戻る。Enterはキーを登録しうるので、この後は保存しない", 12).Asks(Whole).Answer(("windows-5", "ほかのキー")),
            Open("before_2"), Enter("全画面_4対3").Answer(("windows-6", "480x360。左右の余白の色、または広がった絵。Vulkan版の枠のない窓で見えた形なので、元のMMDとは違うかもしれない")), Leave("Escで戻る"),
            Open("before_3"), Enter("全画面_縦長").Answer(("windows-6", "270x480。余白")), Leave("Escで戻る"),
            Do("`MMD_記録用\\VulkanBridge.log` を `VulkanBridge.txt` に写す（元のログは変えない。次の起動で消えるので、閉じる前に行う）").Answer(("windows-4", "`fullscreen -> borderless 0x…` の数が、MMDが求めた大きさ。16進の下4桁が高さ、その上が幅（0x50002d0 なら 1280x720）。求めた大きさだけが分かり、本物のMMDで解像度が変わった後の姿は分からない")) with { Files = [new OutputFile("VulkanBridge.txt") { Mentions = ["borderless"] }] },
        ])
        {
            IsTimed = false, Start = "全画面から戻れなくなっても、ほかの記録を失わないように",
            Worked = "`窓_全画面.png` に、色の升目が大きく写っている。終わりに、本体の窓が元に戻っている。",
        };
    }

    private static OutputRecipe InEnglish()
    {
        OutputFile[] Files(string language) => [.. Dialogs.SelectMany(d => new[] { new OutputFile($@"{language}\{d.Name}.txt"), new OutputFile($@"{language}\{d.Name}.png") { IsPhoto = true } })];
        string Of(string from) => string.Join("、", Dialogs.Where(d => d.From == from).Select(d => $"{d.Name}（{d.Item}）"));
        OutputStep Visit(string language) => new OutputStep(
            $"次の窓を1つずつ `Read-Item` で開き、残して、キャンセルで閉じる（キャンセルがない窓は、何も変えずに閉じる）。先に選ぶ物がある。**箱のモデル（PMD）**を選んで: {Of(Pmd)}。**「口と目」**を選んで: {Of(Lipped)}。**「ｶﾒﾗ･照明･ｱｸｾｻﾘ」**を選んで: {Of(Camera)}。英語のときは、436の一覧の名前も変わりうるので、`Save-Windows` で読んでから選ぶ。開かない物は `省いた物.txt` に、文だけの知らせはその文を `観察.md` に書く", Files(language)) { Seconds = Dialogs.Length * 5, Dialogs = Dialogs.Length };
        OutputStep Panels(string language) => new($"`Save-Menu` で全部のメニュー、`Save-Windows` で全部のパネルを残し、窓の写真を撮る。モデル編（メニューもこのとき残す）と、「ｶﾒﾗ･照明･ｱｸｾｻﾘ」（436の一番上）を選んだカメラ編の両方", new OutputFile($@"{language}\メニュー.txt"),
            new OutputFile($@"{language}\モデル編.txt"), new OutputFile($@"{language}\モデル編.png") { IsPhoto = true }, new OutputFile($@"{language}\カメラ編.txt"), new OutputFile($@"{language}\カメラ編.png") { IsPhoto = true }) { Seconds = 20 };
        return new(English, "English Modeの前と後で、全部のメニュー、パネル、窓、名前を並べて残す。",
        [
            Open("before", isFirst: true),
            Panels("日本語"),
            Visit("日本語"),
            Open("before"),
            Do("English Mode（260）を選ぶ。印と、すぐに変わるか、起動し直しが要るかを `観察.md` に書く").Answer(("english-1", "いつ変わるか")),
            Save("english", "English Modeを入れたほかは、何もしない", []).OrChanges("画面").Answer(("english-3", Same)),
            Panels("英語").With(f => f with { Unlike = [f.Name.Replace("英語", "日本語", StringComparison.Ordinal)] }).Answer(("english-1", "同じ番号の文字を並べる。英語にならない物。文字が切れる所"), ("english-2", "モデルの一覧、ボーンの枠、表情の一覧に、英語名が出るか。英語名のないモデル（箱）ではどうか")),
            Visit("英語").Answer(("english-1", "窓の中の文字")),
            Do("何も書き出さずに、「AVIファイルに出力」（223）に、`before` のフォルダーの、作らない名前を打ち、出た設定の窓を残して、キャンセルする").Fronts(2).Answer(("english-1", "書き出しの窓")) with { Files = [new OutputFile(@"英語\AVI出力設定.txt") { Mentions = [] }, new OutputFile(@"英語\AVI出力設定.png") { IsPhoto = true }] },
            Open("before").AndThen("`Open-Project` は、英語の問いを知らないので、文を言って止まる（問いは開いたまま）。その文を `観察.md` に写し、「保存せずに進む」ボタンの番号を `Save-Windows` で確かめて `Press-Button`（日本語では1がOK）、ファイルの窓が出たら `Give-File （before.pmmの完全な場所）` で続ける。英語のままかも書く").Answer(("english-1", "知らせと問いの文"), ("english-3", "作品を開いて言葉が戻るなら、PMMに入っている")),
            Do("English Mode（260）を切り、日本語に戻る。モデル編のまま、`Save-Menu` で残す") with { Files = [new OutputFile("メニュー_終わり.txt") { Like = @"日本語\メニュー.txt" }] },
        ])
        {
            IsTimed = false, Start = "言葉の切り替えがほかの記録に残らないように",
            Worked = "`英語\\メニュー.txt` の文字が英語で、番号が `日本語\\メニュー.txt` と同じ。終わりのメニューは日本語。",
        };
    }

    private static OutputRecipe InKept() => new(Kept, "起動し直しても残る設定を、一度に見る。最後に行い、終わったら `mmconfig.ini` を戻す。",
    [
        Open("before", isFirst: true),
        Do("始まりの `Data\\mmconfig.ini` を、`mmconfig_初め.txt` に写し、メニューの印を残す") with { Files = [new OutputFile("mmconfig_初め.txt"), new OutputFile("メニュー_初め.txt")] },
        Do("ワイヤーフレーム（287）を入れ、ミップマップ（298）を切り、省エネモード（299）を入れ、30fps制限（235）を選び、剛体表示（264）を入れ、English Mode（260）を入れる。そのあと別窓（280）と別窓最前列（281）を入れる。印を残す", 15).Asks(OnTop) with { Disturbs = OnTop, Files = [new OutputFile("メニュー_変えた.txt") { Unlike = ["メニュー_初め.txt"] }] },
        Do("`Stop-Mmd` で閉じる。英語の問いで止まったら、文を `観察.md` に写し、`Press-Button 1` で答え、閉じたことを見る。`Data\\mmconfig.ini` を `mmconfig_変えた後.txt` に写す", 10).Asks(OnTop).Answer(("kept-1", "増えた行と変わった値")) with { Files = [new OutputFile("mmconfig_変えた後.txt") { Unlike = ["mmconfig_初め.txt"] }] },
        LookAt("`mmconfig.ini` を戻さずに、MMDをもう1度起動する。作品は開かない", "2回目").Asks(OnTop).Answer(("kept-1", "別窓、最前列、言葉が残っているか。題や文が英語なら、言葉は残っている")) with { Seconds = 30 },
        Do("メニューの印を残す").Answer(("kept-1", "`メニュー_変えた.txt` と `メニュー_初め.txt` のどちらと同じ印か。1つずつ見る")) with { Files = [new OutputFile("メニュー_2回目.txt")] },
        Do("操作4と同じように `Stop-Mmd` で閉じ、`Restore-Settings` で `mmconfig.ini` を元に戻す", 10),
    ])
    {
        IsTimed = false, Start = "設定を変えたまま閉じるので、必ず最後に行う",
        Worked = "`メニュー_2回目.txt` がある。`mmconfig.ini` のハッシュが、始める前と同じ。",
    };
}
