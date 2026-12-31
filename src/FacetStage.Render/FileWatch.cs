using FacetStage.Formats;

namespace FacetStage.Render;

/// <summary>
/// Notices when files change, appear or go, by looking at their times again and again, on a thread of its own so that no frame waits for the disk. What
/// it finds only decides which files are read anew; no real time gets into a picture.
/// </summary>
internal sealed class FileWatch : IDisposable
{
    /// <summary>Of a file that is not there, or whose time cannot be asked for.</summary>
    private const long Missing = 0;

    /// <summary>Differs from every time: the next look says that the file has changed.</summary>
    private const long Unknown = -1;

    /// <summary>Guards the two lists. Never held while the disk is asked, which can take long: the thread that draws needs the lists for every change.</summary>
    private readonly object _gate = new();
    private readonly Dictionary<string, Known> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, long> _timeOf;
    private readonly Timer? _timer;
    private volatile bool _hasChanges;
    private int _isLooking;

    /// <param name="interval">Between two looks; null to look only when <see cref="Look"/> is called.</param>
    /// <param name="timeOf">For tests: asks the disk for the time of a file.</param>
    public FileWatch(TimeSpan? interval, Func<string, long>? timeOf = null)
    {
        _timeOf = timeOf ?? TimeOf;
        _timer = interval is { } time ? new Timer(_ => Look(), null, time, time) : null;
    }

    /// <param name="IsAwaited">It counts as changed as soon as it can be opened, see <see cref="TryAgain"/>.</param>
    /// <param name="WaitsForRest">See <see cref="AddSlow"/>.</param>
    /// <param name="IsBeingWritten">It has changed, and nobody was told yet.</param>
    private readonly record struct Known(long Time, bool IsAwaited, bool WaitsForRest = false, bool IsBeingWritten = false);

    /// <summary>Whether something waits for <see cref="Take"/>. Costs nothing.</summary>
    public bool HasChanges => _hasChanges;

    /// <summary>Whether a file could not be read only because somebody else has it open or does not let us.</summary>
    public static bool IsHeld(Exception? error) => error switch
    {
        null => false,
        UnauthorizedAccessException => true,
        FileNotFoundException or DirectoryNotFoundException or EndOfStreamException => false,
        IOException => true,
        _ => IsHeld(error.InnerException),
    };

    /// <summary>From now on these files are watched and no others.</summary>
    /// <param name="since">When their reading began: one that was written later counts as changed.</param>
    /// <param name="slow">Of those that came with <see cref="AddSlow"/> the ones to stay.</param>
    public void Set(IEnumerable<string> files, DateTime since, IEnumerable<string>? slow = null)
    {
        var stays = new HashSet<string>(slow ?? [], StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(files.Where(IsWatched), StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (var file in _files.Keys.Where(file => !wanted.Contains(file) && !stays.Contains(file)).ToArray())
            {
                _files.Remove(file);
            }

            wanted.ExceptWith(_files.Keys);
        }

        foreach (var file in wanted)
        {
            Add(file, since);
        }
    }

    /// <summary>Another one, that could not be used just now.</summary>
    public void Add(string file)
    {
        if (IsWatched(file))
        {
            Add(file, DateTime.MaxValue);
        }
    }

    /// <summary>
    /// Another one, a picture that was read. It counts as changed only when it has stayed the same from one look to the next and nobody writes it any more: half a picture can often be read, and
    /// looks broken.
    /// </summary>
    /// <param name="since">When its reading began.</param>
    public void AddSlow(string file, DateTime since)
    {
        if (IsWatched(file))
        {
            Add(file, since, waitsForRest: true);
        }
    }

    /// <summary>
    /// One of the watched files could not be used for a reason that will pass, although it may be right already: at the next look at which it can be opened it
    /// counts as changed, also if its time stays the same.
    /// </summary>
    public void TryAgain(string file)
    {
        lock (_gate)
        {
            if (_files.TryGetValue(file, out var known))
            {
                _files[file] = known with { IsAwaited = true };
            }
        }
    }

    /// <summary>Looks at all files once. Does nothing while another look is not done yet.</summary>
    public void Look()
    {
        if (Interlocked.Exchange(ref _isLooking, 1) != 0)
        {
            return;
        }

        try
        {
            KeyValuePair<string, Known>[] files;
            lock (_gate)
            {
                files = [.. _files];
            }

            foreach (var (file, known) in files)
            {
                var time = _timeOf(file);
                var isSame = time == known.Time;
                if (isSame && !((known.IsAwaited && CanOpen(file)) || (known.IsBeingWritten && (time == Missing || CanOpen(file)))))
                {
                    continue;
                }

                var isDone = isSame || !known.WaitsForRest;
                lock (_gate)
                {
                    // Meanwhile it may have been let go, or it is awaited now; that is for the next look.
                    if (_files.TryGetValue(file, out var now) && now == known)
                    {
                        _files[file] = new Known(time, false, known.WaitsForRest, !isDone);
                        if (isDone)
                        {
                            _changed.Add(file);
                            _hasChanges = true;
                        }
                    }
                }
            }
        }
        finally
        {
            Volatile.Write(ref _isLooking, 0);
        }
    }

    /// <summary>The files that have changed since the last call.</summary>
    public HashSet<string> Take()
    {
        lock (_gate)
        {
            var result = new HashSet<string>(_changed, StringComparer.OrdinalIgnoreCase);
            _changed.Clear();
            _hasChanges = false;
            return result;
        }
    }

    public void Dispose() => _timer?.Dispose();

    /// <summary>Asking another PC again and again could take long, and what is not a path has no time.</summary>
    private static bool IsWatched(string file) => !ForeignPath.Is(file) && ForeignPath.Refusal(file) is null;

    private void Add(string file, DateTime since, bool waitsForRest = false)
    {
        var time = _timeOf(file);
        lock (_gate)
        {
            _files.TryAdd(file, new Known(time != Missing && time >= since.Ticks ? Unknown : time, false, waitsForRest));
        }
    }

    /// <summary>In the way it is opened for reading.</summary>
    private static bool CanOpen(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static long TimeOf(string file)
    {
        try
        {
            // Of a file that is not there Windows gives the year 1601.
            var time = File.GetLastWriteTimeUtc(file);
            return time.Year <= 1601 ? Missing : time.Ticks;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Missing;
        }
    }
}
