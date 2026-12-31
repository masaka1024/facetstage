using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// The keys of one thing in the order of the frames. Any time can be asked for in any order; the place of the last answer is
/// only a shortcut and never changes the result. Asking uses no new memory.
/// </summary>
public sealed class KeyTrack<T>
{
    private readonly int[] _frames;
    private readonly T[] _keys;
    private int _last;

    /// <param name="keys">Normally sorted. Of several on one frame the last counts from that frame on.</param>
    /// <param name="whenEmpty">The only key when there is none.</param>
    public KeyTrack(IReadOnlyCollection<T> keys, Func<T, int> frameOf, T whenEmpty)
    {
        _keys = keys.Count == 0 ? [whenEmpty] : [.. keys.OrderBy(frameOf)];    // keeps the order of equal ones
        _frames = keys.Count == 0 ? [0] : [.. _keys.Select(frameOf)];
    }

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _frames[^1];

    /// <summary>
    /// The last key that is not later than <paramref name="frame"/>. Before all keys it is the first one, also for a time that
    /// is no number.
    /// </summary>
    /// <param name="next">The key after it; the same one before the first and from the last on.</param>
    /// <param name="t">How much of the time to the next key is over, from 0 to less than 1.</param>
    public ref readonly T Before(float frame, out T next, out float t)
    {
        t = 0;
        if (!((double)frame >= _frames[0]))    // as in Find: a float does not hold every large number
        {
            next = _keys[0];
            return ref _keys[0];
        }

        var at = Find(frame);
        if (at == _keys.Length - 1)
        {
            next = _keys[at];
            return ref _keys[at];
        }

        next = _keys[at + 1];
        t = PmmKeys.Rate(frame, _frames[at], _frames[at + 1]);
        return ref _keys[at];
    }

    /// <param name="frame">Not before the first key. Compared as double, which holds every frame number exactly.</param>
    private int Find(double frame)
    {
        var last = _last;
        for (var at = last; at < Math.Min(last + 2, _frames.Length); at++)
        {
            if (_frames[at] <= frame && (at + 1 == _frames.Length || frame < _frames[at + 1]))
            {
                return _last = at;
            }
        }

        var (low, high) = (0, _frames.Length);    // the first is not later, the second is
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = _frames[middle] <= frame ? (middle, high) : (low, middle);
        }

        return _last = low;
    }
}

/// <summary>The same for a track of a project as it is, for a single question: nothing has to be made for it.</summary>
internal static class PmmKeys
{
    /// <inheritdoc cref="KeyTrack{T}.Before"/>
    /// <param name="keys">Sorted, and not empty.</param>
    public static T Before<T>(this ImmutableArray<T> keys, float frame, out T next, out float t) where T : PmmKey
    {
        t = 0;
        var (low, high) = (0, keys.Length);
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            (low, high) = keys[middle].Frame <= (double)frame ? (middle, high) : (low, middle);
        }

        next = keys[low];
        if (low + 1 < keys.Length && (double)frame >= keys[low].Frame)
        {
            next = keys[low + 1];
            t = Rate(frame, keys[low].Frame, next.Frame);
        }

        return keys[low];
    }

    /// <summary>How much of the time between two keys is over, from 0 to less than 1.</summary>
    internal static float Rate(float frame, int from, int to) => Math.Min((float)(((double)frame - from) / ((double)to - from)), MathF.BitDecrement(1));
}
