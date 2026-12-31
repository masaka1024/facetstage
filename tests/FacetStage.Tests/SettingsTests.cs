using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using SharpGen.Runtime;
using static FacetStage.Tests.MainFormTests;
using static FacetStage.Tests.PanelTests;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>The settings of the menus 表示, 背景 and 物理演算. How their pictures look in MMD is compared in <see cref="WorkRecordingTests"/>; here that the menus lead there, and to the file.</summary>
[Collection(GpuCollection.Name)]
public sealed class SettingsTests : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings;

    public SettingsTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
    }

    public void Dispose() => _folder.Dispose();

    /// <param name="Value">What the file has of it.</param>
    /// <param name="First">Done before, as the project of the recording has it so already.</param>
    /// <param name="IsSeen">Whether the picture is as it should be, before and after; null for how fast it plays, which no picture shows.</param>
    /// <param name="Of">Another project than usual, in which it is to be seen, and the frame there.</param>
    private sealed record Setting(Command Command, Func<PmmDocument, object> Value, object Expected, Func<Image, Image, bool>? IsSeen, decimal[]? Typed = null, bool OfModel = false, Command? First = null,
        (string Project, int Frame)? Of = null);

    private static (string, int) Screen => ("sample1", 100);

    private static (string, int) Swinging => ("physics_2", 60);

    private static bool IsOther(Image a, Image b)
    {
        TestContext.Current.TestOutputHelper!.WriteLine($"{Changed(a, b)} pixels are others.");
        return Changed(a, b) > 1000;
    }

    private static readonly Dictionary<string, Setting> Settings = new Setting[]
    {
        new(Command.ShowInformation, d => d.Settings.ShowsInformation, true, (a, b) => Changed(a, b) > 200 && Changed(a, b, new RectangleF(0, 0, 0.5f, 0.5f)) == Changed(a, b)),
        new(Command.ShowAxes, d => d.Settings.ShowsAxes, true, (a, b) => Changed(a, b) > 200),
        new(Command.ShowGroundShadow, d => d.Settings.ShowsGroundShadow, false, (a, b) => Changed(a, b) > 200 && Mean(b) > Mean(a)),
        new(Command.GroundShadowTransparent, d => d.Settings.IsGroundShadowTransparent, false, (a, b) => Changed(a, b) > 200 && Mean(b) < Mean(a)),
        new(Command.GroundShadowColor, d => d.Settings.GroundShadowStrength, 0.5f, (a, b) => Changed(a, b) > 200 && Mean(b) < Mean(a), [0.5m]),
        new(Command.ShowSelfShadow, d => d.Settings.ShowsSelfShadow, false, (a, b) => Changed(a, b) > 200),
        new(Command.EdgeColor, d => d.Settings.EdgeColor, (255, 0, 10), (a, b) => Count(a, IsRed) + 50 < Count(b, IsRed), [255, 0, 10]),
        new(Command.EdgeSize, d => string.Join(' ', d.Models.Select(m => m.EdgeSize)), "2.5 1", (a, b) => Changed(a, b) > 200, [2.5m], OfModel: true),
        new(Command.BlackBackground, d => d.Settings.HasBlackBackground, true, (a, b) => (At(a, 2, 2), At(b, 2, 2)) == (0xFFFFFF, 0)),
        new(Command.OutputSize, d => (d.View.Width, d.View.Height), (500, 1000), (a, b) => a.Width > a.Height && Math.Abs(b.Width - (b.Height / 2f)) <= 1, [500, 1000]),
        new(Command.RateUnlimited, d => d.Settings.FrameRate is <= 0 or > 60, true, null),
        new(Command.Rate30, d => d.Settings.FrameRate, 30f, null),
        new(Command.Capture1, d => d.Settings.ScreenCapture, 1, IsOther, First: Command.CaptureOff, Of: Screen),
        new(Command.Capture2, d => d.Settings.ScreenCapture, 2, IsOther, First: Command.Capture1, Of: Screen),
        new(Command.Rate60, d => d.Settings.FrameRate, 60f, null, First: Command.Rate30),
        new(Command.CaptureOff, d => d.Settings.ScreenCapture, 0, IsOther, First: Command.Capture1, Of: Screen),
        new(Command.PhysicsNone, d => d.Settings.PhysicsMode, 0, IsOther, First: Command.PhysicsAlways, Of: Swinging),
        new(Command.PhysicsOnOff, d => d.Settings.PhysicsMode, 2, IsOther, First: Command.PhysicsNone, Of: Swinging),
        new(Command.PhysicsAlways, d => d.Settings.PhysicsMode, 1, IsOther, First: Command.PhysicsNone, Of: Swinging),
        new(Command.PhysicsTrace, d => d.Settings.PhysicsMode, 3, IsOther, First: Command.PhysicsNone, Of: Swinging),

        // The hair hangs lower than the floor there.
        new(Command.PhysicsFloor, d => d.Settings.HasPhysicsFloor, false, IsOther, Of: ("physics_1", 388)),
    }.ToDictionary(s => s.Command.ToString());

    public static TheoryData<string> Names => [.. Settings.Keys];

    /// <param name="range">Of the self shadow, when it shall be another than in the recording: that one is so far that more pixels for the shadow change nothing.</param>
    /// <param name="notice">What the window is to say when it is open.</param>
    /// <param name="of">Another project, by the name of its recording.</param>
    private PlayerWindow Opened(float? range = null, string notice = "", string? of = null)
    {
        var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(_folder.Write("a.pmm", File.ReadAllBytes(of is null ? EditRecordings.Get("light_shadow_gravity").PathOf("before.pmm") : ProjectFiles.PathOf(of))), notice: notice);
        if (range is { } distance)
        {
            window.Do(form => form.Editor.Select(document => SceneEdits.SetSelfShadow(document, 1, distance)));
        }

        return window;
    }

    /// <summary>A picture that nothing changes any more: hair comes to rest.</summary>
    private static Image Still(PlayerWindow window)
    {
        window.WaitForPictures(3);
        var last = window.Picture();
        for (var i = 0; i < 300; i++)
        {
            var next = window.Picture();
            if (last.Rgba.AsSpan().SequenceEqual(next.Rgba))
            {
                return next;
            }

            last = next;
        }

        throw new InvalidOperationException("The picture never comes to rest.");
    }

    private static int At(Image image, int x, int y) => At(image, (y * image.Width) + x);

    private static int At(Image image, int pixel) => (image.Rgba[pixel * 4] << 16) | (image.Rgba[(pixel * 4) + 1] << 8) | image.Rgba[(pixel * 4) + 2];

    /// <param name="place">In parts of the picture; null for all of it.</param>
    private static int Changed(Image a, Image b, RectangleF? place = null)
    {
        Assert.Equal((a.Width, a.Height), (b.Width, b.Height));
        var inside = place ?? new RectangleF(0, 0, 1, 1);
        return Enumerable.Range(0, a.Width * a.Height).Count(i => At(a, i) != At(b, i) && inside.Contains((i % a.Width) / (float)a.Width, (i / a.Width) / (float)a.Height));
    }

    private static int Count(Image image, Func<int, bool> isMeant) => Enumerable.Range(0, image.Width * image.Height).Count(i => isMeant(At(image, i)));

    private static bool IsRed(int color) => color >> 16 > 200 && (color >> 8 & 255) < 60 && (color & 255) < 70;

    private static double Mean(Image image) => Enumerable.Range(0, image.Width * image.Height).Average(i => (At(image, i) >> 16) + (At(image, i) >> 8 & 255) + (At(image, i) & 255));

    private static bool IsChecked(PlayerWindow window, Command command) => window.Get(form =>
    {
        form.Menu.Show(form.Editor.Edit);
        return form.Menu.ItemOf(command).Checked;
    });

    private static bool CanRun(PlayerWindow window, Command command) => window.Get(form => form.Commands.CanRun(command));

    /// <summary>From the menu to the file and to the picture, as one step that can be taken back. Nothing else in the file changes.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Settings_AreSavedAndDrawn(string name)
    {
        var setting = Settings[name];
        using var window = Opened(of: setting.Of?.Project);
        var file = Path.Combine(_folder.Path, "a.pmm");
        if (setting.Of is { Frame: var frame })
        {
            window.Do(form => form.Editor.GoTo(frame));

            // The timeline comes after, with a timer that pictures do not wait for, and what it shows is saved, too.
            window.WaitUntil(form => form.Side.Timeline.View.Frame == frame);
            Still(window);
        }

        if (setting.OfModel)
        {
            window.Do(form => form.Editor.WorkOn(0));
        }

        if (setting.First is { } first)
        {
            window.Run(first);
        }

        // Sample 1 is of an old MMD, and the first saving asks about that.
        window.Dialogs.Yes = true;
        window.Run(Command.Save);
        window.Dialogs.Said.Clear();
        var (saved, document, before) = (Read(), Document(window), Still(window));
        Assert.NotEqual(setting.Expected, setting.Value(saved));
        Assert.Equal("a.pmm - FacetStage", Title(window));

        window.Dialogs.Numbers = question =>
        {
            Assert.Equal(setting.Typed!.Length, question.Rows.Sum(row => row.Fields.Length));
            return new(setting.Typed, []);
        };
        window.Run(setting.Command);
        Assert.Equal(setting.Expected, setting.Value(Document(window)));
        Assert.Equal((setting.Typed is null ? 0 : 1, "*a.pmm - FacetStage"), (window.Dialogs.Said.Count, Title(window)));
        var step = Steps(window).Undo;
        Assert.NotNull(step);
        if (setting.IsSeen is { } isSeen)
        {
            Assert.True(isSeen(before, Still(window)));
        }

        window.Run(Command.Save);
        Assert.Equal(setting.Expected, setting.Value(Read()));
        Assert.Single(PmmCompare.Differences(saved, Read()));

        window.Run(Command.Undo);
        Assert.Equal((setting.Value(document), step), (setting.Value(Document(window)), Steps(window).Redo));
        if (setting.IsSeen is not null)
        {
            Assert.Equal(before.Rgba, Still(window).Rgba);
        }

        // A file of an old MMD needs its models, wherever they are.
        PmmDocument Read() => setting.Of is null ? MainFormTests.Read(file) : ProjectFiles.Open(file).Document;
    }

    /// <summary>Check marks and pressed buttons say what is on, by whatever way it came.</summary>
    [Fact]
    public void Marks_FollowTheSettings()
    {
        using var window = Opened();
        foreach (var (command, button) in new[] { (Command.ShowInformation, "情　報"), (Command.ShowAxes, "座標軸") })
        {
            Assert.Equal((false, false), (IsChecked(window, command), IsPressed(button)));
            window.Do(form => Switch(form, button).PerformClick());
            Assert.Equal((true, true), (IsChecked(window, command), IsPressed(button)));
            window.Run(Command.Undo);
            Assert.Equal((false, false), (IsChecked(window, command), IsPressed(button)));
        }

        // Of these exactly one is on. Chosen again it stays, and that is no step.
        foreach (var group in new Command[][]
        {
            [Command.RateUnlimited, Command.Rate30, Command.Rate60], [Command.PhysicsNone, Command.PhysicsAlways, Command.PhysicsTrace, Command.PhysicsOnOff],
            [Command.Capture1, Command.Capture2, Command.CaptureOff],
        })
        {
            Assert.All(group, command =>
            {
                window.Run(command);
                Assert.Equal([command], group.Where(c => IsChecked(window, c)));
                var document = Document(window);
                window.Run(command);
                Assert.Same(document, Document(window));
            });
        }

        // B is the background.
        window.Do(form => form.Editor.WorkOn(0));
        window.Press(form => form.Picture, Keys.B);
        Assert.True(Document(window).Settings.HasBlackBackground);

        bool IsPressed(string button) => window.Get(form => Switch(form, button).IsPressed);

        static PanelButton Switch(MainForm form, string button) => form.Head.Controls.OfType<PanelButton>().Single(b => b.Text == button);
    }

    /// <summary>What was not typed over stays to the last bit, and with 取消 nothing happens. The size of the outlines belongs to a model.</summary>
    [Fact]
    public void Numbers_KeepWhatWasNotTyped()
    {
        using var window = Opened();
        Assert.False(CanRun(window, Command.EdgeSize));
        window.Do(form => form.Editor.WorkOn(1));
        Assert.True(CanRun(window, Command.EdgeSize));
        window.Do(form => form.Editor.Do("x", d => ModelEdits.SetEdgeSize(SceneEdits.SetSettings(d, s => s with { GroundShadowStrength = 1 / 3f }), 1, 20 / 3f)));
        var document = Document(window);
        Assert.Equal((1 / 3f, 20 / 3f), (document.Settings.GroundShadowStrength, document.Models[1].EdgeSize));
        foreach (var command in new[] { Command.GroundShadowColor, Command.EdgeSize, Command.EdgeColor, Command.OutputSize })
        {
            window.Dialogs.Numbers = question =>
            {
                Assert.All(question.Rows.SelectMany(row => row.Fields), field => Assert.InRange(field.Start, field.Least, field.Most));
                return new([.. question.Rows.SelectMany(row => row.Fields).Select(field => field.Start)], []);
            };
            window.Run(command);
            window.Dialogs.Numbers = _ => null;
            window.Run(command);
        }

        Assert.Equal(8, window.Dialogs.Said.Count);
        Assert.Same(document, Document(window));
    }

    [Fact]
    public void SetSettings_RefusesWhatNoFileCanHave()
    {
        var document = EditProjects.Small();
        Assert.Same(document, SceneEdits.SetSettings(document, s => s with { ShowsAxes = s.ShowsAxes }));
        Assert.Same(document, SceneEdits.SetOutputSize(document, document.View.Width, document.View.Height));
        Assert.Same(document, ModelEdits.SetEdgeSize(document, 1, document.Models[1].EdgeSize));
        foreach (var change in new Func<PmmSettings, PmmSettings>[]
        {
            s => s with { GroundShadowStrength = float.NaN }, s => s with { GroundShadowStrength = -1 }, s => s with { FrameRate = float.PositiveInfinity }, s => s with { EdgeColor = (0, 256, 0) },
            s => s with { EdgeColor = (0, 0, -1) }, s => s with { PhysicsMode = 4 }, s => s with { ScreenCapture = -1 },
        })
        {
            Assert.Throws<EditException>(() => SceneEdits.SetSettings(document, change));
        }

        Assert.Throws<EditException>(() => SceneEdits.SetOutputSize(document, 0, 100));
        Assert.Throws<EditException>(() => SceneEdits.SetOutputSize(document, 100, 16385));
        Assert.Throws<EditException>(() => ModelEdits.SetEdgeSize(document, 1, float.NaN));
        Assert.Throws<EditException>(() => ModelEdits.SetEdgeSize(document, 1, -0.1f));

        // What a damaged file has already does not keep anybody from changing something else.
        var odd = document with { Settings = document.Settings with { EdgeColor = (999, 0, 0), FrameRate = float.NaN, GroundShadowStrength = float.NaN } };
        Assert.True(SceneEdits.SetSettings(odd, s => s with { ShowsInformation = !s.ShowsInformation }).Settings.EdgeColor == (999, 0, 0));
    }

    /// <summary>They are of the program and not of a project: no step, no change, and there again in the next window. The picture has them at once.</summary>
    [Theory]
    [InlineData(nameof(Command.Antialiasing), false, true)]
    [InlineData(nameof(Command.Translucent), true, true)]
    [InlineData(nameof(Command.HideModel), true, true)]
    [InlineData(nameof(Command.FineShadow), true, true)]
    [InlineData(nameof(Command.FollowCamera), true, false)]
    [InlineData(nameof(Command.OnOffWhilePlaying), true, false)]
    public void Settings_NotInPmm_AreRemembered(string name, bool isOn, bool isSeen)
    {
        var command = Enum.Parse<Command>(name);
        Image before, after;
        var notice = command == Command.HideModel ? Texts.ModelsAreHidden.ToString() : "";
        Assert.Null(new PlayerSettings(_settings).SetMmdFolder(PmmFiles.Recording));
        using (var window = Opened(0.01125f))
        {
            before = Still(window);
            Assert.Equal(!isOn, IsOn(window));
            window.Run(command);
            Assert.Equal((isOn, "a.pmm - FacetStage", null, notice), (IsOn(window), Title(window), Steps(window).Undo, window.Get(form => form.Notice.Message)));
            window.Do(form => form.Notice.Clear());
            after = Still(window);
            Assert.Equal(isSeen, Changed(before, after) > 100);
        }

        Assert.Equal(PmmFiles.Recording, new PlayerSettings(_settings).MmdFolder);
        Assert.Null(new PlayerSettings(_settings).SetMmdFolder(PmmFiles.Recording));
        using (var window = Opened(0.01125f, notice))
        {
            Assert.Equal(isOn, IsOn(window));

            // It takes room from the picture.
            window.Do(form => form.Notice.Clear());
            Assert.Equal(after.Rgba, Still(window).Rgba);
            window.Run(command);
            Assert.Equal(!isOn, IsOn(window));
            Assert.Equal(before.Rgba, Still(window).Rgba);
        }

        _gpu.CheckDebugLayer();

        // 美影 has no item in a menu.
        bool IsOn(PlayerWindow window) => command == Command.FineShadow
            ? window.Get(form => form.Head.Controls.OfType<PanelButton>().Single(b => b.Text == Texts.FineShadowButton).IsPressed) : IsChecked(window, command);
    }

    /// <summary>Hidden is as if the models were not there, outlines and all; their shadows stay. Shift+V is the same. And through a translucent one the background is seen.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Models_HiddenOrTranslucent(bool hasSelfShadow)
    {
        using var window = Opened();
        window.Do(form => form.Editor.Do("x", d => SceneEdits.SetSettings(d, s => s with { ShowsSelfShadow = hasSelfShadow, ShowsGroundShadow = false })));
        var full = Still(window);
        window.Do(form => form.Editor.WorkOn(0));
        window.Press(form => form.Picture, Keys.V);
        window.Do(form => form.Editor.WorkOn(null));
        var half = Still(window);
        Assert.True(Mean(half) > Mean(full));

        // Nothing of the figure is as it was, nor as dark as an outline.
        Assert.True(Count(full, color => color == 0) > 20);
        Assert.Equal(0, Count(half, color => color == 0));

        window.Do(form => form.Editor.WorkOn(0));
        window.Press(form => form.Picture, Keys.Shift | Keys.V);
        window.Do(form => form.Editor.WorkOn(null));
        window.Do(form => form.Notice.Clear());
        var hidden = Still(window);
        Assert.True(IsChecked(window, Command.HideModel) && IsChecked(window, Command.Translucent));
        window.Do(form => form.Editor.Do("x", d => SceneEdits.SetSettings(d, s => s with { ShowsGroundShadow = true })));
        Assert.True(Changed(hidden, Still(window)) > 200);
        window.Run(Command.Undo);
        window.Run(Command.HideModel);
        window.Run(Command.Translucent);
        window.Do(form => form.Editor.Do("x", d => Enumerable.Range(0, d.Models.Length).Aggregate(d, (all, i) => ModelEdits.Show(all, i, false))));
        if (!hasSelfShadow)
        {
            Assert.Equal(Still(window).Rgba, hidden.Rgba);
        }
    }

    /// <summary>
    /// Simulated: the graphics card has no room for the large map of 美影, or only for half of it. Then the usual one does, said once, and nobody is kept from his projects. Switched off and on it is
    /// tried again.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FineShadow_WithoutTheMemory_IsTheUsualOne(int failing)
    {
        var made = 0;
        void NoRoom(int width, int height)
        {
            if ((width, height) == (4096, 4096) && Interlocked.Increment(ref made) == failing)
            {
                throw new SharpGenException(new Result(unchecked((int)Gpu.OutOfMemory)));
            }
        }

        try
        {
            using (var window = Opened(0.01125f))
            {
                var usual = Still(window);
                _gpu.Gpu.Creating = NoRoom;
                window.Run(Command.FineShadow);
                Assert.Equal(usual.Rgba, Still(window).Rgba);
                Assert.Equal((failing, "a.pmm - FacetStage"), (made, Title(window)));
                window.WaitUntil(form => form.Warnings.Count(IsAboutIt) == 1);

                made = 0;
                window.Run(Command.FineShadow);
                Still(window);
                _gpu.Gpu.Creating = null;
                window.Run(Command.FineShadow);
                Assert.True(Changed(usual, Still(window)) > 100);
                Assert.Equal(1, window.Get(form => form.Warnings.Count(IsAboutIt)));
            }

            // It is remembered, and the next start is as good.
            made = 0;
            _gpu.Gpu.Creating = NoRoom;
            using (var window = Opened(0.01125f))
            {
                window.WaitUntil(form => form.Warnings.Count(IsAboutIt) == 1);
                made = 0;
                window.Do(form => form.Create());
                window.WaitUntil(form => !form.Notice.IsWaiting);
                Assert.Equal(("", 1), window.Get(form => (form.Notice.Message, form.Editor.Edit!.Document.Models.Length + 1)));
            }
        }
        finally
        {
            _gpu.Gpu.Creating = null;
        }

        _gpu.CheckDebugLayer();

        static bool IsAboutIt(string warning) => warning.Contains("美影") && warning.Contains("メモリー");
    }

    /// <summary>What belongs to no project needs none: whatever goes wrong with one, a switch can be taken back.</summary>
    [Theory]
    [InlineData(nameof(Command.Antialiasing))]
    [InlineData(nameof(Command.Translucent))]
    [InlineData(nameof(Command.HideModel))]
    [InlineData(nameof(Command.Transparent))]
    [InlineData(nameof(Command.FineShadow))]
    [InlineData(nameof(Command.FollowCamera))]
    [InlineData(nameof(Command.OnOffWhilePlaying))]
    public void Switches_WorkWithoutAProject(string name)
    {
        var command = Enum.Parse<Command>(name);
        var before = new PlayerSettings(_settings);
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        Assert.True(CanRun(window, command));
        Assert.True(window.Get(form => form.Head.Controls.OfType<PanelButton>().Single(b => b.Text == Texts.FineShadowButton).Enabled && form.Panels.View.Follow.Enabled));
        window.Run(command);
        var after = new PlayerSettings(_settings);
        Assert.NotEqual((before.Options, before.FollowsCamera), (after.Options, after.FollowsCamera));
        window.Run(command);
        after = new PlayerSettings(_settings);
        Assert.Equal((before.Options, before.FollowsCamera), (after.Options, after.FollowsCamera));
        Assert.False(CanRun(window, Command.ResetBodies));
    }

    /// <summary>Each writes what was switched in it, and nothing else.</summary>
    [Fact]
    public void TwoWindows_KeepEachOthersSwitches()
    {
        var (one, two) = (new PlayerSettings(_settings), new PlayerSettings(_settings));
        Assert.Null(one.Keep(one.Options with { HasFineShadows = true }, true));
        Assert.Null(two.Keep(two.Options with { Antialiases = false }, false));
        Assert.Equal((new PlayOptions(Antialiases: false, HasFineShadows: true), true), Kept());

        // The other knows nothing of it, and it stays off.
        Assert.Null(one.Keep(one.Options with { HasFineShadows = false }, true));
        Assert.Null(two.Keep(two.Options with { IsTranslucent = true }, false));
        Assert.Equal((new PlayOptions(Antialiases: false, IsTranslucent: true), true), Kept());

        // What could not be written goes with the next.
        var file = File.ReadAllText(_settings);
        File.Delete(_settings);
        Directory.CreateDirectory(_settings);
        Assert.NotNull(two.Keep(two.Options with { HidesModels = true }, false));
        Directory.Delete(_settings);
        File.WriteAllText(_settings, file);
        Assert.Null(two.Keep(two.Options with { IsTranslucent = false }, false));
        Assert.Equal((new PlayOptions(Antialiases: false, HidesModels: true), true), Kept());

        (PlayOptions, bool) Kept() => new PlayerSettings(_settings) is var kept ? (kept.Options, kept.FollowsCamera) : default;
    }

    /// <summary>A project without its models looks lost: so the window says why, whenever that begins and with every project, and how to have them back.</summary>
    [Fact]
    public void HiddenModels_AreTold()
    {
        Assert.True(Texts.ModelsAreHidden.ToString().Contains(Texts.PlainName(Command.HideModel)) && Texts.ModelsAreHidden.ToString().Contains("Shift＋V"));
        using (var window = Opened())
        {
            window.Press(form => form.Picture, Keys.Shift | Keys.V);
            Assert.Equal(Texts.ModelsAreHidden, Said(window));
            window.Press(form => form.Picture, Keys.Shift | Keys.V);
            Assert.Equal("", Said(window));
            window.Run(Command.HideModel);

            // Another switch leaves it there, and when they are back something else that was said stays.
            window.Run(Command.Translucent);
            Assert.Equal(Texts.ModelsAreHidden, Said(window));
            window.Do(form => form.Notice.Tell("x"));
            window.Run(Command.HideModel);
            Assert.Equal("x", Said(window));
            window.Run(Command.HideModel);
        }

        using (var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording))
        {
            Assert.Equal("", Said(window));
            window.Open(Path.Combine(_folder.Path, "a.pmm"), notice: Texts.ModelsAreHidden);
            window.Do(form => form.Create());
            window.WaitUntil(form => !form.Notice.IsWaiting);
            Assert.Equal(Texts.ModelsAreHidden, Said(window));
            window.Do(form => form.Notice.Button.PerformClick());
            Assert.Equal("", Said(window));
        }

        static string Said(PlayerWindow window) => window.Get(form => form.Notice.Message);
    }

    /// <summary>A file that nobody can write or read keeps nothing from working.</summary>
    [Fact]
    public void Settings_ThatCannotBeKept_AreTold()
    {
        Directory.CreateDirectory(_settings);
        using (var window = Opened())
        {
            window.Run(Command.HideModel);
            Assert.True(IsChecked(window, Command.HideModel));
            Assert.NotEqual("", window.Get(form => form.Notice.Message));
        }

        Directory.Delete(_settings);
        File.WriteAllText(_settings, """{ "mmdFolder": 3, "hideModels": "yes", "antialiasing": false, "own": [1] }""");
        var settings = new PlayerSettings(_settings);
        Assert.Equal((null, new PlayOptions(Antialiases: false), false), (settings.MmdFolder, settings.Options, settings.FollowsCamera));
        Assert.Null(settings.Keep(settings.Options with { HasFineShadows = true }, true));
        settings = new PlayerSettings(_settings);
        Assert.Equal((new PlayOptions(Antialiases: false, HasFineShadows: true), true), (settings.Options, settings.FollowsCamera));

        // What another version wrote stays.
        Assert.Contains("\"own\"", File.ReadAllText(_settings));
        File.WriteAllText(_settings, "{ damaged");
        Assert.Null(new PlayerSettings(_settings).Keep(new PlayOptions(IsTranslucent: true), false));
        Assert.Equal(new PlayOptions(IsTranslucent: true), new PlayerSettings(_settings).Options);
    }

    /// <summary>While a model is edited one sees through the camera of the project, whatever the mouse does; switched off, the view stands still until somebody turns it.</summary>
    [Fact]
    public void FollowCamera_ShowsTheCameraOfTheProject()
    {
        using var window = Opened();
        var camera = Seen(window);
        window.Do(form => form.Editor.WorkOn(0));
        window.Run(Command.ViewBack);
        Assert.NotEqual(camera, Seen(window));
        Assert.False(Pressed());
        window.Do(form => form.Panels.View.Follow.PerformClick());
        Assert.True(Pressed() && IsChecked(window, Command.FollowCamera));
        Assert.Equal(camera, Seen(window));
        Assert.All(new[] { Command.ViewFront, Command.ViewTop, Command.LookAtModel, Command.LookAtBone }, command => Assert.False(CanRun(window, command)));
        Hand(window, Wheel, new Point(20, 20), 120 << 16);
        Assert.NotEqual("", window.Get(form => form.Notice.Message));
        Drag(window, new Point(20, 20), new Size(40, 0), RightDown, RightHeld);
        Assert.Equal(camera, Seen(window));

        // In カメラ編 the camera itself is turned as always.
        window.Do(form => form.Editor.WorkOn(null));
        Assert.True(CanRun(window, Command.ViewFront));
        window.Do(form => form.Editor.WorkOn(0));
        camera = Seen(window);
        window.Run(Command.FollowCamera);
        Assert.False(Pressed());
        Assert.Equal(camera, Seen(window));
        window.Do(form => form.Editor.Do("x", d => SceneEdits.ChangeCamera(d, now => now with { Position = now.Position + Vector3.UnitX })));
        Assert.Equal(camera, Seen(window));
        window.Run(Command.ViewFront);
        Assert.NotEqual(camera, Seen(window));

        bool Pressed() => window.Get(form => form.Panels.View.Follow.IsPressed);

        static Matrix4x4 Seen(PlayerWindow window)
        {
            window.WaitForPictures(3);
            return window.Session.Pose!.Camera.View;
        }
    }

    /// <summary>ASSUMED, as view_buttons was recorded without a bone: 正面 is the front there too, however the camera stood before. The place beside the bone stays.</summary>
    [Fact]
    public void ViewButtons_SetTheAngle_AlsoBesideABone()
    {
        var recording = EditRecordings.Get("camera_follow");
        var followed = SceneEdits.ChangeCamera(recording.Project("after_2"), now => now with { Angle = new Vector3(0.3f, 0.4f, 0.5f), Position = new Vector3(1, 2, -20) });
        Assert.True(followed.CameraNow.Follow.IsBone);
        foreach (var (side, angle) in new[] { (ViewSide.Front, Vector3.Zero), (ViewSide.Left, new Vector3(0, MathF.PI / 2, 0)), (ViewSide.Top, new Vector3(-MathF.PI / 2, 0, 0)) })
        {
            var made = CameraDrags.Look(followed, side);
            Assert.Equal((angle, new Vector3(1, 2, -45), followed.CameraNow.Follow), (made.CameraNow.Angle, made.CameraNow.Position, made.CameraNow.Follow));
            Assert.Same(made, CameraDrags.Look(made, side));
        }
    }

    /// <summary>再生時は常にオン/オフモードにする: the film is the one of that mode. Where it stops nothing jumps, and at the next frame the mode of the project is back.</summary>
    [Fact]
    public void OnOffWhilePlaying_IsTheOtherMode()
    {
        var (expected, other, player) = (Player(2), Player(0), Player(0));
        player.Options = new PlayOptions(OnOffWhilePlaying: true);
        Same(other, player, 0, false);
        Assert.Equal(PhysicsMode.Off, player.Physics.Mode);
        for (var frame = 0; frame <= 30; frame += 5)
        {
            Same(expected, player, frame, true);
        }

        Assert.Equal(PhysicsMode.PlayingOnly, player.Physics.Mode);
        Same(expected, player, 30, false);
        Same(other, player, 31, false);
        Assert.Equal(PhysicsMode.Off, player.Physics.Mode);

        // Nothing calls for it: the mode stays, whatever is switched.
        player = Player(2);
        var physics = player.Physics;
        player.Options = new PlayOptions(OnOffWhilePlaying: true);
        _ = player.Evaluate(0, true);
        Assert.Same(physics, player.Physics);

        static ProjectPlayer Player(int mode)
        {
            var project = ProjectFiles.Load("physics_2");
            return new ProjectPlayer(project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = mode } }), clock: () => 0);
        }
    }

    private static void Same(ProjectPlayer a, ProjectPlayer b, double frame, bool isPlaying)
    {
        var (x, y) = (a.Evaluate(frame, isPlaying), b.Evaluate(frame, isPlaying));
        foreach (var (one, two) in x.Objects.Zip(y.Objects))
        {
            Assert.Equal(one.BoneWorlds.ToArray(), two.BoneWorlds.ToArray());
        }
    }

    /// <summary>剛体位置初期化: what swings hangs again as after a jump to the frame. It is no edit, and no other film.</summary>
    [Fact]
    public void ResetBodies_BeginsAnew()
    {
        var (played, fresh) = (new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0), new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0));
        for (var frame = 0; frame <= 20; frame++)
        {
            _ = played.Evaluate(frame, true);
        }

        var film = played.Evaluate(20, true).Film;
        var swung = Worlds(played.Evaluate(20, true));
        played.ResetBodies();
        var state = played.Evaluate(20, true);
        Assert.NotEqual(swung, Worlds(state));
        Assert.Equal(Worlds(fresh.Evaluate(20, true)), Worlds(state));
        Assert.Same(film, state.Film);

        static Matrix4x4[] Worlds(FrameState state) => [.. state.Objects.SelectMany(item => item.BoneWorlds.ToArray())];
    }

    [Fact]
    public void ResetBodies_InTheWindow()
    {
        using var window = new PlayerWindow(_gpu.Gpu, _settings, null, PmmFiles.Recording);
        window.Open(ProjectFiles.Load("physics_2").File);
        _ = Still(window);
        var before = window.Session.Pose!;
        window.Run(Command.ResetBodies);
        window.WaitUntil(form => form.Session.Pose != before);
        Assert.Equal((null, "physics_2.pmm - FacetStage"), (Steps(window).Undo, Title(window)));
    }
}
