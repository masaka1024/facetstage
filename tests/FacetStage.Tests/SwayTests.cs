using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;

namespace FacetStage.Tests;

/// <summary>How far hair and skirt swing, compared with the recordings of MMD, and the comparison itself.</summary>
public sealed class SwayTests
{
    /// <summary>What MMD did. With physics nearly every recording was made twice, as MMD does not do the same again.</summary>
    internal static MotionLog Recording(string name, string run = "run")
    {
        var file = Path.Combine(TestPaths.Require("motion:" + name), run, "motion.bin");
        Assert.SkipUnless(File.Exists(file), $"{name} の記録がありません。");
        return MotionLog.Read(file);
    }

    public static TheoryData<string> Samples => ["sample1", "sample2", "sample3"];

    [Theory]
    [MemberData(nameof(Samples))]
    public void Sway_MatchesMmd(string name)
    {
        var project = ProjectFiles.Load(name);
        var recording = Recording(name + "_physics");
        var ours = new ProjectMotionLog(project, new ProjectPhysics(project)).Like(recording.LongestRun());

        var result = SwayCompare.Compare(recording, ours, [.. project.Models.Select(m => m.Model.Data)]);

        var text = string.Join('\n', result.Models.Select(m => $"{m.Model}: {m.Median:F3} of {m.Bones.Count} bones, worst "
            + string.Join(", ", m.Worst.Select(b => $"{b.Bone} {b.Ratio:F2} ({b.Reference:F2})"))));
        TestContext.Current.TestOutputHelper!.WriteLine(text);
        Assert.Empty(result.Problems);
        Assert.NotEmpty(result.Models);
        Assert.True(result.Passed, text);
    }

    private static readonly ModelData Rig = Made();

    private static ModelData Made()
    {
        var data = Model(Bone("体", default), Bone("髪１", new(0, 1, 0), 0), Bone("間", new(0, 2, 0), 1), Bone("髪２", new(0, 3, 0), 2), Bone("親なし", default), Bone("飾り", default, 0));
        RigidBody Body(int bone, byte mode) => new("", "", bone, 0, 0, 0, default, default, default, 1, 0, 0, 0, 0, mode);
        data.RigidBodies = [Body(0, 0), Body(1, 1), Body(3, 2), Body(4, 1), Body(-1, 1)];
        return data;
    }

    /// <param name="place">Of a bone, at a frame.</param>
    private static MotionLog Log(Func<int, int, Vector3> place, int frames = 100, float turn = 0)
    {
        var model = new MotionModel(@"C:\a\髪.pmx", [.. Rig.Bones.Select(b => b.Name)], []);
        return new MotionLog
        {
            Frames = [.. Enumerable.Range(0, frames).Select(f =>
            {
                var body = Matrix4x4.CreateRotationZ(turn * f) * Matrix4x4.CreateTranslation(f, 0, 0);
                var bones = Enumerable.Range(0, Rig.Bones.Length).Select(b => Matrix4x4.CreateTranslation(place(b, f)) * (b == 4 ? Matrix4x4.Identity : body)).ToArray();
                return new MotionFrame(f / 30f, f / 30f, null, null, [new MotionModelState(model, 0, 1, true, bones, [])], []);
            })],
        };
    }

    /// <summary>One unit up and down swings with a root mean square of one, seen from the bone that carries it, wherever that goes and turns.</summary>
    [Fact]
    public void Compare_MeasuresFromTheBoneWithoutPhysics()
    {
        static float Side(int f) => f % 2 == 0 ? 1 : -1;
        var reference = Log((bone, f) => bone switch { 1 => new(3 + Side(f), 0, 0), 3 => new(0, 0.5f * Side(f), 0), 4 => new(0, 0, 0.04f * Side(f)), 5 => new(9 * Side(f), 0, 0), _ => default }, turn: 0.1f);
        var actual = Log((bone, f) => bone switch { 1 => new(-7, 1.05f * Side(f), 0), 3 => new(0, 0, 0.25f * Side(f)), _ => default }, turn: 0.1f);

        var result = SwayCompare.Compare(reference, actual, [Rig]);

        Assert.Empty(result.Problems);
        var model = Assert.Single(result.Models);
        Assert.Equal("髪.pmx", model.Model);
        // 親なし swings less than 0.05 in MMD, and 飾り has no body.
        Assert.Equal(["髪２", "髪１"], model.Bones.Select(b => b.Bone));
        Assert.Equal([0.5, 1.05], model.Bones.Select(b => b.Ratio), (a, b) => Math.Abs(a - b) < 0.001);
        Assert.Equal([0.5, 1], model.Bones.Select(b => b.Reference), (a, b) => Math.Abs(a - b) < 0.001);
        Assert.Equal(0.775, model.Median, 0.001);
        Assert.False(model.Passed || result.Passed);
        Assert.True(SwayCompare.Compare(reference, reference, [Rig]).Passed);
    }

    [Theory]
    [InlineData(0.89f, false)]
    [InlineData(0.91f, true)]
    [InlineData(1.09f, true)]
    [InlineData(1.11f, false)]
    [InlineData(float.NaN, false)]
    public void Compare_JudgesTheMedian(float ratio, bool passes)
    {
        MotionLog With(float size) => Log((bone, f) => bone == 1 ? new Vector3(size * MathF.Sin(f), 0, 0) : default);
        Assert.Equal(passes, SwayCompare.Compare(With(1), With(ratio), [Rig]).Passed);
    }

    [Fact]
    public void Compare_NamesWhatIsMissing()
    {
        MotionLog With(int frames) => Log((bone, f) => new Vector3(MathF.Sin(f), 0, 0), frames);
        Assert.NotEmpty(SwayCompare.Compare(With(100), With(100 - SwayCompare.MostLeftOut - 1), [Rig]).Problems);
        Assert.NotEmpty(SwayCompare.Compare(With(5), With(0), [Rig]).Problems);
        Assert.NotEmpty(SwayCompare.Compare(With(0), With(0), [Rig]).Problems);
        Assert.NotEmpty(SwayCompare.Compare(With(9), With(9), []).Problems);
        Assert.NotEmpty(SwayCompare.Compare(With(9), With(9), [Model(Bone("体", default))]).Problems);
        Assert.False(SwayCompare.Compare(With(100), With(100 - SwayCompare.MostLeftOut - 1), [Rig]).Passed);

        // Nothing swings, so nothing is shown.
        var still = SwayCompare.Compare(Log((_, _) => default), Log((_, _) => default), [Rig]);
        Assert.False(still.Passed);
    }

    /// <summary>A recording of MMD goes on for some frames after the last key. What only one of them has does not count, but is said.</summary>
    [Fact]
    public void Compare_LeavesOutAFewFramesAtTheEnd()
    {
        // Behind frame 96 it swings a hundred times as far.
        static MotionLog With(int frames) => Log((bone, f) => bone == 1 ? new Vector3((f < 96 ? 1 : 100) * MathF.Sin(f), 0, 0) : default, frames);
        foreach (var (reference, actual) in new[] { (100, 96), (96, 100) })
        {
            var result = SwayCompare.Compare(With(reference), With(actual), [Rig]);
            Assert.Empty(result.Problems);
            Assert.Equal((4, true), (result.LeftOut, result.Passed));
            Assert.Equal(1, Assert.Single(result.Models).Median, 0.001);
        }

        Assert.Equal(0, SwayCompare.Compare(With(96), With(96), [Rig]).LeftOut);

        // At most a tenth of the longer one, and never more than ten.
        foreach (var (count, most) in new[] { (12, 1), (50, 5), (100, 10), (300, 10) })
        {
            Assert.Empty(SwayCompare.Compare(With(count), With(count - most), [Rig]).Problems);
            Assert.NotEmpty(SwayCompare.Compare(With(count), With(count - most - 1), [Rig]).Problems);
            Assert.NotEmpty(SwayCompare.Compare(With(count - most - 1), With(count), [Rig]).Problems);
        }

        // Of another length and of other times: no beginning of the other one.
        var late = new MotionLog { Frames = [.. With(100).Frames.Skip(4)] };
        Assert.NotEmpty(SwayCompare.Compare(With(100), late, [Rig]).Problems);
        Assert.NotEmpty(SwayCompare.Compare(late, With(100), [Rig]).Problems);
    }
}
