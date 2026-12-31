using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <param name="First">The frame from which the first pause counts.</param>
/// <param name="Last">The first blink that begins here or behind it is the last. ASSUMED: when this is the smaller one, the two are exchanged.</param>
/// <param name="Seed">With the same number chance is the same: it belongs to the edit, and not to the moment.</param>
public sealed record BlinkOptions(int First, int Last, int Seed);

/// <summary>まばたきランダム登録. The form of a blink is that of the recordings of "blink", and so is how far they are apart; MMD's own chance nobody knows.</summary>
public static class Blink
{
    /// <summary>The only expression that gets keys.</summary>
    private const string Name = "まばたき";

    /// <summary>
    /// How the pauses of the recordings can come about: a number below <see cref="Longest"/>. A short one means that the eyes close a second time at once, but not within the next
    /// <see cref="Rest"/> blinks, where the shortest are drawn again.
    /// </summary>
    private const int Longest = 230, DoubleBelow = 90, ShortestAtRest = 50, Double = 7, Rest = 3;

    private static readonly (int Frame, float Weight)[] Shape = [(0, 0), (2, 1), (3, 1), (6, 0)];

    /// <summary>Whether a model has the expression.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static bool IsPossible(PmmDocument document, int place) => MorphOf(document.Models[place]) is not null;

    /// <summary>The frames on which the blinks begin. A whole one has to come before the last frame that there can be.</summary>
    /// <exception cref="EditException">There are no such frames.</exception>
    public static ImmutableArray<int> Starts(BlinkOptions options)
    {
        var refusal = Speech.Say("まばたきを付けられません", "let eyes blink at");
        KeyEdits.CheckFrame(options.First, refusal);
        KeyEdits.CheckFrame(options.Last, refusal);
        var (at, last) = (Math.Min(options.First, options.Last), Math.Max(options.First, options.Last));
        var random = new Random(options.Seed);
        var starts = ImmutableArray.CreateBuilder<int>();
        for (var since = Rest; ;)
        {
            var pause = random.Next(since < Rest ? ShortestAtRest : 0, Longest);
            var isDouble = since >= Rest && pause < DoubleBelow;
            at += isDouble ? Double : pause;
            since = isDouble ? 0 : since + 1;
            if (at + Shape[^1].Frame > KeyEdits.LastFrame)
            {
                return starts.ToImmutable();
            }

            starts.Add(at);
            if (at >= last)
            {
                return starts.ToImmutable();
            }
        }
    }

    /// <summary>Other keys stay; those on the same frame are replaced.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <exception cref="EditException">There are no such frames, or the model cannot blink. Nothing was changed.</exception>
    public static PmmDocument Apply(PmmDocument document, int place, BlinkOptions options) => Put(document, place, Starts(options));

    /// <summary>Blinks that begin on these frames. As in MMD the panel shows 0 then, whatever the motion has at the current frame (blink_over_keys), and keys that were selected still are (blink_twice).</summary>
    internal static PmmDocument Put(PmmDocument document, int place, IEnumerable<int> starts)
    {
        var morph = MorphOf(document.Models[place]) ?? throw new EditException(Speech.Say($"このモデルには「{Name}」の表情がないので、まばたきを付けられません。何も変えませんでした。", $"This model has no expression \"{Name}\" (blink), so blinking cannot be added. Nothing was changed."));
        var keys = new Dictionary<int, float>();
        foreach (var start in starts)
        {
            foreach (var (frame, weight) in Shape)
            {
                keys[start + frame] = weight;
            }
        }

        var after = MorphEdits.SetKeys(document, place, new Dictionary<int, Dictionary<int, float>> { [morph] = keys });
        return ReferenceEquals(after, document) ? document
            : after with { Models = after.Models.SetItem(place, after.Models[place] with { Now = after.Models[place].Now with { Morphs = after.Models[place].Now.Morphs.SetItem(morph, 0) } }) };
    }

    private static int? MorphOf(PmmModel model) => ItemNames.OfMorphs(model).First(Name);
}
