using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>How many pictures a film has and which, and what its files are, without a graphics card.</summary>
public sealed class FilmPlanTests
{
    private static FilmPlan Plan(int first, int last, int perSecond) => new(first, last, perSecond, 4, 2, HasSound: false, HasAlpha: true);

    /// <summary>The first three are the plan's, the others films of MMD in the recording "film".</summary>
    [Theory]
    [InlineData(0, 150, 30, 151)]
    [InlineData(0, 150, 60, 302)]
    [InlineData(0, 150, 24, 121)]
    [InlineData(0, 60, 60, 122)]
    [InlineData(20, 40, 60, 42)]
    [InlineData(0, 30, 24, 25)]
    [InlineData(10, 10, 30, 1)]
    [InlineData(0, 0, 1, 1)]
    [InlineData(0, 10_000_000, 240, 80_000_008)]
    public void Plan_Counts(int first, int last, int perSecond, int count)
    {
        var plan = Plan(first, last, perSecond);

        Assert.Null(plan.Problem);
        Assert.Equal(count, plan.Count);
        Assert.Equal(first, plan.FrameOf(0));
        Assert.True(plan.FrameOf(count - 1) < last + 1);
        Assert.True(plan.FrameOf(count) >= last + 1);
    }

    [Theory]
    [InlineData(5, 4, 30, 4, 2)]
    [InlineData(-1, 4, 30, 4, 2)]
    [InlineData(0, 10_000_001, 30, 4, 2)]
    [InlineData(0, 4, 0, 4, 2)]
    [InlineData(0, 4, 241, 4, 2)]
    [InlineData(0, 4, 30, 0, 2)]
    [InlineData(0, 4, 30, 4, 16385)]
    public void Plan_OfNoFilm_SaysWhy(int first, int last, int perSecond, int width, int height)
    {
        var problem = new FilmPlan(first, last, perSecond, width, height, false, false).Problem;

        Assert.NotNull(problem);
        Assert.False(FileProblem.IsEnglish(problem));
    }

    /// <summary>The sound is cut by its samples where the frame begins. What MMD does not do: it writes a film from the middle without any sound.</summary>
    [Theory]
    [InlineData(20, 40, 30, 1000)]
    [InlineData(7, 22, 60, 1000)]
    [InlineData(10, 200, 30, 44100)]
    public void Plan_FromTheMiddle_SoundFits(int first, int last, int perSecond, int rate)
    {
        // Every sample is its own number.
        var samples = new byte[rate * 2 * 2];
        for (var i = 0; i < rate * 2; i++)
        {
            BitConverter.TryWriteBytes(samples.AsSpan(i * 2), (short)i);
        }

        using var folder = new TempFolder();
        var (plan, path) = (Plan(first, last, perSecond), Path.Combine(folder.Path, "a.avi"));
        using (var film = new AviFilm(new FileStream(path, FileMode.CreateNew), 4, 2, perSecond, plan.Count, new WavData(1, rate, 16, false, [.. samples]), plan.StartsAt, null))
        {
            for (var i = 0; i < plan.Count; i++)
            {
                film.Add(new byte[4 * 2 * 4]);
            }

            film.Finish();
        }

        var (sound, pictures) = AviSound.Read(path);
        Assert.Equal(plan.Count, pictures);
        var heard = Math.Min((rate * 2) - (int)Math.Round(first * rate / 30.0), (int)((long)plan.Count * rate / perSecond));
        Assert.Equal(heard, sound.Samples.Length / 2);
        for (var i = 0; i < heard; i += 97)
        {
            Assert.Equal((short)((int)Math.Round(first * rate / 30.0) + i), BitConverter.ToInt16(sound.Samples.AsSpan(i * 2, 2)));
        }
    }

    [Fact]
    public void Film_BehindTheSound_HasNone()
    {
        using var memory = new MemoryStream();
        using (var film = new AviFilm(memory, 4, 2, 30, 1, new WavData(1, 1000, 16, false, [.. new byte[200]]), 5, null))
        {
            film.Add(new byte[32]);
            film.Finish();
        }

        Assert.DoesNotContain("auds", System.Text.Encoding.Latin1.GetString(memory.ToArray()));
    }

    /// <summary>Pictures come with the top row first and stand in the file with the bottom one first.</summary>
    [Fact]
    public void AviFilm_TurnsPictures()
    {
        var picture = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        using var memory = new MemoryStream();
        using (var film = new AviFilm(memory, 4, 2, 30, 1, null, 0, null))
        {
            Assert.Throws<ArgumentException>(() => film.Add(picture.AsSpan(1)));
            film.Add(picture);
            film.Finish();
        }

        using var read = AviReader.Open(new MemoryStream(memory.ToArray()));
        Assert.Equal((4, 2, 32, 0u, 30, 1, 1), (read.Video.Width, read.Video.Height, read.Video.BitsPerPixel, read.Video.Compression, read.Video.Rate, read.Video.Scale, read.Count));
        Assert.Equal([.. picture[16..], .. picture[..16]], read.Read(0));
    }

    /// <summary>MMD's physics: up to the picture i, counted from the first of the film, 60 * i / rate steps, rounded up. So 3 and 2 in turn with 24 pictures, as recorded.</summary>
    [Theory]
    [InlineData(24, 0, new[] { 3, 2, 3, 2, 3, 2 })]
    [InlineData(24, 20, new[] { 3, 2, 3, 2, 3, 2 })]
    [InlineData(25, 7, new[] { 3, 2, 3, 2, 2, 3 })]
    [InlineData(30, 0, new[] { 2, 2, 2 })]
    [InlineData(50, 1, new[] { 2, 1, 1, 1, 1, 2 })]
    [InlineData(60, 5, new[] { 1, 1, 1 })]
    [InlineData(120, 0, new[] { 1, 0, 1, 0 })]
    [InlineData(240, 100_001, new[] { 1, 0, 0, 0, 1, 0 })]
    [InlineData(1, 3, new[] { 60, 60 })]
    [InlineData(7, 0, new[] { 9, 9, 8, 9, 8, 9, 8 })]
    public void Physics_HasAsManyStepsAsMmd(int perSecond, int first, int[] steps)
    {
        using var folder = new TempFolder();
        var player = new ProjectPlayer(FilmExportTests.Pendulum(folder)) { PerSecond = perSecond };
        player.Physics.Time = new StepTime();
        var plan = Plan(first, first + 1000, perSecond);
        player.Evaluate(plan.FrameOf(0), playing: true);
        var told = new List<int>();
        for (var (i, before) = (1, player.Physics.Time.Steps); i <= 1000; i++)
        {
            player.Evaluate(plan.FrameOf(i), playing: true);
            told.Add(player.Physics.Time.Steps - before);
            before = player.Physics.Time.Steps;
        }

        Assert.Equal(steps, told.Take(steps.Length));
        var sum = 0;
        Assert.All(told.Index(), t => Assert.Equal(((60 * (t.Index + 1)) + perSecond - 1) / perSecond, sum += t.Item));
    }

    /// <summary>What is kept of the opacity, and how the files are called.</summary>
    [Fact]
    public void Pictures_Numbered()
    {
        using var folder = new TempFolder();
        using (var film = new PngFilm(folder.Path, "踊り", 2, 1))
        {
            film.Add([1, 2, 3, 0, 4, 5, 6, 128]);
            film.Add([9, 9, 9, 255, 9, 9, 9, 255]);
            film.Finish();
        }

        Assert.Equal(["踊り_000001.png", "踊り_000002.png"], Directory.GetFiles(folder.Path).Select(Path.GetFileName).Order());
        var image = ImageLoader.Load(Path.Combine(folder.Path, "踊り_000001.png"));
        Assert.Equal((2, 1), (image.Width, image.Height));
        Assert.Equal([3, 2, 1, 0, 6, 5, 4, 128], image.Rgba);
    }

    /// <summary>A virus scanner holds the picture that was there for a moment; when somebody holds it for good that one stays, and nothing else is left.</summary>
    [Fact]
    public async Task Pictures_OldOneIsHeld_TriesAgain()
    {
        using var folder = new TempFolder();
        var path = folder.Write("a_000001.png", [1]);
        using (var film = new PngFilm(folder.Path, "a", 1, 1))
        {
            var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = Task.Run(() =>
            {
                Thread.Sleep(150);
                held.Dispose();
            }, TestContext.Current.CancellationToken);
            film.Add([1, 2, 3, 4]);
            await release;
        }

        Assert.Equal([3, 2, 1, 4], ImageLoader.Load(path).Rgba);
        var before = File.ReadAllBytes(path);
        using (var film = new PngFilm(folder.Path, "a", 1, 1))
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => film.Add([9, 9, 9, 9]));
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(folder.Path));
    }
}
