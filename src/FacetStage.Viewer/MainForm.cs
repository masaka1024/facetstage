using System.ComponentModel;
using System.Runtime.InteropServices;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The window in which projects are opened, played, edited and saved: rows on the left, the picture on the right, as large as possible in the shape that the project has, and below it
/// MMD's panels and the controls for playing. It places all of these itself, because they have to fit at any scaling of Windows, also after the window was moved to another screen. What
/// is done where: <see cref="WindowCommands"/>, <see cref="KeyInput"/>, <see cref="ProjectOpener"/>, <see cref="Saving"/>, <see cref="Editor"/>, <see cref="PlaybackControl"/>.
/// </summary>
internal sealed class MainForm : Form
{
    /// <summary>The width that is left for the picture, however wide the user makes the timeline, with the edge between them. Of a screen without scaling, as all below.</summary>
    internal const int SmallestPicture = 200;

    private const int StartWidth = 1280, StartHeight = 800, SmallestWidth = 480, SmallestHeight = 400, WarningsHeight = 150, SmallestStage = 60, SmallestPanels = 40, GripWidth = 5;

    private const int Activation = 6, ScreensChanged = 0x7E, Power = 0x218, Suspend = 4, ResumeByUser = 7, ResumeByItself = 0x12;

    /// <summary>So long after the first change that is in no copy the next one is written.</summary>
    private static readonly TimeSpan BetweenCopies = TimeSpan.FromMinutes(5);

    private readonly PlayerSettings _settings;
    private readonly Questions _dialogs;
    private readonly bool _takesFocus;
    private readonly PlayMeasure? _measure;

    /// <summary>Null when the window only measures: then nothing is edited.</summary>
    private readonly AutoSave? _auto;
    private readonly MmdFinder _finder;
    private readonly ModelSaving _models;
    private readonly Saving _saving;
    private readonly ProjectOpener _opener;
    private readonly PlaybackControl _playing;
    private readonly KeyInput _keys;
    private readonly TypedFirst _typedFirst;
    private readonly PictureEditing _editing;
    private readonly OptionEditing _options;
    private readonly PanelEditing _panels;
    private readonly RangeEditing _range;
    private readonly Dropping _dropping;
    private readonly Messages _messages;
    private readonly PictureHome _home;

    private readonly StageView _stage;
    private readonly TextBox _warnings = new TextBox
    {
        Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Visible = false, BackColor = SystemColors.Window,
    }.Says(list => list.AccessibleName = Texts.WarningsName);
    private readonly NoticeBar _notice = new();

    /// <summary>In place of the picture while that fills the screen, for whoever comes back here by another way.</summary>
    private readonly Label _elsewhere = new Label { TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false, Visible = false }.Says(label => label.Text = Texts.PictureIsFull);
    private readonly PlayBar _bar = new();

    private float _scale = 1;

    /// <summary>The key that has just moved the picture to another window, until it is let go: held down it goes on there, where it would mean something else.</summary>
    private Keys _used;

    /// <summary>The Alt key was part of such a key; when it is let go it does not mean the menu.</summary>
    private bool _isAltUsed;

    /// <summary>
    /// How wide the timeline should be, as the project or the user says it: in MMD's pixels, those of a screen without scaling. Kept as it is where there is less room, so that nothing
    /// is lost by a small window; see <see cref="ShownSideWidth"/>.
    /// </summary>
    private int _sideWidth = SideColumn.Wide;

    /// <summary>When the user took hold of its edge: what was wanted, and what was to be seen, which is where the mouse is.</summary>
    private (int Wanted, int Shown) _sideWidthBefore;
    private bool _isClosed, _isPlaybackOnly, _holdsUpTheEnd;

    /// <param name="gpu">Used by nobody else until the window is closed.</param>
    /// <param name="project">To be opened at once; null for an empty window.</param>
    /// <param name="mmd">The folder of MMD for this time, in place of that of the settings.</param>
    /// <param name="takesFocus">Off for tests, which must not disturb whoever sits at the PC.</param>
    /// <param name="device">For tests, as all below: what plays a sound.</param>
    /// <param name="showing">Gets each picture as it is about to be shown.</param>
    /// <param name="measure">Not only for tests: with it the window plays the project at once, again and again, and closes when the measurement is complete or cannot be done.</param>
    /// <param name="clock">For the auto-save, and for what turns of the wheel belong together.</param>
    public MainForm(
        Gpu gpu, PlayerSettings settings, string? project = null, string? mmd = null, IMainDialogs? dialogs = null, bool takesFocus = true,
        Func<IWaveDevice>? device = null, Action<Gpu, GpuTexture>? showing = null, PlayMeasure? measure = null, TimeProvider? clock = null)
    {
        (_settings, _dialogs, _takesFocus, _measure) = (settings, new Questions(dialogs ?? new MainDialogs()), takesFocus, measure);

        // Its parts are not all there yet.
        SuspendLayout();
        _isPlaybackOnly = measure is not null;
        Text = ProgramName.Shown;
        (AutoScaleMode, KeyPreview, AllowDrop, StartPosition, ImeMode) = (AutoScaleMode.None, true, true, FormStartPosition.CenterScreen, ImeMode.Disable);
        Menu = new MainMenu(Commands, () => Editor?.Edit, command => _options?.IsOn(command) == true || _home?.IsOn(command) == true);
        (Side, Head, Values, Panels) = (new SideColumn(Commands), new HeadStrip(Commands), new ValueStrip(Commands), new PanelRow(Commands));
        _stage = new StageView(measure?.Size);

        // In the order of the Tab key.
        Controls.AddRange([Head, _stage, Side, Grip, Values, Panels, _warnings, _notice, _bar, Menu, _elsewhere]);
        MainMenuStrip = Menu;

        // For the drawing thread, which begins at once.
        var window = Picture.Handle;
        Session = new PlayerSession(gpu, own => new PlayerScreen(own, () => _stage.PictureHandle, _stage.SeenSize, showing, measure), device, log: settings.Errors, measure: measure);
        Session.Mouse.Follow(Picture);
        Picture.Exposed += Session.DrawAgain;
        _auto = measure is null ? new AutoSave(settings.AutoSaveFolder, BetweenCopies, clock ?? TimeProvider.System) : null;
        Editor = new Editor(Session, _auto, () => Panels.OpenPanels, () => (_sideWidth, Side.Timeline.View.FirstFrame, _editing!.ModeInFile), (document, waits) => _editing!.CameraToSave(document, waits));
        _finder = new MmdFinder(settings, mmd, _dialogs, this);
        _messages = new Messages(_notice, _bar, _warnings, _finder, _auto, settings.Errors, isRead: measure is null);
        _messages.KnowsCard(Texts.SlowCard(gpu));
        _models = new ModelSaving(Session, Editor, _dialogs, this, settings.Errors, _messages.Say);
        _saving = new Saving(Editor, _auto, _models, _dialogs, this, _messages.Say);
        _opener = new ProjectOpener(Session, Editor, _saving, _finder, _auto, _dialogs, this, _notice, settings.Errors, isOnlyPlayed: measure is not null);
        _playing = new PlaybackControl(Session, Editor, _bar, Side.FrameBox, Side.Timeline.View, () => !_stage.SeenSize().IsEmpty);
        _keys = new KeyInput(this, AllWindows, Commands, Picture, _bar.PlayButton, _dialogs, GiveKeysBack, () => _isPlaybackOnly, form => form == _home?.Full.Window);
        _typedFirst = new TypedFirst(AllWindows);
        Application.AddMessageFilter(_typedFirst);
        Commands.Running += _keys.ConfirmTyped;
        _editing = new PictureEditing(Picture, Head, Session, Editor, Commands, () => !_isPlaybackOnly, clock ?? TimeProvider.System, _messages.Say);
        _options = new OptionEditing(settings, Commands, Session, Editor, _editing.View, _messages);
        _home = new PictureHome(this, _stage, Commands, settings, _options, _dialogs, TakeKey, () => measure is null && !Editor.IsExporting, () => HasEnded, takesFocus);
        _panels = new PanelEditing(Panels, Values, Commands, Editor, () => Side.Timeline.View.Rows, _editing.PoseOf, _messages.Say);
        _range = new RangeEditing(Side.Timeline.Buttons, Commands, Editor);
        _dropping = WindowCommands.Attach(this, Commands, Session, Editor, _saving, _models, _playing, _panels, _dialogs, _editing.PoseOf, settings, _auto, _messages, takesFocus);
        Listen();
        ShowParts();
        ResumeLayout(performLayout: false);
        Rescale(DeviceDpi);
        if (measure is not null)
        {
            measure.Window = window;
        }

        Shown += (_, _) => Begin(project);
    }

    public PlayerSession Session { get; }

    /// <summary>For the user: why there is no measurement although one was wanted. Null when the drawing has failed, see <see cref="PlayerSession.Failure"/>.</summary>
    public string? MeasureProblem { get; private set; }

    /// <summary>What the list of warnings says, or said before the window was closed.</summary>
    public IReadOnlyList<string> Warnings => _messages.Warnings;

    internal CommandTable Commands { get; } = new();

    internal Editor Editor { get; }

    internal new MainMenu Menu { get; }

    internal SideColumn Side { get; }

    /// <summary>The right edge of <see cref="Side"/>.</summary>
    internal WidthGrip Grip { get; } = new();

    internal HeadStrip Head { get; }

    internal ValueStrip Values { get; }

    internal PanelRow Panels { get; }

    internal PictureArea Picture => _stage.Picture;

    internal PlayBar Bar => _bar;

    /// <summary>In which window the picture is.</summary>
    internal PictureHome Home => _home;

    internal NoticeBar Notice => _notice;

    internal TextBox WarningList => _warnings;

    /// <inheritdoc cref="StageView.SeenSize"/>
    internal Size SeenSize => _stage.SeenSize();

    /// <summary>What stands in place of the picture.</summary>
    internal string StartText => _stage.StartText;

    /// <summary>The drawing is over, and with it all but saving.</summary>
    internal bool HasEnded => Session.Failure is not null;

    /// <summary>As in stage 2: only the picture and the controls below it.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsPlaybackOnly
    {
        get => _isPlaybackOnly;
        set
        {
            _isPlaybackOnly = value;
            ShowParts();
            _editing.ShowState();
            Commands.Refresh();
            PerformLayout();
        }
    }

    /// <summary>See <see cref="PlaybackControl.KeepsScreenOn"/>.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<bool> KeepsScreenOn
    {
        get => _playing.KeepsScreenOn;
        set => _playing.KeepsScreenOn = value;
    }

    /// <inheritdoc cref="PlaybackControl.SlowAfter"/>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal TimeSpan SlowAfter
    {
        get => _playing.SlowAfter;
        set => _playing.SlowAfter = value;
    }

    /// <summary>For films. Tests have others than those of Windows.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal CodecAccess Codecs { get; set; } = CodecAccess.OfWindows;

    /// <summary>Neither the timeline nor the picture goes away, whatever is wanted.</summary>
    private int ShownSideWidth => WithinRoom(_sideWidth);

    protected override bool ShowWithoutActivation => !_takesFocus;

    /// <summary>Opens a project in place of the present one, when the user lets that one go. What came of it stands in the window.</summary>
    internal Task Open(string file) => _opener.Open(file);

    /// <summary>An empty one.</summary>
    internal async void Create() => await _opener.Create();

    internal void AskProject()
    {
        if (_dialogs.AskProject(this, Session.Project is null || !_settings.Window.KeepsLastFolder ? _finder.ProjectFolder : null) is { } file)
        {
            Start(file);
        }
    }

    /// <summary>The user chooses another MMD. What is being opened, or else the present project, is opened again, as it may have missed files.</summary>
    internal void AskMmdFolder()
    {
        if (_finder.Ask(Present) && Present() is { } file)
        {
            Start(file);
        }

        string? Present() => _opener.File ?? Editor.Project?.File;
    }

    /// <summary>English Mode, or back. All windows that are open say what they say in the other language at once, and so does the next start.</summary>
    internal void SwitchLanguage()
    {
        var before = Speech.Current;
        Speech.Current = before == Language.Japanese ? Language.English : Language.Japanese;
        var problem = _settings.Keep(Speech.Current);
        SayAgain(before);
        if (problem is not null)
        {
            _messages.SayWhenFree(Texts.OptionsNotKept(problem));
        }
    }

    private void SayAgain(Language before)
    {
        SuspendLayout();
        try
        {
            foreach (var window in AllWindows().SelectMany(window => window.OwnedForms.Prepend(window)).Distinct().ToArray())
            {
                Spoken.SayAgain(window);
                window.PerformLayout();
            }

            Panels.Curve.SayAgain();
            _messages.SayAgain(before);
            ShowState();
        }
        finally
        {
            ResumeLayout(false);
        }

        // The new texts need other room.
        Rescale(DeviceDpi);
        foreach (var part in new Control[] { Head, Values, Panels, Side }.Concat(Panels.Boxes))
        {
            part.PerformLayout();
            part.Invalidate(true);
        }

        Head.Parent?.PerformLayout();
    }

    /// <summary>What is half typed counts, before another window does something to the project.</summary>
    internal void ConfirmTyped() => _keys.ConfirmTyped();

    /// <summary>Those that the picture and its strips can be in. This one first.</summary>
    private IEnumerable<Form> AllWindows() => _home?.Windows ?? [this];

    /// <summary>The picture comes back here from another window, with the strips when these were there too. All parts are where they were before.</summary>
    internal void TakePicture()
    {
        SuspendLayout();
        try
        {
            foreach (var (i, part) in new Control[] { Head, _stage, Side, Grip, Values }.Index())
            {
                if (part.Parent != this)
                {
                    Controls.Add(part);
                }

                Controls.SetChildIndex(part, i);
            }
        }
        finally
        {
            ResumeLayout(false);
        }

        // The other window can have been on a screen with another scaling.
        Rescale(DeviceDpi);
    }

    /// <summary>Of this window or one of those that have its picture: they all have the same keys.</summary>
    internal bool TakeKey(Form from, ref Message msg, Keys keyData)
    {
        const int wasDown = 1 << 30;
        var key = Shortcuts.KeyOf(keyData, msg.LParam);
        if (((long)msg.LParam & wasDown) == 0)
        {
            _used = Keys.None;
            _isAltUsed &= (key & Keys.Alt) != 0 && (key & Keys.KeyCode) != Keys.Menu;
        }
        else if (_used != Keys.None && (key & Keys.KeyCode) == _used)
        {
            return true;
        }

        if ((key & Keys.KeyCode) == Keys.Escape)
        {
            // Whoever drags with Shift, Ctrl or Alt still holds it.
            var wasDragging = Side.Timeline.View.GiveUp() || Grip.GiveUp() || _editing.GiveUp() || _panels.GiveUp();
            if (_home.Full.IsOn && (from == _home.Full.Window || !wasDragging))
            {
                // Before anything else that it could mean: this is the way back.
                _used = Keys.Escape;
                _home.LeaveFull();
                return true;
            }

            if (wasDragging)
            {
                return true;
            }
        }

        if (key == Keys.Escape && _notice.IsWaiting && !Menu.IsActive)
        {
            _notice.GiveUp();
            return true;
        }

        if (key == (Keys.Alt | Keys.Enter))
        {
            (_used, _isAltUsed) = (Keys.Enter, true);
        }

        return _keys.Take(from, msg, keyData);
    }

    /// <summary>A file above this window or that of the picture.</summary>
    internal void LookAtFiles(DragEventArgs e) => e.Effect = _dialogs.AreOpen || HasEnded || Dropped(e) is null ? DragDropEffects.None : DragDropEffects.Copy;

    /// <summary>It was let go there.</summary>
    internal void TakeFiles(DragEventArgs e)
    {
        if (Dropped(e) is { } files)
        {
            // Whoever it comes from waits until this returns, and there may be something to ask.
            BeginInvoke(() => Take(files));
        }
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        _scale = dpi / 96f;
        Font = Menu.Font = WindowFonts.For(_scale);
        _bar.Rescale(_scale);
        _notice.Rescale(_scale);
        Side.Rescale(_scale);
        Panels.Rescale(_scale);

        // Those that are in another window have its scaling.
        if (_stage.Parent == this)
        {
            _stage.Rescale(_scale);
            _editing.Rescale(_scale);
        }

        if (Head.Parent == this)
        {
            Head.Rescale(_scale);
            Values.Rescale(_scale);
        }

        LimitSize();
        PerformLayout();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var room = Screen.FromControl(this).WorkingArea.Size;
        ClientSize = new Size(Math.Min(Scaled(StartWidth), room.Width * 9 / 10), Math.Min(Scaled(StartHeight), room.Height * 9 / 10));
        if (StartPosition == FormStartPosition.CenterScreen)
        {
            CenterToScreen();
        }
    }

    protected override void OnShown(EventArgs e)
    {
        // Before a project is opened, and before anything is asked.
        if (_measure is null)
        {
            _home.Restore();
        }

        base.OnShown(e);
        _playing.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Rescale(e.DeviceDpiNew);

        // Windows tells the parts only after this; what they make of it themselves does not count.
        BeginInvoke(() => Rescale(e.DeviceDpiNew));
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);

        // Asked of Windows: what Windows Forms knows of it can be old, and then perhaps no other layout follows.
        if (IsHandleCreated && WindowWatch.IsMinimised(Handle))
        {
            return;
        }

        LimitSize();

        // From below; the picture gets the rest.
        var (width, bottom) = (ClientSize.Width, ClientSize.Height);
        Place(_bar, _bar.HeightFor(width));
        if (_notice.Message.Length > 0)
        {
            Place(_notice, _notice.HeightFor(width));
        }

        if (_bar.Warnings.Checked)
        {
            Place(_warnings, Math.Min(Scaled(WarningsHeight), ClientSize.Height / 3));
        }

        var (top, left) = (Menu.Bottom, 0);
        if (!_isPlaybackOnly && Head.Parent != this)
        {
            // 別窓: the timeline has the whole width.
            PlacePanels(bottom - top - Scaled(SmallestStage));
            Side.Bounds = new Rectangle(0, top, width, Math.Max(bottom - top, 0));
            return;
        }

        if (!_isPlaybackOnly)
        {
            Head.Bounds = new Rectangle(0, top, width, Head.WantedHeight);
            top = Head.Bottom;

            left = Scaled(ShownSideWidth);
            var behind = left + Scaled(GripWidth);

            // In a low window the numbers and the panels scroll, so that the picture is still to be seen.
            var values = Math.Min(Values.HeightFor(Math.Max(width - behind, 0)), Math.Max(bottom - top - Scaled(SmallestStage + SmallestPanels), Values.OneLine));
            var room = bottom - top - values - Scaled(SmallestStage);
            PlacePanels(room);
            Side.Bounds = new Rectangle(0, top, left, Math.Max(bottom - top, 0));
            Grip.Bounds = new Rectangle(left, top, behind - left, Side.Height);
            left = behind;
            bottom -= values;
            Values.Bounds = new Rectangle(left, bottom, Math.Max(width - left, 0), values);
        }

        (_stage.Parent == this ? _stage : (Control)_elsewhere).Bounds = new Rectangle(left, top, Math.Max(width - left, 0), Math.Max(bottom - top, 0));

        // On the way to a much larger scaling the panels can still have the old one, and are then lower than the least that they get.
        void PlacePanels(int height)
        {
            var most = Panels.HeightFor(width);
            Place(Panels, Math.Clamp(height, Math.Min(Scaled(SmallestPanels), most), most));
        }

        void Place(Control control, int height)
        {
            bottom -= height;
            control.Bounds = new Rectangle(0, bottom, ClientSize.Width, height);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => TakeKey(this, ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        LookAtFiles(drgevent);
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        TakeFiles(drgevent);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Power && (int)m.WParam is Suspend or ResumeByUser or ResumeByItself)
        {
            _playing.Halt();
        }

        if (_isAltUsed && MenuKey.IsMeantBy(m) && m.LParam == 0)
        {
            // Alt+Enter was pressed, not Alt alone, but Windows has not seen the Enter key.
            _isAltUsed = false;
            return;
        }

        // Without the picture no part may have the keys. For Windows Forms that is a reason to look for the first one that takes some when the window comes to the front, and that is a button.
        var meansProject = m.Msg == Activation && (m.WParam & 0xFFFF) != 0 && ActiveControl is null && _stage.Parent != this;
        base.WndProc(ref m);
        if (meansProject && !_isClosed)
        {
            ActiveControl = null;
        }

        if (m.Msg == ScreensChanged && !_isClosed)
        {
            BeginInvoke(() => _home.LookAtScreens());
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel)
        {
            return;
        }

        if (e.CloseReason == CloseReason.WindowsShutDown)
        {
            // Windows does not wait for an answer. It can still be stopped by another program: so nothing is closed before it says that it really ends.
            e.Cancel = !KeepForTheNextTime();
            return;
        }

        // While a question is open its answer decides.
        if (_dialogs.AreOpen || !_saving.MayLeave() || _isClosed)
        {
            e.Cancel = true;
            return;
        }

        // Saved, or not wanted.
        Editor.Take(null);
        TearDown();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        TearDown();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (!_isClosed)
            {
                KeepAfterAnError();
            }

            TearDown();
            _playing.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Also what cannot be opened: then the window says so.</summary>
    private static string[]? Dropped(DragEventArgs e) => e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files : null;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(nint window, string reason);

    [DllImport("user32.dll")]
    private static extern bool ShutdownBlockReasonDestroy(nint window);

    /// <summary>Not while it is minimised: Windows Forms would take the smallest size for the one to which it comes back.</summary>
    private void LimitSize()
    {
        if (WindowState != FormWindowState.Minimized)
        {
            MinimumSize = new Size(Scaled(SmallestWidth), Scaled(SmallestHeight));
        }
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);

    private void Listen()
    {
        Session.Warned += warnings => BeginInvoke(() => _messages.Warn(warnings));
        Session.Reopened += own =>
        {
            // The drawing thread knows which one it is.
            var problem = Texts.SlowCard(own);
            BeginInvoke(() => _messages.KnowsCard(problem));
        };
        Session.GpuLost += isBack => BeginInvoke(() => ShowLoss(isBack));
        Session.ProjectFailed += (project, error) => BeginInvoke(() => ShowFault(project, error));
        Session.Ended += () => BeginInvoke(End);
        Session.Measured += () => BeginInvoke(Close);
        _finder.Changed += _messages.ShowWarnings;
        _saving.Settle = _opener.Settle;
        _saving.ConfirmTyped = _keys.ConfirmTyped;
        if (_auto is not null)
        {
            _auto.Coming += CountTyped;
        }

        _opener.Opened += ShowProject;
        _opener.Failed += error =>
        {
            if (_measure is not null)
            {
                MeasureProblem = error ?? Texts.GivenUp;
                Close();
            }
        };

        _opener.Ended += text => _messages.Say(Texts.Lines(_options.AfterOpening(text, Editor.Project is not null), _messages.TakeOwed()));
        _notice.Changed += () =>
        {
            if (!_notice.Visible && ActiveControl is { } active && _notice.Contains(active))
            {
                // Its button is gone, and would keep the keys.
                GiveKeysBack();
            }

            PerformLayout();
            _home.Heard(_notice.Message);
        };
        _home.Going += () =>
        {
            _editing.GiveUp();
            _panels.GiveUp();
            Picture.Capture = false;
        };
        _home.Rescaled += () => _editing.Rescale(_home.Factor);
        _home.Moved += () =>
        {
            ShowParts();
            PerformLayout();
            _editing.OnlyShow(_home.Full.IsOn ? FullScreen.Marks : null);
            GiveKeysBack();
            Commands.Refresh();
        };
        _stage.OpenAsked += () => Commands.Run(Command.Open);
        Editor.Changed += ShowState;
        Editor.Changed += () =>
        {
            if (!Editor.IsReading)
            {
                _messages.TakeBack(Texts.ReadingBeforeModels);
            }
        };
        Editor.GestureEnded += Commands.Refresh;
        Editor.Refused += _messages.SayWhenFree;
        Editor.Told += (text, begins) => _messages.WaitMeanwhile(text, begins, Editor.GiveUpReading);
        _playing.Slowed += isSlow => _messages.WaitMeanwhile(Texts.IsCalculating, isSlow, () => Session.GiveUpPicture());
        Session.PictureGivenUp += () => BeginInvoke(() =>
        {
            _playing.Look();

            // To have gone to another frame is none: there he is no more, or it has its picture.
            var isEditLeft = Session is { OwesPicture: true, SeenDocument: { } seen } && Editor.Edit?.HasOnlyGoneFrom(seen) == false;
            _messages.SayWhenFree(Texts.Lines(Texts.CalculationGivenUp, isEditLeft ? Texts.EditsStay : null));
        });
        _playing.Turned += () =>
        {
            ShowTimeline();
            Head.ShowMarks(Editor.CanEdit);
            _panels.ShowState();
            _range.ShowState();
            Commands.Refresh();
        };
        _playing.Looked += _messages.SayWhenCopiesFail;
        _bar.PlayButton.Click += (_, _) => Commands.Run(Command.Play);
        _bar.Warnings.CheckedChanged += (_, _) =>
        {
            _warnings.Visible = _bar.Warnings.Checked;
            PerformLayout();
        };

        Panels.Bone.ShowMode(_editing.Mode);
        Panels.View.ShowView(_editing.View);
        ShowSwitches();
        Head.ShowMarks(false);
        Commands.Refresh();
        _options.Changed += ShowSwitches;
        if (_measure is null)
        {
            _options.Changed += ShowSoundSwitches;
            ShowSoundSwitches();
            _bar.Sound.CheckedChanged += (_, _) => _options.Silence(!_bar.Sound.Checked);
        }

        _editing.Changed += () =>
        {
            Panels.Bone.ShowMode(_editing.Mode);
            Panels.View.ShowView(_editing.View);

            // The automatic copy has the view, too.
            Editor.Offer();
        };

        var timeline = Side.Timeline.View;
        timeline.Pressed += GiveKeysBack;
        timeline.Selecting += Editor.Select;
        timeline.RowChosen += row =>
        {
            if (row.Tracks is [{ Kind: TrackKind.Morph } track])
            {
                _range.ChooseMorph(track.Item);
            }
        };
        _panels.MorphChosen += _range.ChooseMorph;
        timeline.MovingKeys += frames => Editor.Do(Texts.MovingKeys, document => KeyEdits.Move(document, frames));
        timeline.Refused += _messages.Say;
        timeline.MarksChanged += Commands.Refresh;

        Grip.Grabbed += () => _sideWidthBefore = (_sideWidth, ShownSideWidth);

        // Where it began it is as if nothing had happened, also when the project wanted more than there is room for.
        Grip.Dragged += pixels => SetSideWidth(pixels == 0 ? _sideWidthBefore.Wanted : WithinRoom(_sideWidthBefore.Shown + (int)Math.Round(pixels / _scale)));
        Grip.GivenUp += () => SetSideWidth(_sideWidthBefore.Wanted);

        // After a click the keys shall mean the project again, and not click there once more.
        foreach (var part in new Control[] { _bar, _notice, Side, Head, Values, Panels }.SelectMany(Parts))
        {
            if (part is ButtonBase or FrameSlider)
            {
                part.MouseUp += (_, _) => GiveKeysBack();
            }
            else if (part is PanelCombo list)
            {
                list.DropDownClosed += (_, _) => GiveKeysBack();
            }
        }

        static IEnumerable<Control> Parts(Control parent) => parent.Controls.Cast<Control>().SelectMany(part => Parts(part).Prepend(part));
    }

    /// <summary>From now on they mean the project.</summary>
    private void GiveKeysBack()
    {
        foreach (var window in AllWindows())
        {
            window.ActiveControl = _stage.HasPicture && window.Contains(Picture) ? Picture : null;
        }
    }

    private int WithinRoom(int sideWidth) => Math.Clamp(sideWidth, SideColumn.Wide, Math.Max((int)(ClientSize.Width / _scale) - SmallestPicture, SideColumn.Wide));

    private void SetSideWidth(int width)
    {
        _sideWidth = width;
        PerformLayout();
    }

    private void ShowSwitches() => Head.ShowSwitches(command => Menu.IsOn(command, Editor.Edit?.Document));

    /// <summary>The menu and the mark below the picture are one switch.</summary>
    private void ShowSoundSwitches() => (_bar.Sound.Checked, _playing.SoundsWhenStepping) = (!_settings.Window.SilencesSound, _settings.Window.SoundsWhenStepping);

    private void ShowTimeline() => Side.Timeline.View.Show(Editor.Edit?.Document, Editor.CanEdit);

    /// <summary>What nobody expects ends the program and is not lost.</summary>
    private async void Begin(string? project) => await _opener.Begin(project);

    /// <inheritdoc cref="Begin"/>
    private async void Start(string file) => await _opener.Open(file);

    /// <inheritdoc cref="Begin"/>
    private async void Take(string[] files) => await _dropping.Take(files);

    private void ShowParts()
    {
        foreach (var part in new Control[] { Side, Grip, Head, Values, Panels })
        {
            part.Visible = !_isPlaybackOnly;
        }

        if (_home?.Window is { } window)
        {
            window.HasStrips = !_isPlaybackOnly;
        }

        // The timeline has the whole width then, and there is nothing to be pulled.
        Grip.Visible = !_isPlaybackOnly && Head.Parent == this;
        _elsewhere.Visible = Head.Parent == this && _stage.Parent != this;
    }

    private void ShowProject(bool knowsMmd)
    {
        if (Session is not { Project: { } project })
        {
            return;
        }

        Panels.Open(project.Document.View.OpenPanels);
        _editing.Open(Editor.Project?.View ?? new SavedView(project.Document, null, null));
        Grip.GiveUp();
        _sideWidth = project.Document.View.TimelineWidth;
        _stage.ShowPicture((float)project.Width / project.Height);
        _playing.Fill();
        _messages.KnowsMmd(knowsMmd);
        ShowState();
        Picture.HandOver();
        GiveKeysBack();
        PerformLayout();
        if (_measure is not null)
        {
            PlayToMeasure(_measure);
        }
    }

    /// <summary>All that depends on the project and on what can be done to it now.</summary>
    private void ShowState()
    {
        var (project, played) = (Editor.Project, Session.Project);
        Text = project is not null ? Texts.TitleOf(project.Name, project.IsUnsaved) : played is not null ? Texts.TitleOf(Path.GetFileName(played.File), false) : ProgramName.Shown;
        Side.ShowSteps(project?.Edit.UndoName, project?.Edit.RedoName);
        Head.KeptBox.Enabled = project is not null;
        Head.ShowName(project is null ? "" : Selected(project.Edit.Document));
        if (project is not null)
        {
            var isCamera = project.Edit.Document.View.IsEditingCamera || project.Edit.Document.Models.IsEmpty;
            Values.ShowFor(isCamera);
            Panels.ShowFor(isCamera);
            if (Project.SizeOf(project.Edit.Document.View) is var (wide, high))
            {
                _stage.Reshape((float)wide / high);
            }
        }

        ShowSwitches();
        Head.ShowMarks(Editor.CanEdit);
        ShowTimeline();
        _panels.ShowState();
        _range.ShowState();
        Commands.Refresh();
        if (project is not { IsUnsaved: true } and not { HasUnsavedModels: true })
        {
            LetWindowsEnd();
        }

        static string Selected(PmmDocument document) => document.View is { IsEditingCamera: false, SelectedModel: var model } && model < document.Models.Length ? SpokenNames.Of(document.Models[model]) : Texts.CameraMode;
    }

    /// <summary>The window gets as large as the picture needs it, whatever the size of the screen and the shape of the project are.</summary>
    private void PlayToMeasure(PlayMeasure measure)
    {
        if (Session is not { Project: { } project, Playback: { } playback })
        {
            return;
        }

        if (playback.Range.Last <= playback.Range.First)
        {
            MeasureProblem = Texts.NothingToMeasure;
            Close();
            return;
        }

        measure.Limit = project.Document.Settings.FrameRate;
        ClientSize = new Size(measure.Size.Width, ClientSize.Height - _stage.Height + measure.Size.Height);
        PerformLayout();
        if (StartPosition == FormStartPosition.CenterScreen)
        {
            CenterToScreen();
        }

        _playing.SetRange(range => range with { Repeats = true });
        playback.Play();
    }

    private void ShowLoss(bool isBack)
    {
        _home.LeaveFull();
        if (isBack)
        {
            Editor.Settle();
            if (!_opener.IsOpening)
            {
                _messages.Say(Texts.Lines(Texts.LostAndBack, _messages.TakeOwed()));
            }
        }
        else if (Session.Project is null)
        {
            ShowNoProject(Wording.Of(() => Texts.Lost), true);
        }
    }

    private void ShowFault(Project project, Exception error)
    {
        // Another one may have taken its place.
        if (Session.Project is null)
        {
            var why = ErrorText.Lasting(error, _settings.Errors);
            ShowNoProject(Wording.Of(() => Texts.CannotDraw(Path.GetFileName(project.File), why)), true, isSafer: true);
            _messages.SayOwed();
        }
    }

    /// <summary>What was changed is still there without the picture, and can be saved.</summary>
    /// <param name="isSafer">Whether another file is the better place for that.</param>
    private void ShowNoProject(Wording why, bool canOpen, bool isSafer = false)
    {
        if (Editor.Project is { } project && (project.IsUnsaved || project.HasUnsavedModels))
        {
            var (cause, isUnsaved, hasModels) = (why, project.IsUnsaved, project.HasUnsavedModels);
            why = Wording.Of(() => Texts.Lines(cause, !isUnsaved ? null : isSafer ? Texts.SaferToSaveElsewhere : Texts.StillToSave, hasModels ? Texts.ModelsStillToSave : null));
        }
        else
        {
            Editor.Take(null);
        }

        _home.LeaveFull();
        _messages.Warn([]);
        _stage.ShowText(why, canOpen);
        _playing.Empty();
        ShowState();
    }

    private void End()
    {
        if (_measure is not null)
        {
            Close();
            return;
        }

        _opener.Stop();
        _messages.Say("");
        AllowDrop = false;
        var why = ErrorText.Lasting(Session.Failure!, _settings.Errors);
        ShowNoProject(Wording.Of(() => Texts.CannotDrawAnyMore(why)), false);
    }

    /// <summary>From the thread of the auto-save, which waits for nobody.</summary>
    private void CountTyped()
    {
        try
        {
            BeginInvoke(() =>
            {
                _keys.CountTyped();

                // The view can have gone on with a bone since the last edit.
                Editor.Offer(waits: true);
            });
        }
        catch (InvalidOperationException)
        {
            // The window is just gone.
        }
    }

    /// <returns>Whether nothing is lost when the program ends now. If not, Windows shows why it should wait.</returns>
    private bool KeepForTheNextTime()
    {
        _keys.ConfirmTyped();
        if (Editor.Project is not { NeedsCopy: true } || _auto is null)
        {
            // Unchanged, or brought back before and still where it was found.
            return true;
        }

        Editor.Offer(waits: true);
        _auto.WriteNow();
        if (_auto.Problem is null)
        {
            LetWindowsEnd();
            return true;
        }

        _holdsUpTheEnd = ShutdownBlockReasonCreate(Handle, Texts.NotSavedAtTheEnd);
        return false;
    }

    /// <summary>There is no reason to wait any more.</summary>
    private void LetWindowsEnd()
    {
        if (_holdsUpTheEnd)
        {
            _holdsUpTheEnd = false;
            ShutdownBlockReasonDestroy(Handle);
        }
    }

    /// <summary>An error in this window ends the program without the closing. What is not saved is written, to be offered at the next start.</summary>
    private void KeepAfterAnError()
    {
        try
        {
            if (Editor.Project is { NeedsCopy: true })
            {
                Editor.Offer(waits: true);
                _auto?.WriteNow();
            }
        }
        catch (Exception)
        {
            // Nobody knows in what state all is. The first error is the one that has to be told, and not this one.
        }
    }

    /// <summary>A picture can take a while; nobody has to look at a window that does not answer. The auto-save goes last, as it is what is left when something fails.</summary>
    private void TearDown()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = _dialogs.AreOver = _messages.AreOver = true;
        Application.RemoveMessageFilter(_typedFirst);
        _playing.Stop();
        _home?.Hide();
        Hide();
        Session.Dispose();
        _home?.Close();
        _auto?.Dispose();
    }
}
