using System.Text;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Motions;
using FacetStage.Scene;
using Xunit.Sdk;

namespace FacetStage.Tests;

/// <summary>What the recordings of films, pictures, backgrounds and effects start from, whether those that are there are whole, and how a program reads our own pictures.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed class OutputRecordingTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    public static TheoryData<string> Names => [.. OutputRecipes.All.Select(r => r.Name)];

    private static readonly Lazy<string?> Written = new(() =>
    {
        if (TestPaths.Output is null || !Directory.Exists(Path.Combine(TestPaths.Output, "..", "MMD_記録用")))
        {
            return null;
        }

        var output = TempFolder.UntilTheEnd("output");
        OutputFolders.Write(Folders.ForOutput(output));
        return output;
    });

    private static string All()
    {
        Assert.SkipUnless(Written.Value is not null, "記録用のMMDの写し（testdata.json の output の隣の MMD_記録用）がありません。");
        return Written.Value!;
    }

    private static string Part(string file) => Path.Combine(All(), OutputParts.Folder, file);

    /// <summary>The recordings on this PC. One that MMD has not made yet is skipped with its name; one that is made in part fails.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Recordings_AreComplete(string name) => Assert.Empty(OutputRecordings.Get(name).Problems());

    [Fact]
    public void Missing_IsASkipAndAPartFails()
    {
        Assert.Contains("「capture3」", Skipped(() => OutputRecordings.Get(null, "capture3")));
        Assert.Contains("「capture3」", Skipped(() => OutputRecordings.Get(_folder.Path, "capture3")));
        Copy("capture3");
        Assert.Contains("「capture3」", Skipped(() => OutputRecordings.Get(_folder.Path, "capture3")));
        Assert.Throws<ArgumentException>(() => OutputRecordings.Get(_folder.Path, "capture"));

        // All films of the instructions, made by us as MMD may make them.
        Capture3();
        var films = OutputRecipes.All.Single(r => r.Name == "capture3").Expected.ToList();
        Assert.Empty(Problems("capture3"));
        films.Skip(1).ToList().ForEach(f => File.Delete(Path.Combine(_folder.Path, "capture3", f.Name)));
        Assert.Equal(films.Skip(1).Select(f => f.Name + " がありません"), Problems("capture3"));
        Capture3();

        // Another rate, another size, no film at all.
        Film(films[0].Name, 60, [Grid(1)]);
        Film(films[1].Name, 30, [new Image(160, 270, new byte[160 * 270 * 4])]);
        _folder.Write($@"capture3\{films[2].Name}", [1, 2, 3]);
        var problems = Problems("capture3");
        Assert.Equal(3, problems.Count);
        Assert.Contains("毎秒60枚", problems[0]);
        Assert.Contains("160x", problems[1]);
        Assert.Contains("読めません", problems[2]);
        Capture3();

        // The project was saved over, a part is another.
        _folder.Write(@"capture3\before.pmm", [1]);
        Assert.Contains("before.pmm", Assert.Single(Problems("capture3")));
        Copy("capture3");
        _folder.Write($@"{OutputParts.Folder}\{OutputParts.Bmp}", [1]);
        Assert.Contains(OutputParts.Bmp, Assert.Single(Problems("capture3")));
        Copy("capture3");

        // Left out on purpose, by a name that the instructions have.
        File.Delete(Path.Combine(_folder.Path, "capture3", films[1].Name));
        _folder.Write(@"capture3\省いた物.txt", Encoding.UTF8.GetBytes(films[1].Name + ": できない\r\n"));
        var recording = OutputRecordings.Get(_folder.Path, "capture3");
        Assert.Empty(recording.Problems());
        Assert.Contains("できない", Skipped(() => recording.PathOf(films[1].Name)));
        _folder.Write(@"capture3\省いた物.txt", Encoding.UTF8.GetBytes($"{films[1].Name}: できない\r\nother.avi: ない"));
        Assert.Contains("other.avi", Assert.Single(Problems("capture3")));
        _folder.Write(@"capture3\省いた物.txt", Encoding.UTF8.GetBytes(films[0].Name + ": ある"));
        Assert.Throws<FormatException>(() => OutputRecordings.Get(_folder.Path, "capture3"));
    }

    /// <summary>Films that a hurried person could leave behind: stopped, of the step before, of the wrong range, without what they are about.</summary>
    [Fact]
    public void WrongFilms_AreNoticed()
    {
        Copy("capture3");

        // One picture for five frames, and all the same: that was once taken for a whole recording.
        foreach (var file in OutputRecipes.All.Single(r => r.Name == "capture3").Expected)
        {
            Film(file.Name, 30, [new Image(OutputScenes.Width, OutputScenes.Height, new byte[OutputScenes.Width * OutputScenes.Height * 4])]);
        }

        var problems = Problems("capture3");
        Assert.Equal(4, problems.Count);
        Assert.All(problems, p => Assert.Contains("1枚です（フレーム10から14まで、毎秒30枚なら5枚）", p));
        Assert.Equal([true, false, true, true], problems.Select(p => p.Contains("升目が見つかりません", StringComparison.Ordinal)));
        Assert.All(problems.Skip(1), p => Assert.Contains("capture3_film.avi と同じです", p));
        Capture3();

        // The board shows a grid, but behind it there is none.
        Film("capture3_film.avi", 30, [.. Enumerable.Range(10, 5).Select(i => Board(null, Grid(i)))]);
        Assert.Contains("升目が見つかりません", Assert.Single(Problems("capture3")));

        // The film was left on, or the picture off.
        Capture3();
        Film("capture3_hidden.avi", 30, [.. Enumerable.Range(10, 5).Select(i => Board(Grid(i), null))]);
        Assert.Contains("ないはず", Assert.Single(Problems("capture3")));
        Capture3();
        Film("capture3_with_picture.avi", 30, [.. Enumerable.Range(10, 5).Select(i => Board(Grid(i), null))]);
        Assert.Contains("画像の物ではありません", Assert.Single(Problems("capture3")));

        // Someone looked at it: so it is.
        _folder.Write(@"capture3\確かめた物.txt", Encoding.UTF8.GetBytes("capture3_with_picture.avi: 画像は映らない"));
        Assert.Empty(Problems("capture3"));
        Film("capture3_with_picture.avi", 60, [new Image(160, 270, new byte[160 * 270 * 4])]);
        Assert.Empty(Problems("capture3"));

        // But not one that cannot be read.
        _folder.Write(@"capture3\capture3_with_picture.avi", [1, 2, 3]);
        Assert.Contains("読めません", Assert.Single(Problems("capture3")));
        _folder.Write(@"capture3\確かめた物.txt", Encoding.UTF8.GetBytes("capture4.avi: ない"));
        Assert.Throws<FormatException>(() => OutputRecordings.Get(_folder.Path, "capture3"));
    }

    /// <summary>The recording asks what size MMD gives a picture larger than its window: any answer can be kept.</summary>
    [Fact]
    public void PictureOfAnotherSize_CanBeConfirmed()
    {
        Copy("picture");
        _folder.Write(@"picture\pic_large.bmp", GridPicture.Bmp(White()));
        Assert.Contains("480x270 です（手順は 2560x1440）", Large());
        _folder.Write(@"picture\確かめた物.txt", Encoding.UTF8.GetBytes("pic_large.bmp: 窓の大きさまで"));
        Assert.Null(Large());

        string? Large() => Problems("picture").SingleOrDefault(p => p.StartsWith("pic_large.bmp", StringComparison.Ordinal));
    }

    [Fact]
    public void FilmsWithoutTimeOrSound_AreNoticed()
    {
        Copy("film");
        var plain = White();
        Film("film_24.avi", 24, [.. Enumerable.Repeat(plain, 25)], "film");
        Assert.Contains("時刻の帯", Of("film_24.avi"));
        var withTimes = White();
        foreach (var (x, y) in new[] { (-0.5, 0.94), (0.5, 0.94), (-0.5, 0.84), (0.5, 0.84) })
        {
            Bar(withTimes, x, y, 1667);
        }

        Film("film_24.avi", 24, [.. Enumerable.Repeat(withTimes, 25)], "film");
        Assert.Null(Of("film_24.avi"));
        Film("film_sound.avi", 30, [.. Enumerable.Repeat(withTimes, 61)], "film");
        Assert.Contains("音がありません", Of("film_sound.avi"));

        // Stopped by the person: whatever is there.
        _folder.Write(@"film\film_cancel.avi", [1]);
        Assert.Null(Of("film_cancel.avi"));

        // The recorder began only after the films.
        _folder.Write(@"film\run\done.txt", "failures=0\r\nframes=80\r\n"u8.ToArray());
        Assert.Contains("86 枚", Of(@"run\done.txt"));
        _folder.Write(@"film\run\done.txt", "failures=0\r\nframes=86\r\n"u8.ToArray());
        Assert.Null(Of(@"run\done.txt"));

        string? Of(string file) => Problems("film").SingleOrDefault(p => p.StartsWith(file + ": ", StringComparison.Ordinal));
    }

    /// <summary>A project that MMD saved must hold the models it was made from, and differ from the one before in what the step is about and in nothing else.</summary>
    [Fact]
    public void WrongProjects_AreNoticed()
    {
        Copy("backdrop_mouse");
        var before = PmmFiles.Read(File.ReadAllBytes(Path.Combine(All(), "backdrop_mouse", "before.pmm")));
        var files = OutputRecipes.All.Single(r => r.Name == "backdrop_mouse").Expected.Select(f => f.Name).ToList();
        PmmDocument Film(PmmDocument d, int x, float size) => d with { Settings = d.Settings with { Film = d.Settings.Film with { X = x, Size = size } } };
        PmmDocument Picture(PmmDocument d, int x, float size) => d with { Settings = d.Settings with { Picture = d.Settings.Picture with { X = x, Size = size } } };
        List<PmmDocument> right = [Film(before, 0, 1.5f), Film(before, 0, 2), Film(before, 0, 0.1f)];
        right.Add(Picture(right[2], 0, 0.8f));
        right.Add(Film(right[3], 40, 0.1f));
        right.Add(Picture(right[4], 40, 0.8f));
        SaveAll(right);
        Assert.Empty(Problems("backdrop_mouse"));

        // No drag did anything: that was once taken for a whole recording.
        SaveAll([.. Enumerable.Repeat(before, 6)]);
        Assert.Equal(files, Problems("backdrop_mouse").Select(p => p[..p.IndexOf(':', StringComparison.Ordinal)]));

        // Ctrl instead of Shift; both at once.
        SaveAll([.. right.Take(4), Picture(right[3], 40, 0.8f), Film(Picture(right[3], 40, 0.8f), 10, 0.1f)]);
        var problems = Problems("backdrop_mouse");
        Assert.Contains("after_5.pmm", problems[0]);
        Assert.Contains("変わるはずの所が同じです: 設定 背景AVI。", problems[0]);
        Assert.Contains("変わらないはずの所が変わっています: 設定 背景画像", problems[0]);
        SaveAll([.. right.Take(5), Film(Picture(right[4], 40, 0.8f), 10, 0.1f)]);
        Assert.Contains("変わらないはずの所が変わっています: 設定 背景AVI", Assert.Single(Problems("backdrop_mouse")));

        // Another project was open. What MMD changes by itself is no mistake.
        SaveAll([.. right.Select(d => d with { LightNow = d.LightNow with { Color = new(0.5f, 0.5f, 0.5f) } })]);
        Assert.Empty(Problems("backdrop_mouse"));
        _folder.Write(@"backdrop_mouse\after_6.pmm", File.ReadAllBytes(Path.Combine(All(), "assign", "before.pmm")));
        Assert.Contains("after_6.pmm と、モデルかアクセサリが違います".Replace("after_6", "before", StringComparison.Ordinal), Assert.Single(Problems("backdrop_mouse")));

        void SaveAll(List<PmmDocument> documents)
        {
            foreach (var (file, document) in files.Zip(documents))
            {
                using var stream = File.Create(Path.Combine(_folder.Path, "backdrop_mouse", file));
                Formats.PmmWriter.Write(stream, document);
            }
        }
    }

    [Fact]
    public void WrongAssignments_AreNoticed()
    {
        Copy("assign");
        var (project, emm) = (File.ReadAllBytes(Path.Combine(All(), "assign", "before.pmm")), File.ReadAllText(Path.Combine(All(), "assign", "before.emm"), Encoding.Latin1));
        Save("after", emm);
        Save("after_2", emm + "; red.fx");
        Save("after_3", emm + "; red.fx green.fx");
        Assert.Empty(Seen());

        // The effect did not arrive, and the step after it neither; the project changed by a wrong click.
        Save("after_2", emm);
        Save("after_3", emm);
        _folder.Write(@"assign\after_3.pmm", File.ReadAllBytes(Path.Combine(All(), "emd", "before.pmm")));
        var problems = Seen();
        Assert.Equal(3, problems.Count);
        Assert.Contains("after.emm と同じです", problems[0]);
        Assert.Contains("red.fx が出てきません", problems[0]);
        Assert.Contains("モデルかアクセサリが違います", problems[1]);
        Assert.Contains("red.fx、green.fx が出てきません", problems[2]);

        // What was read from the window is no text of the window.
        Copy("assign_look");
        _folder.Write(@"assign_look\窓_木.txt", "FAILED: 0 windows\r\n"u8.ToArray());
        _folder.Write(@"assign_look\窓_割り当てた.txt", "row box.pmd none\r\n"u8.ToArray());
        problems = [.. Problems("assign_look").Where(p => !p.EndsWith("がありません", StringComparison.Ordinal))];
        Assert.Equal(2, problems.Count);
        Assert.Contains("FAILED", problems[0]);
        Assert.Contains("red.fx が出てきません", problems[1]);

        void Save(string name, string text)
        {
            _folder.Write($@"assign\{name}.pmm", project);
            _folder.Write($@"assign\{name}.emm", Encoding.Latin1.GetBytes(text));
        }

        List<string> Seen() => [.. Problems("assign").Where(p => !p.EndsWith("がありません", StringComparison.Ordinal))];
    }

    /// <summary>What asks for "never before" comes before anything that would spoil it since MMD was started.</summary>
    [Fact]
    public void FreshStarts_ComeWhereTheyAreNeeded()
    {
        var all = OutputRecipes.All;
        Assert.Equal(["film", "backdrop", "picture", "capture3_none"], all.Where(r => r.Start is not null).Select(r => r.Name));
        Assert.Equal(all.Where(r => r.IsArmed), all.Take(1));
        var (hadFilm, hadPicture, hadEffects) = (true, true, true);
        foreach (var recipe in all)
        {
            if (recipe.Start is not null)
            {
                (hadFilm, hadPicture, hadEffects) = (false, false, false);
            }

            Assert.False(recipe.Name is "capture3_none" or "backdrop" && hadFilm, recipe.Name);
            Assert.False(recipe.Name is "backdrop" && hadPicture, recipe.Name);
            Assert.False(recipe.Name is "emd_beside" or "backdrop" && hadEffects, recipe.Name);
            foreach (var file in recipe.Steps.Where(s => s.Opens is not null).Select(s => Path.Combine(All(), recipe.Name, s.Opens + ".pmm")))
            {
                var settings = PmmFiles.Read(File.ReadAllBytes(file)).Settings;

                // One without assignments must not come after one that has some, or MME might have kept them.
                var hasEffects = File.Exists(Path.ChangeExtension(file, ".emm"));
                Assert.True(hasEffects || !hadEffects, file);
                (hadFilm, hadPicture, hadEffects) = (hadFilm || settings.Film.File.Text.Length > 0, hadPicture || settings.Picture.File.Text.Length > 0, hadEffects || hasEffects);
            }

            hadFilm |= recipe.Name == "backdrop";
        }

        var text = File.ReadAllText(Path.Combine(All(), "一覧.md"));
        Assert.Contains("MMDの起動 4 回", text);
        Assert.All(all, r => Assert.Equal(r.Start is not null, File.ReadAllText(Path.Combine(All(), r.Name, "手順.md")).Contains("**MMDを起動し直す記録。**", StringComparison.Ordinal)));
    }

    /// <summary>Each question of the plan is asked in some step, and the file named there is made by that step or stands in the notes.</summary>
    [Fact]
    public void Questions_AreAllAsked()
    {
        var answers = OutputRecipes.All.SelectMany(r => r.Steps.SelectMany(s => s.Answers.Select(a => (r.Name, Step: s, a.Question, a.Look)))).ToList();
        Assert.Empty(answers.Select(a => a.Question).Except(OutputRecipes.Questions.Keys));
        Assert.Empty(OutputRecipes.Questions.Keys.Except(answers.Select(a => a.Question)));
        Assert.All(answers.Where(a => a.Question != "emd5"), a => Assert.True(a.Step.Files.Any(f => a.Look.Contains(f.Name, StringComparison.Ordinal)), $"{a.Name}: {a.Look}"));

        var all = OutputRecipes.All;
        Assert.Equal(all.Length, all.Select(r => r.Name).Distinct().Count());
        Assert.Equal(["film", "backdrop", "assign_look"], all.TakeWhile(r => r.IsTrial).Select(r => r.Name));
        Assert.Equal(3, all.Count(r => r.IsTrial));
        Assert.All(all, r => Assert.Equal(r.Expected.Count(), r.Expected.Select(f => f.Name).Distinct().Count()));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Before_IsAProjectToStartFrom(string name)
    {
        var folder = Path.Combine(All(), name);
        var text = File.ReadAllText(Path.Combine(folder, "手順.md"));
        Assert.DoesNotContain('\r', text);
        foreach (var file in Directory.GetFiles(folder, "before*.pmm"))
        {
            Assert.Contains($"`{Path.GetFileName(file)}` を開く", text);
            var document = PmmFiles.Read(File.ReadAllBytes(file));
            Assert.Empty(document.Warnings);
            Assert.Empty(PmmCheck.Problems(document));
            Assert.All(document.Models.Select(m => m.File).Concat(document.Accessories.Select(a => a.File)), f => Assert.True(File.Exists(f), f));
            Assert.All(new[] { document.Settings.Film.File, document.Settings.Picture.File }.Select(f => f.Text).Where(f => f.Length > 0), f => Assert.True(File.Exists(f), f));
            var project = ProjectFiles.Open(file);
            Assert.Empty(project.Warnings.Where(w => !w.Contains("背景", StringComparison.Ordinal) && !w.Contains("取り込み", StringComparison.Ordinal)));

            var emm = Path.ChangeExtension(file, ".emm");
            if (File.Exists(emm))
            {
                using var stream = File.OpenRead(emm);
                var data = EmmReader.Read(stream);
                Assert.Empty(data.Warnings);
                var files = data.Objects.Select(o => o.File).Concat(data.Tabs.SelectMany(t => t.Entries.Append(t.Default)).Select(e => e?.File));
                Assert.All(files.Where(f => !string.IsNullOrEmpty(f)), f => Assert.True(File.Exists(Path.Combine(Folders.ForOutput(folder).Mmd, f!)), f));
            }
        }
    }

    [Fact]
    public void WrittenTwice_IsTheSame()
    {
        var first = Read();
        OutputFolders.Write(Folders.ForOutput(All()));
        Assert.Equal(first, Read());

        static Dictionary<string, string> Read() =>
            Directory.EnumerateFiles(All(), "*", SearchOption.AllDirectories).ToDictionary(f => f, f => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
    }

    [Theory]
    [InlineData("film", @"run\motion.bin")]
    [InlineData("emd", @"モデル\only_emd.emd")]
    [InlineData("backdrop", "観察.md")]
    public void Recorded_IsNotTouched(string name, string file)
    {
        _ = All();
        var folders = Folders.ForOutput(_folder.Path);
        OutputFolders.Write(folders);
        var steps = Path.Combine(_folder.Path, name, "手順.md");
        _folder.Write($@"{name}\{file}", [1]);
        File.WriteAllText(steps, "old");

        Assert.Equal([name], OutputFolders.Write(folders).Where(d => !d.IsWritten).Select(d => d.Recipe.Name));
        Assert.Equal("old", File.ReadAllText(steps));

        // What it was recorded with stays as well.
        File.WriteAllBytes(Path.Combine(_folder.Path, OutputParts.Folder, OutputParts.Bmp), [3]);
        Assert.Contains(name, Assert.Throws<IOException>(() => OutputFolders.Write(folders)).Message);
    }

    [Fact]
    public void Before_IsRestoredOnDemand()
    {
        _ = All();
        string[] restore = ["output", "--before", "emd", _folder.Path];
        Assert.NotEqual(0, Motions.Program.Main(restore));
        Assert.Equal(0, Motions.Program.Main(["output", _folder.Path]));
        var files = new[] { "before.pmm", "before.emm", @"モデル\only_fx.fx" }.Select(f => Path.Combine(_folder.Path, "emd", f)).ToList();
        var bytes = files.Select(File.ReadAllBytes).ToList();
        files.ForEach(f => File.WriteAllBytes(f, [1]));

        Assert.Equal(0, Motions.Program.Main(restore));
        Assert.Equal(bytes, files.Select(File.ReadAllBytes));

        // Made from other projects than those written now.
        File.WriteAllText(Path.Combine(_folder.Path, "emd", "手順.md"), "old");
        File.WriteAllBytes(files[0], [1]);
        Assert.NotEqual(0, Motions.Program.Main(restore));
        Assert.Equal([1], File.ReadAllBytes(files[0]));
    }

    /// <summary>What the list says about our own films is what their files say, and each picture carries its number.</summary>
    [Fact]
    public void Films_AreAsTheListSays()
    {
        foreach (var film in OutputParts.Films)
        {
            using var file = new OutputFilm(Part(film.File));
            Assert.Equal((film.Width, film.Height, film.Count, film.Rate), (file.Video.Width, file.Video.Height, file.Count, file.Video.Rate / file.Video.Scale));
            Assert.Equal(film.Bits == 0, file.Video.Compression != 0);
            Assert.True(film.Bits == 0 || film.Bits == file.Video.BitsPerPixel);
            // In this order, so that pictures made from others are asked for backwards as well.
            foreach (var number in new[] { film.Count - 1, 0, 5, film.Count / 2 })
            {
                AssertPlace(new(0, 0, film.Width, film.Height, number), GridReader.Find(file.Picture(number)), 0.75);
            }
        }

        var (sound, _) = AviSound.Read(Part(OutputParts.Film24.File));
        Assert.True(sound.Samples.Length > 0);
        Assert.True(OutputParts.FilmShort.Seconds < OutputScenes.Last / 30.0);
        Assert.All(OutputParts.Films.Where(f => f.Rate != 30), f => Assert.True(f.Seconds > OutputScenes.Last / 30.0));
        using var clear = new OutputFilm(Part(OutputParts.Film32.File));
        Assert.Equal([0, 128, 255], clear.Picture(0).Rgba.Where((_, i) => i % 4 == 3).Distinct().Order().Select(a => (int)a));
    }

    [Fact]
    public void Pictures_AreAsTheListSays()
    {
        AssertPlace(new(0, 0, OutputParts.BmpWidth, OutputParts.BmpHeight, OutputParts.BmpNumber), GridReader.Find(ImageLoader.Load(Part(OutputParts.Bmp))), 0.01);
        AssertPlace(new(0, 0, OutputParts.JpegWidth, OutputParts.JpegHeight, OutputParts.JpegNumber), GridReader.Find(ImageLoader.Load(Part(OutputParts.JpegPicture))), 0.5);
        var png = ImageLoader.Load(Part(OutputParts.Png));
        AssertPlace(new(0, 0, OutputParts.PngWidth, OutputParts.PngHeight, OutputParts.PngNumber), GridReader.Find(png), 0.01);
        Assert.Equal([0, 128, 255], png.Rgba.Where((_, i) => i % 4 == 3).Distinct().Order().Select(a => (int)a));

        // Hardly any loss: other programs must be able to read it as well as the grid.
        var (drawn, jpeg) = (GridPicture.Draw(OutputParts.JpegWidth, OutputParts.JpegHeight, OutputParts.JpegNumber), ImageLoader.Load(Part(OutputParts.JpegPicture)));
        Assert.True(drawn.Rgba.Zip(jpeg.Rgba, (a, b) => Math.Abs(a - b)).Average() < 1.5);
    }

    /// <summary>As the background may come out of MMD: scaled, moved, cut off at the edges, turned over, with something in front.</summary>
    [Theory]
    [InlineData(0, 0, 480, 270)]
    [InlineData(120, 67.5, 240, 135)]
    [InlineData(-240, -135, 960, 540)]
    [InlineData(100, 60, 480, 270)]
    [InlineData(-50, -30, 480, 270)]
    [InlineData(33.3, 12.7, 311, 170)]
    [InlineData(0, 270, 480, -270)]
    [InlineData(480, 0, -480, 270)]
    [InlineData(80, 0, 320, 270)]
    public void Grid_IsFound(double left, double top, double width, double height)
    {
        var grid = GridPicture.Draw(320, 180, 137);
        var image = Placed(grid, left, top, width, height);
        var isCodeSeen = new[] { 0.25, 0.75 }.All(x => left + (x * width) is >= 0 and <= 480) && GridPicture.CodeRows.Any(r => top + ((r + 0.5) / 6 * height) is >= 0 and < 270);
        AssertPlace(new(left, top, width, height, isCodeSeen ? 137 : null), GridReader.Find(image), 1.5);
    }

    [Fact]
    public void Grid_IsFoundInAPartAndNotWhereThereIsNone()
    {
        // The board of "capture3" shows another picture than the background behind it.
        var image = Placed(GridPicture.Draw(320, 180, 7), 0, 0, 480, 270);
        var inner = Placed(GridPicture.Draw(320, 180, 6), 0, 0, 160, 120);
        for (var y = 0; y < 120; y++)
        {
            inner.Rgba.AsSpan(y * 480 * 4, 160 * 4).CopyTo(image.Rgba.AsSpan((((y + 60) * 480) + 170) * 4));
        }

        AssertPlace(new(170, 60, 160, 120, 6), GridReader.Find(image, (170, 60, 160, 120)), 1);
        AssertPlace(new(0, 0, 480, 270, 7), GridReader.Find(image, without: (170, 60, 160, 120)), 1);
        Assert.Null(GridReader.Find(new Image(480, 270, [.. Enumerable.Repeat((byte)255, 480 * 270 * 4)])));
    }

    [Fact]
    public void Times_AreRead()
    {
        var image = new Image(480, 270, [.. Enumerable.Repeat((byte)255, 480 * 270 * 4)]);
        Assert.Equal((null, null, null, null), TimeReader.Read(image));
        Bar(-0.5, 0.94, 20000);
        Bar(0.5, 0.94, -133333);
        Bar(0.5, 0.84, 1667);
        Assert.Equal((2.0, -1.33333, null, 0.01667), TimeReader.Read(image));

        void Bar(double x, double y, int value) => OutputRecordingTests.Bar(image, x, y, value);
    }

    /// <summary>A mistake in an effect would only show in MMD, during the recording.</summary>
    [Fact]
    public void Effects_Compile()
    {
        using var files = new FxFiles();
        var effects = Directory.GetFiles(Path.Combine(All(), OutputParts.Folder), "*.fx").Concat(Directory.GetFiles(Path.Combine(All(), "emd"), "*.fx", SearchOption.AllDirectories)).ToList();
        Assert.All(OutputParts.TimeCodes.Concat(OutputParts.Tabs).Append("own_target"), name => Assert.Contains(Part(name + ".fx"), effects));
        foreach (var file in effects)
        {
            var effect = FxEffect.Load(file);
            Assert.Empty(effect.Warnings);
            foreach (var pass in effect.Techniques.SelectMany(t => t.Passes))
            {
                PassBridge.Compile(effect, pass, files.Cache, EffectCompiler.Default, TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>What the instructions say about the needle, by our own interpolation.</summary>
    [Fact]
    public void Needle_ShowsHalfFrames()
    {
        var document = PmmFiles.Read(File.ReadAllBytes(Path.Combine(All(), "film", "before.pmm")));
        var model = document.Models.Single(m => Path.GetFileName(m.File) == OutputParts.Pointer);
        var keys = model.Bones[model.BoneNames.IndexOf(OutputParts.Needle)];
        Assert.Equal([(0, 0f), (OutputScenes.Last, OutputScenes.Last * OutputParts.PointerStep)], keys.Select(k => (k.Frame, k.Move.X)));
        Assert.All(keys.Last().Interpolation.Chunk(4), c => Assert.Equal((c[0], c[2]), (c[1], c[3])));
        var picture = PmmFiles.Read(File.ReadAllBytes(Path.Combine(All(), "picture", "before.pmm")));
        Assert.Equal(OutputScenes.PictureFrame, picture.Settings.CurrentFrame);
        Assert.Equal(OutputScenes.UnregisteredFrame * OutputParts.PointerStep, picture.Models.Last().Now.Bones[model.BoneNames.IndexOf(OutputParts.Needle)].Move.X, 3);
    }

    /// <summary>As timecode.fxsub draws it.</summary>
    private static void Bar(Image image, double x, double y, int value)
    {
        for (var py = (int)((1 - y - 0.04) / 2 * 270) + 1; py < (int)((1 - y + 0.04) / 2 * 270); py++)
        {
            for (var px = 0; px < 480; px++)
            {
                var field = (int)Math.Floor((((px + 0.5) / 240) - 1 - x + 0.45) / 0.9 * 24);
                if (field is >= 0 and < 24)
                {
                    var isSet = field == 1 ? value < 0 : (Math.Abs(value) >> (22 - Math.Clamp(field, 2, 22)) & 1) != 0;
                    byte[] color = field == 0 ? [255, 0, 255] : field == 23 ? [0, 255, 0] : isSet ? [255, 255, 255] : [0, 0, 0];
                    color.CopyTo(image.Rgba, ((py * 480) + px) * 4);
                }
            }
        }
    }

    private static Image White() => new(OutputScenes.Width, OutputScenes.Height, [.. Enumerable.Repeat((byte)255, OutputScenes.Width * OutputScenes.Height * 4)]);

    /// <summary>The whole picture as background.</summary>
    private static Image Grid(int number) => Placed(GridPicture.Draw(320, 180, number), 0, 0, OutputScenes.Width, OutputScenes.Height);

    /// <summary>As the board of "capture3" stands before the background: white where there is nothing.</summary>
    private static Image Board(Image? behind, Image? on)
    {
        var image = behind ?? White();
        for (var y = 57; y < 191; y++)
        {
            for (var x = 173; x < 307; x++)
            {
                (on is null ? [200, 200, 200, 255] : on.Rgba.AsSpan(((y * on.Width) + x) * 4, 4)).CopyTo(image.Rgba.AsSpan(((y * image.Width) + x) * 4));
            }
        }

        return image;
    }

    private void Capture3()
    {
        Copy("capture3");
        int[] frames = [10, 11, 12, 13, 14];
        Film("capture3_film.avi", 30, [.. frames.Select(i => Board(Grid(i), Grid(i)))]);
        Film("capture3_hidden.avi", 30, [.. frames.Select(i => Board(null, null))]);
        Film("capture3_with_picture.avi", 30, [.. frames.Select(i => Board(Grid(OutputParts.BmpNumber), null))]);
        Film("capture1_film.avi", 30, [.. frames.Select(i => Board(Grid(i), null))]);
    }

    /// <summary>As MMD writes one without compression.</summary>
    private void Film(string name, int rate, Image[] pictures, string recording = "capture3")
    {
        var path = Path.Combine(_folder.Path, recording, name);
        using var writer = new AviWriter(File.Create(path), AviVideo.Uncompressed(pictures[0].Width, pictures[0].Height, 32, rate, 1), null, pictures.Length);
        foreach (var picture in pictures)
        {
            writer.Add(GridPicture.AsDib(picture, 32), true);
        }

        writer.Finish();
    }

    private List<string> Problems(string name) => OutputRecordings.Get(_folder.Path, name).Problems();

    /// <summary>Between the pixels mixed, as a graphics card draws it.</summary>
    private static Image Placed(Image grid, double left, double top, double width, double height)
    {
        var result = new Image(480, 270, [.. Enumerable.Repeat((byte)255, 480 * 270 * 4)]);
        for (var y = 0; y < 270; y++)
        {
            for (var x = 0; x < 480; x++)
            {
                var (u, v) = ((x + 0.5 - left) / width, (y + 0.5 - top) / height);
                if (u is < 0 or >= 1 || v is < 0 or >= 1)
                {
                    continue;
                }

                var (px, py) = (Math.Clamp((u * grid.Width) - 0.5, 0, grid.Width - 1), Math.Clamp((v * grid.Height) - 0.5, 0, grid.Height - 1));
                var (x0, y0) = ((int)px, (int)py);
                var (x1, y1) = (Math.Min(x0 + 1, grid.Width - 1), Math.Min(y0 + 1, grid.Height - 1));
                for (var c = 0; c < 3; c++)
                {
                    double At(int ax, int ay) => grid.Rgba[(((ay * grid.Width) + ax) * 4) + c];
                    var (fx, fy) = (px - x0, py - y0);
                    result.Rgba[(((y * 480) + x) * 4) + c] = (byte)Math.Round((((At(x0, y0) * (1 - fx)) + (At(x1, y0) * fx)) * (1 - fy)) + (((At(x0, y1) * (1 - fx)) + (At(x1, y1) * fx)) * fy));
                }
            }
        }

        return result;
    }

    private static void AssertPlace(GridPlace expected, GridPlace? actual, double tolerance)
    {
        Assert.True(actual is not null, "No grid.");
        Assert.True(
            new[] { actual.Left - expected.Left, actual.Top - expected.Top, actual.Width - expected.Width, actual.Height - expected.Height }.All(d => Math.Abs(d) <= tolerance),
            $"{actual} instead of {expected}");
        Assert.Equal(expected.Number, actual.Number);
    }

    /// <summary>What a recording starts from, and the parts, into the folder of this test.</summary>
    private void Copy(string name)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(All(), name)).Concat(Directory.GetFiles(Path.Combine(All(), OutputParts.Folder))))
        {
            _folder.Write(Path.GetRelativePath(All(), file), File.ReadAllBytes(file));
        }
    }

    /// <summary>Not Record.Exception, which lets a skip through.</summary>
    private static string Skipped(Func<object> get)
    {
        try
        {
            _ = get();
        }
        catch (SkipException skip)
        {
            return skip.Message;
        }

        throw new InvalidOperationException("Not skipped.");
    }
}
