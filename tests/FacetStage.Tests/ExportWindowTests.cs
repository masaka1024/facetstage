using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>Films and pictures written from the main window, with its real drawing. What it would ask in windows of its own is answered here; those are in <see cref="ExportFormTests"/>.</summary>
[Collection(GpuCollection.Name)]
public sealed class ExportWindowTests : IDisposable
{
    private const int QueryEnd = 0x11, EndSession = 0x16;

    /// <summary>Longer than any test waits for its first pictures.</summary>
    private const string Long = "100000";

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();

    public ExportWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    private string[] Copies => Directory.Exists(In(@"設定\AutoSave")) ? Directory.GetFiles(In(@"設定\AutoSave"), "*.pmm", SearchOption.AllDirectories) : [];

    private string[] Films => [.. Directory.GetFiles(_folder.Path, "*.avi").Select(f => Path.GetFileName(f)!).Order()];

    private PlayerWindow Window() => new(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));

    /// <summary>64x64 pixels, the last key at 60.</summary>
    private PlayerWindow Swinging(bool hasSound = false)
    {
        FilmExportTests.Pendulum(_folder, hasSound: hasSound);
        var window = Window();
        window.Open(In("p.pmm"));
        return window;
    }

    /// <summary>A model without physics, 64x64 as well.</summary>
    private PlayerWindow Standing(string? effect = null)
    {
        var file = ProjectPlayTests.Write(_folder, "a", effect, hasSound: false);
        var window = Window();
        window.Open(file);
        Resize(window, FilmExportTests.Side, FilmExportTests.Side);
        return window;
    }

    private static void Resize(PlayerWindow window, int width, int height) =>
        window.Do(form => form.Editor.Do("大きさ", (PmmDocument document) => document with { View = document.View with { Width = width, Height = height } }));

    private static void MoveBone(PlayerWindow window, float x) =>
        window.Do(form => form.Editor.Do("ボーンの移動", document => PoseEdits.SetBone(document, 0, 0, new Vector3(x, 0, 0), Quaternion.Identity)));

    /// <summary>The user gives a name, changes something in the window with the settings and starts.</summary>
    private void Film(PlayerWindow window, string name, Action<ExportForm>? change = null)
    {
        window.Dialogs.SaveFile = In(name);
        window.Dialogs.Export = question => Answered(question, change);
        window.Run(Command.ExportFilm);
    }

    private static ExportAnswer Answered(ExportQuestion question, Action<ExportForm>? change)
    {
        using var form = new ExportForm(question);
        change?.Invoke(form);
        Assert.True(form.CanAccept, form.Problem);
        return form.Answer;
    }

    private static void ChoosePictures(ExportForm form) => form.Kinds.SelectedIndex = form.Kinds.Items.Count - 1;

    private Image Picture(PlayerWindow window, string name)
    {
        window.Dialogs.SaveFile = In(name);
        window.Dialogs.SaveKind = Path.GetExtension(name).ToUpperInvariant() switch { ".BMP" => 1, ".JPG" or ".JPEG" => 2, _ => 0 };
        window.Run(Command.ExportPicture);
        window.WaitUntil(form => !form.Editor.IsExporting);
        Assert.True(File.Exists(In(name)), $"{string.Join('|', window.Dialogs.Said)} {window.Get(form => form.Notice.Message)}");
        return WicDecoder.Load(In(name));
    }

    /// <summary>What a renderer of its own draws of the project as it stands. The window must be closed.</summary>
    private Image Expected(Project project, bool hasAxes = true)
    {
        using var renderer = new FrameRenderer(_gpu.Gpu);
        var player = new ProjectPlayer(project) { ShowsAxes = hasAxes };
        var pixels = _gpu.Gpu.ReadBack(renderer.Render(player.Evaluate(project.Document.Settings.CurrentFrame, playing: false, PoseSource.Now)));
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }

        return new Image(project.Width, project.Height, pixels);
    }

    [Fact]
    public void Menu_ExportIsNotGrey()
    {
        using var window = Window();
        Assert.Equal((false, false), Can());
        window.Open(ProjectPlayTests.Write(_folder, "a", hasSound: false));
        Assert.Equal((true, true), Can());
        window.Do(form =>
        {
            form.Menu.Show(form.Editor.Edit);
            Assert.True(form.Menu.ItemOf(Command.ExportFilm).Enabled && form.Menu.ItemOf(Command.ExportPicture).Enabled);
        });

        (bool, bool) Can() => window.Get(form => (form.Commands.CanRun(Command.ExportFilm), form.Commands.CanRun(Command.ExportPicture)));
    }

    [Fact]
    public void Form_StartsWithPlayRange()
    {
        using var window = Swinging(hasSound: true);
        var asked = new List<(string, string, string, bool, string)>();
        window.Dialogs.SaveFile = In("a.avi");
        window.Dialogs.Export = question =>
        {
            using var form = new ExportForm(question);
            asked.Add((form.First.Text, form.Last.Text, form.Rate.Text, form.Sound.Checked, form.Place));
            return null;
        };

        // Without a range the end is the last key.
        window.Run(Command.ExportFilm);
        window.Do(form => form.Session.Playback!.Range = form.Session.Playback.Range with { First = 5, Last = 20 });
        window.Run(Command.ExportFilm);

        Assert.Equal([("0", "60", "30", true, In("a.avi")), ("5", "20", "30", true, In("a.avi"))], asked);
        Assert.Equal("p.avi", window.Dialogs.FileQuestions[0].Name);
        Assert.Empty(Films);

        // Whoever does not give a name is not asked anything else.
        window.Dialogs.SaveFile = null;
        window.Run(Command.ExportFilm);
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void Export_WritesTheFilm()
    {
        using var window = Swinging(hasSound: true);
        window.Do(form => form.Editor.GoTo(12));
        Film(window, "a.avi", form => form.Last.Text = "20");

        Assert.Equal(["a.avi"], Films);
        Assert.Equal(21, AviSound.Read(In("a.avi")).Pictures);
        var (text, place) = Assert.Single(window.Dialogs.Exported);
        Assert.Equal(In("a.avi"), place);
        Assert.Contains("a.avi", text);
        Assert.Contains("21枚", text);
        Assert.Empty(window.Dialogs.Said);
        window.WaitForPictures(2);
        Assert.Equal((12, true, false), window.Get(form => ((int)form.Session.Playback!.Frame, form.Editor.CanEdit, form.Editor.IsExporting)));

        // The choice is there the next time, though not the numbers of this project.
        Film(window, "b.avi", form =>
        {
            Assert.Equal("60", form.Last.Text);
            (form.Last.Text, form.Rate.Text) = ("3", "60");
            ChoosePictures(form);
        });
        Assert.Equal([.. Enumerable.Range(1, 8).Select(i => $"p_{i:D6}.png")], Directory.GetFiles(In("b")).Select(Path.GetFileName).Order());
        Assert.Equal(["a.avi"], Films);
        Assert.Equal(In("b"), window.Dialogs.Exported[1].Place);
        window.Dialogs.Export = question =>
        {
            using var form = new ExportForm(question);
            Assert.Equal(("60", Texts.NumberedPictures), (form.Rate.Text, form.Kinds.Text));
            return null;
        };
        window.Run(Command.ExportFilm);
        Assert.Contains("exportPerSecond", File.ReadAllText(In(@"設定\settings.json")));
        _gpu.CheckDebugLayer();
    }

    /// <summary>What cannot be is said, and the window with the settings comes again, as in MMD, with what was typed.</summary>
    [Fact]
    public void Export_Refused_AsksAgain()
    {
        using var window = Swinging(hasSound: true);
        using var held = File.Open(_folder.Write("s.avi", [1]), FileMode.Open, FileAccess.Read, FileShare.Read);
        var lasts = new List<string>();
        window.Dialogs.SaveFile = In("s.avi");
        window.Dialogs.Export = question =>
        {
            using var form = new ExportForm(question);
            lasts.Add(form.Last.Text);
            form.Last.Text = "7";
            return lasts.Count == 1 ? form.Answer : null;
        };
        window.Run(Command.ExportFilm);

        Assert.Equal(["60", "7"], lasts);
        Assert.Contains("s.avi", Assert.Single(window.Dialogs.Said));
        Assert.Equal(1, held.Length);
        Assert.True(window.Get(form => form.Editor.CanEdit));
    }

    [Fact]
    public void Export_BrokenEffect_Asks()
    {
        using var window = Standing("This is no effect.");
        window.WaitUntil(form => form.Session.UnusableEffects.Length > 0);
        Film(window, "a.avi", form => form.Last.Text = "2");
        Assert.Contains("a.fx", Assert.Single(window.Dialogs.Said));
        Assert.Empty(Films);
        Assert.Empty(window.Dialogs.Exported);

        window.Dialogs.Yes = true;
        Film(window, "a.avi", form => form.Last.Text = "2");
        Assert.Equal(2, window.Dialogs.Said.Count);
        Assert.Equal(["a.avi"], Films);

        // Also at once after a film, when nothing has been drawn anew yet; but not when effects are switched off.
        window.Dialogs.Yes = false;
        Film(window, "b.avi", form => form.Last.Text = "2");
        Assert.Equal(3, window.Dialogs.Said.Count);
        window.Run(Command.UseEffects);
        window.WaitForPictures(3);
        Film(window, "b.avi", form => form.Last.Text = "2");
        Assert.Equal(3, window.Dialogs.Said.Count);
        Assert.Equal(["a.avi", "b.avi"], Films);
    }

    /// <summary>An effect that is not there is in no way in use either.</summary>
    [Fact]
    public void Export_MissingEffect_Asks()
    {
        _folder.Write("a.emm", "[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmx\r\n\r\n[Effect]\r\nPmd1 = weg.fx\r\n"u8.ToArray());
        using var window = Standing();
        Film(window, "a.avi", form => form.Last.Text = "2");
        Assert.Contains("weg.fx", Assert.Single(window.Dialogs.Said));
        Assert.Empty(Films);
    }

    [Fact]
    public void Export_SavesItselfFirst()
    {
        using var window = Swinging();
        var copies = new List<int>();
        window.Dialogs.WhileExporting = (_, _) => copies.Add(Copies.Length);
        Film(window, "a.avi", form => form.Last.Text = "2");
        Assert.Equal(0, copies[0]);

        // Before anything of a codec is touched, as each is a program of somebody else: to make the list opens them all.
        copies.Clear();
        window.Dialogs.WhileExporting = null;
        var codecs = ExportFormTests.Codecs();
        window.Do(form => form.Codecs = codecs with
        {
            List = () => Noted(codecs.List()),
            HasSettings = choice => Noted(false),
            ProblemOf = (_, _, _, _) => Noted<string?>(null),
        });
        MoveBone(window, 3);
        Assert.Empty(Copies);
        window.Dialogs.SaveFile = In("a.avi");
        window.Dialogs.Export = question =>
        {
            using var form = new ExportForm(question);
            form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().First(kind => kind.Format == ExportFormat.Codec);
            return null;
        };
        window.Run(Command.ExportFilm);
        Assert.True(copies.Count >= 3);
        Assert.All(copies, count => Assert.Equal(1, count));
        T Noted<T>(T answer)
        {
            copies.Add(Copies.Length);
            return answer;
        }

        Assert.Equal(3, MainFormTests.Read(Assert.Single(Copies)).Models[0].Now.Bones[0].Move.X);
    }

    [Fact]
    public void Export_LetsNoEditThrough()
    {
        using var window = Swinging();
        MoveBone(window, 1);
        var looked = false;
        window.Dialogs.WhileExporting = (form, export) =>
        {
            looked = true;
            Assert.False(form.Editor.CanEdit);
            foreach (var command in new[] { Command.Undo, Command.Play, Command.NextFrame, Command.New, Command.Open, Command.Save, Command.SaveAs, Command.ExportFilm, Command.ExportPicture, Command.LoadMotion, Command.LipSync, Command.ShiftLipKeys, Command.Blink })
            {
                Assert.False(form.Commands.CanRun(command), $"{command} can be run.");
            }

            MoveBone(window, 9);
            form.Editor.GoTo(30);
            _ = form.Open(In("p.pmm"));
            Assert.Equal(DragDropEffects.None, window.Drop(In("p.pmm")));
            form.Close();
            Assert.False(form.IsDisposed);
        };
        Film(window, "a.avi", form => form.Last.Text = "5");

        Assert.True(looked);
        Assert.Equal((1f, 0, true, "p.pmm"), window.Get(form =>
            (form.Editor.Edit!.Document.Models[0].Now.Bones[0].Move.X, (int)form.Session.Playback!.Frame, form.Editor.CanEdit, form.Editor.Project!.Name)));
        Assert.Equal(["a.avi"], Films);
    }

    /// <summary>The window of the effects can stay open meanwhile, but changes nothing.</summary>
    [Fact]
    public void Export_EffectsCannotBeChanged()
    {
        using var window = Swinging();
        var effects = EffectFormTests.Show(window);
        window.Do(_ => effects.ChooseRows([1]));
        var looked = false;
        window.Dialogs.WhileExporting = (_, _) =>
        {
            looked = true;
            Assert.All(new[] { EffectAction.ChooseFile, EffectAction.Remove, EffectAction.Toggle, EffectAction.Reset, EffectAction.LoadAll, EffectAction.LoadObject }, action => Assert.False(effects.CanDo(action), $"{action}"));
            Assert.False(effects.Context.Items[0].Enabled);
        };
        Film(window, "a.avi", form => form.Last.Text = "5");
        Assert.True(looked);
        window.WaitUntil(_ => effects.CanDo(EffectAction.ChooseFile) && effects.Context.Items[0].Enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Export_Cancel_AsksWhatToKeep(bool keeps)
    {
        _folder.Write("a.avi", [1, 2]);
        using var window = Swinging();
        window.Dialogs.KeepsFilm = keeps;
        window.Dialogs.WhileExporting = (_, export) => Cancel(export);
        Film(window, "a.avi", form => form.Last.Text = Long);

        var question = Assert.Single(window.Dialogs.Said);
        Assert.Contains("残し", question);
        Assert.Equal([1, 2], File.ReadAllBytes(In("a.avi")));
        if (keeps)
        {
            var part = Assert.Single(Films, film => film != "a.avi");
            using var film = new OutputFilm(In(part));
            Assert.Contains($"{film.Count}枚", question);
            Assert.Equal(FilmExportTests.Side, film.Picture(film.Count - 1).Width);
            Assert.Equal(In(part), Assert.Single(window.Dialogs.Exported).Place);
        }
        else
        {
            Assert.Equal(["a.avi"], Films);
            Assert.Empty(window.Dialogs.Exported);
        }

        window.WaitForPictures(2);
        Assert.True(window.Get(form => form.Editor.CanEdit));
    }

    /// <summary>The last step fails, so there is a file that nobody can play. The user hears that, where it is and why, and decides about it.</summary>
    [Theory]
    [InlineData("a.avi", true)]
    [InlineData("a.mp4", true)]
    [InlineData("a.mp4", false)]
    public void Export_NotFinished_AsksAboutTheRest(string name, bool keeps)
    {
        using var window = Swinging();
        FileStream? holder = null;
        window.Dialogs.KeepsFilm = keeps;
        window.Dialogs.WhileExporting = (_, export) =>
        {
            if (export.Progress.Done >= 3 && holder is null)
            {
                holder = FilmExportTests.Hold(_folder.Path, all: true);
            }
        };
        Film(window, name, form => form.Last.Text = Long);
        var part = Directory.GetFiles(_folder.Path, $"*{Texts.Unfinished}*").SingleOrDefault();
        holder!.Dispose();

        var question = Assert.Single(window.Dialogs.Said);
        Assert.Contains("再生できません", question);
        Assert.Contains("残しますか", question);
        Assert.DoesNotContain("残しました", question);
        Assert.Empty(window.Dialogs.Exported);
        Assert.Equal(keeps, part is not null && File.Exists(part));
        if (keeps)
        {
            Assert.Contains(part!, question);
        }
        else
        {
            Assert.Equal(Texts.BrokenIsDeleted, window.Get(form => form.Notice.Message));
        }

        Assert.True(window.Get(form => form.Editor.CanEdit));
    }

    /// <summary>Only what was written now goes, and the folder when it was made for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Export_CancelPictures_TakesThemAway(bool hadFolder)
    {
        if (hadFolder)
        {
            _folder.Write(@"a\p_000001.txt", [1]);
            _folder.Write(@"a\p_099999.png", [1]);
            _folder.Write(@"a\p_000001.png", [1]);
        }

        using var window = Swinging();
        (window.Dialogs.KeepsFilm, window.Dialogs.WhileExporting, window.Dialogs.Yes) = (false, (_, export) => Cancel(export), true);
        Film(window, "a.avi", form =>
        {
            form.Last.Text = Long;
            ChoosePictures(form);
        });

        Assert.Equal(hadFolder, Directory.Exists(In("a")));
        Assert.Equal(hadFolder ? ["p_000001.txt", "p_099999.png"] : [], hadFolder ? Directory.GetFiles(In("a")).Select(f => Path.GetFileName(f)!).Order().ToArray() : []);

        // Those of before are gone already, and do not come back either.
        Assert.Equal(hadFolder, Assert.Single(window.Dialogs.Said, said => said.Contains("残し")).Contains(Texts.ReplacedAreGone));
    }

    /// <summary>For the thread of the window.</summary>
    private static void Cancel(RunningExport export)
    {
        if (export.Progress.Done >= 3)
        {
            export.Cancel();
        }
    }

    [Fact]
    public void Export_WindowsEnds_KeepsTheFile()
    {
        using var window = Swinging();
        MoveBone(window, 1);
        window.Dialogs.WhileExporting = (_, export) =>
        {
            if (export.Progress.Done < 3)
            {
                return;
            }

            window.Dialogs.WhileExporting = null;
            Assert.Equal(1, window.Tell(QueryEnd, 0));

            // It could still go on: another program can say no.
            Assert.False(export.Cancelled.IsCancellationRequested);
            window.Tell(EndSession, 1);
        };
        Film(window, "a.avi", form => form.Last.Text = Long);
        window.WaitForEnd();

        Assert.Empty(window.Dialogs.Said);
        Assert.Empty(window.Dialogs.Exported);
        using var film = new OutputFilm(In(Assert.Single(Films)));
        Assert.InRange(film.Count, 3, 100_000);
        Assert.Single(Copies);
    }

    /// <summary>The same with the window of the program that shows how far it is, which Windows asks and tells before the one behind it.</summary>
    [Fact]
    public void Export_WindowsEnds_WithItsRealWindow()
    {
        using var window = Swinging();
        var (hasEnded, wasCancelled, askedAt) = (false, false, 0);
        window.Dialogs.HasRealProgress = true;
        window.Dialogs.WhileExporting = (_, export) =>
        {
            if (export.Progress.Done < 3 || hasEnded)
            {
                return;
            }

            // Another program can be against it. Then all goes on.
            if (askedAt == 0)
            {
                askedAt = export.Progress.Done;
                foreach (var form in new Form[] { window.Dialogs.Progress!, window.Dialogs.Progress!.Owner! })
                {
                    PlayerWindow.Send(Message.Create(form.Handle, QueryEnd, 0, 0));
                    PlayerWindow.Send(Message.Create(form.Handle, EndSession, 0, 0));
                }
            }

            if (export.Progress.Done < askedAt + 10)
            {
                return;
            }

            Assert.True(window.Dialogs.Progress!.Visible);
            Assert.False(export.Cancelled.IsCancellationRequested);
            hasEnded = true;
            var progress = window.Dialogs.Progress!.Handle;
            PlayerWindow.Send(Message.Create(progress, QueryEnd, 0, 0));
            Assert.Equal(1, window.Tell(QueryEnd, 0));
            Assert.False(export.Cancelled.IsCancellationRequested);
            PlayerWindow.Send(Message.Create(progress, EndSession, 1, 0));
            wasCancelled = export.Cancelled.IsCancellationRequested;
            window.Tell(EndSession, 1);
        };
        Film(window, "a.avi", form => form.Last.Text = Long);
        window.WaitForEnd();

        Assert.True(wasCancelled);
        Assert.Empty(window.Dialogs.Said);
        using var film = new OutputFilm(In(Assert.Single(Films)));
        Assert.InRange(film.Count, 13, 100_000);
    }

    /// <summary>A film cannot go on where it was stopped, so no key that was meant for something else does it.</summary>
    [Fact]
    public void Export_OnlyEscapeStops()
    {
        using var window = Swinging();
        var wasCancelled = new List<bool>();
        (window.Dialogs.HasRealProgress, window.Dialogs.KeepsFilm) = (true, false);
        window.Dialogs.WhileExporting = (_, export) =>
        {
            if (export.Progress.Done < 3 || wasCancelled.Count > 0)
            {
                return;
            }

            var progress = window.Dialogs.Progress!;
            var focused = progress.ActiveControl ?? progress;
            foreach (var key in Typed())
            {
                const int keyDown = 0x100, keyUp = 0x101;
                var down = Message.Create(focused.Handle, keyDown, (nint)key, 0);
                if (!focused.PreProcessMessage(ref down))
                {
                    PlayerWindow.Send(down);
                }

                PlayerWindow.Send(Message.Create(focused.Handle, keyUp, (nint)key, 0));
                focused = progress.ActiveControl ?? progress;
                wasCancelled.Add(export.Cancelled.IsCancellationRequested);
            }
        };
        Film(window, "a.avi", form => form.Last.Text = Long);
        Assert.Equal([.. Enumerable.Repeat(false, Typed().Length - 1), true], wasCancelled);

        // Whatever moves the focus, an Enter after it must not stop the film.
        static Keys[] Typed() =>
        [
            Keys.Enter, Keys.Space,
            .. new[] { Keys.Tab, Keys.Left, Keys.Right, Keys.Up, Keys.Down }.SelectMany(key => new[] { key, Keys.Enter, Keys.Space }),
            Keys.Escape,
        ];
    }

    /// <summary>With the real encoder. The kind decides what the file is, whatever name was given first, and the next film begins with it.</summary>
    [Fact]
    public void Export_WritesAnMp4()
    {
        using var window = Swinging(hasSound: true);
        Film(window, "a.avi", form =>
        {
            form.Last.Text = "20";
            form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().First(kind => kind.Format == ExportFormat.Mp4);
        });
        Assert.Empty(Films);
        Assert.Equal(In("a.mp4"), Assert.Single(window.Dialogs.Exported).Place);
        using (var film = new Mp4Reader(In("a.mp4")))
        {
            Assert.Equal((FilmExportTests.Side, FilmExportTests.Side, true), (film.Width, film.Height, film.HasSound));
            Assert.Equal(21, film.Pictures().Count());
        }

        Assert.Equal(("p.avi", ".avi"), (window.Dialogs.FileQuestions[0].Name, window.Dialogs.FileQuestions[0].Endings[0][0]));
        window.Dialogs.SaveFile = null;
        window.Run(Command.ExportFilm);
        Assert.Equal(("p.mp4", ".mp4"), (window.Dialogs.FileQuestions[1].Name, window.Dialogs.FileQuestions[1].Endings[0][0]));
        Assert.All(window.Dialogs.FileQuestions, question => Assert.Equal(question.Filter.Split('|').Length / 2, question.Endings.Length));
        Assert.All(window.Dialogs.FileQuestions, question => Assert.DoesNotContain("AVI", question.Title));
        Assert.All(window.Dialogs.FileQuestions, question => Assert.Contains(question.Endings[0][0], question.Filter.Split('|')[1]));
    }

    /// <summary>The window for names has asked about another name. Whoever says no can change the settings again.</summary>
    [Fact]
    public void Export_OverAnotherFile_Asks()
    {
        _folder.Write("a.mp4", [1]);
        using var window = Swinging();
        var times = 0;
        window.Dialogs.SaveFile = In("a.avi");
        window.Dialogs.Export = question => ++times > 1 ? null : Answered(question, form =>
        {
            form.Last.Text = "2";
            form.Kinds.SelectedItem = form.Kinds.Items.Cast<ExportKind>().First(kind => kind.Format == ExportFormat.Mp4);
        });
        window.Run(Command.ExportFilm);
        Assert.Contains("a.mp4", Assert.Single(window.Dialogs.Said));
        Assert.Equal((2, 1), (times, File.ReadAllBytes(In("a.mp4")).Length));

        (times, window.Dialogs.Yes) = (0, true);
        window.Run(Command.ExportFilm);
        using var film = new Mp4Reader(In("a.mp4"));
        Assert.Equal(3, film.Pictures().Count());
    }

    /// <summary>Nobody was asked about a file that somebody puts there later: while the settings are open, or while the film is written.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Export_NameIsTakenMeanwhile_KeepsBoth(bool isWriting)
    {
        using var window = Swinging();
        if (isWriting)
        {
            window.Dialogs.WhileExporting = (_, _) => _folder.Write("a.avi", [1]);
        }

        Film(window, "a.avi", form =>
        {
            form.Last.Text = "2";
            if (!isWriting)
            {
                _folder.Write("a.avi", [1]);
            }
        });
        Assert.Equal(["a (2).avi", "a.avi"], Films);
        Assert.Equal([1], File.ReadAllBytes(In("a.avi")));
        Assert.Contains("a (2).avi", Assert.Single(window.Dialogs.Said));
        using var film = new OutputFilm(In("a (2).avi"));
        Assert.Equal(3, film.Count);
    }

    /// <summary>It closes by itself when the film is done.</summary>
    [Fact]
    public void Export_WithItsRealWindow_Ends()
    {
        using var window = Swinging();
        window.Dialogs.HasRealProgress = true;
        Film(window, "a.avi", form => form.Last.Text = "5");
        Assert.Equal(["a.avi"], Films);
        Assert.Single(window.Dialogs.Exported);
    }

    /// <summary>A name with a point in it, and a name for another kind than the chosen one.</summary>
    [Fact]
    public void Names_GetTheEndingOfTheirKind()
    {
        using var window = Standing();
        Film(window, "踊り.v2", form => form.Last.Text = "1");
        Assert.Equal(["踊り.v2.avi"], Films);
        Film(window, "B.AVI", form => form.Last.Text = "1");
        Assert.Contains("B.AVI", Films);

        // The user was asked about the name that he has written. Now it is another one, and there is such a file.
        var before = File.ReadAllBytes(In("踊り.v2.avi"));
        Film(window, "踊り.v2", form => form.Last.Text = "2");
        Assert.Contains("踊り.v2.avi", Assert.Single(window.Dialogs.Said));
        Assert.Equal(before, File.ReadAllBytes(In("踊り.v2.avi")));
        window.Dialogs.Yes = true;
        Film(window, "踊り.v2", form => form.Last.Text = "2");
        Assert.NotEqual(before, File.ReadAllBytes(In("踊り.v2.avi")));

        // The kind decides, not the ending.
        foreach (var (name, kind, written, first) in new[]
        {
            ("1.bmp", 0, "1.png", (byte)0x89), ("2.v3", 0, "2.v3.png", (byte)0x89), ("3.png", 1, "3.bmp", (byte)'B'), ("4.bmp", 2, "4.jpg", (byte)0xFF), ("5.jpeg", 2, "5.jpeg", (byte)0xFF), ("6", 0, "6.png", (byte)0x89),
        })
        {
            (window.Dialogs.SaveFile, window.Dialogs.SaveKind) = (In(name), kind);
            window.Run(Command.ExportPicture);
            window.WaitUntil(form => !form.Editor.IsExporting);
            Assert.True(File.Exists(In(written)), $"{name} {kind}: {string.Join('|', Directory.GetFiles(_folder.Path).Select(Path.GetFileName))}");
            Assert.Equal(first, File.ReadAllBytes(In(written))[0]);
            Assert.Equal(In(written), window.Dialogs.Exported[^1].Place);
            Assert.True(name == written || !File.Exists(In(name)));
        }

        // The filter has as many kinds as there are endings.
        Assert.All(window.Dialogs.FileQuestions, question => Assert.Equal(question.Filter.Split('|').Length / 2, question.Endings.Length));
    }

    [Theory]
    [InlineData("b.pmx")]
    [InlineData("b.pmm")]
    public void Drop_WhileAPictureIsWritten_SaysWhy(string name)
    {
        using var window = Standing();
        _folder.Write(name, [1]);
        window.Dialogs.SaveFile = In("a.png");
        var goesOn = window.Stop();
        window.Run(Command.ExportPicture);
        Assert.True(window.Get(form => form.Editor.IsExporting));
        window.Drop(In(name));
        window.WaitUntil(form => form.Notice.Message.Contains(name));
        Assert.Contains(Texts.WhileExporting, window.Get(form => form.Notice.Message));
        goesOn.Set();
        window.WaitUntil(form => !form.Editor.IsExporting);
        Assert.True(File.Exists(In("a.png")));
    }

    [Fact]
    public void Export_KeepsAwakeOnlyMeanwhile()
    {
        using var window = Swinging();
        Assert.Equal((0, 0), window.Awake);
        var during = (0, 0);
        window.Dialogs.WhileExporting = (_, export) =>
        {
            if (export.Progress.Done > 0 && !export.Cancelled.IsCancellationRequested)
            {
                during = window.Awake;
                export.Cancel();
            }
        };
        Film(window, "a.avi", form => form.Last.Text = Long);
        Assert.Equal((1, 0), during);
        Assert.Equal((1, 1), window.Awake);
    }

    [Fact]
    public void Picture_HasUnregisteredPose()
    {
        Image before, after;
        Project project;
        using (var window = Standing())
        {
            window.Do(form => form.Editor.WorkOn(0));
            before = Picture(window, "1.png");
            MoveBone(window, 4);
            after = Picture(window, "2.png");
            Assert.True(window.Get(form => form.Editor.Edit!.Document.Models[0].Now.Bones[0].Move.X) == 4);
            project = window.Session.Project!.With(window.Get(form => form.Editor.Edit!.Document));

            // Where there are keys it is the motion again.
            window.Do(form => form.Editor.GoTo(5));
            Assert.Equal(before.Rgba, Picture(window, "3.png").Rgba);
        }

        Assert.NotEqual(before.Rgba, after.Rgba);
        Assert.Equal((FilmExportTests.Side, FilmExportTests.Side), (after.Width, after.Height));

        // And no marks of the bones, though they are to be seen in the window.
        Assert.Equal(Expected(project).Rgba, after.Rgba);
        Assert.Contains(after.Rgba.Where((_, i) => i % 4 == 3), alpha => alpha == 0);
        Assert.Contains(after.Rgba.Where((_, i) => i % 4 == 3), alpha => alpha == 255);
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void Picture_HasAxesWhenShown()
    {
        Image with, without;
        Project project;
        using (var window = Standing())
        {
            Show(true);
            with = Picture(window, "1.png");
            project = window.Session.Project!;
            Show(false);
            without = Picture(window, "2.png");

            void Show(bool shows) => window.Do(form => form.Editor.Do("座標軸", (PmmDocument document) => document with { Settings = document.Settings with { ShowsAxes = shows } }));
        }

        Assert.NotEqual(with.Rgba, without.Rgba);
        Assert.Equal(Expected(project).Rgba, with.Rgba);
        Assert.Equal(Expected(project, hasAxes: false).Rgba, without.Rgba);
    }

    [Fact]
    public void Picture_BmpJpegPng()
    {
        using var window = Standing();
        var png = Picture(window, "a.png");
        Assert.Equal(png.Rgba, Picture(window, "b.bmp").Rgba.Select((value, i) => i % 4 == 3 ? png.Rgba[i] : value));
        Assert.Equal(png.Rgba, File.ReadAllBytes(In("b.bmp"))[54..].Chunk(FilmExportTests.Side * 4).Reverse().SelectMany(row => row.Chunk(4)).SelectMany(p => new[] { p[2], p[1], p[0], p[3] }));
        foreach (var name in new[] { "c.jpg", "d.JPEG" })
        {
            Assert.True(png.Rgba.Zip(Picture(window, name).Rgba).Where((_, i) => i % 4 != 3).Average(p => Math.Abs(p.First - p.Second)) < 4);
            Assert.Equal(0xD8FF, BitConverter.ToUInt16(File.ReadAllBytes(In(name))));
        }

        Assert.Equal([In("a.png"), In("b.bmp"), In("c.jpg"), In("d.JPEG")], window.Dialogs.Exported.Select(e => e.Place));
        Assert.Empty(window.Dialogs.Said);
    }

    /// <summary>A picture that the effect of a model reads must not be lost.</summary>
    [Fact]
    public void Picture_OverTheProject_IsRefused()
    {
        var texture = Path.GetFullPath(In("t.png"));
        PngWriter.Save(texture, new Image(1, 1, [1, 2, 3, 255]));
        var before = File.ReadAllBytes(texture);
        using var window = Standing(FxScene.Vs + """
            texture T < string ResourceName = "t.png"; >;
            sampler S = sampler_state { texture = <T>; };
            float4 ps() : COLOR0 { return tex2D(S, float2(0, 0)); }
            technique X < string MMDPass = "object"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """);
        Assert.Empty(window.Session.UnusableEffects);
        window.Dialogs.SaveFile = texture;
        window.Run(Command.ExportPicture);
        window.WaitUntil(form => !form.Editor.IsExporting);
        Assert.Contains("t.png", Assert.Single(window.Dialogs.Said));
        Assert.Equal(before, File.ReadAllBytes(texture));
    }

    [Fact]
    public void Picture_BiggerThanTheWindow()
    {
        const int width = 2560, height = 1440;
        Image picture;
        Project project;
        using (var window = Standing())
        {
            Resize(window, width, height);
            picture = Picture(window, "a.png");
            window.WaitForPictures(2);
            project = window.Session.Project!;
            Assert.True(window.Size.Width < width);
        }

        Assert.Equal((width, height), (picture.Width, picture.Height));
        Assert.True(Expected(project).Rgba.AsSpan().SequenceEqual(picture.Rgba));
        _gpu.CheckDebugLayer();
    }

    /// <summary>The frame at which the user wants it: the film stops there.</summary>
    [Fact]
    public void Picture_WhilePlaying_StopsTheFilm()
    {
        using var window = Swinging();
        window.Run(Command.Play);
        window.WaitUntil(form => form.Session.Playback!.Frame > 2);
        Picture(window, "a.png");
        Assert.False(window.Get(form => form.Session.Playback!.IsPlaying));
        window.WaitUntil(form => form.Editor.CanEdit);
    }
}
