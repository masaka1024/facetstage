using System.Reflection;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Fx;
using FacetStage.Motions;
using FacetStage.Render;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The window of "play". Nothing here can be heard or seen, and the settings of the user are not touched.</summary>
[Collection(GpuCollection.Name)]
public sealed class PlayerFormTests : IDisposable
{
    private const int LeftDown = 0x201, LeftUp = 0x202, MouseMove = 0x200, Wheel = 0x20A, KeyDown = 0x100, KillFocus = 0x8, CaptureChanged = 0x215;

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings;
    private readonly string _mmd;

    public PlayerFormTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>Beside the settings, so never that of the user.</summary>
    private string LogFile => Path.Combine(_folder.Path, "設定", "error.log");

    private string Project(string name = "a", string? effect = null) => ProjectPlayTests.Write(_folder, name, effect);

    /// <summary>One whose effect takes a minute to convert.</summary>
    private string Slow(string name) => Project(name, ShaderHostTests.Endless.Replace("technique T", "technique T < string MMDPass = \"object_ss\"; >"));

    private PlayerWindow Window(string? project = null) => new(_gpu.Gpu, _settings, project, _mmd);

    [Fact]
    public void Open_FromTheCommand_TheMenu_AndByDropping()
    {
        using var window = Window(Project("a"));
        window.WaitForPictures(3);
        Assert.Equal(("a.pmm - FacetStage", "", ""), window.Get(form => (form.Text, form.Notice.Message, form.StartText)));
        window.Dialogs.Project = Project("b");
        window.Press(form => form.Bar.Slider, Keys.Control | Keys.O);
        window.WaitUntil(form => form.Text == "b.pmm - FacetStage");

        // Of several files the project, and nothing else; that is said.
        var third = Project("c");
        Assert.Equal(DragDropEffects.Copy, window.Drop(Path.ChangeExtension(third, ".pmx"), third));
        window.WaitUntil(form => form.Text == "c.pmm - FacetStage" && form.Notice.Message.Contains("c.pmx"));
        Assert.Equal(0, window.Dialogs.Asked);
        window.Close();
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void EmptyWindow_SaysWhatToDo()
    {
        using var window = Window();
        Assert.Equal("FacetStage", window.Get(form => form.Text));
        Assert.Contains("PMMファイルを開く", window.Get(form => form.StartText));
        Assert.All(window.Get(form => form.Bar.Controls.Cast<Control>().Select(control => control.Enabled).ToArray()), Assert.False);

        // Nothing to play, nothing chosen.
        window.Press(form => form, Keys.P);
        window.Press(form => form, Keys.Control | Keys.O);
        Assert.False(window.Get(form => form.Notice.IsWaiting));
        Assert.InRange(window.Close(), 0, 5);
    }

    [Fact]
    public void FailedOpening_LeavesThePresentOnePlaying()
    {
        using var window = Window();
        window.Do(form => _ = form.Open(_folder.Write("x.pmm", [1, 2, 3])));
        window.WaitUntil(form => form.Notice.Message.Contains("「x.pmm」を開けませんでした。") && !form.Notice.IsWaiting);
        Assert.Contains("PMMファイルを開く", window.Get(form => form.StartText));
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        var playback = window.Playback;
        window.Do(form => _ = form.Open(Path.Combine(_folder.Path, "無い.pmm")));
        window.WaitUntil(form => form.Notice.Message.Contains("「無い.pmm」を開けませんでした。") && !form.Notice.IsWaiting);
        Assert.Contains("がありません", window.Get(form => form.Notice.Message));
        Assert.Same(playback, window.Playback);
        var frame = playback.Frame;
        window.WaitForPictures(10);
        Assert.True(playback.IsPlaying && playback.Frame > frame && window.Sound.IsPlaying);
        Assert.Equal("a.pmm - FacetStage", window.Get(form => form.Text));

        // The message can be sent away.
        window.Do(form => form.Notice.Button.PerformClick());
        Assert.Equal("", window.Get(form => form.Notice.Message));
    }

    /// <summary>With the button and with the Escape key, without and with a present project, which goes on where it was.</summary>
    [Fact]
    public void Opening_CanBeCancelled()
    {
        using var window = Window();
        window.Do(form => _ = form.Open(Slow("s1")));
        Assert.Contains("「s1.pmm」を開いています", window.Get(form => form.Notice.Message));
        Thread.Sleep(1500);
        var watch = Stopwatch.StartNew();
        window.Do(form => form.Notice.Button.PerformClick());
        window.WaitUntil(form => form.Notice.Message.Length == 0);
        Assert.Null(window.Session.Project);
        window.Open(Project());
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 10);

        window.Press(form => form.Picture, Keys.Space);
        window.WaitForPictures(10);
        window.Do(form => _ = form.Open(Slow("s2")));
        Assert.True(SpinWait.SpinUntil(() => !window.Sound.IsPlaying, PlayerWindow.Patience));
        var frame = window.Playback.Frame;
        Thread.Sleep(1000);
        Assert.True(window.Get(form => form.Notice.IsWaiting));
        Assert.Equal(frame, window.Playback.Frame);
        watch.Restart();
        window.Press(form => form.Picture, Keys.Escape);
        window.WaitUntil(form => form.Notice.Message.Length == 0);
        window.WaitForPictures(5);

        // Not further than the time since then.
        Assert.InRange(window.Playback.Frame - frame, 0.1, (watch.Elapsed.TotalSeconds * 30) + 1);
        Assert.True(window.Sound.IsPlaying);
        Assert.Equal("a.pmm - FacetStage", window.Get(form => form.Text));
    }

    /// <summary>The user goes on working while the tests run: what is held on the real keyboard must not turn P into Ctrl+P.</summary>
    [Theory]
    [InlineData(Keys.ControlKey)]
    [InlineData(Keys.ShiftKey)]
    [InlineData(Keys.Menu)]
    public void KeysHeldByTheUser_DoNotReachTheTest(Keys held)
    {
        using var window = Window();
        window.Open(Project());
        window.Hold(held);
        window.Press(form => form.Picture, Keys.P, 'p');
        Assert.True(window.Playback.IsPlaying);
    }

    /// <summary>Wherever the focus is. In the boxes for numbers neither key writes anything, and what was typed counts.</summary>
    [Fact]
    public void Keys_PlayAndStop()
    {
        using var window = Window();
        window.Open(Project());
        Func<MainForm, Control>[] places = [form => form.Picture, form => form.Bar.Slider, form => form.Bar.PlayButton, form => form.Bar.FrameBox, form => form.Bar.FirstBox, form => form.Bar.LastBox];
        foreach (var place in places)
        {
            foreach (var (key, letter) in new[] { (Keys.P, 'p'), (Keys.Space, ' ') })
            {
                window.Press(place, key, letter);
                Assert.Equal((true, "停止"), window.Get(form => (form.Session.Playback!.IsPlaying, form.Bar.PlayButton.Text)));

                // Held down it does not flicker.
                window.Press(place, key, letter, isRepeated: true);
                Assert.True(window.Playback.IsPlaying);
                window.Press(place, key, letter);
                Assert.Equal((false, "再生"), window.Get(form => (form.Session.Playback!.IsPlaying, form.Bar.PlayButton.Text)));
            }
        }

        // The numbers are what they were, and other letters do nothing. Together with Ctrl or Alt the keys are not ours.
        Assert.Equal((0, 9000), window.Get(form => ((int)form.Bar.FirstBox.Value, (int)form.Bar.LastBox.Value)));
        window.Press(form => form.Picture, Keys.Control | Keys.P);
        window.Press(form => form.Picture, Keys.X, 'x');
        Assert.False(window.Playback.IsPlaying);

        // On a mark the space key sets it, and P plays.
        window.Do(form => form.Bar.StartsAtShown.Checked = form.Bar.Stays.Checked = true);
        window.Press(form => form.Bar.Repeats, Keys.Space, ' ');
        Assert.Equal((true, false), (window.Playback.Range.Repeats, window.Playback.IsPlaying));

        // Typed, not confirmed, and played.
        window.Type(form => form.Bar.FrameBox, "300");
        Assert.Equal(0, window.Playback.Frame);
        var watch = Stopwatch.StartNew();
        window.Press(form => form.Bar.FrameBox, Keys.P, 'p');

        // Here and below: not further than the time since then.
        Assert.InRange(window.Playback.Frame, 300, 300 + (watch.Elapsed.TotalSeconds * 30) + 1);
        window.Press(form => form.Bar.FrameBox, Keys.Space, ' ');
        window.WaitForPictures(3);
        Assert.InRange(window.Get(form => (int)form.Bar.FrameBox.Value), 300, 300 + (watch.Elapsed.TotalSeconds * 30) + 1);
        window.Type(form => form.Bar.FrameBox, "50");
        window.Press(form => form.Bar.FrameBox, Keys.Enter);
        Assert.Equal(50, window.Playback.Frame);
    }

    /// <summary>While it is dragged the film stands and is silent, each picture is that of the newest place, and it goes on from where it was let go.</summary>
    [Fact]
    public void Slider_WhilePlaying()
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        var width = window.Get(form => form.Bar.Slider.Width);
        window.Mouse(form => form.Bar.Slider, LeftDown, 1, width / 8);
        Assert.False(window.HasFocus);
        Assert.InRange(window.Playback.Frame, 800, 1250);
        Assert.False(window.Sound.IsPlaying);
        for (var x = width / 8; x <= width / 4; x += 3)
        {
            window.Mouse(form => form.Bar.Slider, MouseMove, 1, x);
        }

        var frame = window.Playback.Frame;
        Assert.InRange(frame, 2000, 2400);
        var begins = window.Playback.Next().Begins;
        window.WaitForPictures(5);
        Assert.Equal((frame, true), (window.Playback.Frame, window.Playback.IsPlaying));
        var watch = Stopwatch.StartNew();
        window.Mouse(form => form.Bar.Slider, LeftUp, 0, width / 4);
        Assert.True(window.Sound.IsPlaying);
        window.WaitForPictures(5);

        // Not further than the time since then.
        Assert.InRange(window.Playback.Frame, frame + 0.1, frame + (watch.Elapsed.TotalSeconds * 30) + 1);
        Assert.Equal(begins, window.Playback.Next().Begins);
        window.WaitUntil(form => form.Bar.Slider.Value > frame);

        // By key, and stopped.
        window.Press(form => form.Picture, Keys.P);
        window.Press(form => form.Bar.Slider, Keys.Home);
        Assert.Equal(0, window.Playback.Frame);
        window.Press(form => form.Bar.Slider, Keys.Right);
        window.Press(form => form.Bar.Slider, Keys.Right);
        Assert.Equal((2, false), (window.Playback.Frame, window.Playback.IsPlaying));
        Assert.False(window.Get(form => form.Bar.Slider.IsHeld));
        // A timer of the window fills the box, not the picture.
        window.WaitUntil(form => form.Bar.FrameBox.Value == 2);
    }

    /// <summary>The wheel holds the film only for the step itself, and goes to the slider only when that was chosen before.</summary>
    [Fact]
    public void Wheel_MovesTheFilm_WhichGoesOn()
    {
        using var window = Window();
        window.Open(Project());
        window.Do(form => form.Bar.StartsAtShown.Checked = true);
        window.Type(form => form.Bar.FrameBox, "300");
        window.Press(form => form.Bar.FrameBox, Keys.P);
        var begins = window.Playback.Next().Begins;
        window.Mouse(form => form.Bar.Slider, Wheel, 120 << 16, 0);
        Assert.Equal(begins, window.Playback.Next().Begins);
        window.Do(form => form.ActiveControl = form.Bar.Slider);
        window.Mouse(form => form.Bar.Slider, Wheel, 120 << 16, 0);
        Assert.True(window.Playback.Next().Begins > begins);
        Assert.False(window.Get(form => form.Bar.Slider.IsHeld));
        Assert.True(window.Sound.IsPlaying);
        var frame = window.Playback.Frame;
        window.WaitUntil(_ => window.Playback.Frame > frame + 5);
    }

    /// <summary>The user goes to another program with the key or the mouse button still down: nobody will tell that it comes up.</summary>
    [Theory]
    [InlineData(KeyDown, (int)Keys.Right, KillFocus)]
    [InlineData(LeftDown, 1, CaptureChanged)]
    public void Slider_LetsGo_WhenItLosesTheInput(int begin, int with, int lost)
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(3);

        // In one go, as nothing else may let it go in between.
        window.Do(form =>
        {
            var slider = form.Bar.Slider;
            SendMessage(slider.Handle, begin, with, begin == LeftDown ? (10 << 16) | (slider.Width / 4) : 0);
            Assert.True(slider.IsHeld && !window.Sound.IsPlaying);
            SendMessage(slider.Handle, lost, 0, 0);
            Assert.False(slider.IsHeld);
            Assert.True(window.Sound.IsPlaying);
        });
        var frame = window.Playback.Frame;
        window.WaitUntil(_ => window.Playback.Frame > frame + 5);
    }

    /// <summary>What was begun to be typed belongs to the project before.</summary>
    [Fact]
    public void HalfTypedNumbers_EndWithTheProject()
    {
        using var window = Window();
        window.Open(Project());
        window.Type(form => form.Bar.FrameBox, "50");
        window.Type(form => form.Bar.FirstBox, "100");
        window.Type(form => form.Bar.LastBox, "200");
        window.Open(Project("b"));
        Assert.Equal(("0", "0", "9000"), window.Get(form => (form.Bar.FrameBox.Text, form.Bar.FirstBox.Text, form.Bar.LastBox.Text)));
        window.Press(form => form.Bar.FirstBox, Keys.Enter);
        Assert.Equal(new PlayRange(0, 9000, false), window.Playback.Range);
    }

    [Fact]
    public void Panel_IsThatOfTheProject_AndCanBeSet()
    {
        var file = Project();
        var project = _folder.Write("q.pmm", PmmFiles.WithPlayPanel(WithoutSound(file), true, false, true, 12, 34));
        var before = File.ReadAllBytes(project);
        using var window = Window();
        window.Open(project);
        Assert.Equal((12, 34, true, false, true), window.Get(form =>
            ((int)form.Bar.FirstBox.Value, (int)form.Bar.LastBox.Value, form.Bar.Repeats.Checked, form.Bar.StartsAtShown.Checked, form.Bar.Stays.Checked)));
        window.Press(form => form.Picture, Keys.P);

        // It repeats: 22 frames last less than a second.
        var begins = window.Playback.Next().Begins;
        Thread.Sleep(1200);
        Assert.True(window.Playback.IsPlaying && window.Playback.Next().Begins > begins);
        Assert.InRange(window.Playback.Frame, 12, 34);
        window.Do(form => form.Bar.Repeats.Checked = false);
        window.WaitUntil(form => !form.Session.Playback!.IsPlaying);
        Assert.Equal(34, window.Playback.Frame);
        window.Do(form => form.Bar.Stays.Checked = false);
        window.Do(form => form.Bar.StartsAtShown.Checked = true);
        window.Type(form => form.Bar.LastBox, "0");
        window.Press(form => form.Bar.LastBox, Keys.Enter);
        Assert.Equal(new PlayRange(12, 9000, false, true, false), window.Playback.Range);
        Assert.Equal(9000, window.Get(form => (int)form.Bar.LastBox.Value));
        window.Type(form => form.Bar.FirstBox, "40");
        window.Press(form => form.Bar.FirstBox, Keys.Enter);
        var watch = Stopwatch.StartNew();
        window.Press(form => form.Picture, Keys.P);

        // Not further than the time since then.
        Assert.InRange(window.Playback.Frame, 34, 34 + (watch.Elapsed.TotalSeconds * 30) + 1);
        window.Press(form => form.Picture, Keys.P);
        Assert.Equal(34, window.Playback.Frame);
        window.Close();
        Assert.Equal(before, File.ReadAllBytes(project));
    }

    /// <summary>The mark and the name behind the panel.</summary>
    private static byte[] WithoutSound(string project)
    {
        var file = File.ReadAllBytes(project);
        var at = file.AsSpan().LastIndexOf("s.wav"u8);
        file.AsSpan(at - 1, 6).Clear();
        return file;
    }

    [Fact]
    public void SoundSwitch_StaysForTheNextProject()
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        Assert.True(window.Sound.IsPlaying);
        var watch = Stopwatch.StartNew();
        window.Do(form => form.Bar.Sound.Checked = false);
        Assert.False(window.Sound.IsPlaying);
        var frame = window.Playback.Frame;
        window.WaitForPictures(10);

        // Not further than the time since then.
        Assert.InRange(window.Playback.Frame, frame + 1, frame + (watch.Elapsed.TotalSeconds * 30) + 1);
        window.Open(Project("b"));
        window.Press(form => form.Picture, Keys.P);
        Assert.False(window.Sound.IsPlaying);
        window.Do(form => form.Bar.Sound.Checked = true);
        Assert.True(window.Sound.IsPlaying);
        window.WaitUntil(form => form.Bar.Rate.EndsWith(" fps"));

        // One that has none.
        window.Open(_folder.Write("still.pmm", WithoutSound(Project("c"))));
        Assert.False(window.Get(form => form.Bar.Sound.Enabled));
    }

    [Fact]
    public void Warnings_AreListedWithTheNamesOfTheFiles()
    {
        var project = Project();
        using var window = Window();
        window.Open(project);
        window.WaitUntil(form => form.Bar.Warnings.Text == "警告なし");
        Assert.False(window.Get(form => form.Bar.Warnings.Enabled));
        File.Delete(Path.Combine(_folder.Path, "s.wav"));
        File.Delete(Path.Combine(_folder.Path, "a.pmx"));
        window.Open(project);
        window.WaitUntil(form => form.Bar.Warnings.Text == "警告 2件");
        var picture = window.Get(form => form.Picture.Height);
        window.Do(form => form.Bar.Warnings.Checked = true);
        var (text, isVisible) = window.Get(form => (form.WarningList.Text, form.WarningList.Visible));
        Assert.True(isVisible && text.Contains("a.pmx") && text.Contains("s.wav") && text.Contains("見つかりません"), text);
        Assert.True(window.Get(form => form.Picture.Height) < picture);
        window.Do(form => form.Bar.Warnings.Checked = false);
        Assert.Equal(picture, window.Get(form => form.Picture.Height));
    }

    /// <summary>It moves on while playing and is right when it stands; and its file is free as soon as another project is open, or the window closed.</summary>
    [Fact]
    public void Backdrop_IsShown_AndLetGoOf()
    {
        string With(string name)
        {
            var path = Project(name);
            BackdropTests.WriteFilm(_folder, name + ".avi", 60);
            var document = Formats.PmmReader.Read(new MemoryStream(File.ReadAllBytes(path)), Formats.ModelLoader.Load);
            using var stream = File.Create(path);
            Formats.PmmWriter.Write(stream, document with { Settings = document.Settings with { Film = new Formats.PmmBackground(name + ".avi", 0, 0, 20, true) } });
            return path;
        }

        using var window = Window();
        window.Open(With("a"));
        Assert.Equal(0, window.Picture().Rgba[0]);
        window.Press(form => form.Picture, Keys.P);
        window.WaitUntil(_ => window.Playback.Frame > 5);
        window.Press(form => form.Picture, Keys.P);
        window.WaitUntil(_ => !window.Playback.IsPlaying);
        window.WaitForPictures(3);
        Assert.Equal(Math.Min((int)window.Playback.Frame, 59) * 4, window.Picture().Rgba[0]);

        window.Open(With("b"));
        File.Move(Path.Combine(_folder.Path, "a.avi"), Path.Combine(_folder.Path, "c.avi"));
        File.WriteAllBytes(Path.Combine(_folder.Path, "c.avi"), []);
        window.Close();
        File.WriteAllBytes(Path.Combine(_folder.Path, "b.avi"), []);
        _gpu.CheckDebugLayer();
    }

    /// <summary>Asked once and remembered; without an answer the project opens all the same, and the list says what that means.</summary>
    [Fact]
    public void MmdFolder_IsAskedOnce()
    {
        var project = Project();
        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            window.Open(project);
            window.Open(project);
            Assert.Equal(1, window.Dialogs.Asked);
            window.WaitUntil(form => form.Bar.Warnings.Text == "警告 1件");
            Assert.Contains("MMDのフォルダー", window.Get(form => form.WarningList.Text));
            Assert.False(File.Exists(_settings));

            // By the menu, and the project is opened with it.
            window.Dialogs.Mmd = _mmd;
            var before = window.Session.Project;
            window.Do(form => form.AskMmdFolder());
            window.WaitUntil(form => form.Session.Project != before && !form.Notice.IsWaiting);
            window.WaitUntil(form => form.Bar.Warnings.Text == "警告なし");
        }

        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            window.Open(project);
            Assert.Equal(0, window.Dialogs.Asked);
        }

        // It is gone meanwhile.
        new PlayerSettings(_settings).SetMmdFolder(Path.Combine(_folder.Path, "weg"));
        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            window.Open(project);
            Assert.Equal(1, window.Dialogs.Asked);
        }
    }

    /// <summary>As MMD itself does: what a project names is looked for in the MMD in which it lies. The settings are for all others and stay as they are.</summary>
    [Fact]
    public void ProjectInsideAnMmd_IsOpenedWithThatOne()
    {
        // The model is only in the first MMD, and only the folder of MMD leads to it.
        var other = Path.Combine(_folder.Path, "other");
        _folder.Write(@"other\MikuMikuDance.exe", []);
        _folder.Write(@"other\Data\a.txt", []);
        var model = _folder.Write(@"MMD\UserFile\Model\m.pmx", RigModel.Write());
        var bytes = PmmWriter.Write(new FacetStage.Motions.Project { Models = { new ProjectModel(ModelInfo.Load(model), @"G:\old\UserFile\Model\m.pmx") } });
        var inside = _folder.Write(@"MMD\作品\古い\p.pmm", bytes);
        var outside = _folder.Write("q.pmm", bytes);
        Assert.Null(new PlayerSettings(_settings).SetMmdFolder(other));
        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            Assert.True(FindsAll(window, inside));
            Assert.False(FindsAll(window, outside));
            Assert.Equal(other, new PlayerSettings(_settings).MmdFolder);
        }

        using (var window = new PlayerWindow(_gpu.Gpu, _settings, null, other))
        {
            Assert.False(FindsAll(window, inside));
        }

        // Chosen in the menu: for all others, and for this project until the program ends.
        Assert.Null(new PlayerSettings(_settings).SetMmdFolder(_mmd));
        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            Assert.True(FindsAll(window, inside));
            window.Dialogs.Mmd = other;
            var before = window.Session.Project;
            window.Do(form => form.AskMmdFolder());
            window.WaitUntil(form => form.Session.Project != before && !form.Notice.IsWaiting);
            window.WaitUntil(form => form.Bar.Warnings.Text == "警告 1件");
            Assert.Equal(other, new PlayerSettings(_settings).MmdFolder);
            Assert.False(FindsAll(window, outside));
            Assert.False(FindsAll(window, inside));
            Assert.True(FindsAll(window, _folder.Write(@"MMD\r.pmm", bytes)));
        }

        using (var window = new PlayerWindow(_gpu.Gpu, _settings))
        {
            Assert.True(FindsAll(window, inside));
            Assert.Equal(0, window.Dialogs.Asked);
        }

        static bool FindsAll(PlayerWindow window, string project)
        {
            window.Do(form => _ = form.Open(project));
            window.WaitUntil(form => !form.Notice.IsWaiting);
            Assert.Equal(("", $"{Path.GetFileName(project)} - FacetStage"), window.Get(form => (form.Notice.Message, form.Text)));

            // Given to the window after the first picture.
            window.WaitForPictures(3);
            return window.Get(form => form.Bar.Warnings.Text) == "警告なし";
        }
    }

    /// <summary>What the user chooses in the window comes after what the command said.</summary>
    [Fact]
    public void MmdFolder_ChosenInTheWindow_CountsInPlaceOfTheCommand()
    {
        var other = Path.Combine(_folder.Path, "other");
        Directory.CreateDirectory(Path.Combine(other, "Data"));
        File.WriteAllText(Path.Combine(other, "MikuMikuDance.exe"), "");
        using var window = Window();
        window.Do(form => form.AskProject());
        Assert.NotEqual(Path.Combine(other, "UserFile"), window.Dialogs.ProjectFolder);
        Directory.CreateDirectory(Path.Combine(other, "UserFile"));
        window.Dialogs.Mmd = other;
        window.Do(form => form.AskMmdFolder());
        window.Do(form => form.AskProject());
        Assert.Equal(Path.Combine(other, "UserFile"), window.Dialogs.ProjectFolder);
    }

    /// <summary>The first project with large effects takes minutes, and meanwhile the user follows the hint: that project is opened again with the folder.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MmdFolder_ChosenWhileOpening_CountsForWhatIsOpened(bool hasPresent)
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings);
        if (hasPresent)
        {
            window.Open(Project());
        }

        window.Do(form => _ = form.Open(Slow("s")));
        Thread.Sleep(1500);
        Assert.True(window.Get(form => form.Notice.IsWaiting));

        // The next time it is opened quickly.
        File.Delete(Path.Combine(_folder.Path, "s.fx"));
        window.Dialogs.Mmd = _mmd;

        // So quickly that it could be there before the notice was read. It waits for that with its sound, which comes with the first picture.
        using var isRead = new ManualResetEventSlim();
        window.Dialogs.WhileOpening = () => isRead.Wait(PlayerWindow.Patience);
        window.Do(form => form.AskMmdFolder());
        Assert.Contains("「s.pmm」を開いています", window.Get(form => form.Notice.Message));
        isRead.Set();
        window.WaitUntil(form => !form.Notice.IsWaiting && form.Text == "s.pmm - FacetStage");
        window.WaitUntil(form => form.Bar.Warnings.Text == "警告なし");
        Assert.Equal(2, window.Dialogs.Asked);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1]")]
    [InlineData("{\"mmdFolder\": 5}")]
    [InlineData("{\"mmdFolder\": \"\"}")]
    [InlineData("\0\0\0\0")]
    public void DamagedSettings_CountAsNone(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
        File.WriteAllText(_settings, content);
        var settings = new PlayerSettings(_settings);
        Assert.Null(settings.MmdFolder);
        Assert.Null(settings.SetMmdFolder(_mmd));
        Assert.Equal(_mmd, new PlayerSettings(_settings).MmdFolder);
        Assert.Equal(_settings, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_settings)!)));
    }

    [Fact]
    public void UnwritableSettings_AreSaid_AndTheFolderCounts()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_settings)!);
        File.WriteAllText(_settings, "{");
        using var held = File.Open(_settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var window = new PlayerWindow(_gpu.Gpu, _settings);
        window.Dialogs.Mmd = _mmd;

        // Said at once, also without a project.
        window.Do(form => form.AskMmdFolder());
        Assert.Equal("警告 1件", window.Get(form => form.Bar.Warnings.Text));
        window.Open(Project());
        window.WaitUntil(form => form.Bar.Warnings.Text == "警告 1件");
        var text = window.Get(form => form.WarningList.Text);
        Assert.True(text.Contains("保存できませんでした") && text.Contains("使用中"), text);
        window.Open(Project("b"));
        Assert.Equal(1, window.Dialogs.Asked);
    }

    [Fact]
    public void MmdFolderDialog_TakesOnlyAnMmd()
    {
        Assert.Contains("選んでください", MmdFolder.Problem(" "));
        Assert.Contains("ありません", MmdFolder.Problem(Path.Combine(_folder.Path, "none")));
        Assert.Contains("ありません", MmdFolder.Problem("."));
        Assert.Contains("MikuMikuDance.exe がありません", MmdFolder.Problem(_folder.Path));
        File.WriteAllBytes(Path.Combine(_folder.Path, "MikuMikuDance.exe"), []);
        Assert.Contains("Data フォルダーがありません", MmdFolder.Problem(_folder.Path));
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                using var dialog = new MmdFolderForm(null);
                Assert.False(dialog.CanAccept);
                dialog.Controls.OfType<TextBox>().Single().Text = $" {_mmd} ";
                Assert.Equal((true, _mmd, "MMDが見つかりました。"), (dialog.CanAccept, dialog.Folder, dialog.Problem));
                Assert.Equal("MMDのフォルダー - FacetStage", dialog.Text);
            }
            catch (Exception e)
            {
                error = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }

    /// <summary>The picture has the shape of the project in a window of any shape, and the film goes on.</summary>
    [Fact]
    public void Resizing_KeepsTheShape_AndThePlaying()
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        foreach (var (width, height) in new[] { (900, 900), (1700, 500), (500, 420), (1300, 800) })
        {
            window.Resize(width, height);
            var (picture, stage) = window.Get(form => (form.Picture.ClientSize, form.Picture.Parent!.ClientSize));
            Assert.Equal(16 / 9.0, (double)picture.Width / picture.Height, 0.02);
            Assert.True(picture.Width == stage.Width || picture.Height == stage.Height, $"{picture} in {stage}");
            window.WaitUntil(_ => window.Size == picture);
        }

        Assert.True(window.Playback.IsPlaying && window.Sound.IsPlaying);

        // All the time new sizes, as while the edge is dragged.
        var frame = window.Playback.Frame;
        for (var i = 0; i < 40; i++)
        {
            window.Resize(700 + (i * 11), 600 + (i * 5));
        }

        window.WaitForPictures(5);
        Assert.True(window.Playback.IsPlaying && window.Playback.Frame > frame);
        window.Close();
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void Minimised_TheFilmGoesOnWithoutPictures()
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        window.Minimize();
        window.WaitUntil(form => form.Session.IsResting);
        var (shown, frame) = (window.Session.Shown, window.Playback.Frame);
        Thread.Sleep(1500);
        Assert.Equal(shown, window.Session.Shown);
        Assert.True(window.Sound.IsPlaying);
        window.Restore();
        window.WaitForPictures(1);
        Assert.True(window.Playback.Frame > frame + 40);
        window.Minimize();
        Assert.InRange(window.Close(), 0, 5);
        _gpu.CheckDebugLayer();
    }

    public enum Unseen { MinimisedInALayout, MinimisedInSecret, MinimisedWithoutALayout, OpenedWithoutALayout }

    /// <summary>
    /// Whether the window is minimised is what Windows says, and not what the window was told: another program can do it in the middle of a layout, and Windows Forms makes none within
    /// another one. In secret: it is said to be minimised, but keeps its place and gets no message, so that minimising it does nothing any more. A test in the whole suite found it so once.
    /// </summary>
    [Theory]
    [InlineData(Unseen.MinimisedInALayout)]
    [InlineData(Unseen.MinimisedInSecret)]
    [InlineData(Unseen.MinimisedWithoutALayout)]
    [InlineData(Unseen.OpenedWithoutALayout)]
    public void Minimised_WithoutTheWindowNoticing_DrawsNothingUntilItIsBack(Unseen how)
    {
        using var window = Window();
        window.Open(Project());
        switch (how)
        {
            case Unseen.MinimisedInALayout:
                window.Do(form =>
                {
                    form.Picture.SizeChanged += Once;
                    form.Height += 50;

                    void Once(object? sender, EventArgs e)
                    {
                        form.Picture.SizeChanged -= Once;
                        window.Minimize();
                    }
                });
                break;
            case Unseen.MinimisedInSecret:
                window.Do(form =>
                {
                    const int style = -16, minimised = 0x20000000;
                    _ = SetWindowLongW(form.Handle, style, GetWindowLongW(form.Handle, style) | minimised);
                });
                window.Minimize();
                break;
            case Unseen.MinimisedWithoutALayout:
                WithoutLayout(window.Minimize);
                break;
            default:
                window.Minimize();
                break;
        }

        Assert.True(window.Get(form => WindowWatch.IsMinimised(form.Handle)));
        window.WaitUntil(form => form.Session.IsResting);
        var shown = window.Session.Shown;
        Thread.Sleep(400);
        Assert.Equal(shown, window.Session.Shown);
        if (how == Unseen.OpenedWithoutALayout)
        {
            WithoutLayout(window.Restore);
        }
        else
        {
            window.Restore();
        }

        window.WaitForPictures(3);
        Assert.Equal((FormWindowState.Normal, false), window.Get(form => (form.WindowState, form.Session.IsResting)));
        Assert.Equal(window.Get(form => form.Picture.ClientSize), window.Size);

        void WithoutLayout(Action action) => window.Do(form =>
        {
            form.SuspendLayout();
            action();
            form.ResumeLayout(performLayout: false);
        });
    }

    /// <summary>With Windows' software renderer, whose device can be taken away between two pictures.</summary>
    [Fact]
    public void DeviceLost_IsSaid_AndTheProgramStaysUsable()
    {
        Assert.SkipUnless(_gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var warp = Gpu.Create(debug: true, warp: true);
        using var window = new PlayerWindow(warp, _settings, null, _mmd);
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        window.AtNextPicture(Lose);
        window.WaitUntil(form => form.Notice.Message.Contains("つなぎ直した"));
        Assert.False(window.Playback.IsPlaying || window.Sound.IsPlaying);
        var frame = window.Playback.Frame;
        window.WaitForPictures(5);
        Assert.Equal(frame, window.Playback.Frame);
        Assert.True(frame > 0);
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        window.AtNextPicture(Lose);
        window.WaitUntil(form => form.StartText.Contains("グラフィックボードとの接続が切れた"));
        Assert.Equal(("FacetStage", false), window.Get(form => (form.Text, form.Bar.PlayButton.Enabled)));
        window.Do(form => form.Notice.Clear());
        window.Open(Project("b"));
        Assert.Equal(("b.pmm - FacetStage", ""), window.Get(form => (form.Text, form.StartText)));
        Assert.InRange(window.Close(), 0, 10);

        static void Lose(Gpu gpu, GpuTexture picture)
        {
            gpu.Flush();
            using var device = gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
            device.RemoveDevice();
        }
    }

    /// <summary>One project that cannot be drawn does not bring the window down: it is let go of, and another one plays.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ErrorInAPicture_LetsGoOfTheProject(bool isMemory)
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(3);
        window.AtNextPicture((_, _) => throw (isMemory
            ? new GpuException("メモリー不足のため、テクスチャの作成に失敗しました。") { Problem = GpuProblem.OutOfMemory }
            : new InvalidOperationException("Sequence contains no elements")));
        window.WaitUntil(form => form.StartText.Length > 0);
        var text = window.Get(form => form.StartText);
        Assert.StartsWith("「a.pmm」を描けなくなったため、閉じました。", text);
        Assert.Contains(isMemory ? "メモリー不足" : "思わぬ問題", text);
        Assert.DoesNotContain("Sequence", text);
        Assert.Equal(!isMemory, text.Contains(LogFile));
        Assert.Equal(!isMemory, File.Exists(LogFile) && File.ReadAllText(LogFile).Contains("Sequence contains no elements"));
        Assert.Equal(("FacetStage", false), window.Get(form => (form.Text, form.Bar.PlayButton.Enabled)));
        Assert.False(window.Sound.IsPlaying || window.Sound.IsOpen);
        Assert.Null(window.Session.Failure);
        window.Open(Project("b"));
        Assert.Equal(("b.pmm - FacetStage", ""), window.Get(form => (form.Text, form.StartText)));
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        Assert.True(window.Playback.IsPlaying && window.Sound.IsPlaying);
        window.Close();
        _gpu.CheckDebugLayer();
    }

    /// <summary>Not even letting go is possible: the drawing is over, which the window says, and it can be closed.</summary>
    [Fact]
    public void EndOfTheDrawing_IsSaid()
    {
        using var window = Window();
        window.Open(Project());
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(3);
        window.Sound.Closing = () => throw new InvalidOperationException("The device is broken");
        window.AtNextPicture((_, _) => throw new InvalidOperationException("Sequence contains no elements"));
        window.WaitUntil(form => form.StartText.Contains("もう一度起動してください"));
        var text = window.Get(form => form.StartText);
        Assert.Contains("絵を描けなくなりました", text);
        Assert.DoesNotContain("device", text);
        Assert.Contains(LogFile, text);
        Assert.Contains("The device is broken", File.ReadAllText(LogFile));
        Assert.Equal(("FacetStage", false), window.Get(form => (form.Text, form.Bar.PlayButton.Enabled)));
        Assert.IsType<InvalidOperationException>(window.Session.Failure);
        Assert.InRange(window.Close(), 0, 5);
    }

    /// <summary>Also when a project is opened at once, whose own notice comes and goes meanwhile; and when that one cannot be opened both are said.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("a.pmm")]
    [InlineData("none.pmm")]
    public void ErrorOfTheLastTime_IsSaidOnce(string? name)
    {
        const string sentence = "前回は、思わぬ問題が起きて終了しました。";
        Project();
        var project = name is null ? null : Path.Combine(_folder.Path, name);
        new PlayerSettings(_settings).Errors.WriteLast(new InvalidOperationException("x"));
        using (var window = Window(project))
        {
            window.WaitUntil(form => !form.Notice.IsWaiting && form.Notice.Message.Contains(sentence));
            Assert.Contains(LogFile, window.Get(form => form.Notice.Message));
            Assert.Equal(name == "none.pmm", window.Get(form => form.Notice.Message.Contains("開けませんでした")));
            window.Do(form => form.Notice.Clear());
            window.Open(Project("b"));
        }

        using (var window = Window())
        {
            Assert.Equal("", window.Get(form => form.Notice.Message));
        }
    }

    /// <summary>An error in a handler fails the test. Windows Forms would else show a window of its own to whoever sits at the PC, and the test would wait for ever.</summary>
    [Fact]
    public void ErrorInTheWindowOfATest_FailsTheTest()
    {
        using var window = Window();
        window.Do(form =>
        {
            // Where it would go instead of the test, and instead of that window.
            Application.ThreadException += (_, _) => { };
            form.BeginInvoke(() => throw new InvalidOperationException("Thrown by a test"));
        });
        Assert.Equal("Thrown by a test", Assert.Throws<InvalidOperationException>(() => window.Close()).Message);
    }

    /// <summary>What .NET says in English is not for the user; what this program says is.</summary>
    [Fact]
    public void ErrorsInTheWindow_AreJapanese()
    {
        Assert.Contains("思わぬ問題", ErrorText.InWindow(new InvalidOperationException("Sequence contains no elements"), null));
        Assert.Contains("思わぬ問題", ErrorText.InWindow(new ArgumentException("Bad 'C:\\作品\\a.pmm'"), null));
        Assert.Contains("メモリー", ErrorText.InWindow(new OutOfMemoryException(), null));
        Assert.Equal("PMMを読めません。", ErrorText.InWindow(new FormatException("PMMを読めません。"), null));
        Assert.Equal("「C:\\a.pmm」がありません。", ErrorText.InWindow(new FileNotFoundException("Could not find file 'C:\\a.pmm'."), null));
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("playing")]
    [InlineData("opening")]
    [InlineData("converting")]
    [InlineData("playing and converting")]
    [InlineData("dragging")]
    public void Close_EndsQuickly(string state)
    {
        using var window = Window();
        if (state is not ("opening" or "converting"))
        {
            window.Open(Project());
        }

        if (state.Contains("playing") || state == "dragging")
        {
            window.Press(form => form.Picture, Keys.P);
            window.WaitForPictures(3);
        }

        if (state == "dragging")
        {
            window.Mouse(form => form.Bar.Slider, LeftDown, 1, 100);
        }

        if (state == "opening")
        {
            window.Do(form => _ = form.Open(Project("b")));
        }

        if (state.Contains("converting"))
        {
            window.Do(form => _ = form.Open(Slow("s")));
            Thread.Sleep(1500);
            Assert.True(SpinWait.SpinUntil(() => AtWork().Length > 0, PlayerWindow.Patience), "No effect is being converted.");
        }

        var hosts = AtWork();
        Assert.InRange(window.Close(), 0, 5);

        // One that was forgotten would work on for 20 seconds and more.
        Assert.True(SpinWait.SpinUntil(() => !AtWork().Intersect(hosts).Any(), TimeSpan.FromSeconds(5)), "A program that converts effects is left.");
        Assert.False(window.Sound.IsPlaying || window.Sound.IsOpen);
        Assert.Null(window.Session.Failure);
        _gpu.CheckDebugLayer();

        // Those that have nothing to do are kept for the next effect.
        static int[] AtWork() => [.. ChildProcesses.Of(Path.GetFileName(ShaderHostClient.DefaultFile)).Except(ShaderHostClient.Default.IdleProcesses)];
    }

    [Fact]
    public void TwentyWindows_LeaveNothing()
    {
        var project = Project();
        using var process = Process.GetCurrentProcess();
        for (var i = 0; i < 5; i++)
        {
            OpenAndClose();
        }

        var before = Count();
        for (var i = 0; i < 20; i++)
        {
            OpenAndClose();
        }

        var after = Count();
        TestContext.Current.TestOutputHelper!.WriteLine($"{before} -> {after}");
        Assert.InRange(after.Threads, 0, before.Threads + 5);
        Assert.InRange(after.Handles, 0, before.Handles + 40);
        Assert.InRange(after.Windows, 0, before.Windows + 5);
        Assert.InRange(after.Drawn, 0, before.Drawn + 10);
        Assert.InRange(after.Video, 0, before.Video + (8 << 20));
        _gpu.CheckDebugLayer();

        void OpenAndClose()
        {
            using var window = Window();
            window.Open(project);
            window.Press(form => form.Picture, Keys.P);
            window.WaitForPictures(3);
        }

        (int Threads, int Handles, int Windows, int Drawn, long Video) Count()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            return (process.Threads.Count, process.HandleCount, GetGuiResources(process.Handle, 1), GetGuiResources(process.Handle, 0), _gpu.Gpu.VideoMemory);
        }
    }

    /// <summary>Nothing lies on something else or outside, and every text has its room, at each scaling and in the smallest window.</summary>
    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void Layout_FitsAtEveryScaling(int dpi)
    {
        using var window = Window();
        window.Open(Project());
        foreach (var (width, height) in new[] { (1300, 800), (900, 700), (480, 400) })
        {
            window.Do(form =>
            {
                form.Rescale(dpi);
                form.ClientSize = new Size(width * dpi / 96, height * dpi / 96);
                form.Notice.Tell("「" + new string('長', 80) + ".pmm」を開けませんでした。C:\\" + new string('a', 200));
                var bar = form.Bar;
                var parts = bar.Controls.Cast<Control>().ToArray();
                foreach (var part in parts)
                {
                    Assert.True(bar.ClientRectangle.Contains(part.Bounds), $"{part.AccessibleName}{part.Text} {part.Bounds} is outside {bar.ClientRectangle}");
                    Assert.All(parts, other => Assert.True(other == part || !other.Bounds.IntersectsWith(part.Bounds), $"{part.Bounds} {other.Bounds}"));
                    if (part is Label or CheckBox)
                    {
                        Assert.True(part.PreferredSize.Width <= part.Width + 1, $"{part.Text} needs {part.PreferredSize}, has {part.Size}");
                    }
                }

                var stage = form.Picture.Parent!;
                Assert.True(stage.Bottom <= form.Notice.Top && form.Notice.Bottom <= bar.Top && bar.Bottom == form.ClientSize.Height);
                Assert.True(form.Picture.Height > 50, $"{form.Picture.Size}");
            });
        }

        // As when the window is moved to a screen with another scaling: Windows proposes the place.
        window.Do(form => form.Rescale(96));
        window.Do(form =>
        {
            var place = new Place { Left = form.Left, Top = form.Top, Right = form.Left + 1311, Bottom = form.Top + 877 };
            SendMessage(form.Handle, 0x2E0, (dpi << 16) | dpi, in place);
        });
        window.Do(form =>
        {
            Assert.Equal(12f * dpi / 96, form.Font.Size, 0.01);
            Assert.Equal(form.Font.Size, form.Bar.FrameBox.Font.Size, 0.01);
            if (dpi != 96)
            {
                Assert.Equal(new Size(1311, 877), form.Size);
            }

            // As if it had begun there.
            var places = Places();
            form.Rescale(dpi);
            Assert.Equal(Places(), places);

            Rectangle[] Places() => [.. form.Bar.Controls.Cast<Control>().Select(part => part.Bounds)];
        });
    }

    /// <summary>
    /// What stands in a box is selected when the user comes into it, so that digits take its place; a second click sets the caret. The messages of the mouse go to the box as Windows
    /// sends them. That a click makes the box the active one is done here by hand, as the tests may not have the focus: only the real screen shows it.
    /// </summary>
    [Fact]
    public void Boxes_AreSelectedWhole_WhenEntered()
    {
        using var window = Window();
        window.Open(Project());

        // The window goes on showing what is true in this box; so it has to be true.
        window.Playback.Range = window.Playback.Range with { Last = 1234 };
        window.Do(form =>
        {
            foreach (var box in new[] { form.Bar.FrameBox, form.Bar.FirstBox, form.Bar.LastBox })
            {
                form.ActiveControl = form.Bar.PlayButton;
                box.Show(1234);
                form.ActiveControl = box;
                Assert.Equal("1234", Selected(box));
            }
        });

        // By the mouse: whole when the button is let go, a second click sets the caret, and what was marked by dragging stays marked.
        window.Do(form =>
        {
            form.ActiveControl = form.Bar.PlayButton;
            form.ActiveControl = form.Bar.LastBox;
            Click(form.Bar.LastBox);
            Assert.Equal("1234", Selected(form.Bar.LastBox));
        });
        window.Do(form =>
        {
            Click(form.Bar.LastBox);
            Assert.Equal("", Selected(form.Bar.LastBox));
        });
        window.Do(form =>
        {
            form.ActiveControl = form.Bar.PlayButton;
            form.ActiveControl = form.Bar.LastBox;
            Send(form.Bar.LastBox, LeftDown, 1);
            Edit(form.Bar.LastBox).Select(1, 2);
            Send(form.Bar.LastBox, LeftUp, 0);
            Assert.Equal("23", Selected(form.Bar.LastBox));
        });

        // After the tab key a click comes later, and sets the caret.
        window.Do(form =>
        {
            form.ActiveControl = form.Bar.PlayButton;
            form.ActiveControl = form.Bar.LastBox;
        });
        window.LetFinish(form => form.Bar.LastBox);
        window.Do(form =>
        {
            Click(form.Bar.LastBox);
            Assert.Equal("", Selected(form.Bar.LastBox));
        });

        // Also when it follows at once, as a message like that of the user.
        var isLetGo = false;
        window.Do(form =>
        {
            form.Bar.LastBox.MouseUp += (_, _) => isLetGo = true;
            form.ActiveControl = form.Bar.PlayButton;
            form.ActiveControl = form.Bar.LastBox;
            Assert.Equal("1234", Selected(form.Bar.LastBox));
            Assert.True(PostMessage(Edit(form.Bar.LastBox).Handle, LeftDown, 1, Middle(form.Bar.LastBox)));
            Assert.True(PostMessage(Edit(form.Bar.LastBox).Handle, LeftUp, 0, Middle(form.Bar.LastBox)));
        });
        window.WaitUntil(_ => isLetGo);
        Assert.Equal("", window.Get(form => Selected(form.Bar.LastBox)));

        // The film goes on below the selection, and digits take the place of the number.
        window.Do(form =>
        {
            form.ActiveControl = form.Bar.PlayButton;
            form.ActiveControl = form.Bar.FrameBox;
            form.Bar.FrameBox.Show(1235);
            Assert.Equal("1235", Selected(form.Bar.FrameBox));
        });
        foreach (var digit in "300")
        {
            window.Press(form => form.Bar.FrameBox, Keys.D0 + (digit - '0'), digit);
        }

        window.Press(form => form.Bar.FrameBox, Keys.Enter);
        window.WaitUntil(form => window.Playback.Frame == 300);

        // The box is still the active one, and the next number takes the place of this one.
        Assert.Equal("300", window.Get(form => Selected(form.Bar.FrameBox)));
        foreach (var digit in "500")
        {
            window.Press(form => form.Bar.FrameBox, Keys.D0 + (digit - '0'), digit);
        }

        window.Press(form => form.Bar.FrameBox, Keys.Enter);
        window.WaitUntil(form => window.Playback.Frame == 500);

        // The arrows count from what stands there.
        window.Do(form =>
        {
            form.Bar.FrameBox.UpButton();
            Assert.Equal("501", form.Bar.FrameBox.Text);
        });

        // And the next digits take the place of theirs, too.
        foreach (var isUp in new[] { true, false })
        {
            window.Press(form => form.Bar.FrameBox, Keys.Enter);
            window.Do(form =>
            {
                if (isUp)
                {
                    form.Bar.FrameBox.UpButton();
                }
                else
                {
                    form.Bar.FrameBox.DownButton();
                }
            });
            window.Press(form => form.Bar.FrameBox, Keys.D5, '5');
            Assert.Equal("5", window.Get(form => form.Bar.FrameBox.Text));
        }

        static TextBox Edit(NumberBox box) => box.Controls.OfType<TextBox>().Single();

        static string Selected(NumberBox box) => Edit(box).SelectedText;

        static void Click(NumberBox box)
        {
            Send(box, LeftDown, 1);
            Send(box, LeftUp, 0);
        }

        static void Send(NumberBox box, int message, int held) => SendMessage(Edit(box).Handle, message, held, Middle(box));

        static nint Middle(NumberBox box) => (nint)((5 << 16) | (Edit(box).Width / 2));
    }

    /// <summary>
    /// The windows of the tests, not of the program: whoever controls the desktop meanwhile may put away all windows that are not his, and a minimised window draws nothing. It opens
    /// again, except when the test itself wants it minimised.
    /// </summary>
    [Fact]
    public void TestWindow_MinimisedFromOutside_OpensAgain()
    {
        using var window = Window();
        window.Open(Project());
        for (var i = 0; i < 3; i++)
        {
            Assert.True(WindowReport.Minimise(Environment.ProcessId));
            Assert.True(SpinWait.SpinUntil(() => window.Get(form => form.WindowState) == FormWindowState.Normal, TimeSpan.FromSeconds(10)), "It stays minimised.");
            window.WaitForPictures(3);
            Assert.False(window.HasFocus);
        }

        window.Minimize();
        Thread.Sleep(300);
        Assert.Equal(FormWindowState.Minimized, window.Get(form => form.WindowState));
        window.Restore();
        window.WaitForPictures(3);
    }

    /// <summary>Whoever minimises the window while it opens again leaves it as small as it can be. A picture from before must still be comparable then, but only then.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TestWindow_LeftSmall_ComparesPictures(bool isPutAway)
    {
        using var window = Window();
        window.Open(Project());

        // What was before the first picture does not count.
        PutAway();
        var before = window.See();
        if (isPutAway)
        {
            PutAway();
        }

        window.Do(form => form.Size = form.MinimumSize);
        window.WaitForPictures(5);
        Assert.NotEqual(before.Picture.Width, window.Picture().Width);

        // Somebody else can have done it as well.
        if (window.TimesPutAway > before.TimesPutAway)
        {
            Assert.Equal(before.Picture.Rgba, window.PictureAsLargeAs(before).Rgba);
        }
        else
        {
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => window.PictureAsLargeAs(before));
        }

        void PutAway()
        {
            var times = window.TimesPutAway;
            Assert.True(WindowReport.Minimise(Environment.ProcessId));
            window.WaitUntil(form => window.TimesPutAway > times && form.WindowState == FormWindowState.Normal);
            window.WaitForPictures(3);
        }
    }

    /// <summary>What a control is for stands below the mouse, over other controls. With the usual time, 5 seconds, Windows 11 leaves it there for as long as the mouse rests.</summary>
    [Fact]
    public void Tips_GoAway()
    {
        using var window = Window();
        window.Do(form =>
        {
            var tips = (ToolTip)typeof(PlayBar).GetField("_tips", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form.Bar)!;
            Assert.False((bool)typeof(ToolTip).GetProperty("IsPersistent", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tips)!);
            Assert.InRange(tips.AutoPopDelay, 3000, 10_000);
        });
    }

    /// <summary>For the keyboard and for programs that read the window aloud.</summary>
    [Fact]
    public void Controls_HaveNames_AndAnOrder()
    {
        using var window = Window();
        window.Open(Project());
        window.Do(form =>
        {
            var stops = new List<Control>();
            for (var control = form.GetNextControl(null, true); control is not null; control = form.GetNextControl(control, true))
            {
                if (control is { TabStop: true, Visible: true, Enabled: true } && control.Parent == form.Bar)
                {
                    stops.Add(control);
                }
            }

            var bar = form.Bar;
            Assert.Equal([bar.PlayButton, bar.Slider, bar.FrameBox, bar.FirstBox, bar.LastBox, bar.Repeats, bar.StartsAtShown, bar.Stays, bar.Sound], stops);
            Assert.All(stops, stop => Assert.False(string.IsNullOrEmpty(stop.AccessibleName)));
            Assert.All(stops, stop => Assert.False(string.IsNullOrEmpty(stop.AccessibleDescription)));
        });
    }

    /// <summary>The command, as a program of its own, minimised so that nobody is disturbed.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Play_OpensAWindow_ThatCanBeClosed(bool hasProject)
    {
        string[] options = ["--settings", _settings, "--mmd", _mmd];
        using var process = ViewerProgram.StartMinimised(["play", .. hasProject ? [Project()] : Array.Empty<string>(), .. options]);
        try
        {
            Assert.True(SpinWait.SpinUntil(() =>
            {
                process.Refresh();
                return process.HasExited || process.MainWindowTitle == (hasProject ? "a.pmm - FacetStage" : "FacetStage");
            }, TimeSpan.FromSeconds(60)));
            Assert.False(process.HasExited);
            Assert.True(process.CloseMainWindow());
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)));
            Assert.Equal(0, process.ExitCode);
            Assert.False(File.Exists(_settings));
        }
        finally
        {
            process.Kill();
        }
    }

    /// <summary>The dialogs of Windows can change the current folder, so all is made full at the start; and a wrong file is never written over with settings.</summary>
    [Fact]
    public void Arguments_AreMadeFull()
    {
        var mmd = Path.GetRelativePath(Environment.CurrentDirectory, _mmd);
        Assert.False(Path.IsPathFullyQualified(mmd));
        var options = PlayCommand.Checked(new PlayCommand.Options("a.pmm", mmd, "b.json"));
        Assert.Equal(new PlayCommand.Options(Path.GetFullPath("a.pmm"), _mmd, Path.GetFullPath("b.json")), options);
        Assert.Equal(new PlayCommand.Options(null, null, null), PlayCommand.Checked(new PlayCommand.Options(null, null, null)));
        foreach (var wrong in new[] { "a.pmm", "", "json" })
        {
            Assert.Contains(".json", Assert.Throws<UsageException>(() => PlayCommand.Checked(new PlayCommand.Options(null, null, wrong))).Message);
        }

        Assert.Contains("選んでください", Assert.Throws<UsageException>(() => PlayCommand.Checked(new PlayCommand.Options(null, "", null))).Message);
    }

    [Fact]
    public void WrongArguments_AreSaidWithoutAWindow()
    {
        foreach (var (args, expected) in new (string[], string)[]
        {
            (["play", "a.txt"], "PMMを指定"), (["play", "--mmd", _folder.Path], "MikuMikuDance.exe がありません"), (["play", "--mmd"], "値が足りません"), (["play", "a.pmm", "--out", "b"], "--out"),
        })
        {
            var (code, text) = ViewerProgram.Run(args);
            Assert.True(code == 2, text);
            Assert.Contains(expected, text);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, in Place place);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, nint l);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, int message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int which);

    [DllImport("user32.dll")]
    private static extern int SetWindowLongW(nint window, int which, int value);

    [DllImport("user32.dll")]
    private static extern int GetGuiResources(nint process, int kind);
}
