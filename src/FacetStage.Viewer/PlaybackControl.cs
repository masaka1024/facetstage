using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>Plays and stops the film as the user says it with the controls below the picture, and brings these to where the film is.</summary>
internal sealed class PlaybackControl : IDisposable
{
    /// <summary>Milliseconds between two looks at what the film shows, and how long pictures are counted for the rate.</summary>
    private const int LookPause = 33, RatePause = 500;

    /// <summary>After so many milliseconds without a picture an effect is probably being converted.</summary>
    private const int Patience = 1500;

    private const uint UntilSaidAnew = 0x80000000, NeedsScreen = 0x2, NeedsPc = 0x1;

    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly PlayBar _bar;
    private readonly NumberBox _otherBox;
    private readonly TimelineView _timeline;
    private readonly Func<bool> _isSeen;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = LookPause };
    private bool _isShowingRange, _isPlaying, _isSlow, _soundsWhenStepping;

    /// <summary>Held while the user drags.</summary>
    private Playback? _held;

    /// <summary>Where the film was when the user took hold of the timeline.</summary>
    private double _heldAt;
    private (long Shown, long At) _rate, _last;

    /// <param name="otherBox">Another box with the frame.</param>
    /// <param name="isSeen">Whether there is a picture that somebody can see.</param>
    public PlaybackControl(PlayerSession session, Editor editor, PlayBar bar, NumberBox otherBox, TimelineView timeline, Func<bool> isSeen)
    {
        (_session, _editor, _bar, _otherBox, _timeline, _isSeen) = (session, editor, bar, otherBox, timeline, isSeen);
        _timer.Tick += (_, _) => Look();
        ListenToBar();
        ListenToTimeline();
    }

    /// <summary>Playing has begun or ended.</summary>
    public event Action? Turned;

    /// <summary>The pictures take so long to be calculated that the user may not want to wait: true; and false when that is over. Not while something is opened, read or exported.</summary>
    public event Action<bool>? Slowed;

    /// <summary>From when on that is so. Tests do not want to wait so long.</summary>
    public TimeSpan SlowAfter { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>With every look.</summary>
    public event Action? Looked;

    /// <summary>Windows would switch the screen off after some minutes without a key, in the middle of a film. For tests another one.</summary>
    public Action<bool> KeepsScreenOn { get; set; } = isOn => SetThreadExecutionState(isOn ? UntilSaidAnew | NeedsScreen | NeedsPc : UntilSaidAnew);

    /// <inheritdoc cref="Playback.SoundsWhenStepping"/>
    public bool SoundsWhenStepping
    {
        get => _soundsWhenStepping;
        set
        {
            _soundsWhenStepping = value;
            if (_session.Playback is { } playback)
            {
                playback.SoundsWhenStepping = value;
            }
        }
    }

    public void Start() => _timer.Start();

    /// <summary>Stops looking, not the film.</summary>
    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Dispose();

    /// <summary>A project has come.</summary>
    public void Fill()
    {
        if (_session is { Project: { } project, Playback: { } playback })
        {
            (playback.PlaysSound, playback.SoundsWhenStepping) = (_bar.Sound.Checked, _soundsWhenStepping);
            _bar.Fill(project.Sound is not null);
            _otherBox.Enabled = true;
            _otherBox.Drop();
            ShowRange(playback.Range);
        }
    }

    public void Empty()
    {
        TellSlow(false);
        _bar.Empty();
        _otherBox.Show(0);
        _otherBox.Enabled = false;
        ShowPlaying(false);
    }

    public void PlayOrStop()
    {
        if (_session.Playback is not { } playback || _editor.IsExporting)
        {
            return;
        }

        if (playback.IsPlaying)
        {
            playback.Stop();
        }
        else
        {
            playback.Play();
        }

        Look();
    }

    /// <summary>The PC goes to sleep or was asleep: the film stands where it was, and does not go on by itself.</summary>
    public void Halt()
    {
        if (_session.Playback is { IsPlaying: true } playback)
        {
            playback.Halt();
            Look();
        }
    }

    public void SetRange(Func<PlayRange, PlayRange> change)
    {
        if (!_isShowingRange && _session.Playback is { } playback)
        {
            playback.Range = change(playback.Range);
            ShowRange(playback.Range);
        }
    }

    /// <summary>Brings the controls to where the film is, and the project to where the film has stopped.</summary>
    public void Look()
    {
        TellSlow(_session.IsSlow(SlowAfter) && _editor is { IsOpening: false, IsReading: false, IsExporting: false });
        if (_session is not { Project: { } project, Playback: { } playback })
        {
            return;
        }

        var isPlaying = playback.IsPlaying;
        ShowPlaying(isPlaying);
        if (!isPlaying && _held is null)
        {
            _editor.Settle();
        }

        _bar.ShowSound(project.Sound is not null);

        // The end can follow the last key.
        _bar.LastBox.Show(playback.Range.Last);
        _bar.ShowFrame(playback.Frame, Math.Max(project.LastFrame, playback.Range.Last), isPlaying);
        _otherBox.Show(playback.Frame);
        _timeline.ShowFrame((int)playback.Frame);
        ShowRate();
        Looked?.Invoke();
    }

    /// <summary>
    /// The film goes along with the mouse, but the project only when it is let go: so the pose that is in no key is still there when the user gives it up.
    /// </summary>
    private void ListenToTimeline()
    {
        _timeline.FrameGrabbed += () =>
        {
            _held = _session.Playback;
            _heldAt = _held?.Frame ?? 0;
            _held?.Hold();
        };
        _timeline.FrameMoved += frame =>
        {
            if (_held is { } held && held == _session.Playback)
            {
                held.Seek(frame);
                Look();
            }
        };
        _timeline.FrameLetGo += isKept =>
        {
            var held = _held;
            if (!isKept && held is not null && held == _session.Playback)
            {
                // Where the project is now: something else may have brought it to another frame meanwhile.
                held.Seek(_editor is { CanEdit: true, Edit: { } edit } ? edit.Frame : _heldAt);
            }

            held?.Release();
            _held = null;
            Look();
        };
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint state);

    private void ShowPlaying(bool isPlaying)
    {
        if (isPlaying != _isPlaying)
        {
            _isPlaying = isPlaying;
            KeepsScreenOn(isPlaying);
            Turned?.Invoke();
        }
    }

    private void TellSlow(bool isSlow)
    {
        if (isSlow != _isSlow)
        {
            _isSlow = isSlow;
            Slowed?.Invoke(isSlow);
        }
    }

    private void ShowRate()
    {
        var (shown, now) = (_session.Shown, Environment.TickCount64);
        if (shown != _last.Shown || !_isSeen())
        {
            _last = (shown, now);
        }

        if (_session.IsSavingEnergy)
        {
            // As MMD says it. When it goes on, it is counted from here.
            (_rate, _last) = ((shown, now), (shown, now));
            _bar.ShowRate(() => Texts.RestingRate);
        }
        else if (now - _last.At > Patience)
        {
            _bar.ShowRate(() => Texts.Preparing);
        }
        else if (now - _rate.At >= RatePause)
        {
            if (shown > _rate.Shown && _rate.At > 0)
            {
                var rate = $"{(shown - _rate.Shown) * 1000.0 / (now - _rate.At):0} fps";
                _bar.ShowRate(() => rate);
            }

            _rate = (shown, now);
        }
    }

    private void ShowRange(PlayRange range)
    {
        _isShowingRange = true;
        _bar.FirstBox.Show(range.First);
        _bar.LastBox.Show(range.Last);
        (_bar.Repeats.Checked, _bar.StartsAtShown.Checked, _bar.Stays.Checked) = (range.Repeats, range.StartsAtShown, range.Stays);
        _isShowingRange = false;
        Look();
    }

    private void ListenToBar()
    {
        _bar.Sound.Checked = true;
        _bar.Slider.Grabbed += () =>
        {
            _held = _session.Playback;
            _held?.Hold();
        };
        _bar.Slider.Moved += frame =>
        {
            if (_held is { } held && held == _session.Playback)
            {
                _editor.GoTo(frame);
            }
        };
        _bar.Slider.LetGo += () =>
        {
            _held?.Release();
            _held = null;
        };
        _bar.FrameBox.Entered += frame => _editor.GoTo(frame);
        _otherBox.Entered += frame => _editor.GoTo(frame);
        _bar.FirstBox.Entered += first => SetRange(range => range with { First = first });
        _bar.LastBox.Entered += last => SetRange(range => range with { Last = last });
        _bar.Repeats.CheckedChanged += (_, _) => SetRange(range => range with { Repeats = _bar.Repeats.Checked });
        _bar.StartsAtShown.CheckedChanged += (_, _) => SetRange(range => range with { StartsAtShown = _bar.StartsAtShown.Checked });
        _bar.Stays.CheckedChanged += (_, _) => SetRange(range => range with { Stays = _bar.Stays.Checked });
        _bar.Sound.CheckedChanged += (_, _) =>
        {
            if (_session.Playback is { } playback)
            {
                playback.PlaysSound = _bar.Sound.Checked;
            }
        };
    }
}
