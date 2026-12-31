using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// Two seconds of the work that ends stage 2, with ray-mmd, physics and sound, as whoever makes a film of it. All of it, two minutes, is what tools\whole_film.ps1 writes: that takes minutes and 14 GB.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class WholeFilmTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    /// <summary>Not from the beginning on, with a tone of the music at the frames 300 and 330 on the way.</summary>
    private const int First = 285, Last = 345;

    private static readonly int[] Looked = [285, 286, 300, 330, 345];

    [Fact]
    public void Part_IsTheSameTwice_WithAllPicturesAndTheSoundInTime()
    {
        using var folder = new TempFolder();
        var project = Open();
        var plan = FilmPlan.Of(project) with { First = First, Last = Last };
        Assert.Equal((1280, 720, 30, true, 61), (plan.Width, plan.Height, plan.PerSecond, plan.HasSound, plan.Count));
        var (first, second) = (Write(project, "1.avi"), Write(Open(), "2.avi"));

        AssertSame(first, second, First);
        using (var file = AviReader.Open(File.OpenRead(first)))
        {
            Assert.Equal(file.Video.Rate, 30 * file.Video.Scale);
        }

        var (sound, pictures) = AviSound.Read(first);
        Assert.Equal(plan.Count, pictures);
        Assert.Equal(pictures / 30.0, sound.Seconds, 1 / 30.0);
        var late = WholeFilmChecks.SoundBehindPictures(sound, First, Last);
        Assert.Equal(2, late.Count);
        Assert.All(late, seconds => Assert.InRange(seconds, -0.05, 0.05));

        // Without anything that writes films the same pictures come out.
        using var film = new OutputFilm(first);
        foreach (var (frame, expected) in WholeFilmChecks.Draw(gpu.Gpu, Open(), First, Looked))
        {
            Assert.True(expected.Rgba.AsSpan().SequenceEqual(film.Picture(frame - First).Rgba), $"Frame {frame}: {WholeFilmChecks.Compare(expected, film.Picture(frame - First))}");
        }

        gpu.CheckDebugLayer();

        string Write(Project work, string name) => this.Write(work, plan, Path.Combine(folder.Path, name));
    }

    /// <summary>
    /// From the beginning on, as the first pictures would show it: nothing hangs on what is in new targets, depth buffers, buffers and upload memory. One film of 29 was another one once, and this could
    /// have been why.
    /// </summary>
    [Fact]
    public void Beginning_IsTheSame_WhateverNewMemoryHolds()
    {
        using var folder = new TempFolder();
        var plan = FilmPlan.Of(Open()) with { First = 0, Last = 10 };
        var usual = Write(Open(), plan, Path.Combine(folder.Path, "usual.avi"));
        foreach (var seed in new[] { 1, 2 })
        {
            gpu.Gpu.Garbage = new Random(seed).NextSingle;
            try
            {
                AssertSame(usual, Write(Open(), plan, Path.Combine(folder.Path, $"{seed}.avi")), 0, hasGarbage: true);
            }
            finally
            {
                gpu.Gpu.Garbage = null;
            }
        }

        gpu.CheckDebugLayer();
    }

    private const string Known = "分かっている違い";

    /// <summary>What a failure says has to tell the rare difference that is known from a new one, and the recordings of MMD are not to be deleted.</summary>
    [Fact]
    public void Differences_TellFewPixelsOfOnePictureFromMore()
    {
        using var folder = new TempFolder();
        var (width, height) = (32, 32);
        var usual = Film("usual.avi", (_, _) => false);
        Assert.Contains("絵は同じ", WholeFilmChecks.Differences(usual, Film("same.avi", (_, _) => false), 5));
        var fewPixels = Film("few.avi", (picture, place) => picture == 1 && place is 70 or 71);
        var few = WholeFilmChecks.Differences(usual, fewPixels, 5);
        Assert.Contains("フレーム 6: 違う画素 2 個、(6,2)～(7,2)", few);
        Assert.Contains("確かめるまでは、新しい不具合として扱う", few);
        Assert.Contains(Known, few);

        // With garbage in new memory the few pixels can be just what is looked for.
        var garbage = WholeFilmChecks.Differences(usual, fewPixels, 5, hasGarbage: true);
        Assert.Contains("同じ種でもう一度", garbage);
        Assert.DoesNotContain(Known, garbage);

        AssertNew("two.avi", (_, place) => place == 70);
        AssertNew("many.avi", (picture, _) => picture == 1);
        AssertNew("nine.avi", (picture, place) => picture == 1 && place is >= 64 and < 67 or >= 96 and < 99 or >= 128 and < 131);
        AssertNew("apart.avi", (picture, place) => picture == 1 && place is 70 or 90);

        void AssertNew(string name, Func<int, int, bool> isOther)
        {
            var text = WholeFilmChecks.Differences(usual, Film(name, isOther), 5);
            Assert.Contains("新しい不具合として調べる", text);
            Assert.DoesNotContain(Known, text);
        }

        string Film(string name, Func<int, int, bool> isOther)
        {
            var file = Path.Combine(folder.Path, name);
            using var film = new AviFilm(new FileStream(file, FileMode.CreateNew), width, height, 30, 3, null, 0, null);
            for (var picture = 0; picture < 3; picture++)
            {
                film.Add([.. Enumerable.Range(0, width * height).SelectMany(place => Enumerable.Repeat((byte)(isOther(picture, place) ? 200 : 100), 4))]);
            }

            film.Finish();
            return file;
        }
    }

    /// <summary>Of the first film only the hash is left. The frame that is drawn anew stands for it when it is the same, and only then.</summary>
    [Fact]
    public void Advice_WithoutTheFirstFilm_CountsOnlyWhatIsTheFirst()
    {
        var (usual, rare, broken) = (Picture(_ => false), Picture(place => place is 70 or 71), Picture(place => place > 500));
        Assert.Contains(Known, Advice(usual, rare, usual));
        Assert.Contains("違う画素 2 個", Advice(usual, rare, usual));

        AssertNew(usual, broken, usual);

        // The first is broken, the second or the drawing has the rare difference, or both.
        AssertNew(rare, usual, broken);
        AssertNew(usual, rare, broken);
        AssertNew(rare, rare, broken);
        AssertNew(usual, usual, broken);
        Assert.Contains("比べる物を間違えている", Advice(usual, rare, rare));

        static string Advice(Image drawn, Image second, Image first) => WholeFilmChecks.AdviceWithoutFirst(drawn, second, WholeFilmChecks.HashInAvi(first));

        static void AssertNew(Image drawn, Image second, Image first)
        {
            Assert.Contains("新しい不具合として調べる", Advice(drawn, second, first));
            Assert.DoesNotContain(Known, Advice(drawn, second, first));
        }

        static Image Picture(Func<int, bool> isOther) => new(32, 32, [.. Enumerable.Range(0, 32 * 32).SelectMany(place => new byte[] { isOther(place) ? (byte)200 : (byte)100, 50, 20, 255 })]);
    }

    /// <summary>As the tool hashes the bytes of the film itself.</summary>
    [Fact]
    public void HashInAvi_IsOfTheBytesOfTheFilm() => Assert.Equal(
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([13, 12, 11, 14, 3, 2, 1, 4])), WholeFilmChecks.HashInAvi(new Image(1, 2, [1, 2, 3, 4, 11, 12, 13, 14])));

    [Theory]
    [InlineData(30, 1, true, true)]
    [InlineData(10000000, 333333, false, true)]
    [InlineData(1000000, 33333, false, true)]
    [InlineData(1000000, 33334, false, true)]
    [InlineData(1000000, 33332, false, false)]
    [InlineData(1000000, 33335, false, false)]
    [InlineData(30000, 1001, false, false)]
    [InlineData(25, 1, false, false)]
    [InlineData(60, 1, false, false)]
    [InlineData(0, 0, false, false)]
    public void Thirty_IsExactForFacetStage_AndRoundedForOthers(long rate, long scale, bool isExact, bool isRounded) =>
        Assert.Equal((isExact, isRounded), (WholeFilmChecks.IsThirty(rate, scale, false), WholeFilmChecks.IsThirty(rate, scale, true)));

    [Fact]
    public void MakeEmpty_DeletesOnlyItsOwn()
    {
        using var folder = new TempFolder();
        var recorded = Path.Combine(folder.Path, "image_000300.png");
        File.WriteAllText(recorded, "MMD");
        Assert.Throws<IOException>(() => WholeFilmChecks.MakeEmpty(folder.Path, "image_*.png"));
        Assert.Equal("MMD", File.ReadAllText(recorded));

        var own = Path.Combine(folder.Path, "own");
        WholeFilmChecks.MakeEmpty(own, "image_*.png");
        var (picture, other) = (Path.Combine(own, "image_000300.png"), Path.Combine(own, "note.txt"));
        File.WriteAllText(picture, "before");
        File.WriteAllText(other, "stays");
        WholeFilmChecks.MakeEmpty(own, "image_*.png");
        Assert.False(File.Exists(picture));
        Assert.True(File.Exists(other));
    }

    /// <summary>Byte for byte. The rare difference of a few pixels that is known fails too; what it says then tells how to find out whether it is that one.</summary>
    private static void AssertSame(string first, string second, int start, bool hasGarbage = false)
    {
        // Not by one array each: that is 450 MB.
        if (FirstDifference(first, second) is >= 0 and var place)
        {
            Assert.Fail($"The films differ from byte {place} on. {WholeFilmChecks.Differences(first, second, start, hasGarbage)}");
        }
    }

    private string Write(Project work, FilmPlan plan, string file)
    {
        var result = new FilmExporter { Shaders = shaders.Cache }.Run(gpu.Gpu, work, PlayOptions.Usual, plan, plan.OpenAvi(work, null), file, _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((FilmEnd.Done, plan.Count, file, null), (result.End, result.Pictures, result.File, result.Error));
        return file;
    }

    private static Project Open() => ProjectFiles.Open(TestPaths.Require("check:作品/alicia_ray.pmm"));

    /// <summary>The place of the first byte that is another, also when one file ends there; -1 when they are the same.</summary>
    private static long FirstDifference(string first, string second)
    {
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        var (left, right) = (new byte[1 << 20], new byte[1 << 20]);
        for (long at = 0; ;)
        {
            var (more, other) = (a.ReadAtLeast(left, left.Length, false), b.ReadAtLeast(right, right.Length, false));
            var same = left.AsSpan(0, more).CommonPrefixLength(right.AsSpan(0, other));
            at += same;
            if (same < Math.Max(more, other) || more == 0)
            {
                return more == 0 && other == 0 ? -1 : at;
            }
        }
    }
}
