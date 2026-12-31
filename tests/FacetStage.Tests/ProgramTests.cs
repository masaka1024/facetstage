using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using static FacetStage.Tests.TestImages;

namespace FacetStage.Tests;

/// <summary>Exit codes and messages of the FacetStage.Compare command. Only this class redirects the console.</summary>
public sealed class ProgramTests : IDisposable
{
    private readonly TempFolder _folder = new("比較");
    private readonly TextWriter _originalOut = Console.Out;
    private readonly StringWriter _output = new();

    private readonly Image _background = Solid(64, 64, 255, 255, 255);
    private Image Model => _background.Fill(8, 8, 40, 40, 80, 120, 160);

    public ProgramTests() => Console.SetOut(_output);

    public void Dispose()
    {
        Console.SetOut(_originalOut);
        _folder.Dispose();
    }

    private string Save(string name, Image image)
    {
        var path = Path.Combine(_folder.Path, name);
        PngWriter.Save(path, image);
        return path;
    }

    private int Run(Image reference, Image actual, Image with, Image without, params string[] extra) =>
        Program.Main(
        [
            "image", Save("reference.png", reference), Save("actual.png", actual),
            "--mask", Save("with.png", with), Save("without.png", without), .. extra,
        ]);

    [Fact]
    public void SameImages_Pass()
    {
        Assert.Equal(0, Run(Model, Model, Model, _background, "--mean", "2", "--block", "12"));
        Assert.Contains("合格", _output.ToString());
    }

    [Fact]
    public void DifferentImages_Fail()
    {
        Assert.Equal(1, Run(Model, _background, Model, _background));
        Assert.Contains("不合格", _output.ToString());
    }

    [Theory]
    [InlineData("1000", "0", 1)]
    [InlineData("0", "1000", 1)]
    [InlineData("1000", "1000", 0)]
    public void BothThresholdsMustHold(string mean, string block, int expected)
    {
        Assert.Equal(expected, Run(Model, _background, Model, _background, "--mean", mean, "--block", block));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingLine_FailsWithDefaultThresholds(bool lineOnlyInActual)
    {
        // The mask covers the whole image, so the mean difference stays under its limit and only the block fails.
        var white = Solid(256, 256, 255, 255, 255);
        var line = white.Fill(40, 0, 1, 256, 0, 0, 0);
        var (reference, actual) = lineOnlyInActual ? (white, line) : (line, white);

        Assert.Equal(1, Run(reference, actual, Solid(256, 256, 0, 0, 0), white));
    }

    [Fact]
    public void EmptyMask_IsNotAPass()
    {
        Assert.Equal(2, Run(Model, Model, _background, _background));
        Assert.Contains("マスク", _output.ToString());
    }

    [Fact]
    public void DifferentSize_IsNotAPass()
    {
        Assert.Equal(2, Run(Model, Solid(64, 63, 255, 255, 255), Model, _background));
        Assert.Contains("大きさ", _output.ToString());
    }

    [Fact]
    public void DifferentMaskSize_IsNotAPass()
    {
        var small = Solid(32, 32, 0, 0, 0);

        Assert.Equal(2, Run(Model, Model, small, Solid(32, 32, 255, 255, 255)));
        Assert.Contains("大きさ", _output.ToString());
    }

    [Fact]
    public void MissingFile_IsNotAPass()
    {
        var image = Save("image.png", Model);
        var missing = Path.Combine(_folder.Path, "nothing.png");

        Assert.Equal(2, Program.Main(["image", image, missing, "--mask", image, image]));
        Assert.Contains("nothing.png", _output.ToString());
    }

    [Fact]
    public void BrokenFile_IsNotAPass()
    {
        var image = Save("image.png", Model);
        var broken = Path.Combine(_folder.Path, "broken.png");
        File.WriteAllText(broken, "not an image");

        Assert.Equal(2, Program.Main(["image", image, broken, "--mask", image, image]));
        Assert.Contains("broken.png", _output.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("other")]
    [InlineData("image", "a.png")]
    [InlineData("image", "a.png", "b.png")]
    [InlineData("image", "a.png", "b.png", "--mask", "c.png")]
    [InlineData("image", "a.png", "b.png", "--mask", "c.png", "d.png", "--mean")]
    [InlineData("image", "a.png", "b.png", "--mask", "c.png", "d.png", "--mean", "abc")]
    [InlineData("image", "a.png", "b.png", "--mask", "c.png", "d.png", "--block", "NaN")]
    [InlineData("image", "a.png", "b.png", "--mask", "c.png", "d.png", "--unknown", "1")]
    public void BadArguments_AreNotAPass(params string[] args)
    {
        Assert.Equal(2, Program.Main(args));
        Assert.Contains("使い方", _output.ToString());
    }

    [Fact]
    public void Out_WritesDiffImage()
    {
        var diff = Path.Combine(_folder.Path, "diff.png");

        Run(Model, _background, Model, _background, "--out", diff);

        var written = ImageLoader.Load(diff);
        Assert.Equal((64, 64), (written.Width, written.Height));
        Assert.Equal(0, written.Rgba[0]);
        Assert.True(written.Rgba[(20 * 64 + 20) * 4] > 0);
    }

    [Fact]
    public void UnwritableOut_IsNotAPass()
    {
        var diff = Path.Combine(_folder.Path, "no-such-folder", "diff.png");

        Assert.Equal(2, Run(Model, Model, Model, _background, "--out", diff));
        Assert.Contains("diff.png", _output.ToString());
    }

    // ---- motion ----

    private static readonly MotionModel Doll = new(@"C:\a\人形.pmx", ["全ての親", "数える"], ["あ"]);

    private static readonly MotionCamera DollCamera = new(Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 0, 45), Matrix4x4.Identity);
    private static readonly MotionLight DollLight = new(Vector4.One, Vector4.One, Vector4.One, -Vector3.UnitY);

    /// <summary>The bone 数える goes 0.1 along X in each frame; its values are those of a frame later or earlier by shift.</summary>
    private string SaveMotion(string name, int frames, float shift = 0, Func<MotionFrame, MotionFrame>? change = null)
    {
        var path = Path.Combine(_folder.Path, name);
        using var file = File.Create(path);
        var writer = new MotionLogWriter(file);
        for (var i = 0; i < frames; i++)
        {
            var bone = Matrix4x4.CreateTranslation((i + shift) * 0.1f, 5, 0);
            var frame = new MotionFrame(i / 30f, (i + 1) / 30f, DollCamera, DollLight, [new MotionModelState(Doll, 1, 1, true, [Matrix4x4.Identity, bone], [0])], []);
            writer.Write(change?.Invoke(frame) ?? frame);
        }

        return path;
    }

    [Fact]
    public void Motion_SameIsZero_OtherIsOne()
    {
        var reference = SaveMotion("a.bin", 20);

        Assert.Equal(0, Program.Main(["motion", reference, SaveMotion("b.bin", 20)]));
        Assert.Contains("合格", _output.ToString());
        Assert.Equal(1, Program.Main(["motion", reference, SaveMotion("c.bin", 20, shift: 1)]));
        Assert.Contains("不合格", _output.ToString());
        Assert.Contains("数える", _output.ToString());
        Assert.Contains("フレーム", _output.ToString());
    }

    [Fact]
    public void Motion_WithoutCameraIsTwo_AndTheCountIsShown()
    {
        var blind = SaveMotion("a.bin", 20, change: f => f with { Camera = null, Light = null });

        Assert.Equal(2, Program.Main(["motion", blind, blind]));
        Assert.Contains("カメラが分からないフレームが 20 ", _output.ToString());
        Assert.Contains("照明が分からないフレームが 20 ", _output.ToString());

        var guessed = SaveMotion("b.bin", 20, change: f => f with { Camera = DollCamera with { IsOnBackBuffer = f.Number > 4 } });
        Assert.Equal(0, Program.Main(["motion", guessed, SaveMotion("c.bin", 20)]));
        Assert.Contains("カメラが推定のフレーム: 基準 5、結果 0", _output.ToString());
        Assert.Contains("カメラが無いフレーム（モデルがすべて非表示）: 0", _output.ToString());
    }

    [Fact]
    public void Motion_LateStartIsSaid_AndTheExpectedFramesCanBeGiven()
    {
        var late = SaveMotion("a.bin", 20, change: f => f with { Time = (f.Number + 5) / 30f });

        Assert.Equal(0, Program.Main(["motion", late, late]));
        Assert.Contains("フレーム 5 から始まっています", _output.ToString());
        Assert.Equal(0, Program.Main(["motion", late, late, "--frames", "5-24"]));
        Assert.Equal(2, Program.Main(["motion", late, late, "--frames", "0-24"]));
        Assert.Contains("どちらにも無いフレームが 5 あります: 0", _output.ToString());
        Assert.Equal(2, Program.Main(["motion", late, late, "--frames", "5-30"]));
        Assert.Equal(2, Program.Main(["motion", late, late, "--frames", "24-5"]));

        // What lies outside does not count.
        Assert.Equal(0, Program.Main(["motion", late, SaveMotion("b.bin", 15, change: f => f with { Time = (f.Number + 5) / 30f }), "--frames", "5-19"]));
    }

    /// <summary>The second recording has 60 frames per second.</summary>
    [Fact]
    public void Motion_WholeFramesOfTwoSpeeds()
    {
        var slow = SaveMotion("a.bin", 11);
        var fast = SaveMotion("b.bin", 21, change: f => f with
        {
            Time = f.Number / 60f,
            Models = [f.Models[0] with { Bones = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(f.Number * 0.05f, 5, 0)] }],
        });

        Assert.Equal(2, Program.Main(["motion", slow, fast]));
        Assert.Equal(0, Program.Main(["motion", slow, fast, "--whole"]));
        Assert.Equal(0, Program.Main(["motion-value", fast, "--bone", "数える", "--frames", "2.5"]));
        Assert.Contains("0.2500", _output.ToString());
    }

    [Fact]
    public void Motion_FolderMeansItsFile()
    {
        Directory.CreateDirectory(Path.Combine(_folder.Path, "run1"));
        SaveMotion(@"run1\motion.bin", 20);

        Assert.Equal(0, Program.Main(["motion", Path.Combine(_folder.Path, "run1"), SaveMotion("b.bin", 20)]));
    }

    [Fact]
    public void Motion_WhatCannotBeComparedIsTwo()
    {
        var reference = SaveMotion("a.bin", 20);
        var broken = Path.Combine(_folder.Path, "x.bin");
        File.WriteAllText(broken, "x");

        Assert.Equal(2, Program.Main(["motion", reference, SaveMotion("b.bin", 0)]));
        Assert.Equal(2, Program.Main(["motion", reference, SaveMotion("c.bin", 20, change: f => f with { Models = [] })]));
        Assert.Equal(2, Program.Main(["motion", reference, SaveMotion("d.bin", 15)]));
        Assert.Contains("結果に無いフレームが 5 あります: 15", _output.ToString());
        Assert.Equal(2, Program.Main(["motion", reference, broken]));
        Assert.Equal(2, Program.Main(["motion", reference, reference + "none"]));
        Assert.Equal(2, Program.Main(["motion", reference]));
        Assert.Equal(2, Program.Main(["motion", reference, reference, "--runs", "1", "2"]));
        Assert.DoesNotContain("\n合格", _output.ToString());
    }

    [Fact]
    public void Motion_ComparesTheChosenRuns()
    {
        var path = SaveMotion("twice.bin", 40, change: f => f with { Time = (f.Number % 20) / 30f, Models = f.Number < 20 ? f.Models : [] });

        Assert.Equal(0, Program.Main(["motion", path, path, "--runs", "1", "1"]));
        Assert.Equal(2, Program.Main(["motion", path, path, "--runs", "1", "2"]));
    }

    [Theory]
    [InlineData(0, 0, "合っています")]
    [InlineData(1, 1, "1 フレーム先")]
    [InlineData(-1, 1, "1 フレーム前")]
    [InlineData(0.5f, 1, "0.5 フレーム先")]
    [InlineData(-0.5f, 1, "0.5 フレーム前")]
    public void MotionOffset_TellsHowFarTheValuesAreAhead(float shift, int expected, string text)
    {
        // As in move_basic: the bone stands still before the first and after the last key, and MMD may leave a hidden model alone.
        var path = SaveMotion("a.bin", 30, change: f => f with
        {
            Models = [f.Models[0] with
            {
                Bones = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(Math.Clamp((f.Number is >= 15 and <= 18 ? 14 : f.Number) + shift, 0, 29) * 0.1f, 5, 0)],
                Displayed = f.Number is < 15 or > 18,
            }],
        });
        Assert.Equal(expected, Program.Main(["motion-offset", path, "--bone", "数える"]));
        Assert.Contains(text, _output.ToString());
        Assert.Contains("非表示の間に値が止まっているフレーム: 4", _output.ToString());
    }

    [Fact]
    public void MotionOffset_WithoutAnAnswerIsNoPass()
    {
        var jumping = SaveMotion("a.bin", 20, change: f => f.Number < 10 ? f : f with { Time = (f.Number + 1) / 30f });

        Assert.Equal(1, Program.Main(["motion-offset", jumping, "--bone", "数える"]));
        Assert.Contains("一定ではありません", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-offset", jumping, "--bone", "無い"]));
        Assert.Equal(2, Program.Main(["motion-offset", SaveMotion("b.bin", 1), "--bone", "数える"]));
    }

    [Fact]
    public void MotionInfo_ListsRunsModelsAndGaps()
    {
        var path = SaveMotion("a.bin", 20, change: f => f.Number < 10 ? f : f with { Time = (f.Number + 3) / 30f });

        Assert.Equal(0, Program.Main(["motion-info", path]));
        Assert.Contains("人形.pmx", _output.ToString());
        Assert.Contains("0〜22", _output.ToString());
        Assert.Contains("抜け 3", _output.ToString());
        Assert.Contains("時刻不明 0 件", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-info", path + "none"]));
    }

    [Fact]
    public void MotionValue_ShowsTheBoneInTheFrames()
    {
        Assert.Equal(0, Program.Main(["motion-value", SaveMotion("a.bin", 20), "--bone", "数える", "--frames", "10,12"]));
        Assert.Contains("1.0000", _output.ToString());
        Assert.Contains("1.2000", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-value", SaveMotion("a.bin", 20), "--bone", "数える", "--frames", "99"]));
    }

    [Fact]
    public void MotionCamera_ShowsWhereItStandsAndLooks()
    {
        // From 45 in front of (1, 2, 3), looking along Z with 90 degrees.
        var camera = new MotionCamera(
            Matrix4x4.CreateTranslation(-1, -2, -3), Matrix4x4.CreateTranslation(0, 0, 45), new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 1, 0, 0, -1, 0));
        var path = SaveMotion("a.bin", 3, change: f => f with { Camera = camera });

        Assert.Equal(0, Program.Main(["motion-camera", path, "--frames", "1"]));
        Assert.Equal(0, Program.Main(["motion-camera", path, "--frames", "1", "--distance", "45"]));
        Assert.Contains("見る点 (1.0000 2.0000 3.0000)", _output.ToString());
        Assert.Contains("位置 (1.0000 2.0000 -42.0000)  前 (0.0000 0.0000 1.0000)  上 (0.0000 1.0000 0.0000)  遠近オン 視野角 90.0000度", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-camera", path, "--frames", "9"]));
        Assert.Equal(2, Program.Main(["motion-camera", SaveMotion("b.bin", 3, change: f => f with { Camera = null }), "--frames", "1"]));
    }

    [Fact]
    public void MotionAccessory_ShowsMatrixAndPanel()
    {
        var negi = new MotionAccessoryState("negi.x", 0, 0, true, Matrix4x4.CreateTranslation(1, 2, 3), [1, 2, 3, 0, 0, 0, 1.5f, 0.5f]);
        var path = SaveMotion("a.bin", 3, change: f => f with { Accessories = [negi] });

        Assert.Equal(0, Program.Main(["motion-accessory", path, "--frames", "1"]));
        Assert.Contains("位置 (1.0000 2.0000 3.0000)", _output.ToString());
        Assert.Contains("1.5000 0.5000", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-accessory", path, "--frames", "1", "--accessory", "1"]));
    }

    private string SaveLog(string name, MotionLog log)
    {
        var path = Path.Combine(_folder.Path, name);
        using var file = File.Create(path);
        var writer = new MotionLogWriter(file);
        foreach (var frame in log.Frames)
        {
            writer.Write(frame);
        }

        return path;
    }

    [Fact]
    public void Sway_ComparesWithOurPhysics()
    {
        var pmm = ProjectFiles.PathOf("physics_2");
        var (with, without) = (Path.Combine(_folder.Path, "with.bin"), Path.Combine(_folder.Path, "without.bin"));
        Assert.Equal(0, Program.Main(["motion-project", pmm, PmmFiles.Recording, with, "--physics"]));
        Assert.Equal(0, Program.Main(["motion-project", pmm, PmmFiles.Recording, without]));

        Assert.Equal(0, Program.Main(["sway", pmm, PmmFiles.Recording, with]));
        Assert.Matches(@"巡音ルカ\.pmd: 中央値 1\.000（[0-9]+ ボーン）合格", _output.ToString());
        _output.GetStringBuilder().Clear();
        Assert.Equal(1, Program.Main(["sway", pmm, PmmFiles.Recording, with, without]));
        Assert.Matches(@"0\.000 = 0\.000 / [0-9.]+  \S+", _output.ToString());
        Assert.Contains("不合格", _output.ToString());

        Assert.Equal(2, Program.Main(["sway", Path.Combine(_folder.Path, "none.pmm"), PmmFiles.Recording, with]));
        Assert.Equal(2, Program.Main(["sway", pmm, PmmFiles.Recording]));
        Assert.Equal(2, Program.Main(["motion-project", pmm, "--physics"]));
    }

    [Fact]
    public void MotionProject_WritesTheMotionOfAProject()
    {
        var file = Path.Combine(_folder.Path, "motion.bin");

        Assert.Equal(0, Program.Main(["motion-project", ProjectFiles.PathOf("camera"), PmmFiles.Recording, file]));
        Assert.Equal(351, MotionLog.Read(file).LongestRun().Count);

        var again = Path.Combine(_folder.Path, "again.bin");
        Assert.Equal(0, Program.Main(["motion-project", ProjectFiles.PathOf("camera"), PmmFiles.Recording, again, "--like", file]));
        var (first, second) = (MotionLog.Read(file).LongestRun(), MotionLog.Read(again).LongestRun());
        Assert.Equal(first.Count, second.Count);
        foreach (var (a, b) in first.Zip(second))
        {
            Assert.Equal((a.Time, a.PresentTime, a.Camera, a.Light), (b.Time, b.PresentTime, b.Camera, b.Light));
            Assert.Equal(a.Models[0].Morphs, b.Models[0].Morphs);
            Assert.Equal((a.Models[0].Order, a.Models[0].Displayed, a.Models[0].Model.File), (b.Models[0].Order, b.Models[0].Displayed, b.Models[0].Model.File));
        }

        _output.GetStringBuilder().Clear();
        Assert.Equal(0, Program.Main(["motion", file, again]));

        // One bone without numbers is named, and the difference of another is still shown.
        var damaged = first.Select(f => f.Number != 12 ? f : f with
        {
            Models = [f.Models[0] with { Bones = [f.Models[0].Bones[0] * System.Numerics.Matrix4x4.CreateTranslation(0, 0.25f, 0), new() { M41 = float.NaN }, .. f.Models[0].Bones[2..]] }],
        });
        var recorded = SaveLog("recorded.bin", new MotionLog { Frames = [.. damaged] });
        _output.GetStringBuilder().Clear();
        Assert.Equal(1, Program.Main(["motion", recorded, again]));
        var names = first[0].Models[0].Model.Bones;
        Assert.Contains("計算されていないボーン: 基準 1、結果 0", _output.ToString());
        Assert.Contains($"{names[1]}: フレーム 12 から 1 フレーム", _output.ToString());
        Assert.Matches($@"0\.250000 0\.250000 +12 +初音ミク\.pmd {names[0]}", _output.ToString());
        Assert.Contains("不合格", _output.ToString());
        Assert.Equal(2, Program.Main(["motion-project", Path.Combine(_folder.Path, "none.pmm"), PmmFiles.Recording, again]));
    }
}
