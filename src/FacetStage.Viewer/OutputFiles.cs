namespace FacetStage.Viewer;

/// <summary>The arguments are wrong; the message says what to do.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>Writing a result must not destroy what the scene is made of.</summary>
internal static class OutputFiles
{
    /// <param name="outputs">Option and path.</param>
    /// <param name="files">Full paths.</param>
    public static void RefuseSame(IEnumerable<(string Option, string? Path)> outputs, IEnumerable<string> files, string what)
    {
        string[] all = [.. files];
        foreach (var (option, path) in outputs)
        {
            if (path is not null && FindSame(path, all) is not null)
            {
                throw new UsageException($"{option} に{what}は指定できません: {path}");
            }
        }
    }

    /// <summary>
    /// Writes a file beside the place where it belongs, and puts it there when it is whole: an error in the middle leaves what was there before. That it cannot be written there at
    /// all is known before the work begins.
    /// </summary>
    public static void Write(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        CheckPlace(path);

        // Not the name with an ending: that can be too long.
        var beside = Path.Combine(Path.GetDirectoryName(path)!, $"facetstage-{Path.GetRandomFileName()}.tmp");
        try
        {
            using (var file = new FileStream(beside, FileMode.CreateNew))
            {
                write(file);
            }

            Exchange(beside, path);
        }
        catch
        {
            File.Delete(beside);
            throw;
        }
    }

    /// <summary>What can be known before a file is written.</summary>
    /// <param name="path">A full one.</param>
    public static void CheckPlace(string path)
    {
        if (Path.Exists(path))
        {
            File.OpenWrite(path).Dispose();
        }
        else if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            throw new DirectoryNotFoundException(Texts.FolderOfFileIsMissing(Texts.Quoted(path)));
        }
    }

    /// <summary>Puts a file into the place of another, or there where none is. When it throws both are as they were.</summary>
    public static void Exchange(string beside, string path)
    {
        // A virus scanner can hold one of them for a moment.
        const int tries = 5, pause = 100;
        for (var left = tries - 1; ; left--)
        {
            try
            {
                File.Move(beside, path, overwrite: true);
                return;
            }
            catch (Exception error) when (left > 0 && error is IOException or UnauthorizedAccessException && File.Exists(beside) && File.Exists(path))
            {
                Thread.Sleep(pause);
            }
            catch (UnauthorizedAccessException error) when (File.Exists(path))
            {
                // Windows says neither which file nor that somebody has opened it meanwhile. This does.
                File.OpenWrite(path).Dispose();
                throw new IOException(Texts.NotWritten(Texts.Quoted(path)), error);
            }
        }
    }

    /// <summary>
    /// Puts a file where none is. Windows itself looks and moves in one step, so that what somebody else puts there at the last moment stays.
    /// </summary>
    /// <returns>Whether it is there now; else there is something already, and both are as they were.</returns>
    /// <exception cref="IOException">It is something else that does not let it be, or <see cref="UnauthorizedAccessException"/>.</exception>
    public static bool PutNew(string beside, string path)
    {
        const int tries = 5, pause = 100;
        for (var left = tries - 1; ; left--)
        {
            try
            {
                File.Move(beside, path, overwrite: false);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && Path.Exists(path))
            {
                return false;
            }
            catch (Exception error) when (left > 0 && error is IOException or UnauthorizedAccessException && File.Exists(beside))
            {
                Thread.Sleep(pause);
            }
        }
    }

    /// <summary>Which of these files an output would destroy; null for none.</summary>
    /// <param name="files">Full paths. One from an effect can be anything, also what cannot be a path.</param>
    public static string? FindSame(string path, IEnumerable<string> files)
    {
        path = Path.GetFullPath(path);
        string[] all = [.. files];
        return all.FirstOrDefault(file => path.Equals(file, StringComparison.OrdinalIgnoreCase))
            ?? (FileIdentity.Of(path) is { } own ? all.FirstOrDefault(file => FileIdentity.Of(file) == own) : null);
    }

    /// <summary>Whether both are one file or folder, whatever way there is written. What is not there yet, or cannot be looked at, has only its name.</summary>
    /// <param name="file">As in <see cref="FindSame"/>.</param>
    public static bool IsSame(string path, string file) => FindSame(path, [file]) is not null;
}
