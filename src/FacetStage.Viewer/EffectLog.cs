using FacetStage.Render;

namespace FacetStage.Viewer;

/// <param name="Time">When it was found last, by the clock of the PC.</param>
/// <param name="Count">How often, with little else in between.</param>
internal sealed record EffectLogEntry(DateTime Time, EffectNote Note, int Count);

/// <summary>What was wrong with effects, the oldest first. For any thread.</summary>
/// <param name="now">For tests: the time.</param>
internal sealed class EffectLog(Func<DateTime>? now = null)
{
    /// <summary>The oldest go when there are more.</summary>
    public const int Most = 1000;

    /// <summary>
    /// Among how many of the newest the same is looked for. A file that cannot be used is read again and again as long as something is in its way, and says all that is wrong with it each time.
    /// </summary>
    private const int Near = 100;

    private readonly Lock _gate = new();
    private readonly List<EffectLogEntry> _entries = [];

    /// <summary>On the thread that has added something or cleared it.</summary>
    public event Action? Changed;

    public EffectLogEntry[] Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>What comes again soon is one entry with the number of times, now the newest, so that the rest is not pushed out by it.</summary>
    public void Add(EffectNote note)
    {
        var time = (now ?? (static () => DateTime.Now))();
        lock (_gate)
        {
            var count = 1;
            var from = Math.Max(_entries.Count - Near, 0);
            if (_entries.FindLastIndex(_entries.Count - 1, _entries.Count - from, entry => entry.Note == note) is >= 0 and var place)
            {
                count += _entries[place].Count;
                _entries.RemoveAt(place);
            }
            else if (_entries.Count >= Most)
            {
                _entries.RemoveAt(0);
            }

            _entries.Add(new EffectLogEntry(time, note, count));
        }

        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
        }

        Changed?.Invoke();
    }
}
