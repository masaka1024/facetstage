using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>The same as <see cref="PmdPatch"/> for a PMX, which stays one: MMD cannot save such a model at all, and stops (extend).</summary>
public static class PmxPatch
{
    /// <inheritdoc cref="PmdPatch.Write"/>
    public static byte[] Write(ReadOnlySpan<byte> original, ModelDraft draft)
    {
        var (bytes, places) = (original.ToArray(), new PmxPlaces());
        var model = PmxReader.Read(new MemoryStream(bytes), places);
        var splices = new Splices();
        if (draft.Names is { } names)
        {
            names.Check(model);
            Rename(places.Names, [names.Model, names.Comment], [model.NameEnglish, model.CommentEnglish]);
            Rename(places.Bones, names.Bones, [.. model.Bones.Select(b => b.NameEnglish)]);
            Rename(places.Morphs, names.Morphs, [.. model.Morphs.Select(m => m.NameEnglish)]);
            Rename([.. places.Frames.Where((_, i) => !model.DisplayFrames[i].Special)], names.Frames, [.. EnglishNames.FramesOf(model).Select(f => f.NameEnglish)]);
        }

        if (draft.Toons is { } toons)
        {
            ModelToons.Check(toons);
            PutToons(toons);
        }

        return splices.Apply(original);

        void Rename(List<PmxPlace> at, ImmutableArray<string> now, ImmutableArray<string> was)
        {
            for (var i = 0; i < at.Count; i++)
            {
                if (now[i] != was[i])
                {
                    splices.Replace(at[i].Start, at[i].Length, Text(now[i]));
                }
            }
        }

        void PutToons(ImmutableArray<string> toons)
        {
            var (was, numbers) = (ModelToons.Of(model), ModelToons.NumberOfMaterials(model));
            var added = new List<string>();
            foreach (var (material, number) in numbers.Index().Where(n => n.Item >= 0 && toons[n.Item] != was[n.Item]))
            {
                var shared = ModelToons.SharedOf(toons[number]);
                splices.Replace(places.Toons[material].Start, places.Toons[material].Length,
                    shared >= 0 ? [1, (byte)shared] : [0, .. Number(toons[number].Length > 0 ? IndexOf(toons[number]) : -1, places.TextureSize, "テクスチャ")]);
            }

            if (added.Count > 0)
            {
                splices.Replace(places.Textures.Start, sizeof(int), BitConverter.GetBytes(model.Textures.Length + added.Count));
                splices.Replace(places.Textures.Start + places.Textures.Length, 0, [.. added.SelectMany(Text)]);
            }

            int IndexOf(string name)
            {
                var index = Array.FindIndex(model.Textures, t => ModelToons.AreSame(t, name));
                if (index >= 0)
                {
                    return index;
                }

                index = added.FindIndex(t => ModelToons.AreSame(t, name));
                if (index < 0)
                {
                    index = added.Count;
                    added.Add(name);
                }

                return model.Textures.Length + index;
            }
        }

        byte[] Text(string text)
        {
            var written = places.Encoding.GetBytes(text);
            return [.. BitConverter.GetBytes(written.Length), .. written];
        }
    }

    /// <summary>Whether a number of so many bytes can be this one.</summary>
    internal static bool Fits(int index, int size) => size switch { 1 => index <= sbyte.MaxValue, 2 => index <= short.MaxValue, _ => true };

    private static byte[] Number(int index, int size, string what) => Fits(index, size) ? BitConverter.GetBytes(index)[..size]
        : throw new WriteException(TooMany(size, what));

    internal static string TooMany(int size, string what) => $"このモデルには、これ以上{what}を足せません（モデルのファイルでは、{(size == 1 ? sbyte.MaxValue : short.MaxValue) + 1}個までです）。";
}
