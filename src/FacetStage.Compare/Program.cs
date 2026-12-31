using System.Globalization;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Compare;

public static class Program
{
    private const int Passed = 0;
    private const int Failed = 1;
    private const int CannotCompare = 2;

    private const string Usage =
        "使い方: FacetStage.Compare image <基準> <結果> --mask <モデル有り> <モデル無し> [--mean 2] [--block 12] [--out <差分.png>]\n" +
        "        FacetStage.Compare pmm <基準> <結果>    （PMMの中身を比べる。違う所を書き出す。古い形式のPMMには、モデルのファイルが要る）\n" + MotionCommands.Usage;

    private sealed record Options(
        string Reference, string Actual, string WithModel, string WithoutModel, double Mean, double Block, string? Out);

    /// <summary>Returns 0 when the images, motions or projects match, 1 when they do not, and 2 when they cannot be compared.</summary>
    public static int Main(string[] args)
    {
        try
        {
            return args is ["pmm", var reference, var actual] ? CompareProjects(reference, actual) : MotionCommands.Run(args) ?? CompareImages(Parse(args));
        }
        catch (CannotCompareException e)
        {
            Console.WriteLine($"比較できません: {e.Message}");
            return CannotCompare;
        }
    }

    private static int CompareImages(Options options)
    {
        var reference = Load(options.Reference);
        var actual = Load(options.Actual);
        var withModel = Load(options.WithModel);
        var withoutModel = Load(options.WithoutModel);
        RequireSameSize(reference, actual, options.Actual);
        RequireSameSize(reference, withModel, options.WithModel);
        RequireSameSize(reference, withoutModel, options.WithoutModel);

        var mask = ImageCompare.MaskFromPair(withModel, withoutModel);
        var (result, difference) = ImageCompare.CompareWithDifference(reference, actual, mask);
        if (result.MaskPixels == 0)
        {
            throw new CannotCompareException("マスクが空です。モデル有りと無しの画像に違いがありません。");
        }

        if (options.Out is not null)
        {
            Save(options.Out, ImageCompare.DiffImage(reference.Width, reference.Height, difference));
        }

        var passed = result.MaskedMean <= options.Mean && result.WorstBlock <= options.Block;
        Console.WriteLine($"モデル部分の平均差: {result.MaskedMean:F3}（基準 {options.Mean} 以下、{result.MaskPixels} 画素）");
        Console.WriteLine($"最悪ブロックの差: {result.WorstBlock:F3}（基準 {options.Block} 以下、位置 x={result.WorstX} y={result.WorstY}）");
        Console.WriteLine(passed ? "合格" : "不合格");
        return passed ? Passed : Failed;
    }

    private static int CompareProjects(string reference, string actual)
    {
        const int shown = 100;
        var differences = PmmCompare.Differences(ReadProject(reference), ReadProject(actual));
        foreach (var difference in differences.Take(shown))
        {
            Console.WriteLine($"違い: {difference}");
        }

        Console.WriteLine(differences.IsEmpty ? "同じ" : $"違う所: {differences.Length} か所{(differences.Length > shown ? $"（初めの {shown} か所を表示）" : "")}");
        return differences.IsEmpty ? Passed : Failed;
    }

    private static PmmDocument ReadProject(string path)
    {
        try
        {
            // Projects lie in UserFile of MMD's folder.
            var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            var locator = new AssetLocator(Path.GetDirectoryName(folder) ?? folder, path);
            using var stream = File.OpenRead(path);
            var document = PmmReader.Read(stream, file => locator.Find(file) is { } found ? ModelLoader.Load(found) : null);
            foreach (var warning in document.Warnings)
            {
                Console.WriteLine($"注意: {path}: {warning}");
            }

            return document;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CannotCompareException($"PMMを読めません: {path}（{e.Message}）");
        }
    }

    private static Options Parse(string[] args)
    {
        if (args is not ["image", var reference, var actual, .. var rest])
        {
            throw UsageError("引数が足りないか、命令が違います。");
        }

        string? withModel = null, withoutModel = null, output = null;
        double mean = 2, block = 12;
        while (rest.Length > 0)
        {
            switch (rest)
            {
                case ["--mask", var with, var without, .. var next]:
                    (withModel, withoutModel, rest) = (with, without, next);
                    break;
                case ["--mean", var value, .. var next]:
                    (mean, rest) = (ParseThreshold("--mean", value), next);
                    break;
                case ["--block", var value, .. var next]:
                    (block, rest) = (ParseThreshold("--block", value), next);
                    break;
                case ["--out", var value, .. var next]:
                    (output, rest) = (value, next);
                    break;
                default:
                    throw UsageError($"指定が不明か、値が足りません: {rest[0]}");
            }
        }

        if (withModel is null || withoutModel is null)
        {
            throw UsageError("--mask の指定が必要です。");
        }

        return new Options(reference, actual, withModel, withoutModel, mean, block, output);
    }

    private static double ParseThreshold(string name, string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value >= 0
            ? value
            : throw UsageError($"{name} には0以上の数値を指定してください: {text}");

    private static CannotCompareException UsageError(string reason) => new($"{reason}{Environment.NewLine}{Usage}");

    private static Image Load(string path)
    {
        try
        {
            return ImageLoader.Load(path);
        }
        catch (Exception e)
        {
            // The decoder reports bad data with plain Exception, so nothing narrower can be caught.
            throw new CannotCompareException($"画像を読み込めません: {path}（{e.Message}）");
        }
    }

    private static void Save(string path, Image image)
    {
        try
        {
            PngWriter.Save(path, image);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CannotCompareException($"差分画像を書き出せません: {path}（{e.Message}）");
        }
    }

    private static void RequireSameSize(Image reference, Image other, string path)
    {
        if (reference.Width != other.Width || reference.Height != other.Height)
        {
            throw new CannotCompareException(
                $"画像の大きさが違います: 基準は{reference.Width}×{reference.Height}、{path} は{other.Width}×{other.Height}です。");
        }
    }
}

internal sealed class CannotCompareException(string message) : Exception(message);
