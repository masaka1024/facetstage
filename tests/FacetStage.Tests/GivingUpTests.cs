using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>What the user does not want to wait for: a project or a model on its way, or a picture that takes long. Then all is as it was before.</summary>
[Collection(GpuCollection.Name)]
public sealed class GivingUpTests : IDisposable
{
    /// <summary>How long a slowed step takes, in milliseconds. A new begin has 60 of them.</summary>
    private const int Slow = 100;

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private volatile bool _isSlow;

    /// <summary>While it is there, a step waits for it: so a test decides what comes while a picture is calculated.</summary>
    private volatile ManualResetEventSlim? _goesOn;
    private int _steps;

    /// <summary>The step that is on its way fails, when it goes on.</summary>
    private volatile bool _fails;

    public GivingUpTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
    }

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    /// <summary>A pendulum at frame 10, with one step to take back and one to do again.</summary>
    private PlayerWindow Opened()
    {
        WritePendulum(_folder);
        var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Session.Stepping = Step;
        window.Open(In("p.pmm"));
        window.Do(form =>
        {
            form.Editor.GoTo(10);
            form.Editor.Do("一", (PmmDocument document) => ModelEdits.SetEdgeSize(document, 0, 2));
            form.Editor.Do("二", (PmmDocument document) => ModelEdits.SetEdgeSize(document, 0, 3));
            form.Editor.Undo();
        });
        window.WaitForPictures(3);
        return window;
    }

    /// <summary>With physics, and its bodies come to rest at each new begin.</summary>
    private static void WritePendulum(TempFolder folder) => folder.Write("p.pmm", ProjectFormat.Bytes(FilmExportTests.Pendulum(folder).Document));

    private void Step()
    {
        Interlocked.Increment(ref _steps);
        if (_isSlow)
        {
            Thread.Sleep(Slow);
        }

        _goesOn?.Wait(PlayerWindow.Patience);
        if (_fails)
        {
            throw new InvalidOperationException("x");
        }
    }

    /// <summary>The picture stands still in the middle of its calculation, and the button is there. It goes on when that is set.</summary>
    private ManualResetEventSlim Standing(PlayerWindow window, Action<MainForm> action)
    {
        var goesOn = new ManualResetEventSlim();
        (_goesOn, _steps) = (goesOn, 0);
        window.Do(action);
        window.WaitUntil(form => Volatile.Read(ref _steps) >= 1 && form.Notice.IsWaiting && form.Notice.Message == Texts.IsCalculating);
        return goesOn;
    }

    private void GoOn(ManualResetEventSlim goesOn)
    {
        _goesOn = null;
        goesOn.Set();
    }

    /// <summary>For the thread of the window, which does nothing else meanwhile: some pictures come after the one that was given up, before the project hears of it.</summary>
    private static void LetPicturesCome(MainForm form)
    {
        var until = form.Session.Shown + 3;
        Assert.True(SpinWait.SpinUntil(() => form.Session.Shown >= until, PlayerWindow.Patience));
    }

    /// <summary>At frame 10, with a pose that is in no key.</summary>
    private PlayerWindow Posed()
    {
        var window = Opened();
        window.Do(form =>
        {
            form.SlowAfter = TimeSpan.FromSeconds(0.2);
            form.Editor.Do("三", (PmmDocument document) => PoseEdits.SetBone(document, 0, 0, new Vector3(0.5f, 0, 0), Quaternion.Identity));
        });

        // Until nothing swings any more.
        window.WaitForRest();
        return window;
    }

    /// <summary>Until some steps of a slow picture are done.</summary>
    private void Slowed(PlayerWindow window, Action<MainForm> action)
    {
        (_isSlow, _steps) = (true, 0);
        window.Do(action);
        window.WaitUntil(_ => Volatile.Read(ref _steps) >= 3);
    }

    /// <summary>What it takes to stop, in steps: one is on its way, and one can begin before the button is heard. And there are pictures again.</summary>
    private void IsBackSoon(PlayerWindow window, Action<MainForm> giveUp)
    {
        var (shown, start) = (window.Session.Shown, Stopwatch.GetTimestamp());
        window.Do(giveUp);
        var steps = Volatile.Read(ref _steps);
        window.WaitUntil(form => form.Session.Shown >= shown + 2 && !form.Notice.IsWaiting);
        var took = Stopwatch.GetElapsedTime(start);
        Assert.InRange(Volatile.Read(ref _steps) - steps, 0, 2);
        Assert.True(took < TimeSpan.FromSeconds(Slow * 30 / 1000.0), took.ToString());
        _isSlow = false;
    }

    private static void PressButton(MainForm form)
    {
        Assert.Equal((true, Texts.GiveUpButton), (form.Notice.IsWaiting, form.Notice.Button.Text));
        form.Notice.Button.PerformClick();
    }

    private static object State(PlayerWindow window) => window.Get(form => (form.Text, form.Editor.Edit!.Document, form.Editor.Edit.Effects, form.Editor.Edit.UndoName, form.Editor.Edit.RedoName, form.Editor.Edit.IsChanged, form.Editor.Edit.Edits));

    private static string Notice(PlayerWindow window) => window.Get(form => form.Notice.Message);

    /// <summary>A picture that is begun after this call: one can be on its way that has looked before how large the window is, while the notice took some of the height.</summary>
    private static FacetStage.Formats.Image FromNowOn(PlayerWindow window)
    {
        window.WaitForPictures(2);
        return window.Picture();
    }

    private static void AssertSame(FacetStage.Formats.Image expected, FacetStage.Formats.Image actual)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        Assert.Equal(expected.Rgba, actual.Rgba);
    }

    /// <summary>The notice takes some of the height.</summary>
    private static FacetStage.Formats.Image WithoutNotice(PlayerWindow window)
    {
        window.Do(form => form.Notice.Clear());
        return FromNowOn(window);
    }

    private static void CanStillBeEdited(PlayerWindow window)
    {
        window.WaitUntil(form => form.Editor.CanEdit);
        window.Run(Command.Redo);
        window.WaitForPictures(3);
        Assert.Equal(3, window.Session.Project!.Document.Models[0].EdgeSize);
        window.Run(Command.Undo);
        window.WaitForPictures(3);
        Assert.Equal(2, window.Session.Project!.Document.Models[0].EdgeSize);
    }

    [Fact]
    public void Opening_GivenUp_KeepsTheProjectBefore()
    {
        using var window = Opened();
        using var other = new TempFolder();
        WritePendulum(other);
        window.Dialogs.Save = SaveAnswer.Discard;
        var (before, picture) = (State(window), window.Picture());
        Slowed(window, form => _ = form.Open(Path.Combine(other.Path, "p.pmm")));
        window.WaitUntil(form => form.Notice.Message == Texts.IsOpening("p.pmm"));
        IsBackSoon(window, PressButton);
        Assert.False(window.Get(form => form.Editor.IsOpening));
        Assert.Equal((before, ""), (State(window), Notice(window)));
        AssertSame(picture, FromNowOn(window));
        CanStillBeEdited(window);
        _gpu.CheckDebugLayer();
    }

    /// <summary>While its file is read, and while its first picture is calculated.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Model_GivenUp_KeepsTheProjectBefore(bool whileReading)
    {
        using var window = Opened();
        var (before, picture) = (State(window), window.Picture());
        using var goesOn = new ManualResetEventSlim();
        window.Dialogs.File = _folder.Write("b.pmd", SmallPmd.WritePendulum());
        if (whileReading)
        {
            window.Do(form => form.Editor.Reading = () => goesOn.Wait(PlayerWindow.Patience));
            window.Run(Command.LoadModel);
            window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message == Texts.IsReading("b.pmd"));
            window.Do(PressButton);
            window.WaitUntil(form => !form.Editor.IsReading);
        }
        else
        {
            Slowed(window, form => form.Commands.Run(Command.LoadModel));
            window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message.Contains(Texts.PreparingFiles));
            IsBackSoon(window, PressButton);
        }

        window.WaitUntil(form => form.Editor.CanEdit);
        Assert.Equal((Texts.ReadingGivenUp, false), window.Get(form => (form.Notice.Message, form.Notice.IsWaiting)));
        Assert.Equal(before, State(window));
        goesOn.Set();
        AssertSame(picture, WithoutNotice(window));
        Assert.Single(window.Session.Project!.Models);
        CanStillBeEdited(window);

        // The next time it comes.
        window.Run(Command.LoadModel);
        window.WaitUntil(form => form.Session.Project!.Models.Length == 2 && form.Editor.CanEdit);
        _gpu.CheckDebugLayer();
    }

    /// <summary>Another frame has a new begin. Also what is in no key is still there, as nobody has gone to that frame.</summary>
    [Fact]
    public void SlowFrame_GivenUp_CanStillBeEdited()
    {
        using var window = Opened();
        window.Do(form =>
        {
            Assert.Equal(TimeSpan.FromSeconds(5), form.SlowAfter);
            form.SlowAfter = TimeSpan.FromSeconds(1);
            form.Editor.Do("三", (PmmDocument document) => PoseEdits.SetBone(document, 0, 0, new Vector3(0.5f, 0, 0), Quaternion.Identity));
            form.Editor.Undo();
            form.Editor.Redo();
        });
        window.WaitForRest();
        var (before, picture) = (State(window), window.Picture());
        Slowed(window, form => form.Editor.GoTo(40));
        Assert.NotEqual(Texts.IsCalculating.ToString(), Notice(window));
        window.WaitUntil(form => form.Notice.IsWaiting);
        Assert.Equal(Texts.IsCalculating, Notice(window));
        IsBackSoon(window, form => Assert.True(Key(form, Keys.Escape)));
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal((10, false), (window.Get(form => form.Editor.Edit!.Frame), window.Playback.IsPlaying));
        Assert.Equal(before, State(window));
        AssertSame(picture, WithoutNotice(window));

        // What comes next is done, and it goes there when there is time.
        window.Do(form => form.Editor.Undo());
        window.WaitForPictures(3);
        window.Do(form => form.Editor.GoTo(40));
        window.WaitUntil(form => form.Session.Pose is { Frame: 40 });
        _gpu.CheckDebugLayer();
    }

    /// <summary>The frame was left and came again, without the pose that is in no key: that is what was seen, and to go there is still a step.</summary>
    [Fact]
    public void SlowFrame_GivenUpAfterThereAndBack_KeepsWhatWasSeenLast()
    {
        using var window = Opened();
        window.Do(form =>
        {
            form.SlowAfter = TimeSpan.FromSeconds(1);
            form.Editor.Do("三", (PmmDocument document) => PoseEdits.SetBone(document, 0, 0, new Vector3(0.5f, 0, 0), Quaternion.Identity));
        });
        window.WaitForPictures(3);
        var posed = window.Get(form => form.Editor.Edit!.Document);
        window.Do(form => form.Editor.GoTo(11));
        window.WaitForPictures(3);
        window.Do(form => form.Editor.GoTo(10));
        window.WaitForPictures(3);
        var (before, picture) = (State(window), window.Picture());
        Slowed(window, form => form.Editor.GoTo(40));
        window.WaitUntil(form => form.Notice.IsWaiting);
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal(before, State(window));
        AssertSame(picture, WithoutNotice(window));
        window.Do(form => form.Editor.Undo());
        Assert.Same(posed, window.Get(form => form.Editor.Edit!.Document));
    }

    /// <summary>It takes a moment until the calculation has stopped. What the user does meanwhile he wants, other than what he has given up.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsDone_WhileItStops_Stays(bool plays)
    {
        using var window = Opened();
        window.Do(form =>
        {
            form.SlowAfter = TimeSpan.FromSeconds(1);
            window.Playback.Range = window.Playback.Range with { StartsAtShown = true, Stays = false, Last = 100000 };
        });
        Slowed(window, form => form.Editor.GoTo(40));
        window.WaitUntil(form => form.Notice.IsWaiting);
        window.Do(form =>
        {
            PressButton(form);
            if (plays)
            {
                window.Playback.Play();
            }
            else
            {
                form.Editor.GoTo(20);
            }

            _isSlow = false;
        });
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp);
        window.WaitForPictures(3);
        if (plays)
        {
            // Where it comes back to is where it began.
            Assert.True(window.Playback.IsPlaying);
            window.Do(_ => window.Playback.Stop());
            Assert.Equal(10, window.Playback.Frame);
        }
        else
        {
            window.WaitUntil(form => form.Editor.CanEdit && form.Session.Pose is { Frame: 20 });
            Assert.Equal((20, 20.0), (window.Get(form => form.Editor.Edit!.Frame), window.Playback.Frame));
        }

        _gpu.CheckDebugLayer();
    }

    /// <summary>What played when he said so ends, also when he goes to another frame before it has.</summary>
    [Fact]
    public void Film_GivenUp_EndsAlsoWhenSomebodyGoesElsewhereMeanwhile()
    {
        using var window = Posed();
        window.Do(_ => window.Playback.Range = window.Playback.Range with { Last = 100000 });
        using var goesOn = Standing(window, _ => window.Playback.Play());
        window.Do(form =>
        {
            Assert.True(window.Playback.IsPlaying);
            PressButton(form);
            form.Editor.GoTo(20);
        });
        GoOn(goesOn);
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp);
        window.WaitForPictures(3);
        Assert.Equal((false, 20.0), (window.Playback.IsPlaying, window.Playback.Frame));
        window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Frame == 20 && form.Session.Pose is { Frame: 20 });
        _gpu.CheckDebugLayer();
    }

    /// <summary>He plays the film before the project has heard that it is back: with the end of the film the pose is there again, as nobody has gone to the other frame.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Film_BegunWhileItStops_LeavesThePose(bool startsAtShown)
    {
        using var window = Posed();
        window.Do(_ => window.Playback.Range = window.Playback.Range with { StartsAtShown = startsAtShown, Stays = false, Last = 100000 });
        var before = State(window);
        using var goesOn = Standing(window, form => form.Editor.GoTo(40));
        window.Do(form =>
        {
            PressButton(form);
            window.Playback.Play();
            GoOn(goesOn);
            LetPicturesCome(form);
            Assert.True(window.Playback.IsPlaying);
            window.Playback.Stop();
        });
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal((10.0, before), (window.Playback.Frame, State(window)));
        window.WaitForPictures(3);
        Assert.NotNull(window.Get(form => form.Session.PoseOf(form.Editor.Edit!.Document, PlayerWindow.Patience)));
        _gpu.CheckDebugLayer();
    }

    /// <summary>
    /// He goes on while the picture of the first frame is still being calculated, and gives up then. Pictures come after that before the project hears of it. Even so all is as with
    /// the last picture that was seen, also when the frame has the same number, and when a picture is
    /// written meanwhile, which is to have all that waited.
    /// </summary>
    [Theory]
    [InlineData(50, false, false)]
    [InlineData(10, false, false)]
    [InlineData(50, true, false)]
    [InlineData(10, true, false)]
    [InlineData(50, false, true)]
    [InlineData(10, false, true)]
    [InlineData(50, true, true)]
    [InlineData(10, true, true)]
    public void SeveralFrames_GivenUp_KeepThePose(int second, bool goesElsewhere, bool isWritten)
    {
        using var window = Posed();
        var (before, picture) = (State(window), window.Picture());
        using var goesOn = Standing(window, form => form.Editor.GoTo(40));
        using var goesOnAgain = new ManualResetEventSlim();
        window.Do(form =>
        {
            form.Editor.GoTo(second);
            PressButton(form);
            GoOn(goesOn);
            LetPicturesCome(form);
            if (isWritten)
            {
                Assert.True(form.Session.Picture().Wait(PlayerWindow.Patience));
                LetPicturesCome(form);
                Assert.Same(form.Editor.Edit!.Document, form.Session.Project!.Document);
            }

            if (goesElsewhere)
            {
                (_goesOn, _steps) = (goesOnAgain, 0);
                form.Editor.GoTo(60);
            }
        });
        if (goesElsewhere)
        {
            // And that one is given up, too.
            window.WaitUntil(form => Volatile.Read(ref _steps) >= 1 && form.Notice.IsWaiting);
            window.Do(PressButton);
            GoOn(goesOnAgain);
        }

        window.WaitUntil(form => !form.Notice.IsWaiting && form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal(before, State(window));
        if (isWritten)
        {
            // The bodies have moved for that picture.
            window.WaitForPictures(3);
            Assert.NotNull(window.Get(form => form.Session.PoseOf(form.Editor.Edit!.Document, PlayerWindow.Patience)));
        }
        else
        {
            AssertSame(picture, WithoutNotice(window));
        }
        _gpu.CheckDebugLayer();
    }

    /// <summary>A picture that takes long does not lead away from the whole screen: there it says so in a corner, and goes on when it is done. The way back is open meanwhile, and there it can be given up.</summary>
    [Theory]
    [InlineData(false, Keys.Escape)]
    [InlineData(true, Keys.Escape)]
    [InlineData(false, Keys.Alt | Keys.Enter)]
    [InlineData(true, Keys.Alt | Keys.Enter)]
    public void Full_WaitsForThePicture(bool isApart, Keys back)
    {
        using var window = Posed();
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        window.Run(Command.FullScreen);
        window.WaitForPictures(3);
        Assert.Null(Corner(window));
        using (var goesOn = Standing(window, form => form.Editor.GoTo(40)))
        {
            Assert.True(window.Get(form => form.Home.Full.IsOn));
            Assert.Equal(Texts.CalculatingInFull, Corner(window));
            window.Do(form =>
            {
                // Small, and not in the way of the keys.
                var (cover, corner) = (form.Home.Full.Window!, CornerOf(form)!);
                Assert.True(cover.ClientRectangle.Contains(corner.Bounds) && corner.Width < cover.Width / 2 && corner.Height < cover.Height / 8, $"{corner.Bounds}");
                Assert.Same(form.Picture, cover.ActiveControl);
            });
            GoOn(goesOn);
        }

        window.WaitUntil(form => !form.Notice.IsWaiting);
        window.WaitForPictures(3);
        Assert.Equal((true, 40.0, "", null), (window.Get(form => form.Home.Full.IsOn), window.Playback.Frame, Notice(window), Corner(window)));

        // The next one is not waited for.
        window.Do(form => form.Editor.Do("四", (PmmDocument document) => PoseEdits.SetBone(document, 0, 0, new Vector3(0.7f, 0, 0), Quaternion.Identity)));
        window.WaitForRest();
        var before = State(window);
        using var stands = Standing(window, form => form.Editor.GoTo(90));
        window.Do(form =>
        {
            Assert.True(form.Home.Full.IsOn);
            Press(form.Home.Full.Window!, form, back);
            Assert.False(form.Home.Full.IsOn);
            Assert.Same(form.Home.Home, form.Picture.FindForm());
            Assert.Equal((true, true, Texts.IsCalculating.ToString()), (form.Notice.Visible, form.Notice.IsWaiting, form.Notice.Message));

            // And there again, which it does not take back.
            form.Commands.Run(Command.FullScreen);
            Assert.Equal(Texts.CalculatingInFull, CornerOf(form)?.Text);
            Press(form.Home.Full.Window!, form, back);
            PressButton(form);
        });
        GoOn(stands);
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal((before, false), (State(window), window.Get(form => form.Home.Full.IsOn)));
        _gpu.CheckDebugLayer();
    }

    /// <summary>Whatever else there is to say or to ask leads back as before, also while a picture is calculated, and so does an error in that.</summary>
    [Theory]
    [InlineData("notice")]
    [InlineData("question")]
    [InlineData("error")]
    public void Full_WhileCalculating_LeavesForAllElse(string what)
    {
        using var window = Posed();
        window.Run(Command.FullScreen);
        using var goesOn = Standing(window, form => form.Editor.GoTo(40));
        Assert.True(window.Get(form => form.Home.Full.IsOn));
        switch (what)
        {
            case "notice":
                window.Do(form => ((Messages)typeof(MainForm).GetField("_messages", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!).Say("x"));
                window.Do(form => Assert.Equal((false, Texts.Lines("x", Texts.IsCalculating)), (form.Home.Full.IsOn, form.Notice.Message)));
                break;
            case "question":
                var isOn = true;
                window.Do(form => window.Dialogs.WhileAskedElse = () => isOn = form.Home.Full.IsOn);
                window.Run(Command.ChooseMmd);
                Assert.False(isOn);
                break;
            default:
                _fails = true;
                break;
        }

        GoOn(goesOn);
        window.WaitUntil(form => what == "error" ? form.StartText.Length > 0 : !form.Notice.IsWaiting);
        Assert.False(window.Get(form => form.Home.Full.IsOn));
    }

    /// <summary>What the whole screen says in its corner; null when nothing is there.</summary>
    private static string? Corner(PlayerWindow window) => window.Get(form => CornerOf(form)?.Text);

    private static Label? CornerOf(MainForm form) => form.Home.Full.Window!.Controls.OfType<Label>().SingleOrDefault(label => label.Visible);

    private static void Press(Form from, MainForm form, Keys key)
    {
        var message = Message.Create(from.Handle, 0x100, (nint)(key & Keys.KeyCode), 0);
        Assert.True(form.TakeKey(from, ref message, key));
    }

    /// <summary>To go to a frame takes two calls. A picture between them has the project of the one frame at the other, which nobody has asked for: it is not what was seen.</summary>
    [Fact]
    public void PictureBetweenTwoCalls_IsNotWhatWasSeen()
    {
        using var window = Posed();
        var seen = window.Get(form => form.Editor.Edit!.Document);
        Assert.Same(seen, window.Session.SeenDocument);
        window.Do(form =>
        {
            form.Session.Use(new NowValues(seen).At(40), form.Editor.Edit!.Effects);
            LetPicturesCome(form);
            Assert.Same(seen, form.Session.SeenDocument);
        });
        using var goesOn = Standing(window, _ => window.Playback.Seek(40));
        window.Do(form =>
        {
            PressButton(form);
            GoOn(goesOn);
            LetPicturesCome(form);
            Assert.Equal(10, window.Playback.Frame);
            Assert.Same(seen, window.Playback.Back);
            window.Playback.Seek(40);
            LetPicturesCome(form);
            Assert.Equal(40, form.Session.SeenDocument!.Settings.CurrentFrame);
        });
    }

    /// <summary>A film in which each picture takes too long: the button stays, and with it the film stops.</summary>
    [Fact]
    public void SlowFilm_GivenUp_Stops()
    {
        using var window = Opened();
        window.Do(form => form.SlowAfter = TimeSpan.FromSeconds(1));
        Slowed(window, _ => window.Playback.Play());
        window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message == Texts.IsCalculating);
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => form.Notice.Message == Texts.CalculationGivenUp && form.Editor.CanEdit);
        Assert.Equal((10, 10.0, false), (window.Get(form => form.Editor.Edit!.Frame), window.Playback.Frame, window.Playback.IsPlaying));
        CanStillBeEdited(window);
    }

    /// <summary>The picture of an edit at the same frame: the project keeps it, and so does a file that is written then.</summary>
    [Fact]
    public async Task SlowEdit_GivenUp_StaysInTheProject()
    {
        using var window = Opened();
        window.Do(form => form.SlowAfter = TimeSpan.FromSeconds(1));
        Slowed(window, form =>
        {
            // With another floor all begins anew.
            form.Editor.Do("床", (PmmDocument document) => document with { Settings = document.Settings with { HasPhysicsFloor = !document.Settings.HasPhysicsFloor } });
            form.Session.ResetBodies();
        });
        window.WaitUntil(form => form.Notice.IsWaiting);
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => form.Editor.CanEdit);

        // Only here it is said, and not when somebody has just gone to another frame.
        window.WaitUntil(form => form.Notice.Message == Texts.Lines(Texts.CalculationGivenUp, Texts.EditsStay));
        var wanted = window.Get(form => form.Editor.Edit!.Document);
        Assert.NotSame(wanted, window.Session.Project!.Document);
        Assert.Null(window.Session.PoseOf(wanted, PlayerWindow.Patience));
        Assert.NotNull(await window.Session.Picture().WaitAsync(PlayerWindow.Patience, TestContext.Current.CancellationToken));
        Assert.Same(wanted, window.Session.Project!.Document);
        window.WaitForPictures(3);
        Assert.NotNull(window.Session.PoseOf(wanted, PlayerWindow.Patience));
    }

    /// <summary>A song goes to its end, which takes long with physics. The lips stay, only the frame goes back; and one undo takes the song away.</summary>
    [Fact]
    public void Song_GivenUp_StaysUntilItIsUndone()
    {
        WritePendulum(_folder);
        RestParts.Write(In("部品"));
        var lips = In(@"部品\" + RestParts.Lips);
        var project = ModelEdits.AddModel(PmmFiles.Read(File.ReadAllBytes(In("p.pmm")), ModelLoader.Load), lips, ModelLoader.Load(lips));
        _folder.Write("p.pmm", ProjectFormat.Bytes(project));
        using var window = new PlayerWindow(_gpu.Gpu, In(@"設定\settings.json"), null, In("MMD"));
        window.Session.Stepping = Step;
        window.Open(In("p.pmm"));
        window.Do(form =>
        {
            form.Editor.WorkOn(1);
            form.Editor.GoTo(10);
        });
        window.WaitForRest();
        window.Do(form => form.SlowAfter = TimeSpan.FromSeconds(1));
        var before = window.Get(form => form.Editor.Edit!.Document);
        window.Dialogs.File = In(@"部品\lip_vowels.vsq");
        Slowed(window, form => form.Commands.Run(Command.LipSync));
        window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message == Texts.IsCalculating);
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Editor.CanEdit);
        window.Do(form =>
        {
            Assert.Equal(Texts.MovingLips, form.Editor.Edit!.UndoName);
            Assert.Equal((17, 10), (form.Editor.Edit.Document.Models[1].Morphs[0].Length, form.Editor.Edit.Frame));
            Assert.Contains(Texts.CalculationGivenUp, form.Notice.Message);
            form.Commands.Run(Command.Undo);
            Assert.Equal((null, Texts.MovingLips, 10), (form.Editor.Edit.UndoName, form.Editor.Edit.RedoName, form.Editor.Edit.Frame));
            Assert.Empty(PmmCompare.Differences(before, form.Editor.Edit.Document));
        });
        window.WaitForPictures(3);
        window.Run(Command.Redo);
        window.WaitForPictures(3);
        Assert.Equal((17, 10), window.Get(form => (form.Session.Project!.Document.Models[1].Morphs[0].Length, form.Editor.Edit!.Frame)));

        // And the end can be reached, when there is time for it.
        window.Do(form => form.Editor.GoTo(390));
        window.WaitUntil(form => form.Session.Pose is { Frame: 390 });
        _gpu.CheckDebugLayer();
    }

    /// <summary>The files are read again before the edit has its picture, and that is given up as well: the edit still comes with what is written.</summary>
    [Fact]
    public async Task ReadingAgain_GivenUp_KeepsTheEditThatWaits()
    {
        using var window = Opened();
        window.Do(form => form.SlowAfter = TimeSpan.FromSeconds(1));
        Slowed(window, form =>
        {
            form.Editor.Do("床", (PmmDocument document) => document with { Settings = document.Settings with { HasPhysicsFloor = !document.Settings.HasPhysicsFloor } });
            form.Session.ResetBodies();
        });
        window.WaitUntil(form => form.Notice.IsWaiting);
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => form.Editor.CanEdit);
        var (wanted, before) = (window.Get(form => form.Editor.Edit!.Document), window.Session.Project!.Document);
        Assert.NotSame(wanted, before);

        Slowed(window, form => form.Editor.ReadAgain());
        window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message.Contains(Texts.PreparingFiles));
        IsBackSoon(window, PressButton);
        window.WaitUntil(form => form.Editor.CanEdit);
        Assert.Same(wanted, window.Get(form => form.Editor.Edit!.Document));
        Assert.Same(before, window.Session.Project!.Document);
        Assert.NotNull(await window.Session.Picture().WaitAsync(PlayerWindow.Patience, TestContext.Current.CancellationToken));
        Assert.Same(wanted, window.Session.Project!.Document);
    }

    /// <summary>Loads a model whose effect takes a minute to convert, and waits until that has begun: nothing is calculated any more, and there is no picture yet.</summary>
    private void Converting(PlayerWindow window)
    {
        _folder.Write("b.fx", System.Text.Encoding.ASCII.GetBytes(ShaderHostTests.Endless.Replace("technique T", "technique T < string MMDPass = \"object_ss\"; >")));
        _folder.Write("b.emd", "[Effect]\r\nObj = b.fx\r\n"u8.ToArray());
        window.Dialogs.File = _folder.Write("b.pmd", SmallPmd.WritePendulum());
        window.Run(Command.LoadModel);
        window.WaitUntil(form => form.Notice.IsWaiting && form.Notice.Message.Contains(Texts.PreparingFiles));
        var (last, since) = (Now(), Stopwatch.StartNew());
        window.WaitUntil(_ =>
        {
            if (Now() is var now && now != last)
            {
                (last, since) = (now, Stopwatch.StartNew());
            }

            return since.Elapsed.TotalSeconds > 1.5;
        });
        Assert.True(window.Get(form => form.Notice.IsWaiting));

        (int, long) Now() => (Volatile.Read(ref _steps), window.Session.Shown);
    }

    /// <summary>The window is closed meanwhile: what comes of the model has nobody any more to whom it could be said.</summary>
    [Fact]
    public void Closing_WhileAModelComes_EndsQuietly()
    {
        using var window = Opened();
        window.Dialogs.Save = SaveAnswer.Discard;
        Converting(window);
        Assert.InRange(window.Close(), 0, 10);
        _gpu.CheckDebugLayer();
    }

    /// <summary>The same while its file is still read, which fails only when Windows has ended the window: that asks nothing, and the project is still there.</summary>
    [Fact]
    public void Closing_WhileAFileIsRead_EndsQuietly()
    {
        using var window = Opened();
        using var goesOn = new ManualResetEventSlim();
        var file = _folder.Write("b.pmd", "No model."u8.ToArray());
        Task? loading = null;
        List<string> said = [];
        window.Do(form =>
        {
            form.Editor.Reading = () => goesOn.Wait(PlayerWindow.Patience);
            var dropping = (Dropping)typeof(MainForm).GetField("_dropping", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
            loading = dropping.Take([file]);
            Assert.True(form.Notice.IsWaiting);

            // Windows gives what was posted before it lets the thread end.
            var thread = SynchronizationContext.Current!;
            form.FormClosed += (_, _) => thread.Post(_ =>
            {
                form.Notice.Changed += () => said.Add(form.Notice.Message);
                goesOn.Set();
                SpinWait.SpinUntil(() =>
                {
                    Application.DoEvents();
                    return loading.IsCompleted;
                }, PlayerWindow.Patience);
            }, null);
        });
        window.Tell(0x11, 0);
        window.Tell(0x16, 1);
        window.WaitForEnd();
        Assert.Equal((TaskStatus.RanToCompletion, null), (loading!.Status, loading.Exception?.InnerException));
        Assert.Empty(said);
        _gpu.CheckDebugLayer();
    }

    /// <summary>While the picture is drawn: the effect of the new model is being converted, which takes a minute. What draws is made anew then.</summary>
    [Fact]
    public void Drawing_GivenUp_KeepsTheProjectBefore()
    {
        using var window = Opened();
        var (before, picture) = (State(window), window.Picture());
        Converting(window);
        var watch = Stopwatch.StartNew();
        window.Do(PressButton);
        window.WaitUntil(form => form.Editor.CanEdit);

        // By itself the conversion ends after 20 to 60.
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);
        Assert.Equal((Texts.ReadingGivenUp, false), window.Get(form => (form.Notice.Message, form.Notice.IsWaiting)));
        Assert.Equal(before, State(window));
        AssertSame(picture, WithoutNotice(window));
        Assert.Single(window.Session.Project!.Models);
        CanStillBeEdited(window);
        Assert.Null(window.Session.Failure);
        _gpu.CheckDebugLayer();
    }

    private static bool Key(MainForm form, Keys key)
    {
        var message = new Message { HWnd = form.Handle, Msg = 0x100, WParam = (nint)key };
        return form.PreProcessMessage(ref message);
    }

    /// <summary>The window does not stay for a picture that nobody will see.</summary>
    [Fact]
    public void Closing_DoesNotWaitForASlowPicture()
    {
        using var window = Opened();
        Slowed(window, form => form.Editor.GoTo(40));
        window.WaitUntil(_ => Volatile.Read(ref _steps) >= 10);
        var steps = Volatile.Read(ref _steps);
        window.Do(form => form.Session.Dispose());
        Assert.InRange(Volatile.Read(ref _steps) - steps, 0, 2);
        Assert.Null(window.Session.Failure);
    }

    /// <summary>Bones, but nothing that swings.</summary>
    [Fact]
    public void Player_ThatCanBeStopped_TakesAModelWithoutBodies()
    {
        var file = ProjectPlayTests.Write(_folder, "a", hasSound: false);
        var project = ProjectFiles.Open(file);
        Assert.Empty(project.Models[0].Model.Data.RigidBodies);
        project = project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = 1 } });
        using var cancel = new CancellationTokenSource();
        var player = new ProjectPlayer(project) { Cancel = cancel.Token };
        player.Evaluate(0, false);
        player.Evaluate(9, false);
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => player.Evaluate(3, false));
        player.Cancel = default;
        player.GoBack(player.Last!, project);
        Assert.Equal(9 / 30f, player.Evaluate(9, false).Time);
    }

    /// <summary>The same as a player that nobody has stopped, bit by bit: whatever was calculated when, and however far it was.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 7)]
    [InlineData(2, 7)]
    [InlineData(3, 0)]
    [InlineData(0, 0)]
    public void Player_GivenUp_GoesOnAsIfNothingHadBeen(int mode, int after)
    {
        using var folder = new TempFolder();
        using var second = new TempFolder();
        var (project, reference) = (FilmExportTests.Pendulum(folder, mode), FilmExportTests.Pendulum(second, mode));
        var (player, other) = (new ProjectPlayer(project, clock: () => 0), new ProjectPlayer(reference, clock: () => 0));
        using var never = new CancellationTokenSource();
        player.Cancel = never.Token;
        var edited = project.With(ModelEdits.SetEdgeSize(PoseEdits.SetBone(project.Document, 0, 0, new Vector3(2, 0, 0), Quaternion.Identity), 0, 2));

        Both(0, false);
        GiveUp(30, false);
        Both(0, false);
        for (var frame = 0.5; frame < 12; frame += 0.5)
        {
            Both(frame, true);
        }

        GiveUp(25.5, true);
        GiveUp(3, true);
        GiveUp(100, true);
        GiveUp(11.5, false, edited);
        Both(12.25, true);
        Both(12, false);
        GiveUp(12, false, edited);
        Both(12, false);
        Both(13, true);
        Both(20, true);
        GiveUp(0, false);
        Both(0, false);
        Both(40, false);

        void Both(double frame, bool playing)
        {
            player.Evaluate(frame, playing);
            other.Evaluate(frame, playing);
            Assert.Equal(reference.Models[0].Model.Worlds, project.Models[0].Model.Worlds);
        }

        void GiveUp(double frame, bool playing, Project? edit = null)
        {
            using var cancel = new CancellationTokenSource();
            var left = after;
            (player.Cancel, player.Stepping) = (cancel.Token, () =>
            {
                if (left-- <= 0)
                {
                    cancel.Cancel();
                }
            });
            if (after == 0)
            {
                cancel.Cancel();
            }

            var last = player.Last!;
            if (edit is not null)
            {
                player.Use(edit);
                player.ResetBodies();
            }

            Assert.Throws<OperationCanceledException>(() => player.Evaluate(frame, playing));
            (player.Cancel, player.Stepping) = (never.Token, null);
            player.GoBack(last, last.Project);
            Assert.Same(project, last.Project);
        }
    }
}
