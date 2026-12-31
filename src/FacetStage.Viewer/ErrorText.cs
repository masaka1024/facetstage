using System.ComponentModel;
using System.Text.RegularExpressions;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What to tell the user about an error. .NET says in English what is wrong with a file; the usual ones are said here in Japanese.</summary>
internal static partial class ErrorText
{
    private const int InUse = 32, IsLocked = 33, HandleDiskFull = 39, DiskFull = 112;

    /// <returns>A reason, which a sentence of <see cref="Texts"/> takes in. Where it is shown as it is, it needs <see cref="Speech.Details"/>.</returns>
    public static string Of(Exception error)
    {
        // Our own sentences can have one of .NET within them.
        if (error.InnerException is { Message.Length: > 0 } inner && error.Message.Contains(inner.Message))
        {
            return error.Message.Replace(inner.Message, Of(inner));
        }

        // What this program says itself is meant for the user already. The reasons of files and effects are in Japanese alone.
        if (Speech.IsOurs(error))
        {
            return error.Message;
        }

        var path = Quoted().Match(error.Message) is { Success: true } match ? match.Groups[1].Value : null;
        var file = path is null ? Texts.AnyFile : Texts.Quoted(path);
        return error switch
        {
            DirectoryNotFoundException => Texts.FolderOfFileIsMissing(file),
            FileNotFoundException => Texts.IsMissing(file),
            UnauthorizedAccessException when Directory.Exists(path) => Texts.IsFolder(file),
            UnauthorizedAccessException when File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly) => Texts.IsReadOnly(file),
            UnauthorizedAccessException => Texts.NoRights(file),
            IOException => OfWindows(error, path, file),
            ArgumentException { ParamName: "path" } => Texts.BadPath,
            _ => error.Message,
        };
    }

    /// <summary>For the window, where no sentence of .NET in English shall stand: whoever wants to know more finds everything in the log and in the console.</summary>
    /// <param name="log">Null for the console only.</param>
    /// <inheritdoc cref="Of" path="/returns"/>
    public static string InWindow(Exception error, ErrorLog? log)
    {
        return Known(error) ?? Unexpected(error, log);
    }

    /// <summary>The same for what stands in the window as long as it is so.</summary>
    /// <inheritdoc cref="InWindow"/>
    public static Wording Lasting(Exception error, ErrorLog? log)
    {
        var (japanese, english) = (Speech.In(Language.Japanese, () => Known(error)), Speech.In(Language.English, () => Known(error)));
        if (japanese is not null && english is not null)
        {
            return new Wording(japanese, english);
        }

        // Into the log once.
        var unexpected = Unexpected(error, log);
        return new Wording(japanese ?? unexpected.In(Language.Japanese), english ?? unexpected.In(Language.English));
    }

    /// <summary>Null when there is only what .NET says.</summary>
    private static string? Known(Exception error)
    {
        if (error is OutOfMemoryException)
        {
            return Texts.NoMemory;
        }

        var text = Program.IsExpected(error) ? Of(error) : "";
        return !FileProblem.IsEnglish(text) || Speech.IsOurs(error) || (Speech.IsEnglish && text.Length > 0 && text != error.Message) ? text : null;
    }

    private static Wording Unexpected(Exception error, ErrorLog? log)
    {
        Console.Error.WriteLine(error);
        var isInLog = log?.Write(error) == true;
        return Wording.Of(() => isInLog ? Texts.Joined(Texts.Unexpected, Texts.MoreInLog(log!.File)) : Texts.Unexpected);
    }

    private static string OfWindows(Exception error, string? path, string file)
    {
        const int FromWindows = unchecked((int)0x80070000);
        var isFromWindows = (error.HResult & 0xFFFF0000) == (FromWindows & 0xFFFF0000);
        return (isFromWindows ? error.HResult & 0xFFFF : 0) switch
        {
            0 => error.Message,
            InUse or IsLocked => Texts.IsInUse(file),
            DiskFull or HandleDiskFull => Texts.DiskIsFull(file),
            var code => (path is null ? "" : file + ": ") + new Win32Exception(code).Message,
        };
    }

    /// <summary>The path in a sentence of .NET.</summary>
    [GeneratedRegex("'(.*)'", RegexOptions.Singleline)]
    private static partial Regex Quoted();
}
