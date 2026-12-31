using System.Text.Json.Nodes;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>What is made of the numbers of a measurement.</summary>
public class FrameMeasureTests
{
    private static readonly Spread None = new(0, 0, 0, 0, 0);

    private static MeasureResult Result(Func<int, long> privateBytes, Func<int, long> video, long heapGrowth = 0, int samples = 60) => new(
        "GPU", 60, 10, 6000, 100, None, None, None, 0, [0, 0, 0], 1000, 1000 + heapGrowth,
        [.. Enumerable.Range(0, samples).Select(i => new MemorySample(i, privateBytes(i), i * 1_000_000, video(i)))]);

    [Fact]
    public void Growing_NamesWhatGrows()
    {
        // Up and down, and one peak at the end, are no growth; the managed heap as such does not count.
        Assert.Empty(Result(i => 500_000_000 + (i % 2 * 50_000_000), i => i == 59 ? 900_000_000 : 400_000_000).Growing!);

        // 150 KB a second make 6 MB from the middle of the first third to that of the last.
        Assert.Equal(["プログラム全体"], Result(i => 500_000_000 + (i * 150_000), _ => 1).Growing!);
        Assert.Equal(["GPUのメモリー"], Result(_ => 1, i => i * 150_000).Growing!);
        Assert.Equal([".NETのメモリー"], Result(_ => 1, _ => 1, 5_000_000).Growing!);
        Assert.Empty(Result(i => 500_000_000 - (i * 1_000_000), _ => 1, -5_000_000).Growing!);
    }

    /// <summary>
    /// The private memory of sample 3, once a second in MB, as measured on 27 December 2026: in 180 seconds, and in 60. It settles in steps, some of them late, and then stays: .NET
    /// takes memory from Windows in large pieces.
    /// </summary>
    private static readonly (double Megabytes, int Seconds)[] Long =
    [
        (416.7, 2), (418.8, 1), (420.4, 2), (420.5, 10), (418.4, 1), (418.5, 3), (422.4, 8), (420.1, 4), (420.2, 3), (420.1, 14), (420.0, 1), (426.0,
        10), (430.5, 8), (427.1, 6), (427.9, 10), (427.7, 2), (427.8, 2), (427.9, 4), (427.8, 7), (428.5, 5), (425.9, 4), (425.8, 35), (427.0, 5),
        (425.0, 34),
    ];

    private static readonly (double Megabytes, int Seconds)[] Short =
    [
        (359.1, 1), (362.5, 1), (365.5, 1), (367.1, 18), (367.7, 3), (373.7, 3), (371.7, 4), (372.1, 2), (371.9, 3), (372.0, 9), (371.9, 2), (372.6,
        6), (372.5, 3), (376.5, 5),
    ];

    [Fact]
    public void Growing_IsNotWhatSettles()
    {
        long[] whole = Bytes(Long), minute = Bytes(Short);
        Assert.Equal((181, 61), (whole.Length, minute.Length));
        Assert.Empty(Result(i => whole[i], _ => 1, samples: whole.Length).Growing!);
        Assert.Empty(Result(i => minute[i], _ => 1, samples: minute.Length).Growing!);

        // Down and up again, scene 1 in 20 seconds.
        double[] scene = [216.7, 216.7, 217.7, 214.5, 213.7, 213.7, 213.7, 213.7, 213.7, 213.9, 214.4, 213.4, 213.9, 214.5, 215.4, 215.9, 216.4, 216.8, 216.8, 216.8, 218.1];
        Assert.Empty(Result(i => (long)(scene[i] * (1 << 20)), _ => 1, samples: scene.Length).Growing!);

        // The same with what a program adds that keeps something: evenly, or 5 MB at each turn of a film of 24 seconds.
        string[] all = ["プログラム全体"];
        Assert.Equal(all, Result(i => whole[i] + (i * 150_000L), _ => 1, samples: whole.Length).Growing!);
        Assert.Equal(all, Result(i => minute[i] + (i * 150_000L), _ => 1, samples: minute.Length).Growing!);
        Assert.Equal(all, Result(i => whole[i] + (i / 24 * (5L << 20)), _ => 1, samples: whole.Length).Growing!);
        Assert.Equal(all, Result(i => minute[i] + (i / 24 * (5L << 20)), _ => 1, samples: minute.Length).Growing!);

        static long[] Bytes((double Megabytes, int Seconds)[] series) => [.. series.SelectMany(step => Enumerable.Repeat((long)(step.Megabytes * (1 << 20)), step.Seconds))];
    }

    /// <summary>Fewer than three samples for each third say nothing, not even with a leak.</summary>
    [Fact]
    public void Growing_IsNotJudgedAfterATooShortTime()
    {
        Assert.All(new[] { 0, 1, 2, 3, 8 }, samples => Assert.Null(Result(i => i * 5_000_000, _ => 1, samples: samples).Growing));
        Assert.Empty(Result(_ => 1, _ => 1, samples: 9).Growing!);
        Assert.Equal(["プログラム全体"], Result(i => i * 5_000_000, _ => 1, samples: 9).Growing!);
    }

    [Fact]
    public void Spread_CountsPercent()
    {
        Assert.Equal(new Spread(50.5, 50, 95, 99, 100), Spread.Of([.. Enumerable.Range(1, 100).Reverse().Select(i => (double)i)]));
        Assert.Equal(new Spread(7, 7, 7, 7, 7), Spread.Of([7]));
        Assert.Equal(None, Spread.Of([]));
    }

    [Fact]
    public void Json_HasTheCircumstancesAndTheNumbers()
    {
        var json = JsonNode.Parse(Result(_ => 1, _ => 2).ToJson("場面", "Release", 1280, 720, true))!;
        Assert.Equal("Release", json["build"]!.GetValue<string>());
        Assert.Equal(1280, json["width"]!.GetValue<int>());
        Assert.True(json["antialias"]!.GetValue<bool>());
        Assert.Equal(100, json["measured"]!["framesPerSecond"]!.GetValue<double>());
        Assert.Equal(60, json["measured"]!["memory"]!.AsArray().Count);
    }
}
