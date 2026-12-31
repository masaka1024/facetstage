using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// Reads VPD poses, a text in Shift_JIS. As in other programs the count of the bones is not looked at: files edited by hand often
/// have a wrong one.
/// </summary>
public static class VpdReader
{
    internal const string Header = "Vocaloid Pose Data file";

    private const int MaxSize = 16 * 1024 * 1024;

    /// <exception cref="FormatException">This is not a VPD, or it is damaged.</exception>
    public static VpdData Read(Stream stream)
    {
        var lines = Cp932.Encoding.GetString(ByteReader.ReadAll(stream, "VPD", MaxSize)).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.AsSpan().Trim(" \t").Length > 0).ToArray();
        if (lines.Length == 0 || !lines[0].StartsWith(Header, StringComparison.Ordinal))
        {
            throw new FormatException("VPD: VPDファイルではありません。");
        }

        var at = 1;
        var modelFile = at < lines.Length && IsFileName(lines, at) ? FileName(lines[at++]) : "";
        var bones = ImmutableArray.CreateBuilder<VpdBone>();
        var morphs = ImmutableArray.CreateBuilder<VpdMorph>();
        while (at < lines.Length)
        {
            var line = lines[at++];
            if (IsStart(line, "Bone"))
            {
                var (move, turn) = (Numbers(3), Numbers(4));
                bones.Add(new VpdBone(Name(line), new Vector3(move), new Quaternion(turn[0], turn[1], turn[2], turn[3])));
            }
            else if (IsStart(line, "Morph"))
            {
                morphs.Add(new VpdMorph(Name(line), Numbers(1)[0]));
            }
        }

        return new VpdData(modelFile, bones.ToImmutable(), morphs.ToImmutable());

        float[] Numbers(int count)
        {
            var text = at < lines.Length ? lines[at++] : "";
            var parts = Value(text).Split(',');
            var numbers = new float[count];
            for (var i = 0; i < count; i++)
            {
                if (parts.Length != count || !float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]) || !float.IsFinite(numbers[i]))
                {
                    throw new FormatException(text.Length == 0 ? "VPD: データが途中で終わっています。" : $"VPD: 「{(text.Length > 200 ? text[..200] + "…" : text)}」を読めません。");
                }
            }

            return numbers;
        }
    }

    /// <summary>
    /// The first line has the file of the model, also when that looks like a bone or morph: then the count of bones stands below it, and
    /// below a bone its place. Below a morph there is one number too, but the next line closes it.
    /// </summary>
    private static bool IsFileName(string[] lines, int at)
    {
        var isCount = at + 1 < lines.Length && int.TryParse(Value(lines[at + 1]), NumberStyles.AllowLeadingWhite, CultureInfo.InvariantCulture, out _);
        return IsStart(lines[at], "Bone") ? isCount
            : !IsStart(lines[at], "Morph") || (isCount && !(at + 2 < lines.Length && lines[at + 2].Trim() == "}"));
    }

    /// <summary>As it stands before the first semicolon that ends the line or has a comment behind it.</summary>
    internal static string FileName(string line)
    {
        for (var end = line.IndexOf(';'); end >= 0; end = line.IndexOf(';', end + 1))
        {
            var rest = line.AsSpan(end + 1).Trim(" \t");
            if (rest.IsEmpty || rest.StartsWith("//"))
            {
                return line[..end];
            }
        }

        return Value(line);
    }

    /// <summary>"Bone12{name".</summary>
    private static bool IsStart(string line, string kind) =>
        (line = line.TrimStart(' ', '\t')).StartsWith(kind, StringComparison.Ordinal) && line.IndexOf('{') is > 0 and var brace && line.AsSpan(kind.Length, brace - kind.Length).Trim().IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>As it stands: a space at an end belongs to it.</summary>
    private static string Name(string line) => line[(line.IndexOf('{') + 1)..];

    /// <summary>What stands before the semicolon and the comment.</summary>
    private static string Value(string line)
    {
        var comment = line.IndexOf("//", StringComparison.Ordinal);
        var value = (comment < 0 ? line : line[..comment]).TrimEnd();
        return value.EndsWith(';') ? value[..^1].TrimEnd() : value;
    }
}
