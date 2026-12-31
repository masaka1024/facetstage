using System.ComponentModel;
using System.Text.RegularExpressions;

namespace FacetStage.Formats;

/// <summary>Why a file cannot be read, for warnings: .NET says it in English. The errors themselves keep that text for whoever looks for a cause.</summary>
public static partial class FileProblem
{
    private const string TryAgain = "もう一度開いてください。";

    /// <summary>What is wrong and, where possible, what to do. The sentence before it names the file.</summary>
    public static string Reason(Exception error)
    {
        if (!IsEnglish(error.Message))
        {
            // Our own sentences can have one of .NET within them.
            return error.InnerException is { Message.Length: > 0 } inner && IsEnglish(inner.Message) ? error.Message.Replace(inner.Message, Reason(inner)) : error.Message;
        }

        return error switch
        {
            FileNotFoundException or DirectoryNotFoundException => "ファイルがなくなっています。元の場所に戻してから、" + TryAgain,
            PathTooLongException => TooLong,
            EndOfStreamException => "ファイルが途中で切れています。コピーし直すか、手に入れ直してください。",
            UnauthorizedAccessException => "読む権限がありません。ファイルのプロパティの「セキュリティ」を確かめてください。",
            IOException => OfWindows(error.HResult),
            OutOfMemoryException => "大きすぎて、メモリーに入りません。",
            _ => "中身が壊れているか、対応していない形式です。",
        };
    }

    /// <summary>Whether a text is one of .NET and not of this program. The names of files in it do not count.</summary>
    public static bool IsEnglish(string text) => Quoted().Replace(text, "").All(char.IsAscii);

    private const string TooLong = "ファイルの場所と名前が長すぎます。浅いフォルダーへ移すか、名前を短くしてください。";

    private static string OfWindows(int result)
    {
        const int FromWindows = unchecked((int)0x80070000);
        if ((result & 0xFFFF0000) != (FromWindows & 0xFFFF0000))
        {
            return "Windowsが読み取りに失敗しました。" + TryAgain;
        }

        var code = result & 0xFFFF;
        switch (code)
        {
            // Sharing and lock violation.
            case 32 or 33:
                return "別のプログラムが使用中です。そのプログラムを閉じてから、" + TryAgain;

            // No such drive, not ready, and the ways in which a server or a device can be gone.
            case 15 or 21 or 51 or 53 or 54 or 55 or 59 or 64 or 67 or 121 or 433 or 1167 or 1231:
                return "ドライブやネットワークにつながりません。つながっていることを確かめてから、" + TryAgain;

            // Checksum, device error, damaged file, damaged disk.
            case 23 or 1117 or 1392 or 1393:
                return "ディスクから読み取れません。ディスクかファイルが壊れているおそれがあります。";
            case 206:
                return TooLong;
        }

        // Anything else is what Windows calls it, if that is in the language of the user.
        var text = new Win32Exception(code).Message;
        return IsEnglish(text) ? $"Windowsが読み取りに失敗しました（番号 {code}）。" : text;
    }

    [GeneratedRegex("'(.*)'", RegexOptions.Singleline)]
    private static partial Regex Quoted();
}
