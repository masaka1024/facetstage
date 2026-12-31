using System.Diagnostics;
using System.Runtime.ExceptionServices;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>
/// Reads a film that stands behind a scene on a thread of its own, some pictures ahead, so that who draws need not wait. The film is opened by that thread and closed by it; <see cref="Dispose"/> waits
/// for that, which takes no longer than one picture; only while the file is being opened it lasts as long as Windows does, for example on a drive in the network that does not answer. All else but <see cref="Wake"/> is called by one thread.
/// </summary>
public sealed class FilmReader : IDisposable
{
    /// <summary>One picture can need hundreds before it. While they are decoded one of them is shown from time to time.</summary>
    private static readonly TimeSpan MeanwhileEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>So many pictures behind the present one are read before they are wanted.</summary>
    private const int Ahead = 3;

    /// <summary>For the present one, those ahead, the one that is shown until the present one is there, and one that came too late, or is only on the way, but is newer than that.</summary>
    private const int Places = Ahead + 3;

    private readonly string _file;
    private readonly CancellationToken _cancel;
    private readonly CancellationTokenRegistration _cancelled;

    /// <summary>Guards all below.</summary>
    private readonly object _gate = new();
    private readonly Place[] _places = [.. Enumerable.Range(0, Places).Select(_ => new Place())];

    /// <summary>For which there is nothing to show at all.</summary>
    private readonly HashSet<int> _failed = [];
    private Thread? _thread;
    private bool _isStopping;

    /// <summary>Null until the film is open.</summary>
    private AviVideo? _video;
    private int _count;

    /// <summary>The reading has ended by itself.</summary>
    private bool _isOver;
    private Exception? _error;
    private string? _problem;

    /// <summary>The number of the picture that was asked for last.</summary>
    private int _wanted;
    private Place? _shown;

    /// <summary>Whoever asked last wants just that picture, and no other meanwhile.</summary>
    private bool _isExact;

    /// <summary>When a picture was there for the last time.</summary>
    private long _lastTime;

    /// <param name="file">Full path. It is opened when the first picture is wanted.</param>
    /// <param name="cancel">Ends the reading for good. Whoever waits for a picture then, or asks for one, gets an <see cref="OperationCanceledException"/>.</param>
    public FilmReader(string file, CancellationToken cancel = default)
    {
        (_file, _cancel) = (file, cancel);
        _cancelled = cancel.Register(Wake);
    }

    /// <summary>Room for one picture.</summary>
    private sealed class Place
    {
        public Image? Image { get; set; }

        /// <summary>-1 when there is none, also while one is being read.</summary>
        public int Number { get; set; } = -1;
    }

    /// <summary>For tests: called before each picture is decoded, by the thread that reads.</summary>
    public Action<int>? Reading { get; init; }

    /// <summary>For <see cref="At"/>: whether there is something else to do than to wait. It is asked again after <see cref="Wake"/>, under a lock, so it must take none.</summary>
    public Func<bool>? IsHurried { get; init; }

    /// <summary>The last picture of <see cref="At"/> is perhaps not the right one because of <see cref="IsHurried"/>.</summary>
    public bool HasHurried { get; private set; }

    public string File => _file;

    /// <summary>For the user: why the film cannot be shown, or a part of it; null for nothing.</summary>
    public string? Problem
    {
        get
        {
            lock (_gate)
            {
                return _problem;
            }
        }
    }

    /// <summary>What is to be seen at a time of the project.</summary>
    /// <param name="waits">For exactly the picture of this time. Otherwise it is an older one when that is not there yet; only for the first of all is waited then. See also <see cref="IsHurried"/>.</param>
    /// <param name="number">Which picture it is.</param>
    /// <returns>Null when nothing can be shown. It stays as it is until the next call.</returns>
    public Image? At(double seconds, bool waits, out int number)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_isStopping, this);
            _cancel.ThrowIfCancellationRequested();
            (_isExact, HasHurried) = (waits, false);
            if (_thread is null)
            {
                _thread = new Thread(Run) { Name = "Backdrop", IsBackground = true };
                _thread.Start();
            }

            while (_video is null && !_isOver && MayWait())
            {
                Monitor.Wait(_gate);
            }

            if (_video is not null)
            {
                Want(BackdropFilm.PictureAt(seconds, _video, _count));
                while (Find(_wanted) is null && !_failed.Contains(_wanted) && !_isOver && (waits || _shown is null) && MayWait())
                {
                    Monitor.Wait(_gate);
                }

                _shown = Find(_wanted) ?? FindNewer() ?? _shown;
            }

            _cancel.ThrowIfCancellationRequested();
            if (_error is not null)
            {
                ExceptionDispatchInfo.Throw(_error);
            }

            number = _shown?.Number ?? -1;
            return _shown?.Image;
        }
    }

    /// <summary>For any thread: whoever waits in <see cref="At"/> looks again whether to go on waiting.</summary>
    public void Wake()
    {
        lock (_gate)
        {
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>For tests: whether a picture is read already.</summary>
    internal bool HasAhead(int number)
    {
        lock (_gate)
        {
            return Find(number) is not null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isStopping = true;
            Monitor.PulseAll(_gate);
        }

        _thread?.Join();
        _cancelled.Dispose();
    }

    private bool MayWait()
    {
        if (_cancel.IsCancellationRequested)
        {
            return false;
        }

        HasHurried = IsHurried?.Invoke() == true;
        return !HasHurried;
    }

    private bool IsSoon(int number) => number >= _wanted && number <= _wanted + Ahead;

    private void Want(int number)
    {
        if (number == _wanted)
        {
            return;
        }

        var goesBack = number < _wanted;
        _wanted = number;
        foreach (var place in _places)
        {
            // What was read before a jump back is older than what is wanted, but not on the way to it.
            if (goesBack && place != _shown && !IsSoon(place.Number))
            {
                place.Number = -1;
            }
        }

        Monitor.PulseAll(_gate);
    }

    private Place? Find(int number)
    {
        foreach (var place in _places)
        {
            if (place.Number == number)
            {
                return place;
            }
        }

        return null;
    }

    /// <summary>The nearest one before the wanted picture that is newer than what is shown: when reading is too slow for the film, it still goes on.</summary>
    private Place? FindNewer()
    {
        Place? newest = null;
        var least = _shown is { } shown && shown.Number <= _wanted ? shown.Number : -1;
        foreach (var place in _places)
        {
            if (place.Number > least && place.Number < _wanted)
            {
                (newest, least) = (place, place.Number);
            }
        }

        return newest;
    }

    /// <summary>What is to be read next, and where to.</summary>
    private (Place Place, int Number)? FindWork()
    {
        for (var number = _wanted; number < _count && IsSoon(number); number++)
        {
            if (Find(number) is not null || _failed.Contains(number))
            {
                continue;
            }

            // At most three of the others are wanted soon and one is shown, so there always is one.
            return (FindRoom(null)!, number);
        }

        return null;
    }

    /// <summary>The place that is needed least.</summary>
    /// <param name="except">Another picture is on its way there.</param>
    private Place? FindRoom(Place? except)
    {
        Place? oldest = null;
        foreach (var place in _places)
        {
            if (place != _shown && place != except && !IsSoon(place.Number) && (oldest is null || place.Number < oldest.Number))
            {
                oldest = place;
            }
        }

        return oldest;
    }

    /// <summary>Between two pictures that are decoded for a later one: ends that when nobody wants it, and shows the last one now and then to whoever does not wait.</summary>
    /// <param name="reads">Where the later one comes to.</param>
    private void ShowMeanwhile(BackdropFilm film, Place reads)
    {
        Place? place;
        var number = film.Last;
        lock (_gate)
        {
            if (_isStopping || _cancel.IsCancellationRequested)
            {
                throw new OperationCanceledException();
            }

            if (_isExact || number < 0 || number >= _wanted || (_shown is { } shown && shown.Number <= _wanted && number <= shown.Number) || Stopwatch.GetElapsedTime(_lastTime) < MeanwhileEvery
                || Find(number) is not null || (place = FindRoom(reads)) is null)
            {
                return;
            }

            place.Number = -1;
        }

        film.Copy(ImageOf(place, film).Rgba);
        lock (_gate)
        {
            (place.Number, _lastTime) = (number, Stopwatch.GetTimestamp());
        }
    }

    private static Image ImageOf(Place place, BackdropFilm film) => place.Image ??= new Image(film.Width, film.Height, new byte[film.Width * film.Height * 4]);

    private void Run()
    {
        string? problem = null;
        Exception? unexpected = null;
        try
        {
            ReadAll();
        }
        catch (OperationCanceledException)
        {
            // Nobody wants the rest.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or CodecException or OutOfMemoryException)
        {
            problem = $"背景の動画「{_file}」を使えません。{FileProblem.Reason(error)}背景なしで表示します。";
        }
        catch (Exception error)
        {
            unexpected = error;
        }

        lock (_gate)
        {
            (_isOver, _error, _problem) = (true, unexpected, problem ?? _problem);
            if (problem is not null)
            {
                // As the user is told: not even what was there before.
                _shown = null;
                foreach (var place in _places)
                {
                    (place.Image, place.Number) = (null, -1);
                }
            }

            Monitor.PulseAll(_gate);
        }
    }

    private void ReadAll()
    {
        using var film = BackdropFilm.Open(_file);
        lock (_gate)
        {
            (_video, _count) = (film.Video, film.Count);
            Monitor.PulseAll(_gate);
        }

        while (true)
        {
            Place place;
            int number;
            lock (_gate)
            {
                (Place, int)? work;
                while ((work = FindWork()) is null && !_isStopping && !_cancel.IsCancellationRequested)
                {
                    Monitor.Wait(_gate);
                }

                if (_isStopping || _cancel.IsCancellationRequested)
                {
                    return;
                }

                (place, number) = work!.Value;
                place.Number = -1;
            }

            var isThere = film.TryRead(number, ImageOf(place, film).Rgba, next =>
            {
                ShowMeanwhile(film, place);
                Reading?.Invoke(next);
            });
            lock (_gate)
            {
                _problem ??= film.Problem;
                if (isThere)
                {
                    (place.Number, _lastTime) = (number, Stopwatch.GetTimestamp());
                }
                else
                {
                    _failed.Add(number);
                }

                Monitor.PulseAll(_gate);
            }
        }
    }
}
