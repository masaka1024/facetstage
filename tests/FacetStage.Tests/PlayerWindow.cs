using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Viewer;
using Image = FacetStage.Formats.Image;

namespace FacetStage.Tests;

/// <summary>
/// The window of "play" on a thread of its own, beside all screens and without the focus. Keys and the mouse are messages to its own handles, and its settings are in a folder of the
/// test. While it is open its drawing thread is the one that may use the GPU.
/// </summary>
internal sealed class PlayerWindow : IDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly Thread _thread;
    private readonly TaskCompletionSource<MainForm> _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MainForm _form;
    private Exception? _error;
    private StaysOpen? _staysOpen;
    private Action<Gpu, GpuTexture>? _next;
    private int _awake, _asleep;

    public PlayerWindow(Gpu gpu, string settings, string? project = null, string? mmd = null, PlayMeasure? measure = null, TimeProvider? clock = null, Action<Answers>? answers = null)
    {
        answers?.Invoke(Dialogs);
        _thread = new Thread(() =>
        {
            try
            {
                // An error in a handler comes out of Run, and does not open a window of .NET on the screen.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                using var noFocus = new NoFocus();
                using var form = new MainForm(gpu, new PlayerSettings(settings), project, mmd, Dialogs, takesFocus: false, () =>
                {
                    Dialogs.WhileOpening?.Invoke();
                    return Sound;
                }, (own, picture) =>
                {
                    Size = new(picture.Width, picture.Height);
                    Interlocked.Exchange(ref _next, null)?.Invoke(own, picture);
                }, measure, clock)
                {
                    KeepsScreenOn = isOn => ScreenIsKeptOn = isOn,
                    Codecs = Dialogs.Codecs,
                };
                form.Session.KeepsAwake = () => new Awakening(this);
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(SystemInformation.VirtualScreen.Right + 200, 0);
                form.Home.Screens = () => Screens;
                _staysOpen = new StaysOpen(form);
                form.Shown += (_, _) => _shown.TrySetResult(form);
                Application.Run(form);
            }
            catch (Exception error)
            {
                _error = error;
                _shown.TrySetException(error);
            }
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _form = _shown.Task.WaitAsync(Patience, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    /// <param name="Window">The size of the window.</param>
    /// <param name="TimesPutAway">See <see cref="StaysOpen.TimesPutAway"/>.</param>
    public sealed record Sight(Image Picture, System.Drawing.Size Window, int TimesPutAway);

    public Answers Dialogs { get; } = new();

    /// <summary>The screens as the program sees them, for the windows of the picture: one where the main window is, beside the real ones.</summary>
    public ScreenPlace[] Screens { get; set; } = [new(Beside, Beside with { Height = Beside.Height - 40 })];

    /// <summary>A screen that nobody sees.</summary>
    public static System.Drawing.Rectangle Beside => new(SystemInformation.VirtualScreen.Right + 200, 0, 1000, 600);

    public ProjectPlayTests.Mute Sound { get; } = new();

    public PlayerSession Session => _form.Session;

    public Playback Playback => _form.Session.Playback!;

    /// <summary>What the program has asked of Windows, which a test does not do.</summary>
    public bool ScreenIsKeptOn { get; private set; }

    /// <summary>How often the PC was kept from sleeping, and how often that has ended.</summary>
    public (int Begun, int Ended) Awake => (Volatile.Read(ref _awake), Volatile.Read(ref _asleep));

    /// <summary>Of the last picture.</summary>
    public System.Drawing.Size Size { get; private set; }

    public void Do(Action<MainForm> action) => _form.Invoke(() => action(_form));

    public T Get<T>(Func<MainForm, T> value) => _form.Invoke(() => value(_form));

    /// <summary>
    /// Waits until a control has done what it has put off with its own BeginInvoke. <see cref="Do"/> does not wait for that: every control has a queue of its own, and the window empties its
    /// queue as a whole, so that two calls of the test can come one after the other before the control has its turn. For the user each key and each click is a message, and comes later.
    /// </summary>
    public void LetFinish(Func<MainForm, Control> where) => Get(where).Invoke(() => { });

    public void WaitUntil(Func<MainForm, bool> condition)
    {
        if (!SpinWait.SpinUntil(() => Get(condition), Patience))
        {
            var state = Get(form => $"{form.Notice.Message} {form.StartText} WindowState {form.WindowState}, SeenSize {form.SeenSize}, IsResting {form.Session.IsResting}, IsSavingEnergy {form.Session.IsSavingEnergy}, {form.Session.Turns} turns");
            Assert.Fail($"What the test waits for did not happen. {state}, {WindowReport.Pictures(() => Session.Shown)}. {Session.Failure} {WindowReport.Of(Environment.ProcessId)}");
        }
    }

    /// <summary>Whether a window of its thread has the focus, which must never be.</summary>
    public bool HasFocus => Get(_ => GetFocus() != 0 || GetActiveWindow() != 0);

    /// <summary>Opens a project and waits until all about it is shown.</summary>
    /// <param name="isSeen">Without that there are no pictures to wait for.</param>
    /// <param name="notice">What the window is to say then.</param>
    public void Open(string project, bool isSeen = true, string notice = "")
    {
        Do(form => _ = form.Open(project));
        WaitUntil(form => !form.Notice.IsWaiting);
        Assert.Equal(notice, Get(form => form.Notice.Message));
        if (isSeen)
        {
            WaitForPictures(3);
        }
    }

    /// <summary>Also for those that show the same as the one before, which are not drawn in 省エネモード.</summary>
    public void WaitForPictures(int count)
    {
        var until = Session.Turns + count;
        WaitUntil(form => form.Session.Turns >= until);
    }

    /// <summary>Until nothing in the picture moves and nothing is on its way into it: ten times one after the other no new one was drawn, as it would show the same. Only in 省エネモード, which is on from the start.</summary>
    public void WaitForRest()
    {
        WaitForPictures(3);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long shown;
        do
        {
            Assert.True(watch.Elapsed < Patience, "The picture does not come to rest.");
            WaitUntil(form => form.Session.IsSavingEnergy);
            shown = Session.Shown;
            WaitForPictures(10);
        }
        while (Session.Shown != shown);
    }

    /// <summary>On the drawing thread, with the next picture just before it is shown. There is one also when nothing changes.</summary>
    public void AtNextPicture(Action<Gpu, GpuTexture> action)
    {
        Interlocked.Exchange(ref _next, action);
        Session.DrawAgain();
    }

    /// <summary>The drawing stands still from now on, and with it whatever is opened: a new project comes only with a picture.</summary>
    /// <returns>Lets it go on.</returns>
    public ManualResetEventSlim Stop()
    {
        var (stands, goesOn) = (new ManualResetEventSlim(), new ManualResetEventSlim());
        AtNextPicture((_, _) =>
        {
            stands.Set();
            goesOn.Wait(Patience);
        });
        Assert.True(stands.Wait(Patience, TestContext.Current.CancellationToken));
        return goesOn;
    }

    public Image Picture()
    {
        var result = new TaskCompletionSource<Image>(TaskCreationOptions.RunContinuationsAsynchronously);
        AtNextPicture((own, picture) => result.SetResult(own.ReadImage(picture)));
        return result.Task.WaitAsync(Patience, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    /// <inheritdoc cref="StaysOpen.TimesPutAway"/>
    public int TimesPutAway => Get(_ => _staysOpen!.TimesPutAway);

    /// <summary>The picture, with what <see cref="PictureAsLargeAs"/> has to know of the window.</summary>
    public Sight See()
    {
        var (size, timesPutAway) = Get(form => (form.Size, _staysOpen!.TimesPutAway));
        return new Sight(Picture(), size, timesPutAway);
    }

    /// <summary>
    /// What is seen now, to be compared with an earlier picture. Only when somebody else has minimised the window since, it first gets a size again with which the picture is as large as
    /// that one was; otherwise another size is a fault and is left as it is.
    /// </summary>
    public Image PictureAsLargeAs(Sight before)
    {
        var earlier = before.Picture;
        WaitForPictures(5);
        var picture = Picture();
        for (var tries = 0; tries < 10 && (picture.Width, picture.Height) != (earlier.Width, earlier.Height) && TimesPutAway > before.TimesPutAway; tries++)
        {
            // The parts around the picture can be a little higher than before, so the same window is not enough.
            var (was, now) = (Get(form => form.Size), default(System.Drawing.Size));
            Resize(
                form =>
                {
                    form.Size = before.Window;
                    form.Height += earlier.Height - form.Picture.Height;
                },
                form => now = form.Size);
            WaitForPictures(5);
            var last = picture;
            picture = Picture();
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{DateTime.Now:HH:mm:ss.fff}: somebody else minimised the window; its size {was.Width}x{was.Height} is now {now.Width}x{now.Height}, that of the picture {last.Width}x{last.Height} is now {picture.Width}x{picture.Height}.");
        }

        Assert.Equal((earlier.Width, earlier.Height), (picture.Width, picture.Height));
        return picture;
    }

    /// <summary>As if this key were held down on the real keyboard, for the thread of the window alone.</summary>
    public void Hold(Keys key) => Do(_ =>
    {
        var keys = new byte[256];
        keys[(int)key] = 0x80;
        SetKeyboardState(keys);
    });

    /// <summary>The buttons that are grey although what they do is possible now, or the other way round.</summary>
    public string[] WrongButtons => Get(form =>
    {
        var buttons = (List<(Button Button, Command Command)>)typeof(CommandTable).GetField("_buttons", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form.Commands)!;
        Assert.NotEmpty(buttons);

        // The part of the window in which it lies can be off as a whole, which says nothing of the button itself.
        return buttons.Where(b => b.Button.Parent is { Enabled: true } && b.Button.Enabled != form.Commands.CanRun(b.Command)).Select(b => b.Command.ToString()).ToArray();
    });

    public void Run(Command command) => Do(form => form.Commands.Run(command));

    /// <summary>A key while the Japanese input is on: Windows says only that the input takes it, and where on the keyboard it lies.</summary>
    /// <param name="scan">Its place, as the keyboard says it.</param>
    public void PressWithIme(Func<MainForm, Control> where, int scan) => Do(form =>
    {
        SetKeyboardState(new byte[256]);
        var control = where(form);
        form.ActiveControl = control;
        if (control is NumberBox)
        {
            control = control.Controls.OfType<TextBox>().Single();
        }

        var message = Message.Create(control.Handle, 0x100, (nint)Keys.ProcessKey, scan << 16);
        control.PreProcessMessage(ref message);
    });

    /// <summary>As the Alt key does it: the menu bar waits for keys. Its menus are kept from coming up, as they would stand on the screen.</summary>
    /// <returns>The names of the menus that were to be opened; for the thread of the window.</returns>
    public List<string> EnterMenuBar() => Get(form =>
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

        typeof(MenuStrip).GetMethod("OnMenuKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form.Menu, null);
        return opened;
    });

    /// <summary>A key while the menu bar has the keys: it sees them first, as Windows Forms does it.</summary>
    public void PressInMenuBar(Keys key) => Do(form =>
    {
        SetKeyboardState(new byte[256]);
        var message = Message.Create(form.Menu.Handle, 0x100, (nint)key, 0);
        form.Menu.PreProcessMessage(ref message);
    });

    /// <summary>Whether Windows is told to wait with its end.</summary>
    public bool HoldsUpTheEnd => Get(form =>
    {
        var length = 0;
        return ShutdownBlockReasonQuery(form.Handle, null, ref length);
    });

    /// <summary>What Windows tells every window.</summary>
    public nint Tell(int message, nint w, nint l = 0) => Get(form => SendMessage(form.Handle, message, w, l));

    /// <summary>A key as Windows gives it to the control that has the focus: first the window may take it, then the control gets it, then its letter.</summary>
    public void Press(Func<MainForm, Control> where, Keys key, char letter = '\0', bool isRepeated = false) => Do(form =>
    {
        const int keyDown = 0x100, keyUp = 0x101, character = 0x102;

        // Which other keys are down the first way reads from the table of this thread, which has those of the real keyboard.
        SetKeyboardState(new byte[256]);
        var control = where(form);

        // The picture can be in another one.
        var own = control.FindForm()!;
        if (control != own)
        {
            own.ActiveControl = control;
        }

        if (control is NumberBox)
        {
            control = control.Controls.OfType<TextBox>().Single();
        }

        var message = Message.Create(control.Handle, keyDown, (nint)(key & Keys.KeyCode), isRepeated ? 1 << 30 : 0);
        if (!Take(ref message))
        {
            SendMessage(control.Handle, keyDown, (nint)key, 0);
            message = Message.Create(control.Handle, character, letter, 0);
            if (letter != '\0' && !Take(ref message))
            {
                SendMessage(control.Handle, character, letter, 0);
            }
        }

        SendMessage(control.Handle, keyUp, (nint)key, 0);

        // The first way knows no other keys, as none is down in the table.
        bool Take(ref Message message) => (key & Keys.Modifiers) == 0
            ? control.PreProcessMessage(ref message)
            : (bool)typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(control, [message, key])!;
    });

    /// <summary>Types over what stands in a box; nothing is confirmed.</summary>
    public void Type(Func<MainForm, NumberBox> where, string digits)
    {
        Do(form =>
        {
            form.ActiveControl = where(form);
            where(form).Select(0, 100);
        });
        foreach (var digit in digits)
        {
            Press(where, Keys.D0 + (digit - '0'), digit);
        }
    }

    public void Mouse(Func<MainForm, Control> where, int message, int held, int x) => Do(form =>
        Send(Message.Create(where(form).Handle, message, held, (where(form).Height / 2 << 16) | (x & 0xFFFF))));

    /// <summary>For the thread of the window. As from its queue, where the real mouse comes from: whoever looks at all messages first sees this one too.</summary>
    public static void Send(Message message)
    {
        if (!Application.FilterMessage(ref message))
        {
            SendMessage(message.HWnd, message.Msg, message.WParam, message.LParam);
        }
    }

    /// <summary>Presses a button as another program does it: sent, not through the queue. For another thread than that of the window; done when this returns.</summary>
    public static void Click(nint button) => SendMessage(button, 0xF5, 0, 0);

    /// <summary>Really through the queue of the thread, as the mouse; done when this returns.</summary>
    public void Post(Func<MainForm, Control> where, int message, int held, int x, int y)
    {
        Do(form => Assert.True(PostMessageW(where(form).Handle, message, held, (y << 16) | (x & 0xFFFF))));

        // What is asked for now comes behind it in the queue.
        Do(_ => { });
    }

    public void Resize(int width, int height, Action<MainForm>? then = null) => Resize(form => form.ClientSize = new System.Drawing.Size(width, height), then);

    /// <inheritdoc cref="StaysOpen.TryResize"/>
    public void Resize(Action<MainForm> resize, Action<MainForm>? then = null) => WaitUntil(form => _staysOpen!.TryResize(() => resize(form), () => then?.Invoke(form)));

    /// <summary>Windows lets no window become larger than the screens; not asked, it does not say so. When it was minimised it is no larger any more.</summary>
    public void ResizeBeyondTheScreen(int width, int height, Action<MainForm>? then = null) => Resize(form =>
    {
        const uint noMove = 0x2, noOrder = 0x4, noFocus = 0x10, unasked = 0x400;
        SetWindowPos(form.Handle, 0, 0, 0, width + form.Width - form.ClientSize.Width, height + form.Height - form.ClientSize.Height, noMove | noOrder | noFocus | unasked);
    }, then);

    /// <summary>Only this keeps it minimised; see <see cref="StaysOpen"/>.</summary>
    public void Minimize() => Do(_ => _staysOpen!.Minimize());

    public void Restore() => Do(_ => _staysOpen!.Restore());

    /// <summary>What Explorer calls when a file is let go above the window.</summary>
    public DragDropEffects Drop(params string[] files) => Get(form =>
    {
        var data = new DataObject(DataFormats.FileDrop, files);
        var e = new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
        Call("OnDragEnter");
        if (e.Effect != DragDropEffects.None)
        {
            Call("OnDragDrop");
        }

        return e.Effect;

        void Call(string name) => typeof(MainForm).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, [e]);
    });

    /// <summary>Waits until the window has closed by itself.</summary>
    public MainForm WaitForEnd()
    {
        Assert.True(_thread.Join(Patience), $"The window did not close. {WindowReport.Of(Environment.ProcessId)}");
        Close();
        return _form;
    }

    /// <summary>As the user does, who may want to stay after all.</summary>
    /// <returns>Whether it closed.</returns>
    public bool TryClose()
    {
        Do(form => form.Close());
        return Get(form => !form.Visible);
    }

    /// <summary>Closes it as the user does, and waits until nothing of it is left.</summary>
    /// <returns>The seconds that it took.</returns>
    public double Close()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (_thread.IsAlive)
            {
                Do(form => form.Close());
            }
        }
        catch (InvalidOperationException) when (_form.IsDisposed)
        {
            // It is gone already.
        }
        catch (Exception) when (_thread.Join(Patience) && _error is not null)
        {
            // An error has ended the window meanwhile; it is thrown below.
        }

        Assert.True(_thread.Join(Patience), $"The window did not close. {WindowReport.Of(Environment.ProcessId)}");
        if (Interlocked.Exchange(ref _error, null) is { } error)
        {
            ExceptionDispatchInfo.Throw(error);
        }

        return watch.Elapsed.TotalSeconds;
    }

    /// <summary>Whatever the user of the test has answered before: now it is over.</summary>
    public void Dispose()
    {
        (Dialogs.Save, Dialogs.WhileAsked, Dialogs.Choice) = (SaveAnswer.Discard, null, null);
        Close();
    }

    /// <summary>In place of what would be said to Windows.</summary>
    private sealed class Awakening : IDisposable
    {
        private readonly PlayerWindow _window;

        public Awakening(PlayerWindow window)
        {
            _window = window;
            Interlocked.Increment(ref window._awake);
        }

        public void Dispose() => Interlocked.Increment(ref _window._asleep);
    }

    /// <summary>What the user would answer.</summary>
    public sealed class Answers : IMainDialogs
    {
        public string? Project { get; set; }

        public string? Mmd { get; set; }

        /// <summary>Where 名前を付けて保存 leads, and what was proposed for it.</summary>
        public string? SaveAs { get; set; }

        public string? ProposedName { get; private set; }

        /// <summary>To whether changes are to be saved. A test that does not expect the question loses nothing by it.</summary>
        public SaveAnswer Save { get; set; } = SaveAnswer.Discard;

        public LostWorkAnswer LostWork { get; set; }

        public bool Yes { get; set; }

        /// <summary>All questions besides those for a file or folder, and what was told, in short.</summary>
        public List<string> Said { get; } = [];

        /// <summary>How often MMD was asked for, and what was proposed the last time.</summary>
        public int Asked { get; private set; }

        public string? Proposed { get; private set; }

        /// <summary>Where the last question for a project began.</summary>
        public string? ProjectFolder { get; private set; }

        public string? AskProject(IWin32Window owner, string? folder)
        {
            ProjectFolder = folder;
            return Project;
        }

        public string? AskMmdFolder(IWin32Window owner, string? folder)
        {
            (Asked, Proposed) = (Asked + 1, folder);
            WhileAskedElse?.Invoke();
            return Mmd;
        }

        public string? AskSaveAs(IWin32Window owner, string file)
        {
            ProposedName = file;
            return SaveAs;
        }

        /// <summary>What happens while that question is open: Windows goes on giving messages to the window behind it.</summary>
        public Action? WhileAsked { get; set; }

        public Action<MainForm, LostWork>? WhileAskedForLostWork { get; set; }

        /// <summary>On the drawing thread, before a project with a sound is shown for the first time: it is still on its way.</summary>
        public Action? WhileOpening { get; set; }

        /// <summary>The same for the questions that are answered with <see cref="Yes"/>, and for MMD's folder.</summary>
        public Action? WhileAskedElse { get; set; }

        public SaveAnswer AskSave(IWin32Window owner, string project, bool isRestored)
        {
            Said.Add("保存しますか " + project + (isRestored ? "（自動保存も消える）" : ""));
            WhileAsked?.Invoke();
            return Save;
        }

        public LostWorkAnswer AskLostWork(IWin32Window owner, LostWork work)
        {
            Said.Add("自動保存 " + work.File);
            WhileAskedForLostWork?.Invoke((MainForm)owner, work);
            return LostWork;
        }

        /// <summary>What is typed into the small windows with numbers, and which marks stay; null to change the mind.</summary>
        public Func<NumbersQuestion, NumbersAnswer?>? Numbers { get; set; }

        public NumbersAnswer? AskNumbers(IWin32Window owner, NumbersQuestion question)
        {
            Said.Add(question.Title);
            WhileAskedElse?.Invoke();
            return Numbers?.Invoke(question);
        }

        /// <summary>The file that is chosen in the windows for models and accessories, and what those were.</summary>
        public string? File { get; set; }

        public List<FileQuestion> FileQuestions { get; } = [];

        public string? AskFile(IWin32Window owner, FileQuestion question)
        {
            FileQuestions.Add(question);
            WhileAskedElse?.Invoke();
            return File;
        }

        /// <summary>The same for the windows in which a file is to be written.</summary>
        public string? SaveFile { get; set; }

        /// <summary>Which kind of the filter is chosen there.</summary>
        public int SaveKind { get; set; }

        public FileAnswer? AskSaveFile(IWin32Window owner, FileQuestion question)
        {
            FileQuestions.Add(question);
            WhileAskedElse?.Invoke();
            return SaveFile is null ? null : new FileAnswer(SaveFile, SaveKind);
        }

        /// <summary>To モデル情報.</summary>
        public bool TakesModel { get; set; } = true;

        public bool AskComment(IWin32Window owner, string model, string comment)
        {
            Said.Add($"モデル情報 {model}: {comment}");
            WhileAskedElse?.Invoke();
            return TakesModel;
        }

        /// <summary>What is done in the windows for an order and for 外部親; null to change the mind.</summary>
        public Func<OrderQuestion, OrderAnswer?>? Order { get; set; }

        public Func<ParentQuestion, ParentAnswer?>? Parent { get; set; }

        public OrderAnswer? AskOrder(IWin32Window owner, OrderQuestion question)
        {
            Said.Add(question.Title);
            WhileAskedElse?.Invoke();
            return Order?.Invoke(question);
        }

        public ParentAnswer? AskParent(IWin32Window owner, ParentQuestion question)
        {
            Said.Add(Texts.OuterParentTitle);
            WhileAskedElse?.Invoke();
            return Parent?.Invoke(question);
        }

        /// <summary>What is done in the windows of モデル拡張; null to change the mind.</summary>
        public Func<EnglishNamesQuestion, EnglishNames?>? Names { get; set; }

        public Func<ToonQuestion, string[]?>? Toons { get; set; }

        /// <summary>Which button, by the heading and the buttons. Without it changes of models are given up, as those of a project, and else nothing is done.</summary>
        public Func<string, string[], int>? Choice { get; set; }

        public EnglishNames? AskEnglishNames(IWin32Window owner, EnglishNamesQuestion question)
        {
            Said.Add(Texts.EnglishNamesTitle);
            WhileAskedElse?.Invoke();
            return Names?.Invoke(question);
        }

        public string[]? AskToons(IWin32Window owner, ToonQuestion question)
        {
            Said.Add(Texts.ToonsTitle);
            WhileAskedElse?.Invoke();
            return Toons?.Invoke(question);
        }

        public int AskChoice(IWin32Window owner, string heading, string text, string[] choices)
        {
            Said.Add(heading + text);
            WhileAskedElse?.Invoke();
            return Choice?.Invoke(heading, choices) ?? (Array.IndexOf(choices, Texts.LeaveModelButton) is >= 0 and var leaves ? leaves : choices.Length - 1);
        }

        public bool Ask(IWin32Window owner, string question, string yes)
        {
            Said.Add(question);
            WhileAskedElse?.Invoke();
            return Yes;
        }

        public void Tell(IWin32Window owner, string title, string text) => Said.Add(title + text);

        /// <summary>The codecs of the PC; without anything else none, as the real ones are for tests that go one after the other.</summary>
        public CodecAccess Codecs { get; set; } = new(() => [], _ => false, (_, _) => null, (_, _, _, _) => null);

        /// <summary>What is done in the window with the settings of a film; null to change the mind.</summary>
        public Func<ExportQuestion, ExportAnswer?>? Export { get; set; }

        /// <summary>Again and again while a film is written: Windows goes on giving messages to the main window.</summary>
        public Action<MainForm, RunningExport>? WhileExporting { get; set; }

        /// <summary>The window of the program itself shows how far it is, beside all screens.</summary>
        public bool HasRealProgress { get; set; }

        public ExportProgressForm? Progress { get; private set; }

        /// <summary>To what is to become of a film that was stopped.</summary>
        public bool KeepsFilm { get; set; } = true;

        /// <summary>What was said when a film or a picture was there, and what could be shown in its folder.</summary>
        public List<(string Text, string Place)> Exported { get; } = [];

        public ExportAnswer? AskExport(IWin32Window owner, ExportQuestion question) => Export?.Invoke(question);

        /// <summary>What is done in the window with the settings of a bake; null to change the mind.</summary>
        public Func<BakeQuestion, BakeAnswer?>? Bake { get; set; }

        public BakeAnswer? AskBake(IWin32Window owner, BakeQuestion question) => Bake?.Invoke(question);

        /// <summary>The folder that is chosen, and where the question for it began.</summary>
        public string? Folder { get; set; }

        public string? FolderBefore { get; private set; }

        public string? AskFolder(IWin32Window owner, string title, string? folder)
        {
            Said.Add(title);
            FolderBefore = folder;
            return Folder;
        }

        public void ShowBake(IWin32Window owner, RunningExport running) => Show(owner, running, isBake: true);

        public void ShowExport(IWin32Window owner, RunningExport export) => Show(owner, export, isBake: false);

        private void Show(IWin32Window owner, RunningExport export, bool isBake)
        {
            if (HasRealProgress)
            {
                using var dialog = new ExportProgressForm(export, isBake) { StartPosition = FormStartPosition.Manual, Location = new(SystemInformation.VirtualScreen.Right + 200, 0) };
                using var timer = new System.Windows.Forms.Timer { Interval = 5 };
                timer.Tick += (_, _) => WhileExporting?.Invoke((MainForm)owner, export);
                Progress = dialog;
                timer.Start();
                dialog.ShowDialog(owner);
                return;
            }

            do
            {
                WhileExporting?.Invoke((MainForm)owner, export);
                Application.DoEvents();
                Thread.Sleep(5);
            }
            while (!export.Task.IsCompleted);
        }

        public bool AskKeep(IWin32Window owner, string heading, string question)
        {
            Said.Add(question);
            return KeepsFilm;
        }

        public void TellExported(IWin32Window owner, string text, string place) => Exported.Add((text, place));
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonQuery(nint window, char[]? reason, ref int length);

    [DllImport("user32.dll")]
    private static extern nint GetFocus();

    [DllImport("user32.dll")]
    private static extern nint GetActiveWindow();

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] keys);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, nint l);
}
