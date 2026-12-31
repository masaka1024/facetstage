using System.Diagnostics;

namespace FacetStage.Viewer;

/// <summary>A film that is being written, or a bake, whose pictures are its frames; for whoever shows how far it is. Safe for several threads, but for <see cref="Task"/>, which has to be set before anybody looks.
/// It has the clock: what writes the film knows none.</summary>
/// <param name="file">Where it goes.</param>
/// <param name="count">Pictures that it will have.</param>
/// <param name="clock">For tests: the time since some moment. Null for the real one.</param>
internal sealed class RunningExport(string file, int count, Func<TimeSpan>? clock = null)
{
    /// <summary>The speed counts when it was seen for so long.</summary>
    private static readonly TimeSpan Enough = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _cancel = new();
    private readonly Lock _gate = new();
    private readonly Func<TimeSpan> _clock = clock ?? (static () => Stopwatch.GetElapsedTime(0));
    private readonly TimeSpan _begin = clock?.Invoke() ?? Stopwatch.GetElapsedTime(0);
    private FilmProgress _progress = new(0, count);

    /// <summary>When the last pictures were told.</summary>
    private TimeSpan _told;

    private (int Done, TimeSpan At)? _first;

    public string File => file;

    /// <summary>Since it was begun. It goes on while a picture takes long.</summary>
    public TimeSpan Elapsed => _clock() - _begin;

    /// <summary>Ends with the film, however it ends.</summary>
    public Task Task { get; set; } = Task.CompletedTask;

    public CancellationToken Cancelled => _cancel.Token;

    public FilmProgress Progress
    {
        get
        {
            lock (_gate)
            {
                return _progress;
            }
        }
    }

    /// <summary>
    /// How long it probably still takes; null as long as nobody can say. Counted from the first picture on, as before that effects are converted, which can take minutes and happens once.
    /// </summary>
    public TimeSpan? Remaining
    {
        get
        {
            lock (_gate)
            {
                return _first is { } first && _told - first.At is var time && time >= Enough && _progress.Done > first.Done
                    ? time / (_progress.Done - first.Done) * (_progress.Count - _progress.Done) : null;
            }
        }
    }

    /// <summary>For the thread that draws. Waits for nobody.</summary>
    public void Tell(FilmProgress progress)
    {
        lock (_gate)
        {
            (_progress, _told) = (progress, Elapsed);
            _first ??= progress.Done > 0 ? (progress.Done, _told) : null;
        }
    }

    /// <summary>What is written stays for now. It takes a moment until <see cref="Task"/> ends.</summary>
    public void Cancel() => _cancel.Cancel();
}
