namespace FacetStage.Edit;

/// <summary>Writes files so that nothing is lost, whatever goes wrong and whenever the PC stops.</summary>
public static class SafeFile
{
    internal const string BackupEnding = ".bak";
    private const string TemporaryStart = "facetstage-", TemporaryEnding = ".tmp";
    private const int LongestName = 255;

    /// <summary>With the pauses of <see cref="FileSteps"/> this is less than half a second.</summary>
    private const int Tries = 5;

    /// <summary>
    /// Puts a file into its place only when it is whole, on the disk and checked: it is written beside it under another name first. At every moment either the old file has its
    /// name, or the new one, or for an instant neither; then the old one is the .bak. When this throws, the old file is as it was, except where the message says that it is the .bak.
    /// </summary>
    /// <param name="write">Everything that it throws comes out of here, and so with <paramref name="check"/>.</param>
    /// <param name="check">Gets what was written, read from its file, and throws when that is not right.</param>
    /// <param name="keepsBackup">The file that is replaced becomes "name.bak", over an older one.</param>
    /// <exception cref="IOException">Windows says no, or <see cref="UnauthorizedAccessException"/>.</exception>
    public static void Replace(string path, Action<Stream> write, Action<Stream> check, bool keepsBackup) => Replace(path, write, check, keepsBackup, new FileSteps());

    /// <param name="mayReplace">Off when there was nothing and nobody was asked: then a file that comes meanwhile is somebody else's, and stays.</param>
    internal static void Replace(string path, Action<Stream> write, Action<Stream> check, bool keepsBackup, FileSteps files, bool mayReplace = true)
    {
        path = Path.GetFullPath(path);
        CheckPlace(path, keepsBackup);
        CheckNew(path, mayReplace);

        // Not the name with an ending: that can be too long.
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $"{TemporaryStart}{Guid.NewGuid():N}{TemporaryEnding}");
        try
        {
            using (var file = files.Create(temporary))
            {
                write(file);
                file.Flush(flushToDisk: true);
            }

            using (var file = files.Open(temporary))
            {
                check(file);
            }

            Exchange(temporary, path, keepsBackup, files, mayReplace);
        }
        catch
        {
            Discard(temporary, files);
            throw;
        }

        try
        {
            files.Settle(path);
        }
        catch (Exception error) when (IsOfDisk(error))
        {
            // The file is in its place. Windows writes the names down a little later then.
        }
    }

    /// <summary>What can be known before anything is written.</summary>
    /// <param name="path">A full one.</param>
    internal static void CheckPlace(string path, bool keepsBackup)
    {
        if (Directory.Exists(path))
        {
            throw Speech.Ours(new IOException(SaveTexts.IsFolder));
        }

        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            throw Speech.Ours(new IOException(SaveTexts.NoFolder));
        }

        var isThere = File.Exists(path);
        if (Path.GetFileName(path).Length + (isThere && keepsBackup ? BackupEnding.Length : 0) > LongestName)
        {
            throw Speech.Ours(new IOException(SaveTexts.TooLong));
        }

        if (isThere && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
        {
            throw Speech.Ours(new IOException(SaveTexts.ReadOnly));
        }
    }

    private static void CheckNew(string path, bool mayReplace)
    {
        if (!mayReplace && File.Exists(path))
        {
            throw Speech.Ours(new IOException(SaveTexts.CameMeanwhile));
        }
    }

    private static void Exchange(string temporary, string path, bool keepsBackup, FileSteps files, bool mayReplace)
    {
        for (var left = Tries - 1; ; left--)
        {
            CheckNew(path, mayReplace);
            var isThere = mayReplace && File.Exists(path);
            try
            {
                if (isThere && keepsBackup)
                {
                    files.Replace(temporary, path, path + BackupEnding);
                }
                else
                {
                    // Where there was nothing, a file that somebody has put there meanwhile is his.
                    files.Move(temporary, path, overwrite: isThere);
                }

                return;
            }
            catch (Exception error) when (IsOfDisk(error))
            {
                CheckNew(path, mayReplace);
                if (isThere && keepsBackup && !File.Exists(path) && File.Exists(temporary))
                {
                    Finish(error, temporary, path, files);
                    return;
                }

                if (left == 0 || !CanPass(error))
                {
                    throw;
                }
            }

            files.Pause();
        }
    }

    /// <summary>
    /// The old file has gone from its place, but the new one has not come: Windows can stop there (1177). The new one is whole and checked, so it is put there after all; if that is
    /// not possible, the old one comes back.
    /// </summary>
    private static void Finish(Exception error, string temporary, string path, FileSteps files)
    {
        const int unableToMoveReplacement = 1176, unableToMoveReplacement2 = 1177;
        try
        {
            files.Move(temporary, path, overwrite: false);
            return;
        }
        catch (Exception second) when (IsOfDisk(second))
        {
        }

        var backup = path + BackupEnding;
        if (SaveTexts.CodeOf(error) is not (unableToMoveReplacement or unableToMoveReplacement2) || !File.Exists(backup))
        {
            // Somebody else took it away; the .bak is an older one, which must not be taken for it.
            throw error;
        }

        try
        {
            files.Move(backup, path, overwrite: false);
        }
        catch (Exception second) when (IsOfDisk(second))
        {
            throw Speech.Ours(new IOException(SaveTexts.OldIsBackup(backup), error));
        }

        throw error;
    }

    /// <summary>A file that nobody needs any more. When it cannot be deleted it stays; nothing reads it.</summary>
    internal static void Discard(string path, FileSteps files)
    {
        for (var left = Tries - 1; ; left--)
        {
            try
            {
                files.Delete(path);
                return;
            }
            catch (Exception error) when (IsOfDisk(error))
            {
                if (left == 0 || !CanPass(error))
                {
                    return;
                }
            }

            files.Pause();
        }
    }

    /// <summary>Whether it is what a program leaves that is ended while it writes.</summary>
    internal static bool IsTemporary(string name) => name.StartsWith(TemporaryStart, StringComparison.Ordinal) && name.EndsWith(TemporaryEnding, StringComparison.Ordinal);

    internal static bool IsOfDisk(Exception error) => error is IOException or UnauthorizedAccessException;

    /// <summary>Access denied, sharing and lock violation, and a backup that cannot be removed: they can come from a virus scanner that has just opened the file.</summary>
    private static bool CanPass(Exception error) => SaveTexts.CodeOf(error) is 5 or 32 or 33 or 1175;
}
