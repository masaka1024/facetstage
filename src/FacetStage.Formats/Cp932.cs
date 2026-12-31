using System.Text;

namespace FacetStage.Formats;

/// <summary>Shift_JIS as Windows uses it; MMD's older formats are written in it.</summary>
internal static class Cp932
{
    public static Encoding Encoding { get; } = Create();

    private static Encoding Create()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932);
    }

    private static readonly Encoding Strict = Encoding.GetEncoding(932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    /// <summary>Each character that does not exist in Shift_JIS becomes "?", also one that is only like another.</summary>
    public static Encoding Replacing { get; } = Encoding.GetEncoding(932, new EncoderReplacementFallback("?"), Encoding.DecoderFallback);

    /// <param name="what">What the text is, for the user.</param>
    /// <exception cref="WriteException">A character does not exist in Shift_JIS.</exception>
    public static byte[] BytesToWrite(string text, string what) => BytesToWrite(text, (what, null));

    /// <param name="what">The English one is null when what it is for speaks Japanese alone.</param>
    internal static byte[] BytesToWrite(string text, (string Japanese, string? English) what)
    {
        try
        {
            return Strict.GetBytes(text);
        }
        catch (EncoderFallbackException error)
        {
            var letter = error.CharUnknownHigh != 0 ? $"{error.CharUnknownHigh}{error.CharUnknownLow}" : $"{error.CharUnknown}";
            var japanese = $"{what.Japanese}「{text}」には、MMDのファイルに書けない文字「{letter}」があります。名前を変えてください。";
            throw new WriteException(what.English is null ? japanese : Notice.Of(japanese, $"{what.English}\"{text}\" has the letter \"{letter}\", which cannot be written into a file of MMD. Please change the name."));
        }
    }

    /// <summary>Decodes a fixed-width field that ends at its first zero byte.</summary>
    public static string FixedString(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.GetString(end < 0 ? bytes : bytes[..end]);
    }

    /// <summary>Decodes text that may have been cut in the middle of a character, without that half.</summary>
    public static string CutString(ReadOnlySpan<byte> bytes) => Encoding.GetString(bytes[..WholeLength(bytes)]);

    /// <summary>The beginning of a text that has room in so many bytes.</summary>
    public static string Cut(string text, int most)
    {
        if (text.Length * 2 <= most)
        {
            return text;
        }

        var bytes = Encoding.GetBytes(text);
        return bytes.Length <= most ? text : CutString(bytes.AsSpan(0, most));
    }

    /// <summary>How many bytes there are without half a character at the end.</summary>
    public static int WholeLength(ReadOnlySpan<byte> bytes)
    {
        var length = 0;
        while (length < bytes.Length)
        {
            var next = length + (bytes[length] is (>= 0x81 and <= 0x9F) or (>= 0xE0 and <= 0xFC) ? 2 : 1);
            if (next > bytes.Length)
            {
                break;
            }

            length = next;
        }

        return length;
    }
}
