using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// 別窓 and フルスクリーン表示. All windows are beside the real screens and never get the focus; so what only real keys, a real mouse and a real screen show is not here. Above all: nobody may be stuck there.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class PictureWindowTests : IDisposable
{
    private const int KeyDown = 0x100, SystemKeyDown = 0x104, Repeated = 1 << 30, MenuByKey = 0xF100, SystemCommand = 0x112, CloseIt = 0x10, QueryEnd = 0x11, EndSession = 0x16, Activated = 6, DpiIsAnother = 0x2E0;
    private const int RightDown = 0x204, RightUp = 0x205, LeftDown = 0x201, LeftUp = 0x202, Moved = 0x200;
    private const Keys AltEnter = Keys.Alt | Keys.Enter;

    /// <summary>Of the windows, not of the pictures: the longest that one of them may keep the user waiting.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(2);

    private readonly GpuFixture _gpu;
    private readonly TempFolder _folder = new();
    private readonly string _settings, _mmd;

    public PictureWindowTests(GpuFixture gpu)
    {
        _gpu = gpu;
        _settings = Path.Combine(_folder.Path, "設定", "settings.json");
        _folder.Write(@"MMD\MikuMikuDance.exe", []);
        _folder.Write(@"MMD\Data\a.txt", []);
        _mmd = Path.Combine(_folder.Path, "MMD");
    }

    public void Dispose() => _folder.Dispose();

    private string Project(string name = "a", string? effect = null) => ProjectPlayTests.Write(_folder, name, effect);

    private PlayerWindow Window(Gpu? gpu = null) => new(gpu ?? _gpu.Gpu, _settings, null, _mmd);

    private PlayerWindow Opened(string? effect = null)
    {
        var window = Window();
        window.Open(Project(effect: effect));
        return window;
    }

    private static PictureWindow Own(MainForm form) => Assert.IsType<PictureWindow>(form.Home.Window);

    private static Form Cover(MainForm form) => form.Home.Full.Window ?? throw new InvalidOperationException("Not on the whole screen.");

    private static bool IsFull(PlayerWindow window) => window.Get(form => form.Home.Full.IsOn);

    /// <summary>In which window the picture really is, as Windows sees it, and that it is seen there.</summary>
    private static Form Where(MainForm form)
    {
        var root = GetAncestor(form.Picture.Handle, 2);
        var where = form.Home.Windows.Single(own => own.Handle == root);
        Assert.True(where.Visible && form.Picture.Visible);
        return where;
    }

    /// <summary>All parts of a window that can be seen, with their places.</summary>
    private static string[] Parts(Control parent) => [.. parent.Controls.Cast<Control>().Where(part => part.Visible).SelectMany(part => Parts(part).Prepend($"{part.GetType().Name} {part.Name} {part.Bounds} {part.TabIndex}"))];

    /// <summary>There is another picture, although the project stands still and 省エネモード is on.</summary>
    private static void IsDrawnAnew(PlayerWindow window, Action action)
    {
        window.WaitUntil(form => form.Session.IsSavingEnergy);
        var shown = window.Session.Shown;
        action();
        window.WaitUntil(form => form.Session.Shown > shown);
    }

    /// <summary>For the thread of the window, sent as Windows does it: with whether it is held down already.</summary>
    private static bool Key(Form window, Keys key, bool isRepeated = false)
    {
        var message = Message.Create(window.Handle, (key & Keys.Alt) != 0 ? SystemKeyDown : KeyDown, (nint)(key & Keys.KeyCode), isRepeated ? Repeated : 0);
        var take = typeof(Control).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        return (bool)take.Invoke(window.ActiveControl ?? window, [message, key])!;
    }

    /// <summary>As the user does it, on whichever window he is.</summary>
    private static void GoFull(PlayerWindow window)
    {
        window.Do(form => Assert.True(Key(form.Home.Home, AltEnter)));
        window.Do(form => Assert.Same(Cover(form), Where(form)));
    }

    /// <summary>It is back, can be seen, and gets its keys.</summary>
    private static void IsBack(MainForm form)
    {
        Assert.False(form.Home.Full.IsOn);
        Assert.Same(form.Home.Home, Where(form));
        Assert.Equal(form.Home.Window is null ? 1 : 2, Application.OpenForms.Count);
        Assert.False(WindowWatch.IsMinimised(form.Home.Home.Handle));
    }

    [Fact]
    public void Window_TakesThePicture_AndGivesItBack()
    {
        using var window = Opened();
        window.WaitForPictures(3);
        var before = window.Get(Parts);
        var (handle, size) = window.Get(form => (form.Picture.Handle, form.SeenSize));
        IsDrawnAnew(window, () => window.Run(Command.OtherWindow));
        window.Do(form =>
        {
            var own = Own(form);
            Assert.Same(own, Where(form));
            Assert.Equal((own, own, handle), (form.Head.FindForm(), form.Values.FindForm(), form.Picture.Handle));
            Assert.True(form.Menu.IsOn(Command.OtherWindow, null));

            // The timeline goes to the right edge, and nothing lies over anything.
            Assert.Equal((0, form.ClientSize.Width, false), (form.Side.Left, form.Side.Width, form.Grip.Visible));
            Assert.Equal((form.Menu.Bottom, form.Panels.Top), (form.Side.Top, form.Side.Bottom));
            Assert.All(own.Controls.Cast<Control>(), part => Assert.True(own.ClientRectangle.Contains(part.Bounds) && part.Width > 0 && part.Height > 0, $"{part} {part.Bounds}"));
            Assert.Equal((form.Head.Bottom, form.Values.Top, 0), (form.Picture.Parent!.Top, form.Picture.Parent.Bottom, form.Head.Top));
        });

        // It keeps the shape of the project, and the rest is black.
        foreach (var (wide, high) in new[] { (800, 500), (400, 560), (900, 300) })
        {
            window.Do(form => Own(form).ClientSize = new Size(wide, high));
            window.WaitUntil(form => window.Size == form.SeenSize);
            window.Do(form =>
            {
                var (picture, stage) = (form.Picture, form.Picture.Parent!);
                Assert.InRange(picture.Width / (float)picture.Height, (16 / 9f) - 0.02f, (16 / 9f) + 0.02f);
                Assert.True(picture.Width == stage.Width || picture.Height == stage.Height);
                Assert.Equal(Color.Black.ToArgb(), stage.BackColor.ToArgb());
            });
        }

        IsDrawnAnew(window, () => window.Run(Command.OtherWindow));
        window.Do(form =>
        {
            Assert.Null(form.Home.Window);
            IsBack(form);
            Assert.False(form.Menu.IsOn(Command.OtherWindow, null));
            Assert.Equal((handle, size), (form.Picture.Handle, form.SeenSize));
            Assert.Same(form.Picture, form.ActiveControl);
        });
        Assert.Equal(before, window.Get(Parts));
        Assert.False(window.HasFocus);
        window.Close();
        _gpu.CheckDebugLayer();
    }

    /// <summary>What it shows is what the main window would show: Windows itself is asked for the pixels, after the window under the picture has become another one.</summary>
    [Fact]
    public void Window_ShowsThePicture_ToWindows()
    {
        using var window = Opened();
        var before = Colors(window.Get(form => Taken(form.Picture)));
        Assert.SkipUnless(before > 1, "Windowsが、画面の外の窓の絵を渡しません。");
        window.Run(Command.OtherWindow);
        window.WaitForPictures(5);
        Assert.InRange(Colors(window.Get(form => Taken(form.Picture))), 2, int.MaxValue);
        GoFull(window);
        window.WaitForPictures(5);
        Assert.InRange(Colors(window.Get(form => Taken(form.Picture))), 2, int.MaxValue);
        window.Run(Command.FullScreen);
        window.Run(Command.OtherWindow);
        window.WaitForPictures(5);
        Assert.InRange(Colors(window.Get(form => Taken(form.Picture))), 2, int.MaxValue);

        static int Colors(HashSet<int> colors) => colors.Count;
    }

    private static HashSet<int> Taken(Control part)
    {
        const uint whole = 2;
        var root = part.FindForm()!;
        using var bitmap = new Bitmap(root.Width, root.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var to = graphics.GetHdc();
            PrintWindow(root.Handle, to, whole);
            graphics.ReleaseHdc(to);
        }

        var corner = part.PointToScreen(default);
        var colors = new HashSet<int>();
        for (var y = 4; y < part.Height - 4; y += 3)
        {
            for (var x = 4; x < part.Width - 4; x += 3)
            {
                colors.Add(bitmap.GetPixel(corner.X - root.Left + x, corner.Y - root.Top + y).ToArgb());
            }
        }

        return colors;
    }

    /// <summary>The word in the corner stays over the picture, which reaches there on most screens, also when the next pictures are shown. For Windows both are windows, one beside the other.</summary>
    [Fact]
    public void Full_WordInTheCorner_IsOverThePicture()
    {
        using var window = Opened();
        var screen = PlayerWindow.Beside with { Height = PlayerWindow.Beside.Width * 9 / 16 };
        window.Screens = [new(screen, screen)];
        GoFull(window);
        window.Do(form => form.Home.Full.IsCalculating = true);
        window.WaitForPictures(5);
        Assert.SkipUnless(window.Get(form => Taken(form.Picture)).Count > 1, "Windowsが、画面の外の窓の絵を渡しません。");
        window.Do(form =>
        {
            Assert.True(form.Picture.Bounds.Contains(Word(form).Bounds with { Height = Word(form).Height - 1 }), $"{form.Picture.Bounds} {Word(form).Bounds}");

            // Windows asks no window beside the screens to paint itself.
            Word(form).Refresh();
        });
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(10);
        window.Press(form => form.Picture, Keys.P);
        window.Do(form => Assert.Contains(Word(form).BackColor.ToArgb(), Taken(Word(form))));
        window.Do(form => form.Home.Full.IsCalculating = false);
        window.WaitForPictures(5);
        window.Do(form => Assert.DoesNotContain(Word(form).BackColor.ToArgb(), Taken(Word(form))));

        static Label Word(MainForm form) => Cover(form).Controls.OfType<Label>().Single();
    }

    [Fact]
    public void Window_KeysAndMouseWork()
    {
        var other = Project("b");
        using var window = Opened();
        window.Run(Command.OtherWindow);
        window.WaitForPictures(3);
        window.Press(form => form.Picture, Keys.P);
        Assert.True(window.Playback.IsPlaying);
        window.Press(form => form.Picture, Keys.Space);
        Assert.False(window.Playback.IsPlaying);

        // The camera, then a bone, then both back.
        var camera = window.Get(form => form.Editor.Edit!.Document.CameraNow);
        window.Mouse(form => form.Picture, RightDown, 2, 100);
        window.Mouse(form => form.Picture, Moved, 2, 160);
        window.Mouse(form => form.Picture, RightUp, 0, 160);
        window.Do(form => Assert.NotEqual(camera, form.Editor.Edit!.Document.CameraNow));
        window.Press(form => form.Picture, Keys.Control | Keys.Z);
        window.Do(form => Assert.Equal(camera, form.Editor.Edit!.Document.CameraNow));

        // A number is typed there, and counts when something is pressed in the other window.
        Typed(window, Keys.D7);
        window.Do(form =>
        {
            Assert.True(form.Values.CameraDistance.IsTyped);
            form.Side.FrameBox.CreateControl();
            PlayerWindow.Send(Message.Create(form.Side.Handle, LeftDown, 1, 0));
            Assert.False(form.Values.CameraDistance.IsTyped);
            Assert.NotEqual(camera, form.Editor.Edit!.Document.CameraNow);
        });

        // Enter ends the typing, and the next one registers: the keys mean the project again.
        Typed(window, Keys.D8);
        window.Press(form => form.Values.CameraDistance, Keys.Enter);
        window.Do(form =>
        {
            Assert.Same(form.Picture, Own(form).ActiveControl);
            Assert.True(Key(Own(form), Keys.F6));
            Assert.NotSame(form.Picture, Own(form).ActiveControl);
            Assert.True(Key(Own(form), Keys.F6));
            Assert.Same(form.Picture, Own(form).ActiveControl);

            // The main window has its keys, too, without the picture.
            Assert.Null(form.ActiveControl);
            Assert.True(Key(form, Keys.P));
            Assert.True(form.Session.Playback!.IsPlaying);
            Assert.True(Key(form, Keys.P));
        });

        // Marks over the picture are there as before.
        window.Run(Command.SwitchMode);
        window.WaitForPictures(3);
        window.Do(form => Assert.NotEmpty(form.Session.Look!.Overlay!(form.Session.Pose!)!.Shapes));

        window.Do(form =>
        {
            var e = new DragEventArgs(new DataObject(DataFormats.FileDrop, new[] { other }), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
            Call("OnDragEnter");
            Assert.Equal(DragDropEffects.Copy, e.Effect);
            Call("OnDragDrop");

            void Call(string name) => typeof(PictureWindow).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Own(form), [e]);
        });
        window.WaitUntil(form => form.Text.Contains("b.pmm") && !form.Notice.IsWaiting);
        Assert.False(window.HasFocus);

        static void Typed(PlayerWindow window, Keys digit) => window.Press(form => form.Values.CameraDistance, digit, (char)digit);
    }

    /// <summary>Another project in it: the window keeps its size, and the picture has the new shape.</summary>
    [Fact]
    public void Window_KeepsItsSize_WithAnotherProject()
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        window.Do(form => Own(form).Size = new Size(700, 500));
        var place = window.Get(form => Own(form).Bounds);
        window.Do(form => form.Editor.Do("大きさ", (PmmDocument document) => document with { View = document.View with { Width = 270, Height = 480 } }));
        window.WaitUntil(form => window.Size.Height > window.Size.Width);
        Assert.Equal(place, window.Get(form => Own(form).Bounds));
        window.Open(Project("b"));
        window.WaitUntil(form => window.Size.Width > window.Size.Height);
        window.Do(form =>
        {
            Assert.Equal(place, Own(form).Bounds);
            Assert.Same(Own(form), Where(form));
        });
    }

    [Fact]
    public void Window_ClosedByItsCross_Returns()
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        window.WaitForPictures(3);
        window.Do(form => Own(form).Close());
        window.WaitUntil(form => form.Home.Window is null);
        window.Do(IsBack);
        window.WaitForPictures(3);
        Assert.False(new PlayerSettings(_settings).Window.HasPictureWindow);

        // Windows asks every window before it ends. None of them says no, and it stays, as another program can stop that end.
        window.Run(Command.OtherWindow);
        window.Do(form => Assert.Equal(1, SendMessageW(Own(form).Handle, QueryEnd, 0, 0)));
        window.Do(form => Assert.Same(Own(form), Where(form)));
    }

    [Fact]
    public void Window_PlaceOnLostScreen_IsMoved()
    {
        var second = PlayerWindow.Beside with { X = PlayerWindow.Beside.Right };
        var there = new Rectangle(second.X + 50, 60, 640, 480);
        using (var window = Opened())
        {
            window.Screens = [.. window.Screens, new(second, second)];
            window.Run(Command.OtherWindow);
            window.Do(form => Assert.True(PlayerWindow.Beside.Contains(Own(form).Bounds)));
            window.Do(form => Own(form).Bounds = there);

            // Another program ends, with the window still open: it is there again, just where it was.
            window.Close();
        }

        Assert.Equal((true, there), (new PlayerSettings(_settings).Window.HasPictureWindow, new PlayerSettings(_settings).Window.PictureWindowPlace));
        using (var window = Window())
        {
            // Now there is only the one with the main window.
            window.Do(form =>
            {
                Assert.Equal(there.Size, Own(form).Size);
                Assert.True(PlayerWindow.Beside.Contains(Own(form).Bounds), $"{Own(form).Bounds}");
                Assert.Same(form.Picture.FindForm(), Own(form));
            });
            window.Screens = [.. window.Screens, new(second, second)];
            window.Do(form => Own(form).Bounds = there);

            // And it goes while the window is on it.
            window.Screens = window.Screens[..1];
            window.Tell(0x7E, 32);
            window.WaitUntil(form => PlayerWindow.Beside.Contains(Own(form).Bounds));
            window.Open(Project());
            window.Do(form => Assert.Same(Own(form), Where(form)));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b c d")]
    [InlineData("1 2 3")]
    [InlineData("10 10 -5 20")]
    [InlineData("99999999999 0 100 100")]
    public void Place_ThatIsDamaged_CountsAsNone(string text)
    {
        _folder.Write(@"設定\settings.json", System.Text.Encoding.UTF8.GetBytes($$"""{ "pictureWindow": "x", "pictureWindowOnTop": 1, "pictureWindowPlace": "{{text}}", "saveEnergy": false }"""));
        var options = new PlayerSettings(_settings).Window;
        Assert.Equal((false, false, null, false), (options.HasPictureWindow, options.IsPictureWindowOnTop, options.PictureWindowPlace, options.SavesEnergy));
    }

    /// <summary>Only that window, and not while there is a question: that would come up behind it.</summary>
    [Fact]
    public void Window_OnTop_IsRemembered()
    {
        using (var window = Opened())
        {
            // Without the window it is only remembered.
            window.Run(Command.OtherWindowOnTop);
            window.Do(form => Assert.True(form.Menu.IsOn(Command.OtherWindowOnTop, null) && !IsOnTop(form)));
            window.Run(Command.OtherWindow);
            window.Do(form => Assert.Equal((true, false), (IsOnTop(Own(form)), IsOnTop(form))));
            var document = window.Get(form => form.Editor.ToSave(form.Editor.Project!, false));
            window.Run(Command.OtherWindowOnTop);
            window.Do(form => Assert.False(IsOnTop(Own(form))));

            // In no project, and no change to it.
            Assert.Equal(ProjectFormat.Bytes(document), ProjectFormat.Bytes(window.Get(form => form.Editor.ToSave(form.Editor.Project!, false))));
            Assert.False(window.Get(form => form.Editor.Project!.IsUnsaved));
            window.Run(Command.OtherWindowOnTop);
        }

        using (var window = Window())
        {
            window.Do(form => Assert.True(IsOnTop(Own(form)) && form.Menu.IsOn(Command.OtherWindowOnTop, null)));
            var asked = 0;
            window.Dialogs.WhileAskedElse = () =>
            {
                asked++;
                var own = Application.OpenForms.OfType<PictureWindow>().Single();
                Assert.Equal((false, false), (IsOnTop(own), IsWindowEnabled(own.Handle)));
                own.Close();
            };
            window.Run(Command.ChooseMmd);
            Assert.Equal(1, asked);
            window.Do(form => Assert.True(IsOnTop(Own(form)) && IsWindowEnabled(Own(form).Handle)));
            window.Do(_ => { });
            window.Do(form => Assert.NotNull(form.Home.Window));
        }
    }

    private static bool IsOnTop(Form form) => ((long)GetWindowLongPtrW(form.Handle, -20) & 8) != 0;

    /// <summary>Empty as it is then, it would stand in front of the picture, or beside it on another screen and say nothing. It comes back as it was.</summary>
    [Theory]
    [InlineData(FormWindowState.Normal)]
    [InlineData(FormWindowState.Maximized)]
    public void Full_PutsTheEmptyWindowAway(FormWindowState state)
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        window.Run(Command.OtherWindowOnTop);
        window.Do(form => Own(form).Bounds = new Rectangle(PlayerWindow.Beside.X + 30, 40, 640, 420));
        window.Do(form => Own(form).WindowState = state);
        var before = window.Get(form => (Own(form).Bounds, Own(form).Place, Own(form).WindowState));
        Assert.Equal(state, before.WindowState);
        GoFull(window);
        window.Do(form => Assert.Equal((false, true, 3), (IsWindowVisible(Own(form).Handle), IsWindowVisible(Cover(form).Handle), Application.OpenForms.Count)));
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.Do(IsBack);
        window.Do(form => Assert.True(IsWindowVisible(Own(form).Handle) && IsOnTop(Own(form))));
        Assert.Equal(before, window.Get(form => (Own(form).Bounds, Own(form).Place, Own(form).WindowState)));

        // Switched off meanwhile, from the main window: it stays away, and comes back behind the others.
        GoFull(window);
        window.Run(Command.OtherWindowOnTop);
        window.Do(form => Assert.False(IsWindowVisible(Own(form).Handle)));
        window.Do(form => Assert.True(Key(form, Keys.Escape)));
        window.Do(IsBack);
        window.Do(form => Assert.True(IsWindowVisible(Own(form).Handle) && !IsOnTop(Own(form))));
        Assert.Equal(before, window.Get(form => (Own(form).Bounds, Own(form).Place, Own(form).WindowState)));

        // Minimised when it went away: the picture that comes back into it has to be seen.
        window.Do(form => Own(form).WindowState = FormWindowState.Minimized);
        window.Run(Command.FullScreen);
        window.Do(form => Assert.Same(Cover(form), Where(form)));
        window.Do(form => Assert.True(Key(form, Keys.Escape)));
        window.Do(IsBack);
        Assert.False(window.HasFocus);
    }

    /// <summary>Windows brings the main window to the front while the picture is elsewhere, as with a click on its title. Windows Forms then looks for the first part that takes keys, which would be 元に戻す.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Main_InFront_KeysMeanTheProject(bool isFull)
    {
        using var window = Opened();
        window.Run(Command.SwitchMode);
        window.Do(form => form.Editor.Do("一", (PmmDocument document) => ModelEdits.SetEdgeSize(document, 0, 2)));
        window.Do(form => form.Editor.Select(document => KeySelection.Bones(document, 0, [0], SelectMode.Only)));
        window.Run(isFull ? Command.FullScreen : Command.OtherWindow);
        window.Do(form => Assert.Equal((null, true), (form.ActiveControl, form.Commands.CanRun(Command.Undo))));
        var before = window.Get(form => form.Editor.Edit!.Document);
        window.Tell(Activated, 1);
        window.Do(form =>
        {
            Assert.Null(KeyInput.FocusedIn(form));
            Assert.True(Key(form, Keys.Enter));
            Assert.NotEqual((before, "一"), (form.Editor.Edit!.Document, form.Editor.Edit.UndoName));
            Assert.Equal(2, form.Editor.Edit.Document.Models[0].EdgeSize);
            Assert.True(Key(form, Keys.Space));
            Assert.True(form.Session.Playback!.IsPlaying);
            Assert.True(Key(form, Keys.Space));
        });

        // Whoever was typing there goes on.
        window.Tell(Activated, 0);
        window.Do(form => form.ActiveControl = form.Side.FrameBox);
        window.Tell(Activated, 1);
        window.Do(form => Assert.Same(form.Side.FrameBox, KeyInput.FocusedIn(form)));
        window.Tell(Activated, 0);
        Assert.False(window.HasFocus);
    }

    /// <summary>Windows ends. It tells the windows one after the other, and Windows Forms lets go of each with all that is in it: here the picture that is still being drawn.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void Windows_Ends_WithThePictureElsewhere(bool isApart, bool isFull)
    {
        using var window = Opened();
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        if (isFull)
        {
            GoFull(window);
        }

        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(3);
        window.Do(form =>
        {
            nint[] others = [.. form.Home.Windows.Where(own => own != form).Select(own => own.Handle)];
            Assert.All([.. others, form.Handle], own => Assert.Equal(1, SendMessageW(own, QueryEnd, 0, 0)));
            Assert.All(others, own => SendMessageW(own, EndSession, 1, 0));

            // It has all its parts until the main window ends.
            Assert.False(form.Picture.IsDisposed || form.Head.IsDisposed || form.Values.IsDisposed);
        });
        window.WaitForPictures(3);
        window.Tell(EndSession, 1);
        window.WaitForEnd();
        Assert.Equal(isApart, new PlayerSettings(_settings).Window.HasPictureWindow);
        _gpu.CheckDebugLayer();
    }

    [Fact]
    public void Main_Minimised_WindowGoesOn()
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        window.WaitForPictures(3);
        window.Minimize();
        window.Do(form => Assert.True(WindowWatch.IsMinimised(form.Handle) && !form.SeenSize.IsEmpty));
        window.Press(form => form.Picture, Keys.P);
        var shown = window.Session.Shown;
        window.WaitUntil(form => form.Session.Shown >= shown + 10);
        window.Press(form => form.Picture, Keys.P);

        // Also to the whole screen and back.
        GoFull(window);
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.Do(IsBack);

        // What is asked belongs to the main window, and is not seen while that is minimised.
        var wasSeen = false;
        window.Do(form => window.Dialogs.WhileAskedElse = () => wasSeen = !WindowWatch.IsMinimised(form.Handle));
        window.Run(Command.ChooseMmd);
        Assert.True(wasSeen);
        window.Restore();
    }

    /// <summary>The picture comes from the main window, which is minimised meanwhile: when it goes back there, it has to be seen.</summary>
    [Fact]
    public void Main_MinimisedMeanwhile_IsThereAfterFull()
    {
        using var window = Opened();
        GoFull(window);
        window.Minimize();
        window.Do(form => Assert.True(WindowWatch.IsMinimised(form.Handle)));
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.Do(IsBack);
        window.Restore();
        window.WaitForPictures(3);
    }

    [Theory]
    [InlineData(Keys.Escape, false)]
    [InlineData(Keys.Escape, true)]
    [InlineData(AltEnter, false)]
    [InlineData(AltEnter, true)]
    public void Full_EscapeAndAltEnter_Return(Keys key, bool isApart)
    {
        using var window = Opened();
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        window.WaitForPictures(3);
        var (before, own, handle) = window.Get(form => (Parts(form), isApart ? Parts(Own(form)) : [], form.Picture.Handle));
        IsDrawnAnew(window, () => GoFull(window));
        window.Do(form =>
        {
            var cover = Cover(form);
            Assert.Equal((PlayerWindow.Beside, FormBorderStyle.None, false), (cover.Bounds, cover.FormBorderStyle, cover.TopMost));
            Assert.Equal((cover.ClientRectangle, handle), (form.Picture.Parent!.Bounds, form.Picture.Handle));

            // Nothing but the picture: no strip, no panel, and no menu.
            Assert.Equal([form.Picture.Parent!], cover.Controls.Cast<Control>().Where(part => part.Visible));
            Assert.Equal([form.Picture], form.Picture.Parent!.Controls.Cast<Control>().Where(part => part.Visible));
            Assert.True(form.Menu.IsOn(Command.FullScreen, null));
        });
        window.WaitUntil(form => window.Size == form.SeenSize && form.SeenSize.Width == PlayerWindow.Beside.Width);
        window.Press(form => form.Picture, Keys.P);
        Assert.True(window.Playback.IsPlaying);
        window.Press(form => form.Picture, Keys.P);
        Assert.False(window.Playback.IsPlaying);
        IsDrawnAnew(window, () => window.Do(form =>
        {
            Assert.True(Key(Cover(form), key));

            // Still held down it means nothing where the picture is now.
            Assert.True(Key(form.Home.Home, key, isRepeated: true));
            Assert.False(form.Home.Full.IsOn);
        }));
        window.Do(IsBack);
        Assert.Equal(before, window.Get(Parts));
        Assert.Equal(own, window.Get(form => isApart ? Parts(Own(form)) : []));

        // Next time it is not remembered.
        GoFull(window);
        window.Close();
        using var again = Window();
        Assert.Equal((false, isApart), again.Get(form => (form.Home.Full.IsOn, form.Home.Window is not null)));
    }

    /// <summary>By another way than its own window: the main one is still there, on another screen for example, or was brought back with the keys of Windows.</summary>
    [Fact]
    public void Full_LeavesFromEveryWindow()
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        foreach (var leave in new Action<MainForm>[]
        {
            form => Key(form, Keys.Escape), form => Key(form, AltEnter), form => form.Commands.Run(Command.FullScreen),
            form => SendMessageW(Cover(form).Handle, CloseIt, 0, 0),
        })
        {
            GoFull(window);
            window.Do(leave);
            window.WaitUntil(form => !form.Home.Full.IsOn);
            window.Do(IsBack);
        }

        // 別窓 there: that is switched, and the picture is in the window in which it then belongs.
        GoFull(window);
        window.Run(Command.OtherWindow);
        window.Do(form => Assert.Same(form, Where(form)));

        // In the main window something says where the picture is.
        GoFull(window);
        Assert.Contains(window.Get(Parts), part => part.StartsWith("Label", StringComparison.Ordinal));
        window.Do(form => Assert.Equal(Texts.PictureIsFull, form.Controls.OfType<Label>().Single().Text));
    }

    /// <summary>MMD shows some marks there; here it was decided that there are none, and that the mouse changes nothing. The view that the user has chosen stays.</summary>
    [Fact]
    public void Full_HasNoMarks()
    {
        using var window = Opened();
        window.Run(Command.SwitchMode);
        window.Run(Command.ShowInformation);
        window.Run(Command.SelectBones);
        window.Run(Command.ViewTop);
        window.WaitForPictures(5);
        var (look, document) = window.Get(form => (form.Session.Look!, form.Editor.Edit!.Document));
        Assert.NotEmpty(Shapes());
        GoFull(window);
        window.WaitForPictures(3);
        Assert.Empty(Shapes());
        Assert.Equal(look.View, window.Get(form => form.Session.Look!.View));
        window.Mouse(form => form.Picture, RightDown, 2, 100);
        window.Mouse(form => form.Picture, Moved, 2, 200);
        window.Mouse(form => form.Picture, RightUp, 0, 200);
        window.Mouse(form => form.Picture, LeftDown, 1, 500);
        window.Mouse(form => form.Picture, Moved, 1, 600);
        window.Mouse(form => form.Picture, LeftUp, 0, 600);
        window.Do(form => Assert.True(Key(Cover(form), Keys.Delete) is var _ && Key(Cover(form), Keys.Enter) is var _));
        Assert.Equal((document, look.View), window.Get(form => (form.Editor.Edit!.Document, form.Session.Look!.View)));

        // The axes belong to the picture, as in written ones.
        window.Run(Command.ShowAxes);
        window.WaitForPictures(3);
        Assert.NotEmpty(Shapes());
        window.Run(Command.ShowAxes);
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.WaitForPictures(3);
        Assert.NotEmpty(Shapes());

        System.Collections.Immutable.ImmutableArray<OverlayShape> Shapes() => window.Get(form => form.Session.Look!.Overlay!(form.Session.Pose!)!.Shapes);
    }

    /// <summary>One press of Alt+Enter, held a little longer than needed: the Enter in it is no 登録, neither here nor there, and the Alt in it does not open the menu.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_AltEnter_RegistersNothing(bool isApart)
    {
        using var window = Opened();
        window.Run(Command.SwitchMode);
        window.Do(form => form.Editor.Select(document => KeySelection.Bones(document, 0, [0], SelectMode.Only)));
        window.Do(form => Assert.True(form.Commands.CanRun(Command.Register)));
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        var before = window.Get(form => (form.Editor.Edit!.Document, form.Editor.Edit.UndoName));
        for (var i = 0; i < 2; i++)
        {
            window.Do(form =>
            {
                var from = form.Home.Full.Window ?? form.Home.Home;
                var (was, menu) = (form.Home.Full.IsOn, Menu(form));
                Key(from, Keys.Alt | Keys.Menu);
                Assert.True(Key(from, AltEnter));
                Assert.NotEqual(was, form.Home.Full.IsOn);
                var to = form.Home.Full.Window ?? form.Home.Home;
                Assert.True(Key(to, AltEnter, isRepeated: true));

                // Alt was let go first.
                Assert.True(Key(to, Keys.Enter, isRepeated: true));
                Assert.True(Key(form, Keys.Enter, isRepeated: true));
                Assert.NotEqual(was, form.Home.Full.IsOn);
                SendMessageW(to.Handle, SystemCommand, MenuByKey, 0);
                Assert.Equal((false, 0), (form.Menu.IsActive, menu.Count));

                // Windows Forms opens the menu of a window with the focus alone, which no test has. So whether that message was taken away is asked of the window itself.
                Assert.Equal(to != form, typeof(MainForm).GetField("_isAltUsed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(form));
            });
        }

        Assert.Equal(before, window.Get(form => (form.Editor.Edit!.Document, form.Editor.Edit.UndoName)));

        // Pressed anew it is the key that it always was.
        window.Do(form => Assert.True(Key(form.Home.Home, Keys.Enter)));
        Assert.NotEqual(before.Document, window.Get(form => form.Editor.Edit!.Document));

        static List<string> Menu(MainForm form)
        {
            var opened = new List<string>();
            foreach (var menu in form.Menu.Items.OfType<ToolStripMenuItem>())
            {
                menu.DropDown.Opening += (_, e) =>
                {
                    opened.Add(menu.Text!);
                    e.Cancel = true;
                };
            }

            return opened;
        }
    }

    /// <summary>Out of a box with a number that is half typed: that counts, and the picture is there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_FromABox_TakesWhatIsTyped(bool isApart)
    {
        using var window = Opened();
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        var before = window.Get(form => form.Editor.Edit!.Document.CameraNow);
        window.Press(form => form.Values.CameraDistance, Keys.D7, '7');
        window.Do(form => Assert.True(form.Values.CameraDistance.IsTyped && Key(form.Home.Home, AltEnter)));
        window.Do(form =>
        {
            Assert.Same(Cover(form), Where(form));
            Assert.False(form.Values.CameraDistance.IsTyped);
            Assert.NotEqual(before, form.Editor.Edit!.Document.CameraNow);
            Assert.True(Key(Cover(form), Keys.Escape));
        });
        window.Do(IsBack);
    }

    /// <summary>A drag of the camera is given up by it, and nothing holds the mouse any more.</summary>
    [Fact]
    public void Switching_EndsADrag()
    {
        using var window = Opened();
        var before = window.Get(form => form.Editor.Edit!.Document.CameraNow);
        window.Mouse(form => form.Picture, RightDown, 2, 100);
        window.Mouse(form => form.Picture, Moved, 2, 180);
        window.Do(form => Assert.NotEqual(before, form.Editor.Edit!.Document.CameraNow));
        window.Do(form => Assert.True(Key(form, AltEnter)));
        window.Do(form => Assert.False(form.Picture.Capture || form.Editor.Edit!.IsInGesture));
        var after = window.Get(form => form.Editor.Edit!.Document.CameraNow);
        window.Mouse(form => form.Picture, Moved, 2, 300);
        Assert.Equal(after, window.Get(form => form.Editor.Edit!.Document.CameraNow));
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.Do(IsBack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_QuestionComesInTheOldWindow(bool isApart)
    {
        using var window = Opened();
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        window.Do(form => form.Editor.Do("一", (PmmDocument document) => ModelEdits.SetEdgeSize(document, 0, 2)));
        var asked = 0;
        window.Do(form => window.Dialogs.WhileAsked = window.Dialogs.WhileAskedElse = () =>
        {
            asked++;
            IsBack(form);
            Assert.False(form.Commands.CanRun(Command.FullScreen) || form.Commands.CanRun(Command.OtherWindow));

            // No key of the picture does anything now.
            Key(form.Home.Home, AltEnter);
            IsBack(form);
        });

        // Whether to save, with the end of the program; the user stays.
        window.Dialogs.Save = SaveAnswer.Cancel;
        GoFull(window);
        Assert.False(window.TryClose());
        Assert.Equal(1, asked);
        window.Do(IsBack);

        // To open another one, with the keys that work there too.
        GoFull(window);
        window.Do(form => Key(Cover(form), Keys.Control | Keys.N));
        Assert.Equal(2, asked);
        window.Do(IsBack);

        // A notice.
        GoFull(window);
        window.Do(form => form.Notice.Tell("x"));
        window.Do(IsBack);

        // The same once more, or that it goes: nobody needs to see that.
        GoFull(window);
        window.Do(form => form.Notice.Tell("x"));
        window.Do(form => form.Notice.Clear());
        Assert.True(IsFull(window));

        // With the save the program can go from there.
        window.Dialogs.Save = SaveAnswer.Discard;
        window.Close();
        Assert.Equal(3, asked);
    }

    /// <summary>A project comes while the picture fills the screen, is given up, or cannot be opened.</summary>
    [Fact]
    public void Full_OpeningAndGivingUp()
    {
        var other = Project("b");
        using var window = Opened();
        using var goesOn = new ManualResetEventSlim();
        window.Dialogs.WhileOpening = () => goesOn.Wait(PlayerWindow.Patience);
        GoFull(window);
        window.Do(form => _ = form.Open(other));
        window.Do(IsBack);

        // While it is on its way, the user goes there again; Esc leads back first, and only then gives up the opening.
        window.Do(form =>
        {
            Assert.True(form.Notice.IsWaiting);
            form.Commands.Run(Command.FullScreen);
            Assert.True(Key(Cover(form), Keys.Escape));
            Assert.Equal((true, Texts.IsOpening("b.pmm").ToString()), (form.Notice.IsWaiting, form.Notice.Message));
            Key(form, Keys.Escape, isRepeated: true);
            Assert.Equal(Texts.IsOpening("b.pmm"), form.Notice.Message);
            Assert.True(Key(form, Keys.Escape));
            Assert.NotEqual(Texts.IsOpening("b.pmm").ToString(), form.Notice.Message);
        });
        goesOn.Set();
        window.WaitUntil(form => !form.Notice.IsWaiting);
        window.Do(IsBack);
        GoFull(window);
        window.Do(form => _ = form.Open(Path.Combine(_folder.Path, "none.pmm")));
        window.WaitUntil(form => !form.Notice.IsWaiting);
        window.Do(IsBack);
        window.Do(form => form.Notice.Clear());
        GoFull(window);
        window.Do(form => _ = form.Open(other));
        window.WaitUntil(form => form.Text.StartsWith("b.pmm", StringComparison.Ordinal) && !form.Notice.IsWaiting);
        window.Do(IsBack);
        window.WaitForPictures(3);
    }

    /// <summary>Without a picture there is nothing to fill the screen with; and one that cannot be drawn any more leaves it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_NeedsAPicture(bool isApart)
    {
        using var window = Window();
        window.Do(form => Assert.True(Key(form, AltEnter) && !form.Home.Full.IsOn && !form.Commands.CanRun(Command.FullScreen)));

        // 別窓 goes without one; the button to open one is there.
        window.Run(Command.OtherWindow);
        window.Do(form => Assert.NotEqual("", form.StartText));
        window.Run(Command.OtherWindow);
        window.Open(Project());
        GoFull(window);
        window.AtNextPicture((_, _) => throw new InvalidOperationException("x"));
        window.WaitUntil(form => form.StartText.Length > 0);
        window.Do(form => Assert.Equal((false, 1), (form.Home.Full.IsOn, Application.OpenForms.Count)));

        // The end of all drawing.
        window.Open(Project("b"));
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        GoFull(window);
        window.Sound.Closing = () => throw new InvalidOperationException("y");
        window.Do(form => form.Session.Playback!.Play());
        window.AtNextPicture((_, _) => throw new InvalidOperationException("x"));
        window.WaitUntil(form => form.HasEnded && form.StartText.Length > 0);
        window.Do(form => Assert.Equal((false, isApart ? 2 : 1), (form.Home.Full.IsOn, Application.OpenForms.Count)));

        // There is nothing to be seen in it any more: it can be closed, but not opened.
        if (isApart)
        {
            window.Do(form => Own(form).Close());
            window.WaitUntil(form => form.Home.Window is null);
            window.Do(form => Assert.Equal((true, true, 1), (form.Contains(form.Picture), form.Contains(form.Head), Application.OpenForms.Count)));
        }

        window.Do(form => Assert.False(form.Commands.CanRun(Command.OtherWindow) || form.Commands.CanRun(Command.FullScreen)));
        Assert.InRange(window.Close(), 0, 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_GpuLost_Returns(bool isApart)
    {
        Assert.SkipUnless(_gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var warp = Gpu.Create(debug: true, warp: true);
        using var window = Window(warp);
        window.Open(Project());
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        // That was said before already, so it is not the notice that leads back.
        window.Do(form => form.Notice.Tell(Texts.LostAndBack));
        GoFull(window);
        window.WaitForPictures(5);
        window.AtNextPicture(Lose);
        window.WaitUntil(form => !form.Home.Full.IsOn);
        window.Do(IsBack);
        window.WaitForPictures(5);

        // Once more, for good.
        window.Do(form => form.Notice.Clear());
        GoFull(window);
        window.WaitForPictures(2);
        window.AtNextPicture(Lose);
        window.WaitUntil(form => form.StartText.Contains("グラフィックボードとの接続が切れた"));
        window.Do(form => Assert.Equal((false, isApart ? 2 : 1), (form.Home.Full.IsOn, Application.OpenForms.Count)));
        window.Do(form => form.Notice.Clear());
        window.Open(Project("b"));
        window.Do(IsBack);

        static void Lose(Gpu gpu, GpuTexture picture)
        {
            gpu.Flush();
            using var device = gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
            device.RemoveDevice();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_ScreenGone_Returns(bool isApart)
    {
        var second = PlayerWindow.Beside with { X = PlayerWindow.Beside.Right };
        using var window = Opened();
        window.Screens = [.. window.Screens, new(second, second)];
        if (isApart)
        {
            window.Run(Command.OtherWindow);
        }

        // It fills the screen on which the window is.
        window.Do(form => form.Home.Home.Location = new Point(second.X + 20, 20));
        GoFull(window);
        window.Do(form => Assert.Equal(second, Cover(form).Bounds));
        window.WaitForPictures(3);
        window.Screens = window.Screens[..1];
        window.WaitUntil(form => !form.Home.Full.IsOn);
        window.Do(IsBack);
        window.Screens = [];
        window.Run(Command.FullScreen);
        window.Do(IsBack);
    }

    /// <summary>To a screen with another scaling: the parts of the window get it, those of the main one do not, and back there all is as it was. The whole screen stays as large as the screen.</summary>
    [Fact]
    public void Switching_BetweenScalings()
    {
        using var window = Opened();
        var (before, usual) = window.Get(form => (Parts(form), form.DeviceDpi));
        window.Run(Command.OtherWindow);
        var (head, panels) = window.Get(form => (form.Head.Height, form.Panels.Height));
        window.Do(form => TellDpi(Own(form), usual * 2, new Rectangle(Own(form).Location, new Size(900, 560))));
        window.Do(_ => { });
        window.LetFinish(form => Own(form));
        window.Do(form =>
        {
            Assert.Equal(new Size(900, 560), Own(form).Size);
            Assert.Equal((usual * 2 / 96f, panels), (Own(form).Factor, form.Panels.Height));
            Assert.InRange(form.Head.Height, head * 3 / 2, head * 5 / 2);
        });
        GoFull(window);
        window.Do(form =>
        {
            TellDpi(Cover(form), usual * 2, new Rectangle(0, 0, 100, 100));
            Assert.Equal(PlayerWindow.Beside, Cover(form).Bounds);
            Assert.True(Key(Cover(form), Keys.Escape));
            IsBack(form);
        });
        window.Run(Command.OtherWindow);
        window.WaitForPictures(3);
        Assert.Equal(before, window.Get(Parts));

        static void TellDpi(Form form, int dpi, Rectangle place)
        {
            var numbers = Marshal.AllocHGlobal(16);
            Marshal.Copy(new[] { place.Left, place.Top, place.Right, place.Bottom }, 0, numbers, 4);
            SendMessageW(form.Handle, DpiIsAnother, (dpi << 16) | dpi, numbers);
            Marshal.FreeHGlobal(numbers);
        }
    }

    [Fact]
    public void Full_HidesTheMouse_UntilItMoves()
    {
        using var window = Opened();
        var at = new Point(5, 5);
        window.Do(form => (form.Home.Full.MouseAt, form.Home.Full.RestsAfter) = (() => at, TimeSpan.FromSeconds(0.3)));
        GoFull(window);
        window.Do(form => Assert.Equal(Cursors.Default, form.Picture.Cursor));
        window.WaitUntil(form => form.Picture.Cursor != Cursors.Default);
        at = new Point(6, 5);
        window.WaitUntil(form => form.Picture.Cursor == Cursors.Default);
        window.WaitUntil(form => form.Picture.Cursor != Cursors.Default);
        window.Do(form =>
        {
            Assert.True(Key(Cover(form), Keys.Escape));
            Assert.Equal((Cursors.Default, Cursors.Default), (form.Picture.Cursor, form.Cursor));
            Assert.Equal(TimeSpan.FromSeconds(2), new FullScreen(new StageView(null), (Form _, ref Message _, Keys _) => false, _ => { }, false).RestsAfter);
        });
    }

    [Fact]
    public void Switching_KeepsPlaying()
    {
        using var window = Opened();
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(5);
        var (playback, begun) = (window.Playback, window.Sound.IsPlaying);
        Assert.True(begun);
        var frame = playback.Frame;
        foreach (var command in new[] { Command.OtherWindow, Command.FullScreen, Command.FullScreen, Command.FullScreen, Command.OtherWindow, Command.OtherWindow })
        {
            window.Run(command);
            Assert.True(playback.IsPlaying && window.Sound.IsPlaying);
            window.WaitForPictures(5);
            Assert.True(playback.Frame > frame);
            frame = playback.Frame;
        }

        Assert.Same(playback, window.Playback);
        Assert.Null(window.Session.Failure);
        window.Close();
        _gpu.CheckDebugLayer();
    }

    /// <summary>An effect that adds up its pictures in a texture of its own goes on with the sum.</summary>
    [Fact]
    public void Switching_KeepsGatheredPictures()
    {
        const string sum = FxScene.Vs + FxScene.ScreenVs + """
            texture2D Sum : RENDERCOLORTARGET < string Format = "A8R8G8B8"; int2 Dimensions = {16, 16}; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return float4(25 / 255.0, 0, 0, 1); }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r, 0, 0, 1); }
            technique T < string MMDPass = "object_ss"; string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 add(); }
              pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 show(); }
            }
            """;
        using var window = Opened(sum);
        window.WaitUntil(_ => IsFull(window.Picture()));
        foreach (var command in new[] { Command.OtherWindow, Command.FullScreen, Command.FullScreen, Command.OtherWindow })
        {
            // The first picture that is drawn there already has it. Begun anew it would take ten.
            var pictures = new List<FacetStage.Formats.Image>();
            window.Do(form =>
            {
                form.Commands.Run(command);
                window.AtNextPicture((own, picture) => pictures.Add(own.ReadImage(picture)));
                SpinWait.SpinUntil(() => pictures.Count > 0, PlayerWindow.Patience);
            });
            Assert.True(IsFull(Assert.Single(pictures)), command.ToString());
        }

        static bool IsFull(FacetStage.Formats.Image image) => image.Rgba.Chunk(4).Any(c => c is [255, 0, 0, _]);
    }

    /// <summary>The drawing stands still, as while an effect is converted: the windows go on all the same, and wait for nothing. And to and fro while it draws as fast as it can.</summary>
    [Fact]
    public void Switching_WaitsForNobody()
    {
        using var window = Opened();
        using (var goesOn = window.Stop())
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (var command in new[] { Command.OtherWindow, Command.FullScreen, Command.FullScreen, Command.OtherWindow, Command.FullScreen })
            {
                window.Run(command);
            }

            window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
            Assert.True(watch.Elapsed < Soon, watch.Elapsed.ToString());
            goesOn.Set();
        }

        window.Do(IsBack);
        window.Press(form => form.Picture, Keys.P);
        for (var i = 0; i < 40; i++)
        {
            window.Run(i % 3 == 0 ? Command.OtherWindow : Command.FullScreen);
            Thread.Sleep(i % 7 * 5);
        }

        window.Press(form => form.Picture, Keys.P);

        // It comes to rest with a picture as large as its place is now. From then on there are no more by themselves, as nothing changes; but the next switch brings one.
        window.WaitUntil(form => form.Session.IsSavingEnergy && window.Size == form.SeenSize);
        IsDrawnAnew(window, () => window.Run(Command.OtherWindow));
        window.WaitUntil(form => form.Session.IsSavingEnergy && window.Size == form.SeenSize);
        Assert.Null(window.Session.Failure);
        Assert.InRange(window.Close(), 0, 10);
        _gpu.CheckDebugLayer();
    }

    /// <summary>Another handle under the picture: what shows it is made anew, and the project does not notice.</summary>
    [Fact]
    public void Picture_WithAnotherHandle_GoesOn()
    {
        using var window = Opened();
        window.Press(form => form.Picture, Keys.P);
        window.WaitForPictures(3);
        for (var i = 0; i < 5; i++)
        {
            var before = window.Get(form => form.Picture.Handle);
            window.Do(form => typeof(Control).GetMethod("RecreateHandle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(form.Picture, null));
            Assert.NotEqual(before, window.Get(form => form.Picture.Handle));
            var shown = window.Session.Shown;
            window.WaitUntil(form => form.Session.Shown >= shown + 5);
        }

        Assert.Equal(("", true, null), window.Get(form => (form.StartText, form.Session.Playback!.IsPlaying, form.Session.Failure)));
        window.Close();
        _gpu.CheckDebugLayer();
    }

    /// <summary>While a film is written the picture stays where it is; but whoever is on the whole screen when it begins is not kept there.</summary>
    [Fact]
    public void Exporting_KeepsThePictureWhereItIs()
    {
        FilmExportTests.Pendulum(_folder, hasSound: false);
        using var window = Window();
        window.Open(Path.Combine(_folder.Path, "p.pmm"));
        window.Run(Command.OtherWindow);
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "x.avi");
        window.Dialogs.Export = question =>
        {
            using var dialog = new ExportForm(question);
            dialog.CreateControl();
            return dialog.Answer;
        };
        var looks = 0;
        window.Dialogs.WhileExporting = (form, _) =>
        {
            looks++;
            Assert.False(form.Commands.CanRun(Command.OtherWindow) || form.Commands.CanRun(Command.FullScreen));
            Key(Own(form), AltEnter);
            SendMessageW(Own(form).Handle, CloseIt, 0, 0);
            Assert.Same(Own(form), Where(form));
        };
        GoFull(window);
        window.Run(Command.ExportFilm);
        window.Do(IsBack);
        Assert.True(looks > 0, string.Join(' ', window.Dialogs.Said));
        window.Do(_ => { });
        window.Do(form => Assert.NotNull(form.Home.Window));
        window.WaitForPictures(3);

        // While a single picture is written nothing is open that would be in the way.
        window.Dialogs.SaveFile = Path.Combine(_folder.Path, "x.png");
        using (var goesOn = window.Stop())
        {
            window.Run(Command.ExportPicture);
            window.Do(form =>
            {
                Assert.True(form.Editor.IsExporting);
                Assert.False(form.Commands.CanRun(Command.OtherWindow) || form.Commands.CanRun(Command.FullScreen));
                Key(Own(form), AltEnter);
                Assert.Same(Own(form), Where(form));
            });
            goesOn.Set();
        }

        window.WaitUntil(form => !form.Editor.IsExporting);
        window.Run(Command.OtherWindow);
        window.Do(form => Assert.Same(form, Where(form)));
    }

    /// <summary>The end, from the whole screen and with the window open: quickly, and nothing is left.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_FromEverywhere(bool plays)
    {
        using var window = Opened();
        window.Run(Command.OtherWindow);
        GoFull(window);
        if (plays)
        {
            window.Press(form => form.Picture, Keys.P);
        }

        window.WaitForPictures(3);
        var shows = 0;
        var others = window.Get(form => (Form[])[Own(form), Cover(form)]);
        window.Do(form => Own(form).VisibleChanged += (own, _) => shows += ((Form)own!).Visible ? 1 : 0);
        Assert.InRange(window.Close(), 0, 5);
        Assert.Equal(0, shows);
        Assert.All(others, other => Assert.True(other.IsDisposed));
        Assert.True(new PlayerSettings(_settings).Window is { HasPictureWindow: true, PictureWindowPlace: not null });
        _gpu.CheckDebugLayer();
    }

    /// <summary>Without the panels the strips are not there either, in no window.</summary>
    [Fact]
    public void PlaybackOnly_HasNoStrips()
    {
        using var window = Opened();
        var before = window.Get(Parts);
        window.Run(Command.OtherWindow);
        window.Run(Command.PlaybackOnly);
        window.Do(form => Assert.Equal((false, false, Own(form).ClientRectangle), (form.Head.Visible, form.Values.Visible, form.Picture.Parent!.Bounds)));
        window.Run(Command.FullScreen);
        window.Do(form => Assert.True(Key(Cover(form), Keys.Escape)));
        window.Do(IsBack);
        window.Run(Command.PlaybackOnly);
        window.Do(form => Assert.True(form.Head.Visible && form.Picture.Parent!.Top == form.Head.Bottom));
        window.Run(Command.OtherWindow);
        Assert.Equal(before, window.Get(Parts));
    }

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtrW(nint window, int which);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint to, uint how);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, int message, nint w, nint l);
}
