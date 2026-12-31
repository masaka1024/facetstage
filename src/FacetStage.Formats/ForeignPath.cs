namespace FacetStage.Formats;

/// <summary>
/// The rule for file names that stand in models and effects, which may come from a stranger: they must not make this program
/// contact a server, because Windows would send it the user's login. Ask before anything looks at the disk. What the user
/// names himself, in a scene or on the command line, is not meant.
/// </summary>
public static class ForeignPath
{
    /// <summary>Longer than any name in a PMM (255) and in all but absurd .emm files.</summary>
    private const int LongestName = 2048;

    private static readonly System.Buffers.SearchValues<char> OddCharacters =
        System.Buffers.SearchValues.Create([':', '*', '?', '"', '<', '>', '|', .. Enumerable.Range(0, 32).Select(i => (char)i)]);

    /// <summary>
    /// Whether a name says itself which machine or device it means: "\\server\...", also with slashes, "\\?\...", "\\.\..." and
    /// "\??\...". All other names, joined to a folder, stay on the machine of that folder or on a drive of this PC.
    /// </summary>
    public static bool Is(string name)
    {
        var normalized = name.Replace('\\', '/');
        return normalized.StartsWith("//", StringComparison.Ordinal) || normalized.StartsWith("/??/", StringComparison.Ordinal);
    }

    /// <summary>Why a name must not reach the disk as it is written, for the user; null when it may.</summary>
    public static string? Refusal(string written) =>
        written.Length <= LongestName && Is(written) ? "ほかのPCや機器を指しているので、書かれた場所は開きません。" : Oddity(written);

    /// <summary>
    /// The full path of a name; null when <see cref="Refusal"/> has something against it. It is below the root of the folder or on
    /// a drive that the name says. Path.Combine would not do: in a folder that starts with "\\.\" Windows lets ".." go past the
    /// drive, to other machines.
    /// </summary>
    /// <param name="name">A foreign one is taken as it is: ask <see cref="Is"/> before, unless the user chose it.</param>
    /// <param name="folder">A full path.</param>
    public static string? Full(string name, string folder)
    {
        if (!Is(name) && Oddity(name) is not null)
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(name, folder);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>What <see cref="Refusal"/> says of names that are not foreign.</summary>
    private static string? Oddity(string written)
    {
        if (written.Length > LongestName)
        {
            return "名前が長すぎます。";
        }

        // "C:a.x" means a folder that depends on the program that asks; a colon elsewhere means a hidden part of a file.
        var isOnDrive = written.Length > 2 && char.IsAsciiLetter(written[0]) && written[1] == ':' && written[2] is '\\' or '/';
        if (written.AsSpan(isOnDrive ? 2 : 0).ContainsAny(OddCharacters))
        {
            return "ファイル名に使えない文字があります。";
        }

        return written.Split(['\\', '/']).Any(IsDevice) ? "ファイルではなく、機器の名前です。" : null;
    }

    /// <summary>Windows takes some names for devices in every folder, also with an extension or spaces behind them.</summary>
    private static bool IsDevice(string part)
    {
        var dot = part.IndexOf('.');
        var name = (dot < 0 ? part : part[..dot]).Trim(' ').ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$"
            || (name.Length == 4 && name[..3] is "COM" or "LPT" && name[3] is (>= '0' and <= '9') or '¹' or '²' or '³');
    }
}
