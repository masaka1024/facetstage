using System.Globalization;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Fx;
using FacetStage.Render;

namespace FacetStage.Viewer;

internal static class Program
{
    private const int Done = 0;
    private const int CannotRender = 1;
    private const int WrongArguments = 2;

    /// <summary>Seconds.</summary>
    private const int LongestMeasurement = 3600;

    /// <summary>Of a picture to be measured, in pixels.</summary>
    private const int LargestSide = 8192;

    private static readonly string[] MeasureOptions = ["--measure", "--log", "--size", "--wait", "--warm-up"];

    private const string Usage = """
        使い方: FacetStage.Viewer render <場面.json> --out <png> [--log <frame.json>] [--dump-rt <フォルダー>] [--frames 5]
                FacetStage.Viewer render <PMM> --frame <番号> --out <png> [--mmd <MMDのフォルダー>] [--log <frame.json>] [--dump-rt <フォルダー>] [--frames 5]
                    （そのフレームから始めて、1枚だけ描く。--frames は、同じ絵を何回描いて落ち着かせるか）
                FacetStage.Viewer motion <PMM> --out <motion.bin> [--mmd <MMDのフォルダー>]
                    （物理演算もした動きを、PMMの開始から終了まで（終了がなければ最後のキーまで）、MMDの記録と同じ形で書き出す）
                FacetStage.Viewer export <PMM> --out <mp4かaviのファイル、またはフォルダー> [--first <番号>] [--last <番号>] [--fps 30] [--quality usual|high|best] [--codec <4文字>] [--overwrite] [--mmd <MMDのフォルダー>]
                    （動画に書き出す。フォルダーなら、連番のPNG。--first と --last を省くと、PMMの開始から終了まで。
                      --quality は、.mp4 のきれいさ。--codec は、.avi に使う、Windowsに入っている圧縮（Video for Windows）の4文字。省くと、圧縮しない。
                      今ある動画には書き出さない。置き換えるときは --overwrite を付ける。連番のPNGは、同じ名前の絵があると書き出さない。Ctrl+C で中止）
                FacetStage.Viewer bake <PMM> --out <ベイクした作品.pmm> [--vmd <フォルダー>] [--all] [--last <番号>] [--models <番号,番号>] [--mmd <MMDのフォルダー>] [--overwrite]
                    （物理演算の揺れを、フレーム0から計算してボーンのキーにする。元の作品は変えない。--out と --vmd は、どちらか1つでもよい。
                      --vmd は、今あるフォルダーに、モデルごとのモーションを書く。--all を付けると、揺れだけでなく、体の動きと表情も全部入れる。
                      --last を省くと、最後のキーまで。--models は、作品のモデルの順に1から。省くと、物理で動くボーンのあるモデル全部。Ctrl+C で中止）
                FacetStage.Viewer play [<PMM>] [--mmd <MMDのフォルダー>] [--settings <設定ファイル>]
                    （窓を開いて再生する。PMMは、窓の中でも開ける。MMDのフォルダーは窓で選び、設定ファイルに残る）
                FacetStage.Viewer play <PMM> --measure <秒> [--log <json>] [--size 1280x720] [--wait display|none] [--warm-up 10] [--mmd <MMDのフォルダー>]
                    （くり返し再生して速さとメモリーを測り、自動で閉じる。最初の --warm-up 秒は数えない。--size は絵の大きさ。
                      --wait none は、画面の書き換えも、PMMのfpsの上限も待たずに、出せるだけ描く）
                FacetStage.Viewer show <場面.json> [--measure <秒> [--log <json>]]

                --mmd は MikuMikuDance.exe のあるフォルダー。省くと testdata.json の mmd を使う（play は、窓で選んだフォルダー）。
        """;

    /// <summary>Returns 0 when everything was done, 1 when the scene cannot be drawn or measured or a result not written, and 2 for wrong arguments.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["show", ..])
            {
                ShowCommand.Run(ParseShow(args));
            }
            else if (args is ["play", ..])
            {
                PlayCommand.Run(ParsePlay(args, canMeasure: true));
            }
            else if (args is ["motion", ..])
            {
                MotionCommand.Run(ParseMotion(args));
            }
            else if (args is ["export", ..])
            {
                ExportCommand.Run(ParseExport(args));
            }
            else if (args is ["bake", ..])
            {
                BakeCommand.Run(ParseBake(args));
            }
            else
            {
                RenderCommand.Run(ParseRender(args));
            }

            return Done;
        }
        catch (UsageException error)
        {
            Console.WriteLine($"{error.Message}{Environment.NewLine}{Usage}");
            return WrongArguments;
        }
        catch (MeasureException error)
        {
            Console.WriteLine(error.Message);
            return CannotRender;
        }
        catch (ExportException error)
        {
            Console.WriteLine($"書き出せませんでした: {error.Message}");
            return CannotRender;
        }
        catch (Exception error) when (IsExpected(error))
        {
            Console.WriteLine($"{(args is ["motion" or "export" or "bake", ..] ? "書き出せませんでした" : "描けませんでした")}: {ErrorText.Of(error)}");
            return CannotRender;
        }
    }

    /// <summary>Something about the files or the PC, to be told in a sentence. Everything else is a fault of this program.</summary>
    internal static bool IsExpected(Exception error) =>
        error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException or GpuException or FxException;

    private static RenderCommand.Options ParseRender(string[] args)
    {
        var (scene, values) = Split(args, "render", ["--out", "--log", "--dump-rt", "--frames", "--frame", "--mmd"]);
        var isProject = ProjectFile.Is(scene);
        if (!isProject && values.Keys.FirstOrDefault(name => name is "--frame" or "--mmd") is { } wrong)
        {
            throw new UsageException($"{wrong} はPMMにだけ指定できます。");
        }

        return new RenderCommand.Options(
            scene, values.GetValueOrDefault("--out") ?? throw new UsageException("--out の指定が必要です。"),
            values.GetValueOrDefault("--log"), values.GetValueOrDefault("--dump-rt"),
            values.TryGetValue("--frames", out var text) ? ParseNumber("--frames", text) : FrameRenderer.FramesUntilStill,
            !isProject ? null
                : ParseNumber("--frame", values.GetValueOrDefault("--frame") ?? throw new UsageException("PMMには --frame の指定が必要です。"), ProjectFile.LargestFrame, smallest: 0),
            values.GetValueOrDefault("--mmd"));
    }

    private static MotionCommand.Options ParseMotion(string[] args)
    {
        var (project, values) = Split(args, "motion", ["--out", "--mmd"]);
        return ProjectFile.Is(project)
            ? new MotionCommand.Options(project, values.GetValueOrDefault("--out") ?? throw new UsageException("--out の指定が必要です。"), values.GetValueOrDefault("--mmd"))
            : throw new UsageException($"motion にはPMMを指定してください: {project}");
    }

    private static ExportCommand.Options ParseExport(string[] args)
    {
        const string overwrite = "--overwrite";
        var (project, values) = Split(args, "export", ["--out", "--first", "--last", "--fps", "--quality", "--codec", "--mmd"], overwrite);
        if (!ProjectFile.Is(project))
        {
            throw new UsageException($"export にはPMMを指定してください: {project}");
        }

        var codec = values.GetValueOrDefault("--codec");
        return new ExportCommand.Options(
            project, values.GetValueOrDefault("--out") ?? throw new UsageException("--out の指定が必要です。"), Frame("--first"), Frame("--last"),
            values.TryGetValue("--fps", out var rate) ? ParseNumber("--fps", rate, FilmPlan.MostPerSecond) : FilmPlan.UsualPerSecond,
            codec is null || (codec.Length == 4 && codec.All(char.IsAscii)) ? codec : throw new UsageException($"--codec には、半角の4文字を指定してください: {codec}"),
            values.GetValueOrDefault("--quality") switch
            {
                null => null,
                "usual" => Mp4Quality.Usual,
                "high" => Mp4Quality.High,
                "best" => Mp4Quality.Best,
                var other => throw new UsageException($"--quality には、usual、high、best のどれかを指定してください: {other}"),
            },
            values.GetValueOrDefault("--mmd"), values.ContainsKey(overwrite));

        int? Frame(string option) => values.TryGetValue(option, out var text) ? ParseNumber(option, text, ProjectFile.LargestFrame, smallest: 0) : null;
    }

    private static BakeCommand.Options ParseBake(string[] args)
    {
        const string overwrite = "--overwrite", all = "--all";
        var (project, values) = Split(args, "bake", ["--out", "--vmd", "--last", "--models", "--mmd"], overwrite, all);
        if (!ProjectFile.Is(project))
        {
            throw new UsageException($"bake にはPMMを指定してください: {project}");
        }

        var (pmm, motions) = (values.GetValueOrDefault("--out"), values.GetValueOrDefault("--vmd"));
        if (pmm is null && motions is null)
        {
            throw new UsageException("--out か --vmd の指定が必要です。");
        }

        if (pmm is not null && !ProjectFile.Is(pmm))
        {
            throw new UsageException($"--out には .pmm のファイルを指定してください: {pmm}");
        }

        if (values.ContainsKey(all) && motions is null)
        {
            throw new UsageException("--all は、--vmd と一緒のときだけ指定できます。");
        }

        return new BakeCommand.Options(
            project, pmm, motions, values.ContainsKey(all) ? BakedPart.Everything : BakedPart.SwingOnly, values.TryGetValue("--last", out var last) ? ParseNumber("--last", last, KeyEdits.LastFrame, smallest: 0) : null,
            values.TryGetValue("--models", out var models) ? [.. models.Split(',').Select(number => ParseNumber("--models", number))] : null, values.GetValueOrDefault("--mmd"), values.ContainsKey(overwrite));
    }

    /// <param name="canMeasure">Only where there is a console to say what came of it.</param>
    internal static PlayCommand.Options ParsePlay(string[] args, bool canMeasure = false)
    {
        var hasProject = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal);
        var (project, values) = Split(hasProject ? args : ["play", "", .. args[1..]], "play", ["--mmd", "--settings", .. canMeasure ? MeasureOptions : []]);
        if (hasProject && !ProjectFile.Is(project))
        {
            throw new UsageException($"PMMを指定してください: {project}");
        }

        return new PlayCommand.Options(hasProject ? project : null, values.GetValueOrDefault("--mmd"), values.GetValueOrDefault("--settings"), ParseMeasure(hasProject, values));
    }

    private static PlayCommand.Measurement? ParseMeasure(bool hasProject, Dictionary<string, string> values)
    {
        if (!values.TryGetValue("--measure", out var seconds))
        {
            return values.Keys.FirstOrDefault(MeasureOptions.Contains) is { } alone ? throw new UsageException($"play の {alone} には --measure も必要です。") : null;
        }

        return new PlayCommand.Measurement(
            hasProject ? ParseNumber("--measure", seconds, LongestMeasurement) : throw new UsageException("--measure にはPMMも必要です。"),
            values.GetValueOrDefault("--log"), ParseSize(values.GetValueOrDefault("--size") ?? "1280x720"),
            values.GetValueOrDefault("--wait") switch
            {
                null or "display" => true,
                "none" => false,
                var other => throw new UsageException($"--wait には display か none を指定してください: {other}"),
            },
            values.TryGetValue("--warm-up", out var warmUp) ? ParseNumber("--warm-up", warmUp, LongestMeasurement) : (int)PlayMeasure.WarmUpSeconds);
    }

    private static Size ParseSize(string text) => text.Split('x') is [var width, var height]
        ? new Size(ParseNumber("--size の幅", width, LargestSide), ParseNumber("--size の高さ", height, LargestSide))
        : throw new UsageException($"--size は 1280x720 のように指定してください: {text}");

    private static ShowCommand.Options ParseShow(string[] args)
    {
        var (scene, values) = Split(args, "show", ["--measure", "--log"]);
        var log = values.GetValueOrDefault("--log");
        if (values.TryGetValue("--measure", out var text))
        {
            return new ShowCommand.Options(scene, ParseNumber("--measure", text, LongestMeasurement), log);
        }

        return log is null ? new ShowCommand.Options(scene, null, null) : throw new UsageException("show の --log には --measure も必要です。");
    }

    private static int ParseNumber(string option, string text, int largest = int.MaxValue, int smallest = 1) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= smallest && number <= largest
            ? number
            : throw new UsageException($"{option} には{smallest}以上{(largest < int.MaxValue ? $"{largest}以下" : "")}の整数を指定してください: {text}");

    /// <summary>The scene file, and the options with their values.</summary>
    /// <param name="alone">Those that have none.</param>
    private static (string Scene, Dictionary<string, string> Values) Split(string[] args, string command, string[] options, params string[] alone)
    {
        if (args is not [var first, var scene, .. var rest] || first != command || scene.StartsWith("--", StringComparison.Ordinal))
        {
            throw new UsageException("命令が違うか、場面ファイルがありません。");
        }

        var values = new Dictionary<string, string>();
        while (rest.Length > 0)
        {
            var isAlone = alone.Contains(rest[0]);
            if (!isAlone && (rest.Length < 2 || !options.Contains(rest[0])))
            {
                throw new UsageException($"指定が不明か、値が足りません: {rest[0]}");
            }

            if (!values.TryAdd(rest[0], isAlone ? "" : rest[1]))
            {
                throw new UsageException($"同じ指定が2回あります: {rest[0]}");
            }

            rest = rest[(isAlone ? 1 : 2)..];
        }

        return (scene, values);
    }
}
