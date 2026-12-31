using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// Writes a VMD ("Vocaloid Motion Data 0002") with all its parts. The keys of all bones stand together in the order of the frames,
/// and so do those of all morphs. Names that are too long for their fields are cut, see <see cref="VmdName.ToWrite"/>; bones that have the
/// same name then stand in the file as one.
/// </summary>
public static class VmdWriter
{
    private const int ModelNameSize = 20;

    /// <summary>How many bytes a file with so many keys has. More than <see cref="VmdReader.MaxSize"/> nobody can read here.</summary>
    /// <param name="ik">In all keys of <paramref name="display"/> together.</param>
    public static long SizeOf(long bones, long morphs, long camera, long light, long selfShadow, long display, long ik) =>
        30 + ModelNameSize + (6 * sizeof(int)) + (bones * 111) + (morphs * 23) + (camera * 61) + (light * 28) + (selfShadow * 9) + (display * 9) + (ik * (VmdName.IkSize + 1));

    /// <exception cref="WriteException">Something does not fit into the format. Then nothing was written to the stream.</exception>
    public static void Write(Stream stream, VmdData data)
    {
        var memory = new MemoryStream();
        using var w = new BinaryWriter(memory);
        Field(w, "Vocaloid Motion Data 0002"u8, 30);
        Name(w, VmdName.Cut(Cp932.BytesToWrite(data.ModelName, "モデルの名前"), ModelNameSize), ModelNameSize);
        Tracks(w, WriteException.Items(data.Bones, "ボーンのキー"), (name, key) =>
        {
            Vector(w, key.Move);
            Number(w, key.Turn.X);
            Number(w, key.Turn.Y);
            Number(w, key.Turn.Z);
            Number(w, key.Turn.W);
            Curves(w, key.Interpolation, 64, $"ボーン「{name}」のフレーム {key.Frame}");
        });
        Tracks(w, WriteException.Items(data.Morphs, "モーフのキー"), (_, key) => Number(w, key.Weight));
        Keys(w, WriteException.Items(data.Camera, "カメラのキー"), key =>
        {
            Number(w, key.Distance);
            Vector(w, key.Position);
            Vector(w, key.Angle);
            Curves(w, key.Interpolation, 24, $"カメラのフレーム {key.Frame}");
            w.Write(key.ViewAngle);
            w.Write(key.IsPerspectiveOff);
        });
        Keys(w, WriteException.Items(data.Light, "照明のキー"), key =>
        {
            Vector(w, key.Color);
            Vector(w, key.Direction);
        });
        Keys(w, WriteException.Items(data.SelfShadow, "セルフシャドウのキー"), key =>
        {
            w.Write(key.Mode is >= 0 and <= 255 ? (byte)key.Mode : throw new WriteException($"セルフシャドウのモード {key.Mode} は書けません。"));
            Number(w, key.Distance);
        });
        Keys(w, WriteException.Items(data.Display, "表示とIKのキー"), key =>
        {
            w.Write(key.IsVisible);
            w.Write(WriteException.Items(key.Ik, $"表示とIKのフレーム {key.Frame}: IKの旗").Length);
            foreach (var ik in key.Ik)
            {
                Name(w, ik.Bone, VmdName.IkSize);
                w.Write(ik.IsOn);
            }
        });
        w.Flush();
        memory.WriteTo(stream);
    }

    private static void Tracks<T>(BinaryWriter w, ImmutableArray<VmdTrack<T>> tracks, Action<string, T> write) where T : VmdKey
    {
        var keys = tracks.SelectMany(t => WriteException.Items(t.Keys, $"「{t.Name.Text}」のキー").Select(k => (t.Name, Key: k))).OrderBy(k => k.Key.Frame).ToList();
        w.Write(keys.Count);
        foreach (var (name, key) in keys)
        {
            Name(w, name, VmdName.TrackSize);
            Frame(w, key);
            write(name.Text, key);
        }
    }

    private static void Keys<T>(BinaryWriter w, ImmutableArray<T> keys, Action<T> write) where T : VmdKey
    {
        w.Write(keys.Length);
        foreach (var key in keys.OrderBy(k => k.Frame))
        {
            Frame(w, key);
            write(key);
        }
    }

    private static void Frame(BinaryWriter w, VmdKey key) => w.Write(key.Frame >= 0 ? key.Frame : throw new WriteException($"フレーム番号 {key.Frame} は書けません。"));

    /// <summary>The bytes that the name has. One that fits can end within a character: so it stood in the file that it is from.</summary>
    private static void Name(BinaryWriter w, VmdName name, int size)
    {
        if (name.FieldSize != size)
        {
            throw new ArgumentException($"The name is for a field of {name.FieldSize} bytes, not of {size}.", nameof(name));
        }

        Field(w, System.Text.Encoding.Latin1.GetBytes(VmdName.Cut(System.Text.Encoding.Latin1.GetBytes(name.Key), size).Key), size);
    }

    private static void Field(BinaryWriter w, ReadOnlySpan<byte> bytes, int size)
    {
        w.Write(bytes);
        w.Write(new byte[size - bytes.Length]);
    }

    private static void Curves(BinaryWriter w, ImmutableArray<byte> bytes, int size, string where) =>
        w.Write(WriteException.Items(bytes, $"{where}: 補間曲線").Length == size
            ? bytes.AsSpan() : throw new WriteException($"{where}: 補間曲線が {bytes.Length} バイトあります。{size} バイトでなければいけません。"));

    private static void Vector(BinaryWriter w, Vector3 v)
    {
        Number(w, v.X);
        Number(w, v.Y);
        Number(w, v.Z);
    }

    private static void Number(BinaryWriter w, float value) =>
        w.Write(float.IsFinite(value) ? value : throw new WriteException("モーションに、数として正しくない値があります。"));
}
