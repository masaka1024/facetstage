using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>
/// A PMD with changes. Only what was changed gets other bytes, so that the new file has all that the old one has, also what this program does not know. MMD writes the whole file anew and loses something
/// by it (extend).
/// </summary>
public static class PmdPatch
{
    /// <param name="original">The whole file for which the changes were made.</param>
    /// <returns>The new file; the same bytes when nothing is changed.</returns>
    /// <exception cref="WriteException">Something cannot be written, for the user.</exception>
    /// <exception cref="FormatException">It is no PMD.</exception>
    public static byte[] Write(ReadOnlySpan<byte> original, ModelDraft draft)
    {
        var (bytes, places) = (original.ToArray(), new PmdPlaces());
        var model = PmdReader.Read(new MemoryStream(bytes), places);
        var splices = new Splices();

        // The parts at the end stand one behind the other, and an old file ends before any of them. One can only be there with those before it. Nothing here touches the bodies and joints behind them.
        var hasEnglish = places.English >= 0;
        if (draft.Names is { } names && !names.Equals(EnglishNames.Of(model)))
        {
            names.Check(model);
            if (model.HasEnglish)
            {
                foreach (var (at, text, was, size, what, _) in Fields(names, model, places))
                {
                    if (text != was)
                    {
                        splices.Replace(at, size, Field(text, size, what));
                    }
                }
            }
            else
            {
                // A name that is still the Japanese one gets the very bytes that this has.
                byte[] all = [1, .. Fields(names, model, places).SelectMany(f => f.Text == f.Was ? Copied(bytes, f.Japanese, f.Size) : Field(f.Text, f.Size, f.What))];
                splices.Replace(hasEnglish ? places.English : bytes.Length, hasEnglish ? 1 : 0, all);
                hasEnglish = true;
            }
        }

        if (draft.Toons is not { } toons || toons.AsSpan().SequenceEqual(model.ToonFiles))
        {
            return splices.Apply(original);
        }

        ModelToons.Check(toons);
        if (!hasEnglish)
        {
            splices.Replace(bytes.Length, 0, [0]);
        }

        if (places.Toons < 0)
        {
            splices.Replace(bytes.Length, 0, [.. toons.SelectMany((name, i) => Toon(name, i))]);
        }
        else
        {
            foreach (var (i, name) in toons.Index().Where(t => t.Item != model.ToonFiles[t.Index]))
            {
                splices.Replace(places.Toons + (i * PmdReader.ToonNameSize), PmdReader.ToonNameSize, Toon(name, i));
            }
        }

        return splices.Apply(original);
    }

    /// <summary>All names in their order in the file.</summary>
    /// <returns>Of each: where it stands when the file has English names, how it is to be, how it is or begins, its size, what it is, and where the Japanese one stands.</returns>
    private static IEnumerable<(int At, string Text, string Was, int Size, string What, int Japanese)> Fields(EnglishNames names, ModelData model, PmdPlaces places)
    {
        var (at, old) = (places.English + 1, EnglishNames.Of(model));
        yield return Next(names.Model, old.Model, PmdReader.NameSize, "モデル名", places.Name);
        yield return Next(names.Comment, old.Comment, PmdReader.CommentSize, "モデル情報", places.Name + PmdReader.NameSize);
        for (var i = 0; i < model.Bones.Length; i++)
        {
            yield return Next(names.Bones[i], old.Bones[i], PmdReader.NameSize, $"ボーン「{model.Bones[i].Name}」の英語名", places.Bones + (i * PmdReader.BoneSize));
        }

        for (var i = 0; i < model.Morphs.Length; i++)
        {
            if (!EnglishNames.IsBase(model, model.Morphs[i]))
            {
                yield return Next(names.Morphs[i], old.Morphs[i], PmdReader.NameSize, $"表情「{model.Morphs[i].Name}」の英語名", places.Morphs[i]);
            }
        }

        foreach (var (i, frame) in EnglishNames.FramesOf(model).Index())
        {
            yield return Next(names.Frames[i], old.Frames[i], PmdReader.FrameNameSize, $"区分「{frame.Name}」の英語名", places.Frames + (i * PmdReader.FrameNameSize));
        }

        (int, string, string, int, string, int) Next(string text, string was, int size, string what, int japanese)
        {
            var here = at;
            at += size;
            return (here, text, was, size, what, japanese);
        }
    }

    /// <summary>A text without what stands behind its end in the file, which is old memory. One without an end gets one.</summary>
    private static byte[] Copied(byte[] file, int start, int size)
    {
        var field = file.AsSpan(start, size);
        var result = new byte[size];
        var end = field.IndexOf((byte)0);
        field[..(end < 0 ? Cp932.WholeLength(field[..^1]) : end)].CopyTo(result);
        return result;
    }

    private static byte[] Toon(string name, int index) => Field(name, PmdReader.ToonNameSize, $"トゥーン{index + 1}");

    /// <summary>Always with a zero at its end, see <see cref="EnglishNameRules.Room"/>.</summary>
    private static byte[] Field(string text, int size, string what)
    {
        var bytes = Cp932.BytesToWrite(text, what);
        if (bytes.Length >= size)
        {
            throw new WriteException($"{what}「{text}」は長すぎます。半角で{size - 1}文字までです。短くしてください。");
        }

        Array.Resize(ref bytes, size);
        return bytes;
    }
}
