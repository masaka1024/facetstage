using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>Films of the project "film" against those that MMD has written of it: the pictures, how far the pendulum swings, what effects are told, the sound.</summary>
[Collection(GpuCollection.Name)]
public sealed class FilmRecordingTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    /// <summary>The bars that say the time are up there; they are read, not compared, as the first ELAPSEDTIME of MMD comes from a clock.</summary>
    private const int Bars = 27;

    /// <summary>The pendulum is the first model; these two of its bones swing, the second one because it hangs on the first.</summary>
    private const int Weight = 2;

    /// <summary>Limits of all pictures with MMD's own look, of 255.</summary>
    private const double MostMean = 2, MostBlock = 12;

    /// <param name="Bones">For each picture and each model.</param>
    private sealed record Written(OutputFile Recipe, string File, List<Matrix4x4[][]> Bones, ModelData[] Models);

    private Written Write(OutputRecording recording, string name, TempFolder folder)
    {
        var recipe = OutputRecipes.All.Single(r => r.Name == OutputRecipes.Film).Expected.Single(f => f.Name == name);
        var project = ProjectFiles.Open(recording.PathOf("before.pmm"));
        var settings = project.Document.Settings with { ShowsAxes = name == "film_axes.avi", HasBlackBackground = name == "film_black.avi" };
        project = project.With(project.Document with { Settings = settings });
        var plan = new FilmPlan(recipe.First, recipe.Last, recipe.Rate, 480, 270, true, true);
        var bones = new List<Matrix4x4[][]>();
        var exporter = new FilmExporter { Shaders = shaders.Cache, Drawing = (_, _) => bones.Add([.. project.Models.Select(m => m.Model.Worlds.ToArray())]) };
        var file = Path.Combine(folder.Path, name);

        var result = exporter.Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), file, _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal((FilmEnd.Done, plan.Count, null), (result.End, result.Pictures, result.Error));
        Assert.Empty(result.Warnings);
        return new Written(recipe, file, bones, [.. project.Models.Select(m => m.Model.Data)]);
    }

    /// <summary>The greatest differences of all pictures. The mean is only over what either film shows of the models and lines, as the empty rest would hide much.</summary>
    private static (double Mean, double Block) Compare(OutputFilm theirs, OutputFilm ours)
    {
        Assert.Equal(theirs.Count, ours.Count);
        var (mean, block) = (0.0, 0.0);
        for (var i = 0; i < theirs.Count; i++)
        {
            var (a, b) = (Below(theirs.Picture(i)), Below(ours.Picture(i)));
            var mask = Enumerable.Range(0, a.Width * a.Height).Select(p => a.Rgba[(p * 4) + 3] > 0 || b.Rgba[(p * 4) + 3] > 0).ToArray();
            var result = ImageCompare.Compare(a, b, mask);
            Assert.True(result.MaskPixels > 500);
            (mean, block) = (Math.Max(mean, result.MaskedMean), Math.Max(block, result.WorstBlock));
        }

        return (mean, block);

        static Image Below(Image image) => new(image.Width, image.Height - Bars, image.Rgba[(image.Width * Bars * 4)..]);
    }

    /// <summary>Pictures, times and, where the log of MMD has the whole film, the bones.</summary>
    /// <param name="run">So many frames has its run in the log; that of a film from the middle has one more before it. 0 for the short films, whose last frame there is not the one that was drawn.</param>
    [Theory]
    [InlineData("film_30.avi", 61)]
    [InlineData("film_60.avi", 122)]
    [InlineData("film_24.avi", 25)]
    [InlineData("film_30_mid.avi", 22)]
    [InlineData("film_60_mid.avi", 43)]
    [InlineData("film_first.avi", 0)]
    [InlineData("film_one.avi", 0)]
    [InlineData("film_black.avi", 0)]
    [InlineData("film_info.avi", 0)]
    [InlineData("film_axes.avi", 0)]
    [InlineData("film_bones.avi", 0)]
    public void Film_MatchesMmd(string name, int run)
    {
        var recording = OutputRecordings.Get(OutputRecipes.Film);
        using var folder = new TempFolder();
        var written = Write(recording, name, folder);
        using var theirs = recording.Film(name);
        using var ours = new OutputFilm(written.File);

        var (mean, block) = Compare(theirs, ours);
        TestContext.Current.TestOutputHelper!.WriteLine($"mean {mean:F3}, worst block {block:F2}");
        Assert.InRange(mean, 0, MostMean);
        Assert.InRange(block, 0, MostBlock);
        CheckTimes(written, ours);
        if (run > 0)
        {
            var (still, turn, sway) = CompareBones(recording, written, run);
            Assert.InRange(still, 0, 0.001);
            Assert.InRange(turn, 0, 0.001);
            Assert.InRange(sway, 0.9, 1.1);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>The whole song of 1.5 seconds and no silence after it, in the bytes of MMD.</summary>
    [Fact]
    public void Film_HasTheSoundOfMmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Film);
        using var folder = new TempFolder();

        var (theirs, count) = AviSound.Read(recording.PathOf("film_sound.avi"));
        var (ours, pictures) = AviSound.Read(Write(recording, "film_sound.avi", folder).File);

        Assert.Equal((count, theirs.SampleRate, theirs.Channels), (pictures, ours.SampleRate, ours.Channels));
        Assert.True(theirs.Samples.AsSpan().SequenceEqual(ours.Samples.AsSpan()));
    }

    /// <summary>As MMD's, except the first ELAPSEDTIME of what does not ask for SyncInEditMode: there it is the time between two pictures.</summary>
    private static void CheckTimes(Written written, OutputFilm film)
    {
        var rate = written.Recipe.Rate;
        for (var i = 0; i < film.Count; i++)
        {
            var (time, elapsed, timeSync, elapsedSync) = TimeReader.Read(film.Picture(i));
            var expected = MmdOutput.FrameOf(written.Recipe.First, i, rate) / 30;
            Assert.Equal(expected, time!.Value, 0.0001);
            Assert.Equal(expected, timeSync!.Value, 0.0001);
            Assert.Equal(1.0 / rate, elapsed!.Value, 0.00001);
            Assert.Equal(i == 0 ? 0 : 1.0 / rate, elapsedSync!.Value, 0.00001);
        }
    }

    /// <returns>How far the bones without physics are away at most, how much the sine of the angle of the weight differs at most, and how far it swings compared with MMD, as <see cref="SwayCompare"/> has it.</returns>
    private static (double Still, double Turn, double Sway) CompareBones(OutputRecording recording, Written written, int run)
    {
        var start = written.Recipe.First / 30f;
        var recorded = MotionLog.Read(recording.PathOf(@"run\motion.bin")).Runs().First(r => r.Count == run && Math.Abs(r[run - written.Bones.Count].Time - start) < 0.001f);
        var reference = recorded.Skip(run - written.Bones.Count).ToList();
        var actual = reference.Index().Select(f => f.Item with { Models = [.. f.Item.Models.Index().Select(m => m.Item with { Bones = written.Bones[f.Index][m.Index] })] }).ToList();
        var (still, turn) = (0.0, 0.0);
        foreach (var (a, b) in reference.Zip(actual))
        {
            Assert.Equal(["pendulum.pmd", "pointer.pmx"], a.Models.Select(m => Path.GetFileName(m.Model.File)));
            turn = Math.Max(turn, Math.Abs(a.Models[0].Bones[Weight].M12 - b.Models[0].Bones[Weight].M12));
            var bones = a.Models[0].Bones[..Weight].Zip(b.Models[0].Bones[..Weight]).Concat(a.Models[1].Bones.Zip(b.Models[1].Bones));
            still = bones.Aggregate(still, (most, pair) => Math.Max(most, Vector3.Distance(pair.First.Translation, pair.Second.Translation)));
        }

        var result = SwayCompare.Compare(new MotionLog { Frames = [.. reference] }, new MotionLog { Frames = [.. actual] }, written.Models);
        Assert.Empty(result.Problems);
        var sway = Assert.Single(result.Models);
        TestContext.Current.TestOutputHelper!.WriteLine($"still bones {still:F6}, sine of the weight {turn:F5}, sway {sway.Median:F4} of {sway.Bones.Count} bones");
        return (still, turn, sway.Median);
    }
}
