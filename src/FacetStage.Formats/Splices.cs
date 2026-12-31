namespace FacetStage.Formats;

/// <summary>Parts of a file that get other bytes. All others stay as they are, also those that nobody understands.</summary>
internal sealed class Splices
{
    private readonly List<(int Start, int Length, byte[] Bytes)> _parts = [];

    /// <summary>Those for one place come one behind the other, as they were given.</summary>
    /// <param name="length">How many of the old bytes go.</param>
    public void Replace(int start, int length, byte[] bytes) => _parts.Add((start, length, bytes));

    public byte[] Apply(ReadOnlySpan<byte> original)
    {
        var result = new MemoryStream(original.Length + _parts.Sum(p => p.Bytes.Length));
        var position = 0;
        foreach (var (start, length, bytes) in _parts.OrderBy(p => p.Start))
        {
            if (start < position)
            {
                throw new InvalidOperationException("Two parts of the file overlap.");
            }

            result.Write(original[position..start]);
            result.Write(bytes);
            position = start + length;
        }

        result.Write(original[position..]);
        return result.ToArray();
    }
}
