namespace FacetStage.Formats;

/// <summary>
/// Finds things by numbers that a file gives them. Not a hash table: there a number is its own hash, so a file could choose
/// numbers that all land in one place, and each search would walk through all of them. Sorting costs the same for any numbers.
/// </summary>
internal sealed class NumberIndex
{
    /// <summary>The number in the upper half, its place in the lower half; so equal numbers stay in the order of the file.</summary>
    private readonly long[] _sorted;

    public NumberIndex(IReadOnlyList<int> numbers)
    {
        _sorted = new long[numbers.Count];
        for (var i = 0; i < _sorted.Length; i++)
        {
            _sorted[i] = ((long)numbers[i] << 32) | (uint)i;
        }

        Array.Sort(_sorted);
    }

    /// <summary>The place of the first thing with this number, or -1.</summary>
    public int Find(int number)
    {
        var at = Array.BinarySearch(_sorted, (long)number << 32);
        at = at < 0 ? ~at : at;
        return at < _sorted.Length && (int)(_sorted[at] >> 32) == number ? (int)_sorted[at] : -1;
    }
}
