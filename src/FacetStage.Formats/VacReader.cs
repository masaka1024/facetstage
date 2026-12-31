using System.Globalization;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>MMD's small text file for an accessory with its place on a model.</summary>
/// <param name="File">The .x file, from the folder of the .vac.</param>
/// <param name="Turn">Radians.</param>
/// <param name="Bone">The bone it hangs on; empty for none.</param>
public sealed record VacData(string Name, string File, float Size, Vector3 Position, Vector3 Turn, string Bone);

/// <summary>
/// Line by line: name, .x file, size, position, turn, bone. Everything after these is a comment (one bundled file has a seventh
/// line "0" whose meaning is unknown). What is missing or no number takes the value of a new accessory.
/// </summary>
public static class VacReader
{
    private const int MaxSize = 1024 * 1024;

    /// <exception cref="FormatException">It names no .x file.</exception>
    public static VacData Read(Stream stream)
    {
        var text = Cp932.Encoding.GetString(ByteReader.ReadAll(stream, "VAC", MaxSize));
        var lines = text.Split('\n', 7).Select(line => line.Trim()).ToArray();
        string Line(int index) => index < lines.Length ? lines[index] : "";
        if (Line(1).Length == 0)
        {
            throw new FormatException("VAC: 2行目にアクセサリのファイル名がありません。");
        }

        return new VacData(Line(0), Line(1), Number(Line(2)) ?? 1, Vector(Line(3)), Vector(Line(4)), Line(5));
    }

    private static Vector3 Vector(string line)
    {
        var parts = line.Split(',', 4);
        return parts.Length >= 3 && Number(parts[0]) is { } x && Number(parts[1]) is { } y && Number(parts[2]) is { } z ? new Vector3(x, y, z) : Vector3.Zero;
    }

    private static float? Number(string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value) ? value : null;
}
