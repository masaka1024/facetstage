namespace FacetStage.Formats;

/// <summary>Reads files that have to be in memory as a whole.</summary>
internal static class WholeFile
{
    /// <exception cref="FormatException">It is larger than an array can be. .NET would say so in English.</exception>
    public static byte[] Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > Array.MaxLength)
        {
            throw new FormatException("ファイルが大きすぎます（2GBまで）。");
        }

        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
