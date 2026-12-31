using System.Runtime.ExceptionServices;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>"show": a window with the scene, or a measurement in one.</summary>
internal static class ShowCommand
{
    /// <param name="Measure">Seconds to measure, or null to stay open.</param>
    public sealed record Options(string Scene, double? Measure, string? Log);

    public static void Run(Options options)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();

        // An error in the window goes to Main instead of a dialog of .NET.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);

        var scene = SceneFile.Load(options.Scene);
        var state = StillScene.Build(scene, TestData.Find(scene.Folder));
        using var gpu = Gpu.Create(debug: false);
        if (options.Log is not null)
        {
            using var renderer = new FrameRenderer(gpu);
            OutputFiles.RefuseSame([("--log", options.Log)], renderer.FilesOf(state).Append(Path.GetFullPath(options.Scene)), "場面が使うファイル");
        }

        using var measure = options.Measure is { } seconds ? new FrameMeasure(gpu, seconds) : null;

        // Nobody has to do anything in a window that only measures, so it does not take the focus from what the user is doing.
        using var form = new ViewerForm(
            gpu, state, Path.GetFileNameWithoutExtension(options.Scene), window => new ViewerSession(gpu, state, window) { Measure = measure }, takesFocus: measure is null);
        Application.Run(form);
        if (form.Session.Failure is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        if (measure is not null)
        {
            Report(options, measure.Result, form.Picture.ClientSize, state);
        }
    }

    private static void Report(Options options, MeasureResult? result, Size size, FrameState state)
    {
        if (result is null)
        {
            Console.WriteLine("測り終わる前に窓が閉じられました。");
            return;
        }

        Console.WriteLine($"{size.Width}x{size.Height}、{result.Adapter}: {result.FramesPerSecond:F1} fps（{result.Seconds:F0}秒、{result.Frames}枚）");
        Console.WriteLine($"1枚の時間: 中央値 {result.Frame.Median:F2}、95% {result.Frame.P95:F2}、99% {result.Frame.P99:F2}、最悪 {result.Frame.Worst:F2} ミリ秒");
        Console.WriteLine($"CPU {result.Cpu.Median:F2}、GPU {result.Gpu.Median:F2} ミリ秒（中央値）");
        Console.WriteLine($"1枚ごとに新しく使うメモリー: {result.AllocatedPerFrame} バイト");
        Console.WriteLine(result.Growing switch
        {
            null => "メモリーが増え続けるかどうかは、測った時間が短すぎて分かりません。10秒以上にしてください。",
            [] => "メモリーは増え続けていません。",
            var growing => $"メモリーが増えています: {string.Join("、", growing)}",
        });
        if (options.Log is not null)
        {
#if DEBUG
            const string build = "Debug";
#else
            const string build = "Release";
#endif
            File.WriteAllText(options.Log, result.ToJson(Path.GetFileNameWithoutExtension(options.Scene), build, size.Width, size.Height, state.Antialias));
            Console.WriteLine($"書き出しました: {options.Log}");
        }
    }
}
