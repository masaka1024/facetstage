using System.Diagnostics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>MMD's panel for playing. All was measured in MMD 9.32, except where it says otherwise.</summary>
/// <param name="First">Where playing begins, and where it goes on when it repeats.</param>
/// <param name="StartsAtShown">ﾌﾚ･ｽﾀｰﾄ: playing begins at the frame that is shown. When that lies behind <paramref name="Last"/>, it stops at once and stays there; ASSUMED when it also repeats.</param>
/// <param name="Stays">
/// ﾌﾚ･ｽﾄｯﾌﾟ: the frame where it stopped stays, by hand or at the end. ASSUMED: between two frames that is the one whose number is shown, so the one before.
/// Without it the frame comes back that was shown before playing began.
/// </param>
internal readonly record struct PlayRange(double First, double Last, bool Repeats, bool StartsAtShown = false, bool Stays = false)
{
    /// <summary>As the PMM says; its two numbers count with and without the marks.</summary>
    public static PlayRange Of(Project project) => In(project.Document.Settings).WithLastKey(project.LastFrame);

    /// <summary>The numbers as they stand in the PMM, whatever they mean.</summary>
    public static PlayRange In(PmmSettings settings) =>
        new(settings.PlayFrom, settings.PlayTo, settings.Repeats, settings.StartsAtShownFrame, settings.StaysWhereStopped);

    /// <summary>The other way round, for saving.</summary>
    public PmmSettings Into(PmmSettings settings) => this == In(settings) ? settings
        : settings with { PlayFrom = (int)First, PlayTo = (int)Last, Repeats = Repeats, StartsAtShownFrame = StartsAtShown, StaysWhereStopped = Stays };

    /// <summary>Whether the end is wherever the last key is.</summary>
    public bool EndsWithLastKey => Last <= Math.Max(First, 0);

    /// <summary>
    /// With numbers that can be played, whoever has set them. An end of 0, or one that does not lie behind the start, is the last key: that is our own choice, as MMD stops at
    /// once there.
    /// </summary>
    public PlayRange WithLastKey(double lastKey)
    {
        var first = Math.Max(First, 0);
        return this with { First = first, Last = Last > first ? Last : Math.Max(lastKey, first) };
    }
}

/// <summary>What to show now.</summary>
/// <param name="Begins">
/// Goes up by one whenever the frame does not follow from the one before: then physics has to begin anew, however near it is. Not when a film stops between two frames and settles on
/// the one before.
/// </param>
internal readonly record struct PlayPoint(double Frame, int Begins, bool IsPlaying);

/// <summary>
/// Knows which frame of a project is to be shown now. The sound decides, as nobody sees a picture that comes a little early or late, but everybody hears a gap; without
/// sound, without a device and after the end of the sound the time of the PC goes on from there. The time is counted from where playing began, never by adding up steps, so
/// no error grows. Safe for several threads.
/// </summary>
/// <param name="sound">Of the same time as the film: its beginning belongs to frame 0. ASSUMED, a PMM has no other number for it.</param>
/// <param name="clock">For tests; normally the time of the PC.</param>
/// <param name="lastKey">Of the project, see <see cref="PlayRange.WithLastKey"/>.</param>
internal sealed class Playback(PlayRange range, ISoundOutput? sound = null, Func<TimeSpan>? clock = null, double lastKey = 0)
{
    /// <summary>Seconds that a sound may stand still before it no longer counts and its device is given up. A device can take a while to begin.</summary>
    private const double Patience = 1;

    /// <summary>Seconds that are heard of the sound at a frame, see <see cref="SoundsWhenStepping"/>. ASSUMED: three frames, as less is only a click.</summary>
    private const double Piece = 0.1;

    private readonly Lock _gate = new();
    private readonly Func<TimeSpan> _clock = clock ?? (static () => Stopwatch.GetElapsedTime(0));

    /// <summary>As it was given, and with the numbers that count.</summary>
    private PlayRange _written = range, _range = range.WithLastKey(lastKey);
    private double _lastKey = lastKey;

    /// <summary>The one given out last.</summary>
    private double _frame = Math.Max(range.First, 0);
    private int _begins;
    private bool _isPlaying, _soundsWhenStepping;
    private bool _playsSound = true;

    /// <summary>When the piece is over that is heard while the film stands still; null when none is.</summary>
    private TimeSpan? _pieceEnds;

    /// <summary>How many want it to stand still.</summary>
    private int _holds;

    /// <summary>See <see cref="Back"/>.</summary>
    private PmmDocument? _back;

    /// <summary>How often playing has begun.</summary>
    private int _plays;

    /// <summary>What was shown before playing began: the frame, <see cref="_begins"/> and <see cref="_back"/>.</summary>
    private (double Frame, int Begins, PmmDocument? Back) _before;

    /// <summary>At this time of the clock, this many seconds of the film had passed.</summary>
    private TimeSpan _since;
    private double _seconds;

    /// <summary>Whether the sound decides, what it said last, and since when it has said that.</summary>
    private bool _hearsSound;
    private double _heard;
    private TimeSpan _heardSince;

    /// <summary>What the user sets in the panel. While it plays it counts from the next picture on.</summary>
    public PlayRange Range
    {
        get
        {
            lock (_gate)
            {
                return _range;
            }
        }

        set
        {
            lock (_gate)
            {
                if (value != _range)
                {
                    // Whoever changes something else leaves the end where the last key is, also when that moves later.
                    _written = _written.EndsWithLastKey && value.Last == _range.Last ? value with { Last = 0 } : value;
                    _range = _written.WithLastKey(_lastKey);
                }
            }
        }
    }

    /// <summary>What the PMM is to say: an end that is wherever the last key is stays so.</summary>
    public PlayRange Written
    {
        get
        {
            lock (_gate)
            {
                return _written;
            }
        }
    }

    /// <summary>Of the project; an edit can move it. While it plays it counts from the next picture on.</summary>
    public double LastKey
    {
        set
        {
            lock (_gate)
            {
                _lastKey = value;
                _range = _written.WithLastKey(value);
            }
        }
    }

    /// <summary>Another one, or none; the film goes on where it is. The one before is silent then, and whoever has made it closes it.</summary>
    public ISoundOutput? Sound
    {
        set
        {
            lock (_gate)
            {
                if (_isPlaying && _holds == 0)
                {
                    _frame = Math.Max(_frame, FrameTime.ToFrames(Seconds()));
                }

                sound?.Stop();
                sound = value;
                if (_isPlaying)
                {
                    Begin();
                }
            }
        }
    }

    /// <summary>Off, the film goes on in silence, by the time of the PC.</summary>
    public bool PlaysSound
    {
        get
        {
            lock (_gate)
            {
                return _playsSound;
            }
        }

        set
        {
            lock (_gate)
            {
                if (value == _playsSound)
                {
                    return;
                }

                if (_isPlaying && _holds == 0)
                {
                    _frame = Math.Max(_frame, FrameTime.ToFrames(Seconds()));
                }

                _playsSound = value;
                if (!value)
                {
                    sound?.Stop();
                }

                if (_isPlaying)
                {
                    Begin();
                }
            }
        }
    }

    /// <summary>ﾌﾚｰﾑ移動時WAVを鳴らす: while the film stands still, a short piece of the sound is heard at each frame to which somebody goes.</summary>
    public bool SoundsWhenStepping
    {
        get
        {
            lock (_gate)
            {
                return _soundsWhenStepping;
            }
        }

        set
        {
            lock (_gate)
            {
                _soundsWhenStepping = value;
            }
        }
    }

    public double Frame
    {
        get
        {
            lock (_gate)
            {
                return _frame;
            }
        }
    }

    public bool IsPlaying
    {
        get
        {
            lock (_gate)
            {
                return _isPlaying;
            }
        }
    }

    /// <summary>From the first frame on, or from the shown one, as <see cref="Range"/> says. Does nothing when that lies behind the end.</summary>
    public void Play()
    {
        lock (_gate)
        {
            if (_isPlaying || (_range.StartsAtShown && _frame > _range.Last))
            {
                return;
            }

            _plays++;
            (_before, _back) = ((_frame, _begins, _back), null);
            if (!_range.StartsAtShown && _frame != _range.First)
            {
                (_frame, _begins) = (_range.First, _begins + 1);
            }

            Begin();
        }
    }

    /// <summary>Where it stays then, <see cref="Range"/> says.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            End(_range.Stays);
        }
    }

    /// <summary>Stops at the shown frame, settled as with ﾌﾚ･ｽﾄｯﾌﾟ, whatever <see cref="Range"/> says.</summary>
    public void Halt()
    {
        lock (_gate)
        {
            End(stays: true);
        }
    }

    /// <summary>
    /// What played when the user gave up a picture ends, as with <see cref="Halt"/>, although that picture was there in time. What he has done since stays, see <see cref="GoBackTo"/>.
    /// </summary>
    /// <param name="since"><see cref="Asked"/>, when he said so.</param>
    public void HaltWhatPlayed((int Begins, int Plays) since)
    {
        lock (_gate)
        {
            if (_isPlaying && _plays == since.Plays)
            {
                End(stays: true);
            }
        }
    }

    /// <summary>
    /// The user does not want to wait for the picture that was asked for last: the film stands where the one before it was. That is no new begin, also when somebody then seeks the same frame, as the bodies are
    /// still there.
    /// </summary>
    /// <param name="before">What was given out for the picture that is seen. Between two frames it settles on the one before, as with <see cref="Halt"/>.</param>
    /// <param name="document">The project as the user has seen it there, for <see cref="Back"/>.</param>
    /// <param name="since">
    /// <see cref="Asked"/>, when he said so. What he has done after that stays: another frame, or that it plays, from where <see cref="Range"/> says; the shown frame is then the one of
    /// <paramref name="before"/>. But what played already ends.
    /// </param>
    public void GoBackTo(PlayPoint before, PmmDocument document, (int Begins, int Plays) since)
    {
        lock (_gate)
        {
            var place = (Frame: before.IsPlaying ? Math.Floor(before.Frame) : before.Frame, before.Begins, document);
            if (_isPlaying && _plays != since.Plays)
            {
                if (_before.Begins != since.Begins)
                {
                    // He has gone to another frame before.
                    return;
                }

                _before = place;
                if (_range.StartsAtShown && _begins == since.Begins)
                {
                    (_frame, _begins) = (place.Frame, place.Begins);
                    Begin();
                }

                return;
            }

            if (_begins != since.Begins)
            {
                HaltWhatPlayed(since);
                return;
            }

            sound?.Stop();
            (_pieceEnds, _isPlaying) = (null, false);
            (_frame, _begins, _back) = place;
        }
    }

    /// <summary>What was asked for last: it is another one after each <see cref="Seek"/> to another place and each <see cref="Play"/>.</summary>
    public (int Begins, int Plays) Asked
    {
        get
        {
            lock (_gate)
            {
                return (_begins, _plays);
            }
        }
    }

    /// <summary>
    /// While it stands where <see cref="GoBackTo"/> has brought it, also again after a film: what that was given. Null anywhere else. Not what the last picture shows, as that can have an edit already that was
    /// still waiting then.
    /// </summary>
    public PmmDocument? Back
    {
        get
        {
            lock (_gate)
            {
                return _back;
            }
        }
    }

    /// <summary>
    /// Stands still at the shown frame and is silent until <see cref="Release"/>, which has to follow as often: while the user drags the frame, or while no picture can be drawn.
    /// Whether it plays does not change by this, and everything else can be called meanwhile.
    /// </summary>
    public void Hold()
    {
        lock (_gate)
        {
            if (_holds++ == 0)
            {
                sound?.Stop();
            }
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (--_holds == 0 && _isPlaying)
            {
                Begin();
            }
        }
    }

    /// <summary>Also to frames that are not among those to be played, but to none that no project can have.</summary>
    public void Seek(double frame)
    {
        lock (_gate)
        {
            var (before, to) = (_frame, frame > 0 ? Math.Min(frame, ProjectFile.LargestFrame) : 0);
            if (_back is not null && to == before)
            {
                return;
            }

            (_frame, _begins, _back) = (to, _begins + 1, null);
            if (_isPlaying)
            {
                Begin();
            }
            else if (_soundsWhenStepping && _playsSound && sound is not null && Math.Floor(_frame) != Math.Floor(before))
            {
                // Only so much is given out: nobody may ask for a picture for a long time, and then nobody stops it.
                sound.Play(TimeSpan.FromSeconds(_frame / FrameTime.PerSecond), TimeSpan.FromSeconds(Piece));
                _pieceEnds = _clock() + TimeSpan.FromSeconds(Piece);
            }
        }
    }

    /// <summary>
    /// What to show in the next picture. To be asked once for each: what was missed is skipped. The frame never goes back but where <see cref="PlayPoint.Begins"/> says so, and within
    /// a frame when playing stops.
    /// </summary>
    public PlayPoint Next()
    {
        lock (_gate)
        {
            if (_isPlaying && _holds == 0)
            {
                var shown = _frame;
                _frame = Math.Max(_frame, FrameTime.ToFrames(Seconds()));
                if (_frame >= _range.Last)
                {
                    if (_range.Repeats && _range.Last > _range.First)
                    {
                        (_frame, _begins) = (_range.First, _begins + 1);
                        Begin();
                    }
                    else
                    {
                        // The user can have set an end before what is shown.
                        (_frame, _begins) = (_range.Last, _range.Last < shown ? _begins + 1 : _begins);
                        End(_range.Stays);
                    }
                }
            }

            if (_pieceEnds is { } end && _clock() >= end)
            {
                sound?.Stop();
                _pieceEnds = null;
            }

            return new PlayPoint(_frame, _begins, _isPlaying);
        }
    }

    private void Begin()
    {
        (_isPlaying, _pieceEnds) = (true, null);
        _seconds = _heard = _frame / FrameTime.PerSecond;
        _hearsSound = sound is not null && _playsSound && _holds == 0;
        if (_hearsSound)
        {
            sound!.Play(TimeSpan.FromSeconds(_seconds));
        }

        _since = _heardSince = _clock();
    }

    private void End(bool stays)
    {
        sound?.Stop();
        if (!_isPlaying)
        {
            return;
        }

        _isPlaying = false;
        if (stays)
        {
            // Values of now and keys belong to whole frames.
            _frame = Math.Floor(_frame);
            return;
        }

        // Also when it is the same frame, but was reached by a jump: the bodies are somewhere else by now.
        _back = _before.Back;
        if ((_before.Frame, _before.Begins) != (_frame, _begins))
        {
            (_frame, _begins) = (_before.Frame, _begins + 1);
        }
    }

    /// <summary>Of the film.</summary>
    private double Seconds()
    {
        var now = _clock();
        if (_hearsSound)
        {
            if (sound!.Position?.TotalSeconds is { } position)
            {
                if (position > _heard)
                {
                    (_heard, _heardSince) = (position, now);
                }

                if ((now - _heardSince).TotalSeconds < Patience)
                {
                    (_seconds, _since) = (_heard, now);
                    return _seconds;
                }

                sound.GiveUp();
            }

            // From where it was heard last.
            _hearsSound = false;
        }

        return _seconds + (now - _since).TotalSeconds;
    }
}
