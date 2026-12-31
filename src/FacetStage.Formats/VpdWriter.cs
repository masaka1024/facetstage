using System.Globalization;
using System.Text;

namespace FacetStage.Formats;

/// <summary>Writes a VPD pose, byte for byte as MMD 9.32 does (recording vpd). Those that come with MMD are older: there the last comment has "Quatanion".</summary>
public static class VpdWriter
{
    /// <exception cref="WriteException">A name or a number cannot be written. Then nothing was written to the stream.</exception>
    public static void Write(Stream stream, VpdData data)
    {
        WriteException.Items(data.Bones, "ポーズのボーン");
        WriteException.Items(data.Morphs, "ポーズのモーフ");
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{VpdReader.Header}\r\n\r\n{FileLine(data.ModelFile)}\r\n");
        text.Append(CultureInfo.InvariantCulture, $"{data.Bones.Length};\t\t\t\t// 総ポーズボーン数\r\n\r\n");
        foreach (var (i, bone) in data.Bones.Index())
        {
            var (move, turn) = (bone.Move, bone.Turn);
            text.Append(CultureInfo.InvariantCulture, $"Bone{i}{{{Line(bone.Name, "ボーン")}\r\n");
            text.Append(CultureInfo.InvariantCulture, $"  {Number(move.X, bone.Name)},{Number(move.Y, bone.Name)},{Number(move.Z, bone.Name)};\t\t\t\t// trans x,y,z\r\n");
            text.Append(CultureInfo.InvariantCulture, $"  {Number(turn.X, bone.Name)},{Number(turn.Y, bone.Name)},{Number(turn.Z, bone.Name)},{Number(turn.W, bone.Name)};\t\t// Quaternion x,y,z,w\r\n");
            text.Append("}\r\n\r\n");
        }

        foreach (var (i, morph) in data.Morphs.Index())
        {
            text.Append(Morph(i, Line(morph.Name, "モーフ"), Number(morph.Weight, morph.Name)));
        }

        stream.Write(Cp932.BytesToWrite(text.ToString(), "ポーズ"));
    }

    private static string FileLine(string file)
    {
        const string what = "モデルのファイル名";
        var line = $"{Line(file, what)};\t\t// 親ファイル名";
        return VpdReader.FileName(line) == file ? line : throw new WriteException($"{what}「{file}」に「;」と「//」が続いているため、VPDに書けません。名前を変えてください。");
    }

    /// <summary>
    /// MMD 9.32 writes no morphs and passes over them when reading (recording vpd), and this program saves poses without them too. The form is the one that Blender's mmd_tools writes;
    /// MikuMikuMoving is said to have introduced it.
    /// </summary>
    private static string Morph(int index, string name, string weight) => $"Morph{index}{{{name}\r\n  {weight};\t\t\t\t// weight\r\n}}\r\n\r\n";

    private static string Number(float value, string name) =>
        float.IsFinite(value) ? value.ToString("F6", CultureInfo.InvariantCulture) : throw new WriteException($"「{name}」に、数として正しくない値があります。");

    private static string Line(string text, string what)
    {
        Cp932.BytesToWrite(text, what);
        return text.AsSpan().IndexOfAny('\r', '\n', '\0') < 0 ? text : throw new WriteException($"{what}「{text}」に改行があるため、VPDに書けません。名前を変えてください。");
    }
}
