using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>A screen, and what of it no bar of Windows takes.</summary>
internal readonly record struct ScreenPlace(Rectangle Bounds, Rectangle Room)
{
    public static ScreenPlace[] All => [.. Screen.AllScreens.Select(screen => new ScreenPlace(screen.Bounds, screen.WorkingArea))];
}

/// <summary>
/// Where the picture is: in the main window, in a window of its own (別窓), or on the whole screen, from which it goes back to where it was. There is one picture, whose parts go from one window to the other with their
/// handles; so what plays, sounds or was gathered by effects does not notice. All is for the thread of the windows, and waits for no other one.
/// </summary>
internal sealed class PictureHome
{
    /// <summary>So much of the title of a window has to be on a screen, so that the mouse can take hold of it. Of a screen without scaling.</summary>
    private const int TitleWidth = 80, TitleHeight = 24;

    private readonly MainForm _main;
    private readonly StageView _stage;
    private readonly PlayerSettings _settings;
    private readonly OptionEditing _options;
    private readonly Questions _dialogs;
    private readonly KeyTaker _keys;
    private readonly bool _takesFocus;
    private readonly FullScreen _full;
    private PictureWindow? _window;
    private Func<ScreenPlace[]> _screens = () => ScreenPlace.All;

    /// <summary>It had the keys when a question came.</summary>
    private bool _hadKeys;

    /// <summary>What the notice of the main window says, line by line.</summary>
    private string[] _told = [];

    /// <summary>The whole screen that is just being left had the keys.</summary>
    private bool _fullHadKeys;

    /// <summary>The program ends: nothing comes up any more.</summary>
    private bool _isOver;

    /// <param name="canTurn">Whether the picture may go somewhere else now.</param>
    /// <param name="hasEnded">Whether there will be no picture any more. Then the window can only be closed.</param>
    public PictureHome(
        MainForm main, StageView stage, CommandTable commands, PlayerSettings settings, OptionEditing options, Questions dialogs, KeyTaker keys, Func<bool> canTurn, Func<bool> hasEnded, bool takesFocus)
    {
        (_main, _stage, _settings, _options, _dialogs, _keys, _takesFocus) = (main, stage, settings, options, dialogs, keys, takesFocus);
        _full = new FullScreen(stage, keys, PutBack, takesFocus);

        // It comes out of the window that goes then.
        var leaves = new Soon(main, LeaveFull);
        _full.LeaveAsked += leaves.Ask;
        _dialogs.Beginning += BeforeQuestion;
        _dialogs.Ended += AfterQuestion;
        commands.Attach(Command.OtherWindow, () => SetApart(_window is null), () => CanTurn() && (_window is not null || !hasEnded()));
        commands.Attach(Command.OtherWindowOnTop, () => SetOnTop(!_settings.Window.IsPictureWindowOnTop));

        // The way back is always open.
        commands.Attach(Command.FullScreen, () =>
        {
            if (_full.IsOn)
            {
                LeaveFull();
            }
            else
            {
                EnterFull();
            }
        }, () => _full.IsOn || (_stage.HasPicture && CanTurn()));

        bool CanTurn() => canTurn() && !_dialogs.AreOpen;
    }

    /// <summary>Before the picture goes: whoever has taken hold of something in it lets go.</summary>
    public event Action? Going;

    /// <summary>The picture is somewhere else now.</summary>
    public event Action? Moved;

    /// <summary>The window in which it is has perhaps another scaling, see <see cref="Factor"/>.</summary>
    public event Action? Rescaled;

    public PictureWindow? Window => _window;

    public FullScreen Full => _full;

    /// <summary>The window in which the picture is when it does not fill the screen.</summary>
    public Form Home => _window is { } window ? window : _main;

    /// <summary>All windows that have parts of the main one, with that.</summary>
    public IEnumerable<Form> Windows => new Form?[] { _main, _window, _full.Window }.OfType<Form>();

    /// <summary>Of the window in which the picture is; 1 on a screen without scaling.</summary>
    public float Factor => (_full.Window ?? Home).DeviceDpi / 96f;

    /// <summary>The screens there are. Tests have others, on which nobody looks.</summary>
    public Func<ScreenPlace[]> Screens
    {
        get => _screens;
        set
        {
            _screens = value;
            _full.Screens = () => value().Select(screen => screen.Bounds);
        }
    }

    public bool IsOn(Command command) => command switch
    {
        Command.OtherWindow => _window is not null,
        Command.OtherWindowOnTop => _settings.Window.IsPictureWindowOnTop,
        Command.FullScreen => _full.IsOn,
        _ => false,
    };

    /// <summary>At the start: as it was the last time.</summary>
    public void Restore()
    {
        if (_settings.Window.HasPictureWindow && _window is null)
        {
            Open();
        }
    }

    public void LeaveFull()
    {
        if (!_full.IsOn)
        {
            return;
        }

        _fullHadKeys = Form.ActiveForm == _full.Window;
        Going?.Invoke();
        _full.Leave();
        TellMoved();
    }

    /// <summary>
    /// What the notice in the main window says now. When there is something new in it, it has to be seen. Only that a picture takes long is no reason to leave the whole screen: that would happen again with each such
    /// picture of a film. It says so itself then.
    /// </summary>
    public void Heard(string notice)
    {
        var told = notice.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var isNew = told.Except(_told).Any(line => !Texts.IsCalculating.Says(line));
        _told = told;
        _full.IsCalculating = told.Any(Texts.IsCalculating.Says);
        if (isNew)
        {
            LeaveFull();
        }
    }

    /// <summary>There are others than before. The window of the picture shall not be where none is any more.</summary>
    public void LookAtScreens()
    {
        if (_window is { WindowState: FormWindowState.Normal } window && PlaceFor(window.Bounds) is var place && place != window.Bounds)
        {
            window.Bounds = place;
            KeepPlace();
        }
    }

    /// <summary>The program ends: nothing is to be seen any more, but all parts keep their handles, as something may still be drawn.</summary>
    public void Hide()
    {
        _isOver = true;
        KeepPlace();
        _full.Window?.Hide();
        _window?.Hide();
    }

    /// <summary>Nothing is drawn any more: the main window gets its parts back, and lets go of them with its own.</summary>
    public void Close()
    {
        _full.Leave();
        Dissolve();
    }

    private void EnterFull()
    {
        var home = Home;
        if (ScreenOf(home) is not { } screen)
        {
            return;
        }

        Going?.Invoke();
        _window?.Return();
        _full.Enter(screen.Bounds);

        // Only now, when the other one has the keys: else Windows would give them to another program. Empty it would stand before the picture when it is on top.
        _window?.PutAway();
        TellMoved();
    }

    /// <summary>From the whole screen, see <see cref="FullScreen"/>. That is still there, so the keys go straight to the other window, and not to another program in between.</summary>
    private void PutBack(StageView stage)
    {
        if (_window is { } window)
        {
            window.Take(stage);
        }
        else
        {
            _main.TakePicture();
        }

        if (!_isOver)
        {
            _window?.BringBack();
            Show(Home, _fullHadKeys);
        }
    }

    private void SetApart(bool isApart)
    {
        LeaveFull();
        Going?.Invoke();
        if (isApart)
        {
            Open();
        }
        else
        {
            KeepPlace();
            var hadKeys = Form.ActiveForm == _window;
            Dissolve();
            Show(_main, hadKeys);
            TellMoved();
        }

        _options.Keep(options => options with { HasPictureWindow = isApart });
    }

    private void SetOnTop(bool isOnTop)
    {
        if (_window is { } window)
        {
            window.IsOnTop = isOnTop;
        }

        _options.Keep(options => options with { IsPictureWindowOnTop = isOnTop });
    }

    private void Open()
    {
        var window = new PictureWindow(_main.Head, _main.Values, _keys, _takesFocus);
        var place = PlaceFor(_settings.Window.PictureWindowPlace);
        window.Bounds = place;
        _window = window;
        var closes = new Soon(_main, () =>
        {
            if (_window == window)
            {
                _main.Commands.Run(Command.OtherWindow);
            }
        });
        window.CloseAsked += () =>
        {
            // Asked while that is not possible it is not done later either, when nobody expects it any more.
            if (_main.Commands.CanRun(Command.OtherWindow))
            {
                closes.Ask();
            }
        };
        window.Placed += KeepPlace;
        window.Rescaled += () => Rescaled?.Invoke();
        window.FilesEnter += _main.LookAtFiles;
        window.FilesDropped += _main.TakeFiles;
        window.Take(_stage);
        window.IsOnTop = _settings.Window.IsPictureWindowOnTop;
        window.Show();

        // Windows can have made something else of it, for a screen with another scaling.
        window.Bounds = place;
        TellMoved();
    }

    private void Dissolve()
    {
        if (_window is { } window)
        {
            _window = null;
            window.Return();
            _main.TakePicture();
            window.Hide();
            window.Dispose();
        }
    }

    private void KeepPlace()
    {
        if (_window is { } window && _settings.Window.PictureWindowPlace != window.Place)
        {
            // When it cannot be written down nobody has to know: it goes with the next that is.
            _settings.Keep(_settings.Window with { PictureWindowPlace = window.Place });
        }
    }

    /// <summary>The keys mean the picture again, and what was painted over it meanwhile is drawn anew, also when the project stands still.</summary>
    private void TellMoved()
    {
        Rescaled?.Invoke();
        Moved?.Invoke();
        _main.Session.DrawAgain();

        // Once more when Windows has done all that it does with the windows after this.
        _main.BeginInvoke(_main.Session.DrawAgain);
    }

    /// <summary>A window that is minimised shows neither a picture nor a question.</summary>
    private void Show(Form window, bool givesKeys)
    {
        if (window.IsHandleCreated && WindowWatch.IsMinimised(window.Handle))
        {
            const int restore = 9, withoutKeys = 4;
            ShowWindow(window.Handle, _takesFocus ? restore : withoutKeys);
        }

        if (givesKeys && _takesFocus)
        {
            window.Activate();
        }
    }

    private void BeforeQuestion()
    {
        LeaveFull();
        if (_window is { } window)
        {
            _hadKeys = Form.ActiveForm == window;
            window.Raise(false);
            window.Stop(true);

            // The question belongs to that one.
            Show(_main, false);
        }
    }

    private void AfterQuestion()
    {
        if (_window is { } window)
        {
            window.Stop(false);
            window.IsOnTop = _settings.Window.IsPictureWindowOnTop;
            if (_hadKeys)
            {
                Show(window, true);
            }
        }

        _hadKeys = false;
    }

    /// <summary>The one with the most of the window, or else the nearest. Null when there is none at all.</summary>
    private ScreenPlace? ScreenOf(Form window)
    {
        var place = window.WindowState == FormWindowState.Minimized ? window.RestoreBounds : window.Bounds;
        return Screens().OrderByDescending(screen => Area(Rectangle.Intersect(screen.Bounds, place))).ThenBy(screen => Away(screen.Bounds, place)).Select(screen => (ScreenPlace?)screen).FirstOrDefault();

        static long Area(Rectangle common) => (long)common.Width * common.Height;

        static long Away(Rectangle screen, Rectangle place)
        {
            long x = screen.X + (screen.Width / 2) - place.X - (place.Width / 2), y = screen.Y + (screen.Height / 2) - place.Y - (place.Height / 2);
            return (x * x) + (y * y);
        }
    }

    /// <summary>Where it was, when the mouse can reach it there; else on the screen of the main window.</summary>
    private Rectangle PlaceFor(Rectangle? wanted)
    {
        var scale = _main.DeviceDpi / 96f;
        var room = ScreenOf(_main)?.Room ?? _main.Bounds;
        if (wanted is not { } place)
        {
            return PictureWindow.UsualPlace(room, scale);
        }

        var title = new Rectangle(place.X, place.Y, place.Width, (int)(TitleHeight * scale));
        if (Screens().Any(screen => Rectangle.Intersect(screen.Room, title) is var seen && seen.Width >= (int)(TitleWidth * scale) && seen.Height >= title.Height / 2))
        {
            return place;
        }

        var size = new Size(Math.Min(place.Width, room.Width), Math.Min(place.Height, room.Height));
        return new Rectangle(Math.Clamp(place.X, room.Left, room.Right - size.Width), Math.Clamp(place.Y, room.Top, room.Bottom - size.Height), size.Width, size.Height);
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);
}
