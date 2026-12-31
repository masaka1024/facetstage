namespace FacetStage.Viewer;

/// <summary>A path where there is not enough room for it.</summary>
internal static class PathText
{
    private const string Left = "…";

    /// <summary>What is longer, with its dot, is no ending but a part of the name: a folder for pictures has none, and can have a dot anywhere.</summary>
    private const int LongestEnding = 10;

    /// <summary>In one line. Of the folders the middle is left out, so that the name of the file is there with its ending; when not even the name has room, its middle.</summary>
    /// <param name="fits">Whether this much text has room.</param>
    public static string Short(string path, Func<string, bool> fits)
    {
        if (fits(path))
        {
            return path;
        }

        var name = path[(path.LastIndexOf('\\') + 1)..];
        var folders = path[..^name.Length];
        if (folders.Length > 0 && fits(WithFolders(0)))
        {
            return WithFolders(Most(folders.Length - 1, count => fits(WithFolders(count))));
        }

        // The ending counts more than the beginning.
        var ending = Path.GetExtension(name).Length is var length and <= LongestEnding ? length : 0;
        return fits(name) ? name : OfName(Most(name.Length - 1, count => fits(OfName(count))));

        string WithFolders(int count) => folders[..Whole(folders, count)] + Left + '\\' + name;

        string OfName(int count)
        {
            var last = Math.Min(Math.Max(count / 2, ending), count);
            return name[..Whole(name, count - last)] + Left + name[Whole(name, name.Length - last)..];
        }
    }

    /// <summary>All of it, in as many lines as it needs.</summary>
    public static string InLines(string path, Func<string, bool> fits)
    {
        var lines = new List<string>();
        while (!fits(path))
        {
            var count = Math.Max(Whole(path, Most(path.Length - 1, count => fits(path[..count]))), 1);
            count += char.IsHighSurrogate(path[count - 1]) ? 1 : 0;
            lines.Add(path[..count]);
            path = path[count..];
        }

        return string.Join(Environment.NewLine, [.. lines, path]);
    }

    /// <summary>The highest number up to <paramref name="end"/> for which it is so; 0 when there is none.</summary>
    private static int Most(int end, Func<int, bool> isSo)
    {
        var (yes, no) = (0, end + 1);
        while (no - yes > 1)
        {
            var middle = (yes + no) / 2;
            (yes, no) = isSo(middle) ? (middle, no) : (yes, middle);
        }

        return yes;
    }

    /// <summary>So that no letter that takes two places is cut through.</summary>
    private static int Whole(string text, int at) => at > 0 && at < text.Length && char.IsLowSurrogate(text[at]) ? at - 1 : at;
}
