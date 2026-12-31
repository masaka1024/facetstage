using System.Text;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Scene;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Exchange;

/// <summary>Makes, with FacetStage's own editing code, the projects with which FacetStage and MMD are compared at the end of stages 3 and 4. MMD opens each and saves it again; nothing may differ then.</summary>
internal static class Program
{
    private const int Done = 0, Failed = 1, WrongArguments = 2;

    public const string ListFile = "一覧.txt", FolderOfMmd = "MMD";

    /// <summary>Before the name of each project in the list.</summary>
    private const string Mark = "■ ";

    private const string Usage = """
        使い方: FacetStage.Exchange write <出力フォルダー> [--only 名前,名前]
          MMDとの行き来を確かめる作品を、FacetStageの編集と保存の部品で作ります。中身と、MMDでの手順は「一覧.txt」に書きます。
        使い方: FacetStage.Exchange emm <基準の.emm> <結果の.emm>
          エフェクトの割り当てが同じことを言っているかを比べます。
        使い方: FacetStage.Exchange compare <FacetStageの.pmm> <MMDが保存した.pmm>
          .pmmと、あれば横の.emmを比べます。前から分かっている違いと、新しい違いを分けて出します。新しい違いがなければ 0 で終わります。
          .emmがなく、モデルの横に.emdがある作品では、MMDの.emmにその.emdの指定が全部あることと、MMEが保存した.emd（MMDの.pmmの横）が同じことを言うことも求めます。
        """;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            return args switch
            {
                ["write", var output] => Write(output, null),
                ["write", var output, "--only", var names] => Write(output, names.Split(',')),
                ["emm", var reference, var actual] => Compare(reference, actual),
                ["compare", var ours, var saved] => CompareSaved(ours, saved),
                _ => Explain(),
            };
        }
        catch (Exception error) when (error is IOException or FormatException or ArgumentException or UnauthorizedAccessException or EditException)
        {
            Console.Error.WriteLine(error.Message);
            return Failed;
        }
    }

    private static int Explain()
    {
        Console.WriteLine(Usage);
        return WrongArguments;
    }

    internal static int Write(string output, string[]? only)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.Combine(output, FolderOfMmd));
        var folders = Folders.Find(null, Folders.WorkName);
        var list = new StringBuilder($"""
            FacetStageが作った、MMDとの行き来を確かめる作品。tools\exchange.ps1 が書き出したもの。
            MMDで保存した物は、このフォルダーの中の「{FolderOfMmd}」に、同じ名前で置く。そのあと次を実行すると、全部を比べる。
              powershell -ExecutionPolicy Bypass -File tools\exchange.ps1 -Compare -Out "{output}"
            1つだけなら、最後に -Only 名前 を付ける。前から分かっている違いと、新しい違いを分けて出す。

            """);
        // With only some of them the others stay in the list as they are in the folder.
        var entries = only is null ? [] : ReadEntries(Path.Combine(output, ListFile));
        var problems = 0;
        foreach (var (name, make) in All(folders, output))
        {
            if (only is not null && !only.Contains(name))
            {
                continue;
            }

            var made = make();
            var file = Path.Combine(output, made.Name + ".pmm");
            File.Delete(file);
            File.Delete(Path.ChangeExtension(file, ".emm"));
            made.Studio.Save(file);
            var found = Check(folders.Mmd, file, made.Studio);
            problems += found.Count;
            Console.WriteLine($"{made.Name}.pmm（モデル {made.Studio.Document.Models.Length}、アクセサリ {made.Studio.Document.Accessories.Length}{(made.Studio.Effects is null ? "" : "、.emm")}）{(found.Count == 0 ? "" : " 問題があります")}");
            foreach (var line in found)
            {
                Console.WriteLine("  " + line);
            }

            var entry = new StringBuilder($"中身: {made.Content}\nMMDですること: {made.ToDo}\n");
            foreach (var note in made.Studio.Notes.Distinct())
            {
                entry.Append($"FacetStageからの知らせ: {note}\n");
            }

            entries[made.Name] = entry.ToString();
        }

        string[] order = [.. All(folders, output).Select(p => p.Name)];
        foreach (var (name, text) in entries.OrderBy(e => Array.IndexOf(order, e.Key) is >= 0 and var place ? place : order.Length))
        {
            list.Append($"\n{Mark}{name}.pmm\n{text}");
        }

        File.WriteAllText(Path.Combine(output, ListFile), list.ToString().ReplaceLineEndings("\r\n"), new UTF8Encoding(true));
        Console.WriteLine($"書き出しました: {output}");
        return problems == 0 ? Done : Failed;
    }

    /// <summary>What <see cref="Write"/> has said of each project, by its name.</summary>
    private static Dictionary<string, string> ReadEntries(string list) => !File.Exists(list) ? [] : File.ReadAllText(list).ReplaceLineEndings("\n").Split("\n" + Mark).Skip(1)
        .Select(entry => entry.Split(".pmm\n", 2)).Where(entry => entry.Length == 2).ToDictionary(entry => entry[0], entry => entry[1].TrimEnd('\n') + "\n");

    /// <summary>What was saved is opened again, with all its files.</summary>
    private static List<string> Check(string mmd, string file, Studio studio)
    {
        var project = Project.Load(file, new AssetLocator(mmd, file));
        List<string> problems = [.. project.Warnings, .. PmmCheck.Problems(project.Document), .. PmmCompare.Differences(studio.Written(), Read(file)).Select(d => $"保存した物と違う: {d}")];
        if (studio.Effects is not null && project.Effects is null)
        {
            problems.Add(".emmがありません。");
        }

        return problems;
    }

    private static PmmDocument Read(string file)
    {
        using var stream = File.OpenRead(file);
        return PmmReader.Read(stream, _ => null);
    }

    private static IEnumerable<(string Name, Func<Made> Make)> All(Folders folders, string output)
    {
        yield return ("dance", () =>
        {
            var studio = Scenes.Dance(folders);
            return new Made("dance", studio, """
                付属の初音ミクの短い踊り（フレーム0～180）。ボーン、表情（あ、まばたき）、補間曲線3種類、左足ＩＫオフ（100～139）、反転ペースト、カメラ（パースと追従つき）、照明、セルフ影（モード1と2）、重力（ノイズつき）、
                ネギ（.vacで右手に付く。途中で半透明、最後は非表示）、ステージ。巡音ルカはフレーム60でミクの左手首に外部親で付き、120で離れる。モデルを1つ消してあり、描画順も変えてある。
                """, Scenes.Reopen + "できれば、フレーム0、60、100、120、150を見て、FacetStageの絵と比べる。");
        });
        yield return ("ray_changed", () => new Made("ray_changed", Scenes.Ray(folders, Path.Combine(folders.Out, "alicia_ray.pmm")), """
            段階2のアリシアのray-mmdの作品を開いて直した物。フレーム300と330に頭と「あ」、補間曲線、カメラ、照明、ray_controllerの SunLight+ を加えた。
            左手首にネギを加えてモデルより前に描き、初音ミクを加えて最初に描き、最初に計算する。エフェクトの割り当て（.emm）の番号は全部ずれている。
            """, Scenes.Reopen + "「エフェクト割当」の画面で、アリシア、空、ray_controller、床の割り当てが、alicia_ray.pmm のときと同じかを見る。"));

        // The motions of the dance, as FacetStage writes them.
        yield return ("own_motion", () =>
        {
            var (dance, before) = (Scenes.Dance(folders), Scenes.Alone(folders));
            var miku = dance.Find(folders.Miku);
            var (motion, camera) = (dance.Motion(miku), dance.Motion(null));
            MotionFiles.Save(Path.Combine(output, "own_motion.vmd"), motion);
            MotionFiles.Save(Path.Combine(output, "own_camera.vmd"), camera);
            before.Save(Path.Combine(output, "own_motion_before.pmm"));
            before.Load(motion, 0);
            before.At(0, null);
            before.Load(camera, null);
            return new Made("own_motion", before, "danceのミクの動きとカメラを、FacetStageがVMDに保存し、ミクだけの作品に読み込んだ物。",
                "own_motion_before.pmm を開く。フレーム0で、ミクに own_motion.vmd を読み込む。カメラ編にして own_camera.vmd を読み込む。「MMD」フォルダーへ own_motion.pmm として保存する。");
        });
        yield return ("vmd_ik", () => Loaded("vmd_ik", Scenes.IkByMotion(folders), output,
            "疑問1。左足ＩＫと左髪ＩＫがオフのミク（フレーム10）に、右足ＩＫだけ（10）と右髪ＩＫだけ（20）を言うVMDを読んだ物。MMDはVMDが言わないＩＫをオンにする。FacetStageも同じ。"));
        yield return ("vmd_across", () => Loaded("vmd_across", Scenes.TurnAcross(folders), output,
            "疑問2。巡音ルカの左腕捩に、軸からちょうど真横の回転（フレーム0、10、20、30）を読んだ物。MMDもFacetStageも軸の正の向きに回す。"));

        foreach (var (name, file) in new[] { ("sample1", "サンプル（きしめん).pmm"), ("sample2", "サンプル（カメラ追従).pmm"), ("sample3", "サンプル（きしめんAllStar).pmm") })
        {
            yield return (name, () => Again(folders, name, Path.Combine(folders.Mmd, "UserFile", file), "MMDに付いてくるサンプル。古い形式（0001）だった物を、今の形式（0002）で書いた。"));
        }

        // Of stage 4.
        yield return ("backdrop", () => new Made("backdrop", Scenes.Backdrop(folders), """
            付属の初音ミク、背景の動画（番号の升目が動く。左下、小さめ）と背景の画像（右上、小さめ）。どちらも表示。画面を映す板があり、画面取り込みはモード3。
            """, Scenes.Reopen + "保存の前に、動画と画像の場所と大きさ、「背景AVI表示」と「背景画像表示」が両方オン、画面取り込みが「モード３」かを見る。"));
        yield return ("backdrop_hidden", () => new Made("backdrop_hidden", Scenes.BackdropHidden(folders), """
            backdrop と同じ作品で、背景の動画だけを「表示しない」にし、画像を大きさ0.5で左上の外へはみ出させた物。画面取り込みはモード1。
            """, Scenes.Reopen + "保存の前に、「背景AVI表示」がオフ、「背景画像表示」がオン、画面取り込みが「モード１」かを見る。"));
        yield return ("effects", () => new Made("effects", Scenes.Effects(folders), """
            箱2つ、初音ミク、描画先を持つエフェクトの付いた板2枚。割り当て（.emm）は、Main で box.pmd の全体が黄、1つ目の材質が緑。box_2.pmd は「表示しない」。MapZ で初音ミクが赤、box_2.pmd が解除。
            背景の動画も表示し、画面取り込みはモード3。
            """, "MMDを起動してすぐに、ほかの作品より先に開く。" + Scenes.Reopen + "保存の前に、「エフェクト割当」の画面で、上の割り当てのとおりかを、Main と MapZ のタブで見る。" + Scenes.CloseEffects));
        yield return ("emd", () => new Made("emd", Scenes.Emd(folders, output), """
            「モデル」フォルダーの box_emd.pmd が1つ。横に、FacetStageの「モデル単位で設定保存」と同じ部品で書いた box_emd.emd（全体が黄、1つ目の材質が緑）がある。作品に .emm はない。
            """, Scenes.Reopen + """
            保存の前に、箱が .emd のとおりの色かを見る。続けて「エフェクト割当」の画面で box_emd.pmd の行を1つだけ選び、「ファイル」の「モデル単位で設定保存」で、「MMD」フォルダーへ box_emd.emd として保存する（「モデル」フォルダーの物の上には書かない）。
            比較の道具は、MMDが書いた emd.emm に .emd の指定が全部あるかと、MMEが保存した box_emd.emd が同じことを言うかを見る。どちらかがなければ「新しい違い」になる。
            """ + "\n" + Scenes.CloseEffects));

        foreach (var file in Directory.EnumerateFiles(folders.Out, "*.pmm").Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            yield return (name, () => Again(folders, name, file, "段階2の確認用の作品。"));
        }
    }

    private static Made Again(Folders folders, string name, string file, string content)
    {
        var studio = Studio.Open(folders.Mmd, file);
        return new Made(name, studio, $"{content}「{file}」を開いて、何も変えずに保存し直した。", Scenes.Reopen);
    }

    private static Made Loaded(string name, (Studio Before, VmdData Motion) scene, string output, string content)
    {
        var (studio, motion) = scene;
        MotionFiles.Save(Path.Combine(output, name + ".vmd"), motion);
        studio.Save(Path.Combine(output, name + "_before.pmm"));
        studio.Load(motion, studio.Document.View.SelectedModel);
        return new Made(name, studio, content, $"{name}_before.pmm を開き、そのままのフレームで {name}.vmd を読み込み、「MMD」フォルダーへ {name}.pmm として保存する。");
    }

    private static int Compare(string reference, string actual)
    {
        var (first, second) = (ReadList(reference), ReadList(actual));
        if (EffectNumbers.AreSame(first, second))
        {
            Console.WriteLine("違いはありません。");
            return Done;
        }

        // Each line that only one of them has.
        var (mine, theirs) = (Lines(first), Lines(second));
        foreach (var line in mine.Except(theirs))
        {
            Console.WriteLine("基準だけ: " + line);
        }

        foreach (var line in theirs.Except(mine))
        {
            Console.WriteLine("結果だけ: " + line);
        }

        return Failed;

        static HashSet<string> Lines(EmmData list) =>
        [
            .. list.Objects.Select(o => $"{o.Id} = {o.File}"), .. list.Tabs.SelectMany(t => t.Entries.Select(e => $"[{t.Name}] {e}")), .. list.Unknown.Select(u => $"[{u.Section}] {u.Line}"),
        ];
    }

    private static EmmData ReadList(string file)
    {
        using var stream = File.OpenRead(file);
        return EmmReader.Read(stream);
    }

    /// <summary>The known differences, then the new ones.</summary>
    private static int CompareSaved(string ours, string saved)
    {
        var project = Path.GetFileNameWithoutExtension(ours);
        var (before, after) = (Read(ours), Read(saved));
        List<(string Difference, string? Reason)> found = [.. PmmCompare.WithValues(before, after).Select(d => (d.ToString(), KnownDifferences.InProject(project, d.Place, before, after)))];
        var (list, savedList) = (Path.ChangeExtension(ours, ".emm"), Path.ChangeExtension(saved, ".emm"));
        if (File.Exists(list))
        {
            found.AddRange(File.Exists(savedList) ? KnownDifferences.InEffects(project, ReadList(list), ReadList(savedList)) : [("MMDの方に .emm がない", null)]);
        }
        else if (OwnFiles.Of(before) is { Count: > 0 } own)
        {
            found.AddRange(OwnFiles.Differences(own, File.Exists(savedList) ? ReadList(savedList) : null, Path.GetDirectoryName(Path.GetFullPath(saved))!).Select(d => (d, (string?)null)));
        }
        else if (File.Exists(savedList) && ReadList(savedList).Tabs.SelectMany(t => t.Entries.Where(e => e.Effect == EmmEffect.File || e.IsShown is not null).Select(e => $"[{t.Name}] {e}")).ToList() is { Count: > 0 } lines)
        {
            Console.WriteLine("  FacetStageは.emmを書いていない。MMDの.emmにある割り当て（違いには数えない。見て確かめる）:");
            foreach (var line in lines)
            {
                Console.WriteLine("    " + line);
            }
        }

        foreach (var group in found.Where(f => f.Reason is not null).GroupBy(f => f.Reason))
        {
            Console.WriteLine($"  分かっている違い {group.Count()} か所（{group.Key}）");
            foreach (var (difference, _) in group)
            {
                Console.WriteLine("    " + difference);
            }
        }

        List<string> news = [.. found.Where(f => f.Reason is null).Select(f => f.Difference)];
        foreach (var difference in news)
        {
            Console.WriteLine("  新しい違い: " + difference);
        }

        foreach (var note in OwnFiles.TooOld(ours, saved, OwnFiles.Of(before)))
        {
            Console.WriteLine("  注意: " + note);
        }

        Console.WriteLine(news.Count > 0 ? $"  新しい違いが {news.Count} か所" : found.Count > 0 ? "  新しい違いはない" : "  同じ");
        return news.Count == 0 ? Done : Failed;
    }
}
