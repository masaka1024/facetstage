using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>What a sound does with the mouth: one of the five vowels, or ん.</summary>
public enum Mouth { A, I, U, E, O, N }

/// <param name="Document">The same project when no key was set.</param>
/// <param name="Missing">The expressions that the song needs and the model does not have. What needs one of them was left out.</param>
public sealed record LipResult(PmmDocument Document, ImmutableArray<string> Missing)
{
    /// <summary>Whether the model has at least one of the expressions that the song needs. Its keys can be there already: then this is true, and the project the same.</summary>
    public bool CanMove { get; init; }
}

/// <summary>
/// The expressions of the mouth follow a song: vsqによるリップシンク and リップフレーム時間シフト. Confirmed by the recordings of "lips", unless something else is said. Two things are not as in MMD, on
/// purpose (残りの働き.md, chapter 10): the changes of the tempo count from where the song has them, and ふぃ has a mouth like every other sound.
/// </summary>
public static class LipSync
{
    /// <summary>So many frames the mouth takes to open before a note, and to close at its end.</summary>
    private const int Opening = 2;

    /// <summary>MMD's names of the expressions, in the order in which they are told.</summary>
    private static readonly string[] Shapes = ["あ", "い", "う", "お"];

    /// <summary>Which mouth a note has.</summary>
    /// <param name="phonetic">The signs of VOCALOID2. Of several vowels the last one counts, which is ASSUMED: no note of the recordings has two.</param>
    /// <param name="lyric">Means nothing, as in MMD: "あ" that is sung as "i" is an い.</param>
    /// <returns>Null for breath, silence, and what is no sound of Japanese.</returns>
    public static Mouth? MouthOf(string phonetic, string lyric)
    {
        Mouth? found = null;
        foreach (var part in phonetic.AsSpan().Split(' '))
        {
            // Consonants stand before a vowel, so these alone, or behind one, are ん.
            found = phonetic.AsSpan()[part] switch
            {
                "a" => Mouth.A,
                "i" => Mouth.I,
                "M" => Mouth.U,
                "e" => Mouth.E,
                "o" => Mouth.O,
                "n" or "m" or "N" or "N\\" or "N'" or "J" => found ?? Mouth.N,
                _ => found,
            };
        }

        return found;
    }

    /// <summary>All that a song can need, for the user.</summary>
    public static ImmutableArray<string> Expressions => [.. Shapes];

    /// <summary>Whether anybody opens the mouth in it.</summary>
    public static bool IsSung(VsqTrack track) => track.Notes.Any(note => MouthOf(note.Phonetic, note.Lyric) is { } mouth && !ShapesOf(mouth).IsEmpty);

    /// <summary>Whether a model has at least one of the expressions for it.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static bool HasMouth(PmmDocument document, int place) => PlacesOf(document.Models[place]).Any(shape => shape is not null);

    /// <summary>
    /// Sets the keys for a song, and goes to the end of its last note. Other keys stay; those on the same frame are replaced. MMD refuses a model without う or あ; here only what is missing is
    /// left out. ASSUMED: that no key comes before the first frame, which no song in MMD can have, as its first measures count too.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <param name="firstFrame">Where the file of the song begins, with the measures before the song. In MMD that is always 0, wherever the user stands.</param>
    /// <exception cref="EditException">A key would come behind the last frame that there can be. Nothing was changed.</exception>
    public static LipResult Apply(PmmDocument document, int place, VsqTrack track, int firstFrame)
    {
        var places = PlacesOf(document.Models[place]);
        var isMissing = new bool[Shapes.Length];
        var keys = new Dictionary<int, Dictionary<int, float>>();
        var last = 0L;
        foreach (var note in track.Notes)
        {
            var (start, end) = FramesOf(note);
            (start, end) = (start + firstFrame, end + firstFrame);
            last = Math.Max(last, end);
            foreach (var (shape, weight) in MouthOf(note.Phonetic, note.Lyric) is { } mouth ? ShapesOf(mouth) : [])
            {
                if (places[shape] is not { } morph)
                {
                    isMissing[shape] = true;
                    continue;
                }

                if (end > KeyEdits.LastFrame)
                {
                    throw new EditException(Speech.Say($"この歌の音が、フレーム {KeyEdits.LastFrame:N0} より後まであります。何も変えませんでした。", $"The song goes on after frame {KeyEdits.LastFrame:N0}. Nothing was changed."));
                }

                // Of two on one frame the later one stays: a short note is still open where it should begin to close.
                var its = keys.TryGetValue(morph, out var set) ? set : keys[morph] = [];
                Set(its, start - Opening, 0);
                Set(its, start, weight);
                Set(its, end - Opening, weight);
                Set(its, end, 0);
            }
        }

        // As after registering just the new ones are selected (second_song).
        var before = KeySelection.None(document);
        var after = MorphEdits.SetKeys(before, place, keys);
        return new LipResult(ReferenceEquals(after, before) ? document : new NowValues(after).At((int)Math.Clamp(last, 0, KeyEdits.LastFrame)), [.. Shapes.Where((_, shape) => isMissing[shape])])
        {
            CanMove = keys.Count > 0,
        };

        static void Set(Dictionary<int, float> keys, long frame, float weight)
        {
            if (frame >= 0)
            {
                keys[(int)frame] = weight;
            }
        }
    }

    /// <summary>Whether <see cref="Shift"/> can move anything.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static bool CanShift(PmmDocument document, int place) => MorphEdits.OfPart(document.Models[place], MorphEdits.Lips).Any(morph => document.Models[place].Morphs[morph].Length > 1);

    /// <summary>
    /// リップフレーム時間シフト: moves all keys of all expressions of the mouth, also of those that belong to no sound, but not the first one of each. What comes before the first frame is gone.
    /// What was changed without a key is lost. ASSUMED: that a key which comes just to the first frame takes the place of that one, as when frames are removed.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <param name="frames">To the left when negative.</param>
    /// <returns>The same project when there is no key to move.</returns>
    /// <exception cref="EditException">A key would come behind the last frame that there can be. Nothing was changed.</exception>
    public static PmmDocument Shift(PmmDocument document, int place, int frames) =>
        KeyBatches.Shift(document, MorphEdits.OfPart(document.Models[place], MorphEdits.Lips).Select(morph => new TrackRef(TrackKind.Morph, place, morph)), frames);

    /// <summary>
    /// MMD computes all of this with single precision and cuts off, so that now and then a note begins a frame early or late: with more precision several notes of sounds, lengths and gaps would be a frame
    /// away from where MMD has them.
    /// </summary>
    private static (long Start, long End) FramesOf(VsqNote note)
    {
        var start = (float)note.Start;
        var end = start + (float)(note.End - note.Start);
        return ((long)(start * 30f), (long)(end * 30f));
    }

    /// <summary>Which of <see cref="Shapes"/>, and how much of each. え and ん of a model are not used, and neither is anything for the strength of a note.</summary>
    private static ImmutableArray<(int Shape, float Weight)> ShapesOf(Mouth mouth) => mouth switch
    {
        Mouth.A => [(0, 0.7f)],
        Mouth.I => [(1, 0.6f)],
        Mouth.U => [(2, 1)],
        Mouth.E => [(0, 0.5f), (1, 0.3f)],
        Mouth.O => [(3, 1)],
        _ => [],
    };

    /// <summary>For each of <see cref="Shapes"/> its position in <see cref="PmmModel.MorphNames"/>, or null.</summary>
    private static int?[] PlacesOf(PmmModel model)
    {
        var names = ItemNames.OfMorphs(model);
        return Array.ConvertAll(Shapes, names.First);
    }
}
