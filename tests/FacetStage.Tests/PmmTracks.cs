using System.Buffers.Binary;
using System.Text;

namespace FacetStage.Tests;

/// <summary>
/// Reads the key frames of a PMM by following each key's "next", as PMMの形式.md describes, for both versions of the format. Knows
/// nothing of the writer in tools/motions; whether it reads rightly shows on the samples that MMD itself saved.
/// </summary>
internal sealed class PmmTracks
{
    private readonly byte[] _file;
    private int _at;

    private PmmTracks(byte[] file) => _file = file;

    /// <summary>For each track, such as "0 bone 12" or "camera 0", the frames of its keys.</summary>
    public Dictionary<string, int[]> Tracks { get; } = [];

    /// <param name="counts">Bones, morphs and IK bones of a model file; the old format does not contain them.</param>
    public static Dictionary<string, int[]> Read(byte[] file, Func<string, (int Bones, int Morphs, int Ik)> counts)
    {
        var reader = new PmmTracks(file);
        reader.ReadAll(Encoding.ASCII.GetString(file, 0, 24) == "Polygon Movie maker 0002", counts);
        return reader.Tracks;
    }

    private void ReadAll(bool isNew, Func<string, (int Bones, int Morphs, int Ik)> counts)
    {
        _at = 30 + 12 + 4 + (isNew ? 7 : 6) + 1;
        var models = Byte();
        _at += isNew ? 0 : 20 * models;
        for (var i = 0; i < models; i++)
        {
            ReadModel(i, isNew, counts);
        }

        Keys("camera", 1, 4 + 24 + (isNew ? 8 : 0) + 24 + 1 + 4 + 1);
        _at += 37;
        Keys("light", 1, 24 + 1);
        if (!isNew)
        {
            return;
        }

        _at += 24 + 1 + 4;
        var accessories = Byte();
        _at += 100 * accessories;
        for (var i = 0; i < accessories; i++)
        {
            _at += 1 + 100 + 256 + 1;
            Keys($"{i} accessory", 1, 39);
            _at += 39;
        }

        _at += 16 + 4 + 8 + 257 + 12 + 260 + 12 + 257 + 3 + 16 + 2 + 21;
        Keys("gravity", 1, 1 + 4 + 16 + 1);
        _at += 1 + 4;
        Keys("shadow", 1, 1 + 4 + 1);
    }

    private void ReadModel(int index, bool isNew, Func<string, (int Bones, int Morphs, int Ik)> counts)
    {
        _at++;
        int bones, morphs, ik, parents = 0;
        if (isNew)
        {
            Text();
            Text();
            _at += 256 + 1;
            bones = Texts();
            morphs = Texts();
            ik = Int();
            _at += 4 * ik;
            parents = Int();
            _at += 4 * parents;
        }
        else
        {
            _at += 20;
            var path = _file.AsSpan(_at, 256);
            path = path[..path.IndexOf((byte)0)];
            (bones, morphs, ik) = counts(Encoding.GetEncoding(932).GetString(path));
            _at += 256;
        }

        _at += 1 + 1 + 4 + 16;
        var rows = Byte();
        _at += rows + 8;
        Keys($"{index} bone", bones, 16 + 28 + (isNew ? 2 : 1));
        Keys($"{index} morph", morphs, 4 + 1);
        Keys($"{index} display", 1, 1 + ik + (8 * parents) + 1);
        _at += (bones * (isNew ? 31 : 34)) + (4 * morphs) + ik + (16 * parents) + (isNew ? 7 : 0);
    }

    /// <summary>The first keys of all tracks, then a count and the others with their numbers.</summary>
    private void Keys(string name, int tracks, int rest)
    {
        var keys = new Dictionary<int, (int Frame, int Previous, int Next)>();
        for (var i = 0; i < tracks; i++)
        {
            keys.Add(i, Key(rest));
        }

        for (var left = Int(); left > 0; left--)
        {
            keys.Add(Int(), Key(rest));
        }

        var reached = 0;
        for (var i = 0; i < tracks; i++)
        {
            var frames = new List<int> { keys[i].Frame };
            for (int at = i, next = keys[i].Next; next != 0; (at, next) = (next, keys[next].Next))
            {
                if (keys[next].Previous != at || keys[next].Frame <= keys[at].Frame)
                {
                    throw new FormatException($"{name} {i}: キー {at} と {next} がつながっていません。");
                }

                frames.Add(keys[next].Frame);
            }

            reached += frames.Count;
            Tracks.Add($"{name} {i}", [.. frames]);
        }

        if (reached != keys.Count)
        {
            throw new FormatException($"{name}: {keys.Count - reached} 個のキーに届きません。");
        }
    }

    private (int, int, int) Key(int rest)
    {
        var key = (Int(), Int(), Int());
        _at += rest;
        return key;
    }

    private int Byte() => _file[_at++];

    private int Int()
    {
        _at += 4;
        return BinaryPrimitives.ReadInt32LittleEndian(_file.AsSpan(_at - 4));
    }

    private void Text() => _at += 1 + _file[_at];

    private int Texts()
    {
        var count = Int();
        for (var i = 0; i < count; i++)
        {
            Text();
        }

        return count;
    }
}
