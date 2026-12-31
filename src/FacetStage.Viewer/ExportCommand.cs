using System.Diagnostics;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>"export": writes a project into a film or numbered pictures, without a window.</summary>
internal static class ExportCommand
{
    /// <summary>Of a second between two lines about how far it is.</summary>
    private const double Interval = 5;

    /// <param name="Out">An .avi, an .mp4, or a folder for pictures.</param>
    /// <param name="First">Null for that of the PMM, as the next.</param>
    /// <param name="Codec">Four letters; null for no compression.</param>
    /// <param name="Quality">Only for an .mp4; null for the usual one.</param>
    /// <param name="Mmd">The folder of MMD, or null to look for it.</param>
    /// <param name="Overwrites">Whether a film that is there already may go. Without it, it is refused; so are numbered pictures always.</param>
    public sealed record Options(string Project, string Out, int? First, int? Last, int PerSecond, string? Codec, Mp4Quality? Quality, string? Mmd, bool Overwrites);

    /// <exception cref="ExportException">There is no whole film.</exception>
    public static void Run(Options options)
    {
        var isPictures = Directory.Exists(options.Out);
        var isMp4 = !isPictures && ExportQuestion.IsMp4(options.Out);
        var isAvi = !isPictures && options.Out.EndsWith(ExportQuestion.AviEnding, StringComparison.OrdinalIgnoreCase);
        if (!isPictures && !isMp4 && !isAvi)
        {
            throw new UsageException($"--out には、.mp4 か .avi のファイルか、今あるフォルダー（連番のPNG）を指定してください: {options.Out}");
        }

        if (!isAvi && options.Codec is not null)
        {
            throw new UsageException("--codec は、.avi に書き出すときだけ指定できます。");
        }

        if (!isMp4 && options.Quality is not null)
        {
            throw new UsageException("--quality は、.mp4 に書き出すときだけ指定できます。");
        }

        if (isPictures && options.Overwrites)
        {
            throw new UsageException("--overwrite は、.mp4 か .avi のファイルに書き出すときだけ指定できます。");
        }

        var project = ProjectFile.Load(options.Project, options.Mmd);
        var usual = FilmPlan.Of(project);
        var plan = usual with { First = options.First ?? usual.First, Last = options.Last ?? usual.Last, PerSecond = options.PerSecond, HasAlpha = !isMp4 && options.Codec is null };
        if (plan.First > plan.Last)
        {
            throw new UsageException($"--first（{plan.First}）が、終了のフレーム（{plan.Last}）より後です。");
        }

        CodecChoice? codec = options.Codec is null ? null : new CodecChoice(AviFormat.Code(options.Codec), []);
        var exporter = new FilmExporter();
        var check = exporter.Check(project, plan, options.Out, isCompressed: isMp4 || codec is not null);
        foreach (var note in check.Notes)
        {
            Console.WriteLine($"警告: {note}");
        }

        // Nobody is there to be asked.
        if ((check.Refusal ?? check.Questions.FirstOrDefault()) is { } problem)
        {
            throw new ExportException(problem);
        }

        if (!isPictures && !options.Overwrites && File.Exists(options.Out))
        {
            throw new ExportException($"「{options.Out}」は、もうあります。置き換えるときは、--overwrite を付けてください。");
        }

        var open = isPictures ? plan.OpenPictures(project) : isMp4 ? plan.OpenMp4(project, options.Quality ?? Mp4Quality.Usual) : plan.OpenAvi(project, codec);
        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler stop = (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += stop;
        FilmResult result;
        var begin = Stopwatch.GetTimestamp();
        var elapsed = TimeSpan.Zero;
        try
        {
            using var gpu = Gpu.Create(debug: false);
            var told = 0d;
            result = exporter.Run(gpu, project, PlayOptions.Usual, plan, open, options.Out, Tell, cancel.Token, options.Overwrites);

            void Tell(FilmProgress progress)
            {
                elapsed = Stopwatch.GetElapsedTime(begin);
                if (elapsed.TotalSeconds >= told + Interval)
                {
                    told = elapsed.TotalSeconds;
                    Console.WriteLine(progress.Prepared is { } percent ? $"{Texts.PreparingExport} {percent}%" : $"{progress.Done}/{progress.Count}枚（{(long)progress.Done * 100 / progress.Count}%）");
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= stop;
        }

        foreach (var warning in result.Warnings)
        {
            Console.WriteLine($"警告: {warning}");
        }

        if (result.End != FilmEnd.Done)
        {
            throw new ExportException(WhyNotWhole(result));
        }

        Console.WriteLine($"書き出しました: {options.Out}（{result.Pictures}枚、{elapsed.TotalSeconds:F1}秒、毎秒{result.Pictures / Math.Max(elapsed.TotalSeconds, 0.001):F0}枚）");
    }

    /// <summary>For the user, of a film that is not whole: why, and what there is of it.</summary>
    internal static string WhyNotWhole(FilmResult result)
    {
        // Also when the reason names the file already: that says nothing about whether it can be played.
        var kept = result.File is null ? "" : !result.IsReadable ? Texts.FilmIsUnreadable(result.File) : $"{result.Pictures}枚までは「{result.File}」にあります。";
        return (result.End == FilmEnd.Cancelled ? "中止しました。" : result.Error) + kept;
    }
}

/// <summary>There is no whole film; the message says why.</summary>
internal sealed class ExportException(string message) : Exception(message);
