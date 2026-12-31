using System.Diagnostics;
using System.Runtime.InteropServices;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>Reading the films that stand behind a scene, with the codecs of Windows and with none.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed class BackdropFilmTests(FilmShaders shaders) : IClassFixture<FilmShaders>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static string Part(string name)
    {
        Assert.SkipWhen(OutputRecordings.Folder is null, "出力の記録がありません。");
        return Path.GetFullPath(Path.Combine(OutputRecordings.Folder!, OutputParts.Folder, name));
    }

    /// <summary>All films that MMD has written over a film with 24, 30 or 60 pictures a second. Of the one with 30 it shows the one before now and then, which is not copied.</summary>
    [Fact]
    public void Film_PictureAt_MatchesMmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.BackdropTime);
        var compared = 0;
        foreach (var file in OutputRecipes.All.Single(r => r.Name == OutputRecipes.BackdropTime).Expected.Where(f => f.Kind == ".avi" && !f.IsFree))
        {
            var part = file.Name.Contains("_24", StringComparison.Ordinal) ? OutputParts.Film24 : file.Name.Contains("_60", StringComparison.Ordinal) ? OutputParts.Film60 : OutputParts.FilmShort;
            using var film = BackdropFilm.Open(Part(part.File));
            Assert.Equal((part.Width, part.Height, part.Count), (film.Width, film.Height, film.Count));
            using var theirs = recording.Film(file.Name);

            // To look for the grid takes long.
            for (var i = 0; i < theirs.Count; i += 5)
            {
                var ours = film.PictureAt(MmdOutput.FrameOf(file.First, i, file.Rate) / 30);
                Assert.InRange(ours - GridReader.Find(theirs.Picture(i))!.Number!.Value, 0, part.Rate == 30 ? 1 : 0);
                Assert.Equal(ours, MmdOutput.PictureAt(MmdOutput.FrameOf(file.First, i, file.Rate) / 30, part.Rate, part.Count));
                compared++;
            }
        }

        Assert.True(compared > 80);
    }

    /// <summary>As it is done before a film comes into a project: opened, read and closed on another thread, with a codec and without.</summary>
    [Fact]
    public async Task Film_IsLookedAt_BeforeItIsLoaded()
    {
        foreach (var part in OutputParts.Films)
        {
            var file = Part(part.File);
            Assert.Equal(new BackdropSize(part.Width, part.Height), await Task.Run(() => BackdropEditing.Look(file, isFilm: true), TestContext.Current.CancellationToken));
        }

        // With a codec that Windows does not have.
        using var folder = new TempFolder();
        var bytes = File.ReadAllBytes(Part(OutputParts.FilmVideo1.File));
        var (from, at) = (0, 0);
        while ((at = bytes.AsSpan(from).IndexOf("CRAM"u8)) >= 0 || (at = bytes.AsSpan(from).IndexOf("msvc"u8)) >= 0)
        {
            "ZZZZ"u8.CopyTo(bytes.AsSpan(from + at));
            from += at + 4;
        }

        var unknown = folder.Write("z.avi", bytes);
        await Assert.ThrowsAsync<CodecException>(() => Task.Run(() => BackdropEditing.Look(unknown, isFilm: true)));
        File.Delete(unknown);
    }

    /// <summary>Rates as films have them: some programs write the time of one picture in ten millionths of a second, and others something close to it.</summary>
    [Fact]
    public void Film_PictureAt_OfAllRates()
    {
        foreach (var (rate, scale) in new[] { (30, 1), (10_000_000, 333_333), (1_000_000, 33_333), (1_000_000, 33_334) })
        {
            for (var frame = 0; frame < 20_000; frame++)
            {
                Assert.Equal(frame, BackdropFilm.PictureAt(frame / 30.0, rate, scale, int.MaxValue));
                Assert.Equal(frame, BackdropFilm.PictureAt((frame + 0.5) / 30, rate, scale, int.MaxValue));
            }
        }

        foreach (var (rate, scale, whole) in new[] { (24, 1, 24), (60, 1, 60), (15, 1, 15), (25, 1, 25) })
        {
            for (var frame = 0; frame < 2_000; frame++)
            {
                Assert.Equal(MmdOutput.PictureAt(frame / 30.0, whole, 1000), BackdropFilm.PictureAt(frame / 30.0, rate, scale, 1000));
            }
        }

        // 29.97 falls behind by one picture in a thousand.
        Assert.Equal(999, BackdropFilm.PictureAt(1000 / 30.0, 30_000, 1001, 10_000));
        Assert.Equal((0, 0, 9, 9), (BackdropFilm.PictureAt(-5, 24, 1, 10), BackdropFilm.PictureAt(double.NaN, 24, 1, 10), BackdropFilm.PictureAt(1e300, 30, 1, 10), BackdropFilm.PictureAt(1e300, int.MaxValue, 1, 10)));
    }

    /// <summary>Behind its end the last picture stays.</summary>
    [Fact]
    public void Film_Shorter_MatchesMmd()
    {
        using var film = BackdropFilm.Open(Part(OutputParts.FilmShort.File));
        var recording = OutputRecordings.Get(OutputRecipes.BackdropTime);
        using var theirs = recording.Film("time_short_mid.avi");
        for (var i = 0; i < theirs.Count; i++)
        {
            var number = film.PictureAt((40 + i) / 30.0);
            Assert.Equal((29, 29, 29), (number, GridReader.Find(theirs.Picture(i))!.Number, GridReader.Find(film.Read(number))!.Number));
        }

        Assert.Equal(29, GridReader.Find(recording.Picture("pic_short_45.bmp"))!.Number);
    }

    /// <summary>From any place to any other: it begins at the key picture before, and goes on from where it is when that is nearer.</summary>
    [Fact]
    public void Film_JumpBack_IsTheSamePicture()
    {
        using var folder = new TempFolder();
        var file = WriteCompressed(folder, 40);
        using var film = BackdropFilm.Open(file);
        var all = Enumerable.Range(0, film.Count).Select(i => film.Read(i).Rgba).ToList();
        Assert.Equal(40, all.Select(Convert.ToHexString).Distinct().Count());
        Assert.Equal(40, film.Decoded);
        foreach (var i in new[] { 5, 39, 0, 12, 11, 12, 13, 25, 25, 24, 38 })
        {
            Assert.Equal(all[i], film.Read(i).Rgba);
        }

        Assert.Null(film.Problem);
        using var again = BackdropFilm.Open(file);
        Assert.Equal(all[31], again.Read(31).Rgba);
        Assert.InRange(again.Decoded, 1, 10);
        var before = again.Decoded;
        again.Read(31);
        again.Read(32);
        Assert.InRange(again.Decoded - before, 1, 2);
    }

    /// <summary>With Microsoft Video 1 and a key each ten pictures. A bar goes over them.</summary>
    private static string WriteCompressed(TempFolder folder, int count, int side = 64, string name = "c.avi")
    {
        var file = Path.Combine(folder.Path, name);
        AviWriter? writer = null;
        VideoCodec? codec = null;
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (i % 10 == 0)
                {
                    codec?.Dispose();
                    codec = null;
                    codec = VideoCodec.Compress(new CodecChoice(AviFormat.Code("msvc"), []), side, side, 30);
                    writer ??= new AviWriter(File.Create(file), codec.Video, null, count);
                }

                var picture = new byte[side * side * 4];
                for (var p = 0; p < side * side; p++)
                {
                    picture.AsSpan(p * 4, 4).Fill((byte)(p / side < i ? 255 : 80));
                }

                var compressed = codec!.Encode(picture, out var isKey);
                writer!.Add(compressed, isKey);
            }

            writer!.Finish();
        }
        finally
        {
            codec?.Dispose();
            writer?.Dispose();
        }

        return file;
    }

    [Fact]
    public void Film_UnknownCodec_Tells()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "strange.avi");
        var format = AviVideo.Uncompressed(16, 16, 24, 30, 1).Format.ToArray();
        MemoryMarshal.Write(format.AsSpan(16), AviFormat.Code("ZZZZ"));
        using (var writer = new AviWriter(File.Create(file), new AviVideo(16, 16, 24, AviFormat.Code("ZZZZ"), [.. format], 30, 1), null, 1))
        {
            writer.Add(new byte[768], true);
            writer.Finish();
        }

        using var films = new BackdropFilms();
        var picture = films.At(file, 0);
        Assert.Null(picture.Image);
        Assert.Contains("ZZZZ", picture.Problem);
        Assert.Contains("strange.avi", picture.Problem);
        Assert.Contains("背景なしで", picture.Problem);
        Assert.Equal(picture.Problem, films.At(file, 1).Problem);

        foreach (var bad in new[] { folder.Write("no.avi", [1, 2, 3]), Path.Combine(folder.Path, "gone.avi") })
        {
            Assert.Contains(Path.GetFileName(bad), films.At(bad, 0).Problem);
            Assert.False(FileProblem.IsEnglish(films.At(bad, 0).Problem!));
        }
    }

    /// <summary>Each part of the project keeps the names that it had, also when nothing can be found; only what matters now is said.</summary>
    [Fact]
    public void Film_Missing_KeepsItsPath()
    {
        const string Film = @"C:\nowhere\dance.avi", Picture = @"C:\nowhere\back.bmp";
        using var folder = new TempFolder();
        var path = folder.Write("p.pmm", FacetStage.Motions.PmmWriter.Write(new Motions.Project { Width = 64, Height = 64 }));
        FacetStage.Scene.Project Open(bool showsFilm, bool showsPicture, int capture = 0) => BackdropTests.Open(path, s => s with
        {
            Film = new PmmBackground(Film, 1, 2, 3, showsFilm), Picture = new PmmBackground(Picture, 4, 5, 6, showsPicture), ScreenCapture = capture,
        });
        var both = Open(true, true);
        Assert.Equal(2, both.Warnings.Length);
        Assert.Contains(both.Warnings, w => w.Contains(Film) && w.Contains("背景の動画") && w.Contains("見つかりません"));
        Assert.Contains(both.Warnings, w => w.Contains(Picture) && w.Contains("背景の画像") && w.Contains("見つかりません"));
        Assert.Empty(Open(false, false).Warnings);

        // The boards want the film even so.
        Assert.Contains(Film, Assert.Single(Open(false, false, 3).Warnings));
        Assert.Equal((null, null), (both.Film, both.Picture));
        Assert.Equal((Film, Picture), (FoundFiles.Of(both).Of(both.Document.Settings.Film.File).Text, FoundFiles.Of(both).Of(both.Document.Settings.Picture.File).Text));
        var state = new ProjectPlayer(both).Evaluate(0, true);
        Assert.Empty(state.Backdrops);

        // What is there is found by its name, shown or not; and only what is shown is drawn, the film before the picture.
        folder.Write("dance.avi", [1]);
        folder.Write("back.bmp", [1]);
        var hidden = Open(false, false, 3);
        Assert.Empty(hidden.Warnings);
        Assert.Equal((Path.Combine(folder.Path, "dance.avi"), Path.Combine(folder.Path, "back.bmp")), (hidden.Film, hidden.Picture));
        state = new ProjectPlayer(hidden).Evaluate(45, true);
        Assert.Empty(state.Backdrops);
        Assert.Equal((ScreenCapture.Film, 1.5), (state.ScreenCapture, state.CapturedFilm!.Seconds));
        state = new ProjectPlayer(Open(true, true)).Evaluate(45, true);
        Assert.Equal([new BackdropState(hidden.Picture!, false, 4, 5, 6, 0), new BackdropState(hidden.Film!, true, 1, 2, 3, 1.5)], state.Backdrops);
        Assert.Null(state.CapturedFilm);
        Assert.Equal(state.Backdrops, state.With(state.Camera, 1, 1, 0, 0).Backdrops);
    }

    private static Image? At(FilmReader reader, int picture, bool waits, out int number) => reader.At((picture + 0.5) / 30, waits, out number);

    private static void Until(Func<bool> happens)
    {
        Assert.True(SpinWait.SpinUntil(happens, Patience));
    }

    /// <summary>While a project plays nobody waits: the old picture stays until the next one is there. The next ones are read before they are wanted.</summary>
    [Fact]
    public void Reader_WhilePlaying_KeepsTheOldPictureUntilTheNextIsThere()
    {
        using var folder = new TempFolder();
        using var mayRead = new SemaphoreSlim(1);
        var read = new List<int>();
        var file = BackdropTests.WriteFilm(folder, "f.avi", 60);
        using (var reader = new FilmReader(file)
        {
            Reading = i =>
            {
                mayRead.Wait();
                lock (read)
                {
                    read.Add(i);
                }
            },
        })
        {
            // Of the first picture there is no old one, so it is waited for.
            Assert.Equal((0, 0), (At(reader, 0, false, out var number)!.Rgba[0], number));
            Assert.Equal(0, At(reader, 1, false, out number)!.Rgba[0]);
            Assert.Equal(0, number);
            mayRead.Release(100);
            Until(() => reader.HasAhead(4));
            Assert.Equal((4, 1), (At(reader, 1, false, out number)!.Rgba[0], number));
            Assert.Equal((16, 4), (At(reader, 4, false, out number)!.Rgba[0], number));
            Until(() => reader.HasAhead(7));
            Assert.False(reader.HasAhead(8));

            // Whoever waits gets the right one, forwards and backwards, and behind the end the last.
            foreach (var i in new[] { 30, 5, 59, 6, 7, 8 })
            {
                Assert.Equal((i * 4, i), (At(reader, i, true, out number)!.Rgba[0], number));
            }

            Assert.NotNull(At(reader, 1000, true, out number));
            Assert.Equal(59, number);
            Assert.Null(reader.Problem);
            lock (read)
            {
                Assert.Equal(Enumerable.Range(0, 8), read.Take(8));
            }
        }

        // Its thread has ended, and with it all use of the file.
        File.Delete(file);
    }

    /// <summary>When reading is always too slow, what is shown still goes on.</summary>
    [Fact]
    public void Reader_AlwaysLate_GoesOn()
    {
        using var folder = new TempFolder();
        using var reader = new FilmReader(BackdropTests.WriteFilm(folder, "f.avi", 60)) { Reading = _ => Thread.Sleep(30) };
        var shown = new List<int>();
        for (var i = 0; i < 60; i += 2)
        {
            Assert.NotNull(At(reader, i, false, out var number));
            shown.Add(number);
            Assert.InRange(number, 0, i);
            Thread.Sleep(10);
        }

        Assert.Equal(shown.Order(), shown);
        Assert.True(shown.Distinct().Count() > 4, string.Join(' ', shown));
    }

    /// <summary>Where only the first picture is a key all others have to be decoded as well. When that takes longer than they are shown, some of them are still seen now and then, and not more seldom with time.</summary>
    [Fact]
    public void Reader_AlwaysLate_WithOneKey_GoesOn()
    {
        using var folder = new TempFolder();
        using var reader = new FilmReader(BackdropTests.WriteFilm(folder, "f.avi", 400, isAllKeys: false)) { Reading = _ => Thread.Sleep(50) };
        Assert.NotNull(At(reader, 0, true, out _));
        var shown = new List<int>();
        for (var begin = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(begin).TotalSeconds is var now && now < 3;)
        {
            // Each picture is what its number says, whichever it is.
            var picture = At(reader, (int)(now * 30), false, out var number)!;
            Assert.Equal((byte)(number * 4), picture.Rgba[0]);
            Assert.InRange(number, 0, (int)(now * 30));
            shown.Add(number);
            Thread.Sleep(5);
        }

        Assert.Equal(shown.Order(), shown);
        // It would be 8 without them, and is about 20 when nothing else is slow.
        Assert.True(shown.Distinct().Count() >= 11, string.Join(' ', shown.Distinct()));
    }

    /// <summary>The end does not wait for all the pictures that are needed for one, only for that which is being decoded.</summary>
    [Fact]
    public void Reader_Disposed_WhileManyAreDecoded()
    {
        using var folder = new TempFolder();
        var file = BackdropTests.WriteFilm(folder, "f.avi", 300, isAllKeys: false);
        using var began = new ManualResetEventSlim();
        var last = 0;
        using (var reader = new FilmReader(file)
        {
            Reading = i =>
            {
                Volatile.Write(ref last, i);
                if (i >= 20)
                {
                    began.Set();
                    Thread.Sleep(20);
                }
            },
        })
        {
            Assert.NotNull(At(reader, 0, true, out _));
            Assert.NotNull(At(reader, 299, false, out _));
            Assert.True(began.Wait(Patience, TestContext.Current.CancellationToken));
        }

        Assert.InRange(last, 20, 40);
        File.Delete(file);
    }

    /// <summary>Whoever waits for a picture is told when nobody wants it any more.</summary>
    [Fact]
    public void Reader_Cancelled_WhileWaiting()
    {
        using var folder = new TempFolder();
        var file = BackdropTests.WriteFilm(folder, "f.avi", 60, isAllKeys: false);
        using var cancel = new CancellationTokenSource();
        var last = 0;
        using (var reader = new FilmReader(file, cancel.Token)
        {
            Reading = i =>
            {
                Volatile.Write(ref last, i);
                if (i == 5)
                {
                    cancel.Cancel();
                }
            },
        })
        {
            Assert.Throws<OperationCanceledException>(() => At(reader, 59, true, out _));
            Assert.Throws<OperationCanceledException>(() => At(reader, 0, false, out _));
        }

        Assert.Equal(5, last);
        File.Delete(file);
    }

    /// <summary>What was looked at before does not matter, also when the film begins with an empty picture: there is nothing to see then.</summary>
    [Fact]
    public void Film_BeginsWithNothing_IsTheSamePicture()
    {
        const int Side = 64;
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "e.avi");
        using (var codec = VideoCodec.Compress(new CodecChoice(AviFormat.Code("msvc"), []), Side, Side, 30))
        using (var writer = new AviWriter(File.Create(file), codec.Video, null, 5))
        {
            writer.Add([], false);
            writer.Add([], false);
            for (var i = 0; i < 3; i++)
            {
                var picture = new byte[Side * Side * 4];
                Array.Fill(picture, (byte)(100 + (i * 50)));
                writer.Add(codec.Encode(picture, out var isKey), isKey);
            }

            writer.Finish();
        }

        using var film = BackdropFilm.Open(file);
        var all = Enumerable.Range(0, 5).Select(i => film.Read(i).Rgba).ToList();
        Assert.All(all[0].Chunk(4), p => Assert.Equal([0, 0, 0, 255], p));
        foreach (var i in new[] { 0, 4, 1, 3, 0, 2 })
        {
            Assert.Equal(all[i], film.Read(i).Rgba);
        }

        Assert.Null(film.Problem);
    }

    /// <summary>A small file that says it has large pictures takes no memory for them.</summary>
    [Fact]
    public void Film_WithTooLittleInIt_IsRefused()
    {
        using var folder = new TempFolder();
        var bytes = File.ReadAllBytes(BackdropTests.WriteFilm(folder, "f.avi", 3));
        var format = bytes.AsSpan().IndexOf("strf"u8) + 8;
        MemoryMarshal.Write(bytes.AsSpan(format + 4), 8000);
        MemoryMarshal.Write(bytes.AsSpan(format + 8), 8000);
        var file = folder.Write("large.avi", bytes);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<FormatException>(() => BackdropFilm.Open(file).Dispose());
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);

        using var films = new BackdropFilms();
        var picture = films.At(file, 0);
        Assert.Null(picture.Image);
        Assert.Contains("large.avi", picture.Problem);
        Assert.False(FileProblem.IsEnglish(picture.Problem!));
    }

    /// <summary>One bad picture is no reason to refuse a film: the others are shown.</summary>
    [Fact]
    public void Film_WithAShortFirstPicture_ShowsTheOthers()
    {
        using var folder = new TempFolder();
        var file = BackdropTests.WriteFilm(folder, "f.avi", 5);
        var bytes = File.ReadAllBytes(file);
        var size = bytes.AsSpan().IndexOf("idx1"u8) + 8 + 12;
        Assert.Equal(64 * 64 * 3, MemoryMarshal.Read<int>(bytes.AsSpan(size)));
        MemoryMarshal.Write(bytes.AsSpan(size), 100);

        // Without its name the new index does not count, only the old one.
        "junk"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("indx"u8)));
        using var film = BackdropFilm.Open(folder.Write("short.avi", bytes));
        Assert.Equal(5, film.Count);
        Assert.Throws<CodecException>(() => film.Read(0));
        Assert.Equal((4, 16), (film.Read(1).Rgba[0], film.Read(4).Rgba[0]));
        Assert.Contains("1枚目", film.Problem);
    }

    /// <summary>Whatever a damaged film says about its pictures: the project opens without it, and the user is told.</summary>
    [Theory]
    [InlineData("bits", 0)]
    [InlineData("bits", 1)]
    [InlineData("bits", 4)]
    [InlineData("bits", 16)]
    [InlineData("bits", 0x7FFF)]
    [InlineData("bits", 0x8000)]
    [InlineData("bits", 0xFFFF)]
    [InlineData("width", 0)]
    [InlineData("width", -1)]
    [InlineData("width", 16384)]
    [InlineData("width", int.MaxValue)]
    [InlineData("width", int.MinValue)]
    [InlineData("height", 0)]
    [InlineData("height", 8192)]
    [InlineData("height", int.MaxValue)]
    [InlineData("height", int.MinValue)]
    public async Task Film_WithDamagedFormat_DoesNotStopTheProject(string field, int value)
    {
        using var folder = new TempFolder();
        var bytes = File.ReadAllBytes(BackdropTests.WriteFilm(folder, "f.avi", 3));
        var format = bytes.AsSpan().IndexOf("strf"u8) + 8;
        if (field == "bits")
        {
            // The size of a usual film, with which the numbers become too large to count.
            MemoryMarshal.Write(bytes.AsSpan(format + 4), 1920);
            MemoryMarshal.Write(bytes.AsSpan(format + 8), 1080);
            MemoryMarshal.Write(bytes.AsSpan(format + 14), (ushort)value);
        }
        else
        {
            MemoryMarshal.Write(bytes.AsSpan(format + (field == "width" ? 4 : 8)), value);
        }

        folder.Write("f.avi", bytes);
        using var gpu = Gpu.Create(debug: false, warp: true);
        var screen = new LoadFilesTests.Screen();
        using var session = new PlayerSession(gpu, _ => screen, () => new ProjectPlayTests.Mute());
        string[] said = [];
        session.Warned += texts => Volatile.Write(ref said, texts);

        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(LoadFilesTests.WithFilm(folder, "a", "f.avi"), folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));

        screen.WaitForPictures(2, session);
        var problem = Assert.Single(Volatile.Read(ref said), text => text.Contains("f.avi", StringComparison.Ordinal));
        Assert.Contains("背景なしで", problem);
        Assert.False(FileProblem.IsEnglish(problem));
    }

    /// <summary>The user hears that there is no background, so none is shown: not even what was there before.</summary>
    [Fact]
    public void Reader_WithoutMemory_ShowsNothing()
    {
        using var folder = new TempFolder();
        using var reader = new FilmReader(BackdropTests.WriteFilm(folder, "f.avi", 60)) { Reading = i => _ = i < 20 ? 0 : throw new OutOfMemoryException() };
        Assert.NotNull(At(reader, 5, true, out _));
        Assert.Null(At(reader, 30, true, out var number));
        Assert.Equal(-1, number);
        Assert.Contains("背景なしで", reader.Problem);
        Assert.Null(At(reader, 5, true, out _));
    }

    /// <summary>The next project, the end of the window and the begin of an export all let go of the film at any moment.</summary>
    [Fact]
    public void Reader_Disposed_LetsGoOfTheFile()
    {
        using var folder = new TempFolder();
        for (var i = 0; i < 20; i++)
        {
            var file = BackdropTests.WriteFilm(folder, "f.avi", 20);
            using (var reader = new FilmReader(file))
            {
                if (i > 0)
                {
                    At(reader, i, waits: i % 2 == 0, out _);
                }
            }

            File.Delete(file);
        }
    }

    /// <summary>A film with pictures that are cut off or damaged: the last one that can be read stays, whatever was looked at before, and it is said once.</summary>
    [Fact]
    public void Film_Damaged_KeepsTheLastReadable()
    {
        using var folder = new TempFolder();
        var bytes = File.ReadAllBytes(WriteCompressed(folder, 40));

        // Only from the pictures on, as the index has the same name in it.
        var positions = new List<int>();
        for (var from = bytes.AsSpan().IndexOf("movi"u8); positions.Count < 40; from = positions[^1] + 4)
        {
            positions.Add(from + bytes.AsSpan(from).IndexOf("00dc"u8));
        }

        // Its name is not that of a picture any more.
        bytes[positions[14]] = (byte)'x';
        var broken = folder.Write("broken.avi", bytes);
        using var film = BackdropFilm.Open(broken);
        Assert.Equal(40, film.Count);
        var good = film.Read(13).Rgba;
        Assert.Null(film.Problem);
        foreach (var i in new[] { 14, 15, 19 })
        {
            Assert.Equal(good, film.Read(i).Rgba);
        }

        Assert.NotEqual(good, film.Read(20).Rgba);
        Assert.Contains("15枚目", film.Problem);
        Assert.Equal(good, film.Read(17).Rgba);
        using (var again = BackdropFilm.Open(broken))
        {
            Assert.Equal(good, again.Read(18).Rgba);
        }

        using var reader = new FilmReader(broken);
        Assert.NotNull(At(reader, 16, true, out var number));
        Assert.Contains("broken.avi", reader.Problem);
        var problem = reader.Problem;
        Assert.NotNull(At(reader, 25, true, out number));
        Assert.Equal((25, problem), (number, reader.Problem));

        // One that was cut off has fewer pictures, and the last stays.
        using var cut = BackdropFilm.Open(folder.Write("cut.avi", bytes[..positions[8]]));
        Assert.Equal(8, cut.Count);
        Assert.Equal(7, cut.PictureAt(100));
        Assert.NotNull(cut.Read(7));
    }

    /// <summary>Films with a palette: without compression, and as the RLE of Windows, which has two names.</summary>
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(0x454C524Du)]    // MRLE
    public void Film_WithPalette_IsRead(uint compression)
    {
        const int Side = 16;
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "p.avi");
        var format = new byte[40 + 1024];
        AviVideo.Uncompressed(Side, Side, 8, 30, 1).Format.CopyTo(format);
        MemoryMarshal.Write(format.AsSpan(16), compression);
        MemoryMarshal.Write(format.AsSpan(32), 256);
        for (var i = 0; i < 256; i++)
        {
            (format[40 + (i * 4)], format[41 + (i * 4)], format[42 + (i * 4)]) = ((byte)i, (byte)(255 - i), (byte)(i / 2));
        }

        // Each row, from the lower one on, has a colour of its own.
        using (var writer = new AviWriter(File.Create(file), new AviVideo(Side, Side, 8, compression, [.. format], 30, 1), null, 3))
        {
            for (var n = 0; n < 3; n++)
            {
                writer.Add(compression == 0
                    ? [.. Enumerable.Range(0, Side).SelectMany(y => Enumerable.Repeat((byte)((n * 50) + y), Side))]
                    : [.. Enumerable.Range(0, Side).SelectMany(y => (byte[])[Side, (byte)((n * 50) + y), 0, 0]), 0, 1], true);
            }

            writer.Finish();
        }

        using var film = BackdropFilm.Open(file);
        foreach (var n in new[] { 0, 2, 1 })
        {
            var image = film.Read(n);
            for (var y = 0; y < Side; y++)
            {
                var colour = (n * 50) + Side - 1 - y;
                Assert.Equal([(byte)(colour / 2), (byte)(255 - colour), (byte)colour, 255], image.Rgba[(((y * Side) + 5) * 4)..][..4]);
            }
        }
    }

    /// <summary>A compressed film behind the scene; and it is drawn by the processor, as here are no other tests of the graphics card.</summary>
    [Fact]
    public void Backdrop_Video1_MatchesMmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Backdrop);
        var project = BackdropTests.Open(recording.PathOf("before.pmm"), s => s with { Film = new PmmBackground(Part(OutputParts.FilmVideo1.File), 0, 0, 4, true) });
        using var gpu = Gpu.Create(debug: false, warp: true);
        using var films = new BackdropFilms();
        using var renderer = new FrameRenderer(gpu, shaders.Cache) { BackdropFilms = films };
        var image = BackdropTests.Read(gpu, renderer.Render(new ProjectPlayer(project) { Size = (480, 270), Options = PlayOptions.Usual with { Antialiases = true } }.Evaluate(0, true)));

        Assert.Empty(renderer.Warnings);
        BackdropTests.Check("film_video1", recording.Picture("pic_film_video1.bmp"), image);
    }
}
