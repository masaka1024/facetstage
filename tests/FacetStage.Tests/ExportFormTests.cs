using System.Buffers.Binary;
using System.Windows.Forms;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>The windows around writing a film, which do not come onto the screen here, and the files for single pictures. What the main window does with them is in <see cref="ExportWindowTests"/>.</summary>
public sealed class ExportFormTests : IDisposable
{
    private const uint Old = 0x44495663, New = 0x34363248, Picky = 0x20656C72;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Two codecs with the same name, and one that takes nothing. What is asked of their settings is written down.</summary>
    internal static CodecAccess Codecs(Func<CodecChoice, CodecChoice?>? configure = null, List<string>? asked = null) => new(
        () => [new CodecInfo(Old, "圧縮の部品"), new CodecInfo(New, "圧縮の部品"), new CodecInfo(Picky, "RLE")],
        choice => choice.Handler == New,
        (choice, _) => configure?.Invoke(choice),
        (choice, width, height, _) =>
        {
            asked?.Add($"{AviFormat.Name(choice.Handler)} {width}x{height}");
            return choice.Handler == Picky ? "この大きさは受け付けません。" : null;
        }) { Mp4ProblemOf = (_, _, _, _) => null };

    private ExportQuestion Question(ExportOptions? options = null, CodecAccess? codecs = null, FilmPlan? plan = null, bool hasSound = true) =>
        ExportQuestion.For(@"C:\動画\踊り.avi", plan ?? new FilmPlan(10, 40, 30, 640, 360, hasSound, HasAlpha: true), options ?? new ExportOptions(), codecs ?? Codecs(), plan => plan.Count * plan.PictureSize);

    /// <summary>On a thread as that of a window.</summary>
    private static void InWindow(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                action();
            }
            catch (Exception thrown)
            {
                error = thrown;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(error is null, error?.ToString());
    }

    [Fact]
    public void Form_LastBeforeFirst_CannotStart() => InWindow(() =>
    {
        using var form = new ExportForm(Question());
        Assert.Equal(("10", "40", "30", "", true), (form.First.Text, form.Last.Text, form.Rate.Text, form.Problem, form.CanAccept));

        form.Last.Text = "9";
        Assert.Equal((Texts.FilmEndsBeforeItBegins, false), (form.Problem, form.CanAccept));

        // One picture is a film.
        form.Last.Text = "１０";
        Assert.True(form.CanAccept);
        Assert.Equal((10, 10, 30), (form.Answer.Plan.First, form.Answer.Plan.Last, form.Answer.Plan.PerSecond));

        foreach (var (box, text) in new[] { (form.First, "-1"), (form.First, "1.5"), (form.Last, ""), (form.Rate, "0"), (form.Rate, "241"), (form.Rate, "x") })
        {
            var before = box.Text;
            box.Text = text;
            Assert.False(form.CanAccept, text);
            Assert.Contains(box.AccessibleName!, form.Problem);
            box.Text = before;
            Assert.True(form.CanAccept);
        }
    });

    [Fact]
    public void Form_ShowsSize() => InWindow(() =>
    {
        using var form = new ExportForm(Question());

        // 31 pictures of 640x360 with 4 bytes each: 28.6 MB.
        Assert.Contains("31枚", form.Facts);
        Assert.Contains("約29MB", form.Facts);
        (form.First.Text, form.Last.Text, form.Rate.Text) = ("0", "1799", "60");
        Assert.Contains("3600枚（60.0秒）", form.Facts);
        Assert.Contains("約3.3GB", form.Facts);

        // Nobody knows how large it will be with a codec.
        Choose(form, AviFormat.Name(Old));
        Assert.DoesNotContain("MB", form.Facts);
        Assert.DoesNotContain("GB", form.Facts);
    });

    private static string[] Mp4s => [Texts.Mp4Name(Mp4Quality.Usual), Texts.Mp4Name(Mp4Quality.High), Texts.Mp4Name(Mp4Quality.Best)];

    /// <summary>The name of the film follows the kind, there is no opacity, and that is said.</summary>
    [Fact]
    public void Form_Mp4() => InWindow(() =>
    {
        var asked = new List<string>();
        var codecs = Codecs() with
        {
            Mp4ProblemOf = (width, height, rate, quality) =>
            {
                asked.Add($"{width}x{height} {rate} {quality}");
                return rate > 100 ? "速すぎます。" : null;
            },
        };
        using var form = new ExportForm(Question(codecs: codecs));
        Assert.DoesNotContain(Texts.WithoutAlpha, form.Facts);
        form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().Single(kind => kind.Name == Mp4s[1]);
        Assert.Equal((@"C:\動画\踊り.mp4", Texts.Mp4Title, true, false, true), (form.Place, form.Text, form.CanAccept, form.Configure.Enabled, form.Sound.Enabled));
        Assert.Contains(Texts.WithoutAlpha, form.Facts);
        Assert.Contains("31枚", form.Facts);
        Assert.Equal((ExportFormat.Mp4, Mp4Quality.High, null, false, true), (form.Answer.Format, form.Answer.Quality, form.Answer.Codec, form.Answer.Plan.HasAlpha, form.Answer.Plan.HasSound));

        // A minute of 640x360 with 0.4 bits for each pixel, and 192 kbit for the sound: 21 MB and 1 MB.
        (form.First.Text, form.Last.Text) = ("0", "1799");
        Assert.Contains("約22MB", form.Facts);
        form.Rate.Text = "101";
        Assert.Equal(("速すぎます。", false), (form.Problem, form.CanAccept));

        // Nobody knows how large the best one will be, and each quality can be refused for itself.
        form.Rate.Text = "30";
        form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().Single(kind => kind.Name == Mp4s[2]);
        Assert.Equal(["640x360 30 High", "640x360 101 High", "640x360 30 High", "640x360 30 Best"], asked);
        Assert.DoesNotContain("MB", form.Facts);
        Assert.Contains(Texts.SizeDependsOnPictures, form.Facts);
        Assert.Contains(Texts.WithoutAlpha, form.Facts);
        Assert.True(form.CanAccept);

        // The other compressions have no opacity either.
        Choose(form, AviFormat.Name(Old));
        Assert.Contains(Texts.WithoutAlpha, form.Facts);
        Assert.Equal(@"C:\動画\踊り.avi", form.Place);
        form.Kinds.SelectedIndex = form.Kinds.Items.Count - 1;
        Assert.DoesNotContain(Texts.WithoutAlpha, form.Facts);
    });

    /// <summary>The name that was given decides about AVI and MP4, and what was chosen the last time about the rest.</summary>
    [Fact]
    public void Form_StartsWithTheKindOfTheName() => InWindow(() =>
    {
        var file = _folder.Write("settings.json", "{}"u8.ToArray());
        Assert.Null(new PlayerSettings(file).Keep(new ExportOptions(ExportFormat.Mp4, 0, [], 60) { Quality = Mp4Quality.Best }));
        var last = new PlayerSettings(file).Export;
        Assert.Equal((ExportFormat.Mp4, Mp4Quality.Best, 60), (last.Format, last.Quality, last.PerSecond));
        Assert.Equal(Mp4s[2], Start(@"C:\a.mp4", last));
        Assert.Equal(Texts.Uncompressed, Start(@"C:\a.avi", last));
        Assert.Equal(Mp4s[0], Start(@"C:\a.MP4", new ExportOptions()));
        Assert.Equal($"圧縮の部品（{AviFormat.Name(New)}）", Start(@"C:\a.avi", new ExportOptions(ExportFormat.Codec, New, [], 30)));
        Assert.Equal(Mp4s[0], Start(@"C:\a.mp4", new ExportOptions(ExportFormat.Codec, AviFormat.Code("ULRG"), [], 30)));

        _folder.Write("settings.json", "{ \"exportMp4Quality\": \"7\", \"exportFormat\": \"Mp4\" }"u8.ToArray());
        Assert.Equal(Mp4Quality.Usual, new PlayerSettings(file).Export.Quality);

        static string Start(string name, ExportOptions options)
        {
            using var form = new ExportForm(ExportQuestion.For(name, new FilmPlan(0, 1, 30, 640, 360, false, true), options, Codecs(), _ => 1));
            Assert.Equal((name, ""), (form.Place, form.Notice));
            return form.Kinds.Text;
        }
    });

    /// <summary>With the real encoder of Windows: an odd size, which names one that goes.</summary>
    [Fact]
    public void Form_Mp4_OddSize_Tells() => InWindow(() =>
    {
        using var form = new ExportForm(ExportQuestion.For(@"C:\a.mp4", new FilmPlan(0, 1, 30, 641, 360, false, true), new ExportOptions(), Codecs() with { Mp4ProblemOf = CodecAccess.OfWindows.Mp4ProblemOf }, _ => 1));
        Assert.False(form.CanAccept);
        Assert.Contains("640×360", form.Problem);
        form.Kinds.SelectedIndex = 0;
        Assert.True(form.CanAccept);
    });

    [Fact]
    public void Form_HasAllKinds() => InWindow(() =>
    {
        var asked = new List<string>();
        using var form = new ExportForm(Question(codecs: Codecs(asked: asked)));
        Assert.Equal([Texts.Uncompressed, .. Mp4s, $"圧縮の部品（{AviFormat.Name(Old)}）", $"圧縮の部品（{AviFormat.Name(New)}）", $"RLE（{AviFormat.Name(Picky)}）", Texts.NumberedPictures],
            form.Kinds.Items.Cast<object>().Select(item => item.ToString()));
        Assert.Equal((0, false, true, true), (form.Kinds.SelectedIndex, form.Configure.Enabled, form.Sound.Enabled, form.Sound.Checked));
        Assert.Equal((ExportFormat.Uncompressed, null, true, true), (form.Answer.Format, form.Answer.Codec, form.Answer.Plan.HasAlpha, form.Answer.Plan.HasSound));
        Assert.Empty(asked);

        // What it cannot do with this size is known at once.
        Choose(form, AviFormat.Name(Picky));
        Assert.Equal(("この大きさは受け付けません。", false), (form.Problem, form.CanAccept));
        Assert.Equal([$"{AviFormat.Name(Picky)} 640x360"], asked);
        form.Last.Text = "50";
        Assert.Single(asked);

        // It can depend on the rate as well, and is asked before the film begins.
        form.Rate.Text = "x";
        Assert.Single(asked);
        form.Rate.Text = "12";
        Assert.Equal(2, asked.Count);
        Assert.Equal("この大きさは受け付けません。", form.Problem);

        Choose(form, AviFormat.Name(New));
        Assert.Equal((true, true), (form.CanAccept, form.Configure.Enabled));
        Assert.Equal((ExportFormat.Codec, false), (form.Answer.Format, form.Answer.Plan.HasAlpha));
        Assert.Equal(New, form.Answer.Codec!.Handler);

        // Pictures have no sound, and lie in a folder.
        form.Kinds.SelectedIndex = form.Kinds.Items.Count - 1;
        Assert.Equal((false, false, false), (form.Sound.Enabled, form.Configure.Enabled, form.Answer.Plan.HasSound));
        Assert.Equal((ExportFormat.Pictures, null), (form.Answer.Format, form.Answer.Codec));
        Assert.Equal((@"C:\動画\踊り", Texts.PicturesTitle), (form.Place, form.Text));
        form.Kinds.SelectedIndex = 0;
        Assert.Equal(Texts.ExportTitle, form.Text);
        Assert.Equal((true, true, @"C:\動画\踊り.avi"), (form.Sound.Checked, form.Answer.Plan.HasSound, form.Place));

        using var silent = new ExportForm(Question(hasSound: false));
        Assert.Equal((false, false, false), (silent.Sound.Enabled, silent.Sound.Checked, silent.Answer.Plan.HasSound));
    });

    /// <summary>To change the mind in the window of the codec leaves what was set before.</summary>
    [Fact]
    public void Form_Configure_KeepsOrTakes() => InWindow(() =>
    {
        CodecChoice? next = new CodecChoice(New, [1, 2, 3]);
        var given = new List<CodecChoice>();
        using var form = new ExportForm(Question(codecs: Codecs(choice =>
        {
            given.Add(choice);
            return next;
        })));
        Choose(form, AviFormat.Name(New));
        Assert.Empty(form.Answer.Codec!.State);
        form.AskCodec();
        Assert.Equal([1, 2, 3], form.Answer.Codec!.State);

        next = null;
        form.AskCodec();
        Assert.Equal([1, 2, 3], given[1].State);
        Assert.Equal([1, 2, 3], form.Answer.Codec!.State);

        // The other one keeps its own.
        Choose(form, AviFormat.Name(Old));
        Assert.Empty(form.Answer.Codec!.State);
        Choose(form, AviFormat.Name(New));
        Assert.Equal([1, 2, 3], form.Answer.Codec!.State);
    });

    /// <summary>What was chosen, its settings and the rate come back from the file of the settings.</summary>
    [Fact]
    public void Form_RemembersCodec() => InWindow(() =>
    {
        var file = _folder.Write("settings.json", "{ \"mmdFolder\": \"C:\\\\x\" }"u8.ToArray());
        var settings = new PlayerSettings(file);
        Assert.Equal((ExportFormat.Uncompressed, 30), (settings.Export.Format, settings.Export.PerSecond));
        using (var form = new ExportForm(Question(settings.Export, Codecs(_ => new CodecChoice(New, [7, 0, 255])))))
        {
            Choose(form, AviFormat.Name(New));
            form.AskCodec();
            form.Rate.Text = "60";
            Assert.Null(settings.Keep(ExportOptions.Of(form.Answer, settings.Export)));
        }

        settings = new PlayerSettings(file);
        Assert.Equal(@"C:\x", settings.MmdFolder);
        using (var form = new ExportForm(Question(settings.Export)))
        {
            Assert.Equal(("60", $"圧縮の部品（{AviFormat.Name(New)}）", ""), (form.Rate.Text, form.Kinds.Text, form.Notice));
            Assert.Equal([7, 0, 255], form.Answer.Codec!.State);
            form.Kinds.SelectedIndex = form.Kinds.Items.Count - 1;
            Assert.Null(settings.Keep(ExportOptions.Of(form.Answer, settings.Export)));
        }

        using (var form = new ExportForm(Question(new PlayerSettings(file).Export)))
        {
            Assert.Equal(ExportFormat.Pictures, form.Answer.Format);
        }

        // Whatever somebody writes there: it counts as nothing.
        _folder.Write("settings.json", "{ \"exportFormat\": 7, \"exportCodec\": -1, \"exportCodecState\": \"%\", \"exportPerSecond\": 100000 }"u8.ToArray());
        var wrong = new PlayerSettings(file).Export;
        Assert.Equal((ExportFormat.Uncompressed, 0u, 0, 30), (wrong.Format, wrong.Codec, wrong.State.Length, wrong.PerSecond));
    });

    /// <summary>A film of another kind in between takes neither the codec away nor its settings. To choose no compression does.</summary>
    [Fact]
    public void Form_RemembersCodec_AfterAnotherKind() => InWindow(() =>
    {
        var file = _folder.Write("settings.json", "{}"u8.ToArray());
        Keep(@"C:\a.avi", form =>
        {
            Choose(form, AviFormat.Name(New));
            form.AskCodec();
        });
        Keep(@"C:\a.mp4", _ => { });
        Assert.Equal((ExportFormat.Mp4, New), (new PlayerSettings(file).Export.Format, new PlayerSettings(file).Export.Codec));
        Assert.Equal([7, 0, 255], Keep(@"C:\a.avi", _ => { }).Codec!.State);

        // Numbered pictures come first again after them, and the codec has what it had as soon as it is chosen.
        Keep(@"C:\a.avi", form => form.Kinds.SelectedIndex = form.Kinds.Items.Count - 1);
        Assert.Equal([7, 0, 255], Keep(@"C:\a.avi", form =>
        {
            Assert.Equal(ExportFormat.Pictures, form.Answer.Format);
            Choose(form, AviFormat.Name(New));
        }).Codec!.State);

        Keep(@"C:\a.avi", form => form.Kinds.SelectedIndex = 0);
        Keep(@"C:\a.mp4", _ => { });
        Assert.Equal(ExportFormat.Uncompressed, Keep(@"C:\a.avi", _ => { }).Format);

        ExportAnswer Keep(string name, Action<ExportForm> change)
        {
            var settings = new PlayerSettings(file);
            using var form = new ExportForm(ExportQuestion.For(name, new FilmPlan(0, 1, 30, 640, 360, false, true), settings.Export, Codecs(_ => new CodecChoice(New, [7, 0, 255])), _ => 1));
            change(form);
            Assert.Null(settings.Keep(ExportOptions.Of(form.Answer, settings.Export)));
            return form.Answer;
        }
    });

    [Fact]
    public void Form_LostCodec_FallsBack() => InWindow(() =>
    {
        using var form = new ExportForm(Question(new ExportOptions(ExportFormat.Codec, AviFormat.Code("ULRG"), [1], 24)));
        Assert.Equal((Texts.Uncompressed, "24", true), (form.Kinds.Text, form.Rate.Text, form.CanAccept));
        Assert.Contains("ULRG", form.Notice);
        Assert.Contains(Texts.Uncompressed, form.Notice);
    });

    /// <summary>What the film will be called and what kind it is can always be read, and the whole place below the mouse.</summary>
    [Fact]
    public void Form_LongPlace_ShowsTheName() => InWindow(() =>
    {
        var folders = @"C:\作品\" + string.Concat(Enumerable.Repeat(@"とても長い名前のフォルダー\", 8));
        using var form = new ExportForm(Question() with { File = folders + "踊り&歌.avi" });
        var label = form.Controls.OfType<Label>().Single(label => label.Text == form.PlaceShown);
        foreach (var dpi in new[] { 96, 120, 144, 192 })
        {
            form.Rescale(dpi);
            Assert.StartsWith(@"C:\作品\", form.PlaceShown);
            Assert.EndsWith(@"…\踊り&歌.avi", form.PlaceShown);

            // In one line, and with as much of the folders as goes.
            Assert.InRange(label.GetPreferredSize(System.Drawing.Size.Empty).Width, label.Width * 9 / 10, label.Width);
            Assert.True(label.GetPreferredSize(new System.Drawing.Size(label.Width, 0)).Height <= label.Height);
            Assert.Equal((folders + "踊り&歌.avi", form.Place), (form.Place, form.PlaceTip.ReplaceLineEndings("")));
            Assert.All(form.PlaceTip.Split(Environment.NewLine), line => Assert.True(TextRenderer.MeasureText(line, form.Font).Width <= 10 * dpi));
        }

        // With another kind, another name.
        form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().Single(kind => kind.Name == Mp4s[0]);
        Assert.EndsWith(@"…\踊り&歌.mp4", form.PlaceShown);
        Assert.Equal(folders + "踊り&歌.mp4", form.PlaceTip.ReplaceLineEndings(""));

        // The name alone is too long.
        using var named = new ExportForm(Question() with { File = @"C:\" + new string('長', 200) + ".avi" });
        Assert.Matches(@"^長+…長+\.avi$", named.PlaceShown);
        Assert.Equal(named.Place, named.PlaceTip.ReplaceLineEndings(""));

        using var usual = new ExportForm(Question());
        Assert.Equal((@"C:\動画\踊り.avi", @"C:\動画\踊り.avi"), (usual.PlaceShown, usual.PlaceTip));
    });

    /// <summary>Letters that take two places are never cut through.</summary>
    [Theory]
    [InlineData(@"C:\a\b.avi", 10, @"C:\a\b.avi")]
    [InlineData(@"C:\abc\def\b.avi", 12, @"C:\ab…\b.avi")]
    [InlineData(@"C:\abc\def\b.avi", 7, @"…\b.avi")]
    [InlineData(@"C:\abc\def\b.avi", 5, "b.avi")]
    [InlineData(@"C:\abcdefghijkl.avi", 10, "abcde….avi")]
    [InlineData(@"C:\abcdefghijkl.avi", 13, "abcdef…kl.avi")]
    [InlineData(@"C:\abcdefghijkl.avi", 5, "….avi")]
    [InlineData(@"C:\踊り", 1, "…")]
    [InlineData(@"C:\1.とても長い曲名のフォルダー", 10, "1.とても…ォルダー")]    // The folder for pictures has no ending, whatever stands behind its last dot.
    [InlineData(@"C:\😀😀\b.avi", 12, @"C:\😀…\b.avi")]
    [InlineData(@"C:\😀😀\b.avi", 11, @"C:\…\b.avi")]
    [InlineData(@"C:\😀😀😀😀.avi", 8, "😀….avi")]
    public void Path_IsMadeShort(string path, int room, string expected)
    {
        Assert.Equal(expected, PathText.Short(path, text => text.Length <= room));

        var lines = PathText.InLines(path, text => text.Length <= room).Split(Environment.NewLine);
        Assert.Equal(path, string.Concat(lines));
        Assert.All(lines, line => Assert.True(line.Length <= room && !char.IsLowSurrogate(line[0]) && !char.IsHighSurrogate(line[^1]), line));
    }

    [Fact]
    public void Forms_FitAtEveryScaling() => InWindow(() =>
    {
        using var usual = new ExportForm(Question());
        using var full = new ExportForm(Question(new ExportOptions(ExportFormat.Codec, AviFormat.Code("ULRG"), [], 24)) with { File = @"C:\" + new string('長', 200) + ".avi" });
        Choose(full, AviFormat.Name(Picky));

        // What a real codec with a long name says.
        using var wordy = new ExportForm(Question(codecs: Codecs() with { ProblemOf = (_, _, _, _) =>
            $"圧縮「{new string('長', 60)}（RLE ）」は、この大きさ（16384x16384）か、色の形（32ビットと24ビット）を受け付けません。大きさを変えるか、別の圧縮を選んでください。" }));
        Choose(wordy, AviFormat.Name(Picky));
        using var mp4 = new ExportForm(ExportQuestion.For(@"C:\踊り.mp4", new FilmPlan(0, 999_999, 60, 1920, 1080, true, true), new ExportOptions(), Codecs(), _ => 1));
        using var odd = new ExportForm(ExportQuestion.For(@"C:\踊り.mp4", new FilmPlan(0, 1, 60, 16383, 16383, true, true), new ExportOptions(), Codecs() with { Mp4ProblemOf = Mp4Film.ProblemOf }, _ => 1));
        using var progress = new ExportProgressForm(new RunningExport(@"C:\動画\踊り.avi", 100));
        foreach (var dpi in new[] { 96, 120, 144, 192 })
        {
            usual.Rescale(dpi);
            full.Rescale(dpi);
            progress.Rescale(dpi);
            wordy.Rescale(dpi);

            // It also has room when it comes afterwards.
            wordy.Kinds.SelectedIndex = 0;
            Choose(wordy, AviFormat.Name(Picky));
            mp4.Rescale(dpi);
            odd.Rescale(dpi);
            foreach (var form in new Form[] { usual, full, wordy, mp4, odd, progress })
            {
                var parts = form.Controls.Cast<Control>().ToArray();
                Assert.All(parts, part => Assert.True(form.ClientRectangle.Contains(part.Bounds), $"{part.GetType().Name} {part.Text} {part.Bounds} in {form.ClientRectangle}"));
                Assert.All(parts, part => Assert.DoesNotContain(parts, other => other != part && other.Bounds.IntersectsWith(part.Bounds)));
                Assert.All(form.Controls.OfType<Label>().Where(label => label.Text.Length > 0 && !label.Text.EndsWith(".avi", StringComparison.Ordinal)), label =>
                    Assert.True(label.GetPreferredSize(new System.Drawing.Size(label.Width, 0)).Height <= label.Height, $"{label.Text} at {dpi}"));
                Assert.All(form.Controls.OfType<Button>(), button => Assert.True(TextRenderer.MeasureText(button.Text, form.Font).Width < button.Width));
            }
        }
    });

    [Fact]
    public void Progress_ShowsHowFarItIs() => InWindow(() =>
    {
        var now = TimeSpan.Zero;
        var export = new RunningExport(@"C:\動画\踊り.avi", 900, () => now);
        using var form = new ExportProgressForm(export);
        Assert.Contains("0 / 900", form.State);

        // The first picture can take long, as effects are converted: the time goes on, and it is said what is done. That says nothing about the rest.
        now = TimeSpan.FromSeconds(41);
        form.ShowState();
        Assert.Contains("0:41", form.State);
        Assert.Contains(Texts.PreparingExport, form.State);
        Assert.DoesNotContain(Texts.RemainingUnknown, form.State);
        export.Tell(new FilmProgress(0, 900, 35));
        form.ShowState();
        Assert.Contains($"{Texts.PreparingExport} 35%", form.State);
        Tell(1, 60);
        Assert.Contains("1 / 900", form.State);
        Assert.Contains("1:00", form.State);
        Tell(50, 69);
        Assert.Contains(Texts.RemainingUnknown, form.State);
        Tell(101, 70);
        Assert.Contains("1:20", form.State); // 100 pictures in 10 seconds, 799 are left

        // Also while a picture takes long.
        now = TimeSpan.FromSeconds(75);
        form.ShowState();
        Assert.Contains("1:15", form.State);
        Tell(500, 4000);
        Assert.Contains("1:06:40", form.State);

        Assert.False(export.Cancelled.IsCancellationRequested);
        form.Stop();
        Assert.True(export.Cancelled.IsCancellationRequested);
        Assert.False(form.CanStop);

        void Tell(int done, int seconds)
        {
            now = TimeSpan.FromSeconds(seconds);
            export.Tell(new FilmProgress(done, 900));
            form.ShowState();
        }
    });

    /// <summary>To close that window means 中止: it stays until the film is closed. When Windows ends it is in nobody's way.</summary>
    [Fact]
    public void Progress_ClosingIsStopping() => InWindow(() =>
    {
        var (export, ended) = (new RunningExport("a.avi", 9), new TaskCompletionSource<FilmResult>());
        export.Task = ended.Task;
        using var form = new ExportProgressForm(export);
        Assert.True(form.Refuses(CloseReason.UserClosing));
        Assert.True(export.Cancelled.IsCancellationRequested);
        Assert.True(form.Refuses(CloseReason.UserClosing));
        Assert.False(form.Refuses(CloseReason.WindowsShutDown));
        ended.SetResult(new FilmResult(FilmEnd.Cancelled, 0, null, null));
        Assert.False(form.Refuses(CloseReason.UserClosing));
    });

    /// <summary>Read back by Windows and by the reader of this program. The BMP has the form that MMD writes.</summary>
    [Theory]
    [InlineData(48, 32)]
    [InlineData(37, 21)]
    [InlineData(1, 1)]
    public void Pictures_ReadBack(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length / 4; i++)
        {
            var (x, y) = (i % width, i / width);
            (pixels[i * 4], pixels[(i * 4) + 1], pixels[(i * 4) + 2], pixels[(i * 4) + 3]) = ((byte)(x * 5), (byte)(y * 7), (byte)(200 - (x * 2)), (byte)(x > width / 2 ? 255 : 0));
        }

        var image = new Image(width, height, pixels);
        var bmp = Save("a.bmp", stream => BmpWriter.Write(stream, image));
        var bytes = File.ReadAllBytes(bmp);
        Assert.Equal((54 + pixels.Length, 54, 40, width, height, 32), (Number(2), Number(10), Number(14), Number(18), Number(22), BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28))));
        Assert.Equal(bytes.Length, Number(2));
        var last = (height - 1) * width * 4;
        Assert.Equal([pixels[last + 2], pixels[last + 1], pixels[last], pixels[last + 3]], bytes[54..58]);
        Same(WicDecoder.Load(bmp), 0);

        var png = Save("a.png", stream => PngWriter.Write(stream, image));
        Assert.Equal(pixels, WicDecoder.Load(png).Rgba);

        var jpeg = Save("a.jpg", stream => JpegWriter.Write(stream, image));
        Assert.Equal((width, height), (WicDecoder.Load(jpeg).Width, WicDecoder.Load(jpeg).Height));
        Same(WicDecoder.Load(jpeg), 12);
        Same(ImageLoader.Load(jpeg), 12);

        int Number(int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));

        void Same(Image read, int most)
        {
            Assert.Equal((width, height), (read.Width, read.Height));
            for (var i = 0; i < pixels.Length; i++)
            {
                Assert.True(i % 4 == 3 || Math.Abs(read.Rgba[i] - pixels[i]) <= most, $"{i}: {read.Rgba[i]} instead of {pixels[i]}");
            }
        }
    }

    /// <summary>Noise is the hardest for the tables of a JPEG: long codes, zeros between, and bytes of 255 that need a zero behind them.</summary>
    [Fact]
    public void Jpeg_OfNoise_ReadsBack()
    {
        var (random, pixels) = (new Random(1), new byte[200 * 120 * 4]);
        random.NextBytes(pixels);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i + 1], pixels[i + 2]) = (pixels[i], pixels[i]);
        }

        var file = Save("n.jpg", stream => JpegWriter.Write(stream, new Image(200, 120, pixels)));
        var read = WicDecoder.Load(file).Rgba;
        Assert.True(pixels.Zip(read).Where((_, i) => i % 4 != 3).Average(p => Math.Abs(p.First - p.Second)) < 4);
        Assert.Equal(2, File.ReadAllBytes(file)[25]); // The first number of the table for a quality of 95.
    }

    private string Save(string name, Action<Stream> write)
    {
        var file = Path.Combine(_folder.Path, name);
        using var stream = File.Create(file);
        write(stream);
        return file;
    }

    private static void Choose(ExportForm form, string letters) =>
        form.Kinds.SelectedIndex = form.Kinds.Items.Cast<object>().ToList().FindIndex(item => item.ToString()!.EndsWith($"（{letters}）", StringComparison.Ordinal));
}
