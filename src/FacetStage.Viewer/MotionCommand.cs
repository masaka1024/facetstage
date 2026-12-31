using FacetStage.Compare;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>"motion": writes down the motion of a project with physics, as tools/recorder does with that of MMD.</summary>
internal static class MotionCommand
{
    /// <summary>An hour. A careless number in the PMM would write a file without end.</summary>
    private const int MostFrames = 60 * 60 * 30;

    /// <param name="Mmd">The folder of MMD, or null to look for it.</param>
    public sealed record Options(string Project, string Out, string? Mmd);

    public static void Run(Options options)
    {
        (string, string?)[] outputs = [("--out", options.Out)];
        OutputFiles.RefuseSame(outputs, [Path.GetFullPath(options.Project)], "PMM");
        var project = ProjectFile.Load(options.Project, options.Mmd);
        OutputFiles.RefuseSame(outputs, ProjectFile.FilesOf(project), "PMMが使うファイル");
        var range = PlayRange.Of(project);
        if (range.Last - range.First >= MostFrames)
        {
            throw new FormatException(
                $"PMMの再生の範囲がフレーム{range.First}から{range.Last}までで、長すぎます。{MostFrames}フレーム（1時間）まで書き出せます。MMDで「終了」の数を直して保存してください。");
        }

        var physics = new ProjectPhysics(project);
        var motion = new ProjectMotionLog(project, physics);
        OutputFiles.Write(options.Out, file =>
        {
            var writer = new MotionLogWriter(file);
            for (var frame = range.First; frame <= range.Last; frame++)
            {
                writer.Write(motion.Frame((float)frame));
            }
        });

        foreach (var warning in project.Warnings.Concat(physics.Warnings))
        {
            Console.WriteLine($"警告: {warning}");
        }

        Console.WriteLine($"書き出しました: {options.Out}（フレーム {range.First}から{range.Last}まで）");
    }
}
