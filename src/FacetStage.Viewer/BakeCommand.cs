using System.Collections.Immutable;
using System.Diagnostics;
using FacetStage.Edit;
using FacetStage.Physics;

namespace FacetStage.Viewer;

/// <summary>"bake": writes a project whose swing is in its keys, without a window.</summary>
internal static class BakeCommand
{
    /// <summary>Of a second between two lines about how far it is.</summary>
    private const double Interval = 5;

    /// <param name="Out">The baked project; null for none.</param>
    /// <param name="Motions">The folder that gets a motion for each model; null for none. One of the two is there.</param>
    /// <param name="Part">Of the motions.</param>
    /// <param name="Last">Null for the last key.</param>
    /// <param name="Models">From 1 on, in the order of the project; null for all that physics moves.</param>
    /// <param name="Mmd">The folder of MMD, or null to look for it.</param>
    /// <param name="Overwrites">Whether files that are there already may go.</param>
    public sealed record Options(string Project, string? Out, string? Motions, BakedPart Part, int? Last, ImmutableArray<int>? Models, string? Mmd, bool Overwrites);

    /// <exception cref="ExportException">Not all is written.</exception>
    public static void Run(Options options)
    {
        var project = ProjectFile.Load(options.Project, options.Mmd);
        var count = project.Document.Models.Length;
        if (options.Models is { } asked && asked.FirstOrDefault(number => number > count) is > 0 and var wrong)
        {
            throw new UsageException($"--models の {wrong} 番のモデルはありません。作品のモデルは{count}個です。");
        }

        var usual = BakePlan.Of(project);
        var plan = usual with
        {
            Models = options.Models is { } models ? [.. models.Select(number => number - 1).Distinct()] : usual.Models, Last = options.Last ?? usual.Last, Pmm = options.Out, MotionFolder = options.Motions, Part = options.Part,
        };
        foreach (var warning in project.Warnings)
        {
            Console.WriteLine($"警告: {warning}");
        }

        var baker = new Baker();
        var check = baker.Check(project, plan, PlayOptions.Usual);
        if (check.Refusal is { } refusal)
        {
            throw new ExportException(refusal);
        }

        foreach (var note in check.Notes)
        {
            Console.WriteLine($"知らせ: {note}");
        }

        // Nobody is there to be asked.
        if (!options.Overwrites && !check.Replaced.IsEmpty)
        {
            throw new ExportException($"次のファイルは、もうあります。置き換えるときは、--overwrite を付けてください。{Texts.QuotedAll(check.Replaced)}");
        }

        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler stop = (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += stop;
        BakeResult result;
        var begin = Stopwatch.GetTimestamp();
        try
        {
            var told = 0d;
            result = baker.Run(project, plan, PlayOptions.Usual, Tell, cancel.Token, options.Overwrites ? null : []);

            void Tell(FilmProgress progress)
            {
                var elapsed = Stopwatch.GetElapsedTime(begin).TotalSeconds;
                if (elapsed >= told + Interval)
                {
                    told = elapsed;
                    Console.WriteLine($"{(long)progress.Done * 100 / progress.Count}%");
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

        foreach (var file in result.Files)
        {
            Console.WriteLine($"書き出しました: {file}");
        }

        if (result.End != BakeEnd.Done)
        {
            throw new ExportException(result.End == BakeEnd.Cancelled ? "中止しました。何も書いていません。" : result.Error!);
        }

        Console.WriteLine($"ベイクしました（モデル {plan.Models.Length}個、フレーム 0から{plan.Last}まで、{Stopwatch.GetElapsedTime(begin).TotalSeconds:F1}秒）");
    }
}
