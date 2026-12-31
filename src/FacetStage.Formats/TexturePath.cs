namespace FacetStage.Formats;

/// <summary>Finds the file a model means by a texture name.</summary>
internal static class TexturePath
{
    /// <summary>
    /// Full path of <paramref name="name"/> relative to <paramref name="folder"/>, matching each part first
    /// exactly and then ignoring case; null when there is no such file.
    /// </summary>
    public static string? Find(string folder, string name)
    {
        var normalized = name.Replace('\\', '/');

        if (normalized.Length == 0 || ForeignPath.Refusal(name) is not null)
        {
            return null;
        }

        try
        {
            if (Path.IsPathRooted(normalized))
            {
                return ForeignPath.Full(normalized, folder) is { } full && File.Exists(full) ? full : null;
            }

            var current = folder;
            foreach (var part in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = part is "." or ".." ? ForeignPath.Full(part, current) : Child(current, part);
                if (next is null)
                {
                    return null;
                }

                current = next;
            }

            return File.Exists(current) ? current : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string? Child(string folder, string name)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        string? ignoringCase = null;
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            var entryName = Path.GetFileName(entry);
            if (entryName == name)
            {
                return entry;
            }

            if (ignoringCase is null && entryName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                ignoringCase = entry;
            }
        }

        return ignoringCase;
    }
}
