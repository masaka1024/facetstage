namespace FacetStage.Viewer;

/// <summary>Tells what a measurement of "play" has found.</summary>
internal static class PlayReport
{
#if DEBUG
    private const string Build = "Debug";
#else
    private const string Build = "Release";
#endif

    public static void Write(string log, string project, string adapter, PlayMeasure measure, IReadOnlyList<string> warnings)
    {
        var json = measure.Result!.ToJson(Path.GetFileNameWithoutExtension(project), Build, adapter, measure.Size, measure.WaitsForDisplay, measure.Limit, warnings);
        OutputFiles.Write(log, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(json)));
    }

    public static void Print(TextWriter to, string project, string adapter, PlayMeasure measure, IReadOnlyList<string> warnings)
    {
        const double megabyte = 1 << 20;
        var result = measure.Result!;
        if (result.Problem is not null)
        {
            to.WriteLine("この結果は使えません。理由は最後に書いてあります。");
        }

        to.WriteLine($"{Path.GetFileName(project)}、{measure.Size.Width}x{measure.Size.Height}、{adapter}: {result.PicturesPerSecond:F1} fps（{result.Seconds:F0}秒、{result.Pictures}枚）");
        var screen = result.DisplayRate == 0 ? "画面の書き換えの回数は分かりません" : $"画面は毎秒{result.DisplayRate:F2}回{(result.DisplayRateIsMeasured ? "" : "（Windowsの設定の値）")}";
        to.WriteLine(!measure.WaitsForDisplay ? $"画面とfpsの上限を待たずに測りました。{screen}。"
            : $"{screen}、PMMのfpsの上限は{(measure.Limit >= 1 ? $"{measure.Limit:0.##}" : "なし")}。出せなかった絵 {result.Dropped}枚、遅れた絵 {result.Late}枚");
        to.WriteLine("枚数とfpsは、画面へ渡した絵の数です。画面に実際に出た数は分かりません。");
        to.WriteLine($"1枚の時間: 中央値 {result.Picture.Median:F2}、95% {result.Picture.P95:F2}、99% {result.Picture.P99:F2}、最悪 {result.Picture.Worst:F2} ミリ秒");
        to.WriteLine($"くり返しで先頭へ戻った回数 {result.Turns}回。戻った絵を除くと、最悪 {result.PictureWithoutTurns.Worst:F2} ミリ秒");
        var parts = result.Parts;
        to.WriteLine(
            $"内訳（平均、ミリ秒）: 動き {parts.Motion.Mean:F2}、物理 {parts.Physics.Mean:F2}、描く準備 {parts.Drawing.Mean:F2}、画面待ち {parts.Display.Mean:F2}、上限待ち {parts.Limit.Mean:F2}、"
            + $"ほか {parts.Other.Mean:F2}。同時に動くGPU {result.Gpu.Mean:F2}");
        to.WriteLine(
            $"ごみ集め: 世代0が{result.Collections[0]}回、世代1が{result.Collections[1]}回、世代2が{result.Collections[2]}回。止まった時間は合計 {result.PauseMilliseconds:F1}、最長 {result.LongestPauseMilliseconds:F1} ミリ秒");
        if (result.Samples is [{ Memory: var first }, .., { Memory: var last }])
        {
            to.WriteLine(
                $"メモリー（MB、最初 → 最後）: 全体 {first.PrivateBytes / megabyte:F1} → {last.PrivateBytes / megabyte:F1}、.NET {result.HeapBefore / megabyte:F1} → {result.HeapAfter / megabyte:F1}、"
                + $"GPU {first.VideoMemory / megabyte:F1} → {last.VideoMemory / megabyte:F1}。1枚ごとに新しく使う量 {result.AllocatedPerPictureByAllThreads} バイト");
        }

        to.WriteLine(result.Growing switch
        {
            null => "メモリーが増え続けるかどうかは、測った時間が短すぎて分かりません。10秒以上にしてください。",
            [] => "メモリーは増え続けていません。",
            var growing => $"メモリーが増えています: {string.Join("、", growing)}",
        });
        if (result.Sound is { } sound)
        {
            to.WriteLine($"絵と音の差（正は絵が先、ミリ秒）: 平均 {sound.Mean:F1}、{sound.Lowest:F1} から {sound.Highest:F1}");
        }

        if (result.WasHidden)
        {
            to.WriteLine("注意: 測っている間に、窓がほかの窓に隠れたか、画面からはみ出しました。結果は参考にとどめてください。");
        }

        if (result.PicturesWhileStopped > 0)
        {
            to.WriteLine($"注意: 測っている間に再生が止められました（{result.PicturesWhileStopped}枚）。");
        }

        if (warnings.Count > 0)
        {
            to.WriteLine($"警告 {warnings.Count}件: {string.Join(" / ", warnings)}");
        }
    }
}
