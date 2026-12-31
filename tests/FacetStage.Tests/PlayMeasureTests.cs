using System.Diagnostics;
using System.Text.Json.Nodes;
using FacetStage.Physics;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>"play --measure": how fast a project plays in the window, and what it needs for it.</summary>
[Collection(GpuCollection.Name)]
public sealed class PlayMeasureTests : IDisposable
{
    private static readonly System.Drawing.Size Small = new(320, 180);

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings;
    private readonly string _mmd;

    public PlayMeasureTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>It plays by itself, has numbers for everything, and is gone afterwards.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Measurement_PlaysAndClosesTheWindow(bool waits)
    {
        using var measure = new PlayMeasure(_gpu.Gpu, 1.5, Small, waits, warmUp: 0.3);
        using var window = new PlayerWindow(_gpu.Gpu, _settings, ProjectPlayTests.Write(_folder, "a"), _mmd, measure);
        var form = window.WaitForEnd();
        Assert.Null(form.MeasureProblem);
        Assert.Null(form.Session.Failure);
        Assert.Equal(Small, window.Size);
        var result = measure.Result!;
        TestContext.Current.TestOutputHelper!.WriteLine(result.ToJson("a", "", "", Small, waits, measure.Limit, form.Warnings));
        Assert.InRange(result.Seconds, 1.5, 10);
        Assert.True(result.Pictures > 5);
        Assert.Equal(result.Pictures / result.Seconds, result.PicturesPerSecond, 3);
        Assert.Equal(60, measure.Limit);

        // No time is lost and none counts twice.
        var parts = result.Parts;
        Assert.Equal(
            result.Picture.Mean, parts.Motion.Mean + parts.Physics.Mean + parts.Drawing.Mean + parts.Display.Mean + parts.Limit.Mean + parts.Other.Mean, result.Picture.Mean * 0.01);
        Assert.All(new[] { parts.Motion, parts.Drawing, result.Gpu }, spread => Assert.True(spread.Median > 0 && spread.Worst >= spread.P99));
        Assert.True(waits || parts.Limit.Worst == 0);
        Assert.InRange(result.Samples.Length, 2, 12);
        Assert.All(result.Samples, sample => Assert.True(sample.Memory is { PrivateBytes: > 0, ManagedHeap: > 0, VideoMemory: > 0 } && !sample.IsMinimised));
        Assert.Equal((0, 3), (result.PicturesWhileStopped, result.Collections.Length));

        // The windows of tests stand where no screen is.
        Assert.True(result.WasHidden);
        Assert.Null(result.Problem);

        // The device of the test is exact, so all that is left is the time between two pictures.
        Assert.InRange(result.Sound!.Mean, -300, 50);
        _gpu.CheckDebugLayer();
    }

    /// <summary>A minimised window shows nothing, but the measurement ends all the same and says so.</summary>
    [Fact]
    public void MinimisedWindow_IsNoted()
    {
        using var measure = new PlayMeasure(_gpu.Gpu, 1.5, Small, warmUp: 0.3);
        using var window = new PlayerWindow(_gpu.Gpu, _settings, ProjectPlayTests.Write(_folder, "a"), _mmd, measure);
        window.Minimize();
        window.WaitForEnd();
        Assert.True(measure.Result!.WasMinimised);
        Assert.Contains("最小化", measure.Result.Problem);
        Assert.True(measure.Result.WasHidden);
        _gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("無い.pmm", "無い.pmm")]
    [InlineData("動きなし.pmm", "動き")]
    public void WhatCannotBeMeasured_IsSaid_AndTheWindowCloses(string name, string expected)
    {
        _folder.Write("動きなし.pmm", Motions.PmmWriter.Write(new Motions.Project()));
        using var measure = new PlayMeasure(_gpu.Gpu, 60, Small);
        using var window = new PlayerWindow(_gpu.Gpu, _settings, Path.Combine(_folder.Path, name), _mmd, measure);
        Assert.Contains(expected, window.WaitForEnd().MeasureProblem);
        Assert.Null(measure.Result);
        _gpu.CheckDebugLayer();
    }

    /// <summary>What is measured must not come from the measuring.</summary>
    [Fact]
    public void Measuring_LeavesNothingBehind()
    {
        using var measure = new PlayMeasure(_gpu.Gpu, 60, Small, warmUp: 0);
        Count(100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        Count(10_000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 10_000, 0, 0.05);

        void Count(int pictures)
        {
            for (var i = 0; i < pictures; i++)
            {
                measure.Lap(PlayPart.Display);
                measure.Lap(PlayPart.Motion);
                measure.Lap(PlayPart.Drawing);
                measure.AddGpuTime(1);
                Assert.False(measure.Count(true, new PlayPoint(i, 0, true), TimeSpan.Zero));
            }
        }
    }

    /// <summary>The time of physics is found out without any influence on it: 60 steps to come to rest, and one for each frame.</summary>
    [Fact]
    public void Physics_IsTimed()
    {
        var (project, other, time) = (ProjectFiles.Load("sample1"), ProjectFiles.Load("sample1"), new StepTime());
        Play(new ProjectPhysics(project) { Time = time });
        Play(new ProjectPhysics(other));
        Assert.Equal(90, time.Steps);
        Assert.True(time.Ticks > 0);
        Assert.All(project.Models.Zip(other.Models), pair => Assert.Equal(pair.First.Model.Worlds.ToArray(), pair.Second.Model.Worlds.ToArray()));

        static void Play(ProjectPhysics physics)
        {
            physics.Jump(100);
            physics.Play(130);
        }
    }

    private static PlayedPicture Picture(float whole, float frame = 0, bool isJump = false, float sound = float.NaN) => new(0, frame, whole, 1, 2, 3, 4, 5, whole - 15, isJump, sound);

    [Fact]
    public void Result_CountsWhatIsMissing()
    {
        // A second at 60 a second in which one picture stood for three, one came late by a third, and the film began anew once.
        PlayedPicture[] pictures =
        [
            .. Enumerable.Repeat(Picture(1000 / 60f), 54), Picture(50, 7), Picture(22), Picture(200 / 60f, isJump: true), Picture(1000 / 60f, sound: 4), Picture(1000 / 60f, sound: -8),
        ];
        var result = PlayResult.Of(pictures, [1, 2, 3], 1, 10, 60, 60);
        Assert.Equal((60, 1, 1, 1), (result.ExpectedPerSecond, result.Dropped, result.Late, result.Turns));
        Assert.Equal((50, 7), (result.Slowest[0].Whole, result.Slowest[0].Frame));
        Assert.Equal(new SoundDifference(2, -2, -8, 4), result.Sound);
        Assert.Equal(2, result.Gpu.Median);
        Assert.Equal(3, result.Parts.Drawing.Mean);

        // The lower of the two counts, and without waiting none.
        Assert.Equal(30, PlayResult.Of(pictures, [], 1, 10, 60, 30).ExpectedPerSecond);
        Assert.Equal(59.94, PlayResult.Of(pictures, [], 1, 10, 59.94, 60).ExpectedPerSecond);
        Assert.Equal(144, PlayResult.Of(pictures, [], 1, 10, 144, 0).ExpectedPerSecond);
        Assert.Equal((0, 0, 0), PlayResult.Of(pictures, [], 1, 10, 0, 60) is var free ? (free.ExpectedPerSecond, free.Dropped, free.Late) : default);
        Assert.Equal(0, PlayResult.Of([], [], 1, 10, 60, 60).Picture.Mean);
    }

    /// <summary>With waiting, a window that nobody could see says nothing, also when nobody knows how often the screen shows a picture.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(0)]
    public void UnseenPictures_AreAProblem_OnlyWithWaiting(double displayRate)
    {
        var result = PlayResult.Of([Picture(100)], [], 1, 10, displayRate, 60) with { WaitsForDisplay = true };
        Assert.Null(result.Problem);
        Assert.Contains("見えない", (result with { PicturesNobodySaw = 1 }).Problem);
        Assert.Null((result with { PicturesNobodySaw = 1, WaitsForDisplay = false }).Problem);
    }

    [Theory]
    [InlineData("--measure")]
    [InlineData("--measure", "0")]
    [InlineData("--measure", "3601")]
    [InlineData("--log", "a.json")]
    [InlineData("--size", "1280x720")]
    [InlineData("--wait", "none")]
    [InlineData("--warm-up", "20")]
    [InlineData("--measure", "1", "--warm-up", "0")]
    [InlineData("--measure", "1", "--wait", "off")]
    [InlineData("--measure", "1", "--size", "1280")]
    [InlineData("--measure", "1", "--size", "0x720")]
    [InlineData("--measure", "1", "--log", "a.png")]
    [InlineData("--measure", "1", "--log", @"無いフォルダー\a.json")]
    public void WrongArguments_ShowUsage(params string[] options)
    {
        var (code, text) = ViewerProgram.Run(["play", "a.pmm", .. options]);
        Assert.Equal(2, code);
        Assert.Contains("使い方", text);
    }

    [Fact]
    public void Arguments_AreUnderstood()
    {
        var options = Program.ParsePlay(["play", "a.pmm", "--measure", "20", "--size", "640x360", "--wait", "none", "--log", "b.json", "--warm-up", "25"], canMeasure: true);
        Assert.Equal(new PlayCommand.Measurement(20, "b.json", new(640, 360), false, 25), options.Measure);
        Assert.Equal(new PlayCommand.Measurement(1, null, new(1280, 720), true, 10), Program.ParsePlay(["play", "a.pmm", "--measure", "1"], canMeasure: true).Measure);
        Assert.Null(Program.ParsePlay(["play", "a.pmm"], canMeasure: true).Measure);
        Assert.Throws<UsageException>(() => Program.ParsePlay(["play", "--measure", "1"], canMeasure: true));

        // The program for people has nowhere to say it.
        Assert.Throws<UsageException>(() => Program.ParsePlay(["play", "a.pmm", "--measure", "1"]));
        Assert.Contains("設定", Assert.Throws<UsageException>(() => PlayCommand.Checked(new PlayCommand.Options("a.pmm", _mmd, _settings, new(1, _settings, Small, true)))).Message);
    }

    /// <summary>The whole command, on a desktop that is never shown. The player rests while nobody can see it, so with waiting the numbers are worth nothing, and that has to be said.</summary>
    [Theory]
    [InlineData("none", 0)]
    [InlineData("display", 1)]
    public void Command_WritesTheLog(string wait, int code)
    {
        var log = Path.Combine(_folder.Path, "log.json");
        Assert.Equal(code, ViewerProgram.RunUnseen(
            "play", ProjectPlayTests.Write(_folder, "a", hasSound: false), "--measure", "1", "--warm-up", "1", "--wait", wait, "--size", "320x180", "--log", log, "--mmd", _mmd, "--settings", _settings));
        var json = JsonNode.Parse(File.ReadAllText(log))!;
        Assert.Equal((320, 180, code == 1), ((int)json["width"]!, (int)json["height"]!, (bool)json["waitsForDisplay"]!));
        Assert.Equal(code == 1, json["problem"]?.ToString().Contains("見えない") ?? false);
        Assert.Equal(1, (double)json["measured"]!["warmUpSeconds"]!);
        Assert.True((int)json["measured"]!["pictures"]! > 0);
        Assert.True((double)json["measured"]!["parts"]!["drawing"]!["mean"]! > 0);
        Assert.False((bool)json["measured"]!["wasMinimised"]!);
        Assert.Null(json["measured"]!["growing"]);
        Assert.Null(json["measured"]!["sound"]);
    }
}
