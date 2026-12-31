using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Where the buttons and keys of MMD's timeline go that lead from key to key.</summary>
public static class FrameSteps
{
    /// <summary>The next frame with a key; null when none comes any more.</summary>
    public static int? NextKey(PmmDocument document, int frame) => Rows(document).SelectMany(Frames).Where(f => f > frame).Select(f => (int?)f).Min();

    /// <inheritdoc cref="NextKey"/>
    public static int? KeyBefore(PmmDocument document, int frame) => Rows(document).SelectMany(Frames).Where(f => f < frame).Select(f => (int?)f).Max();

    /// <summary>The frame of the last key of all models, accessories and so on, whatever is selected.</summary>
    public static int LastKey(PmmDocument document)
    {
        IEnumerable<PmmKey> last =
        [
            .. document.Models.SelectMany(m => m.Bones.Select(k => (PmmKey)k[^1]).Concat(m.Morphs.Select(k => (PmmKey)k[^1])).Append(m.Display[^1])),
            .. document.Accessories.Select(a => a.Keys[^1]), document.Camera[^1], document.Light[^1], document.SelfShadow[^1], document.Gravity[^1],
        ];
        return last.Max(k => k.Frame);
    }

    /// <summary>
    /// ASSUMED, as the manual only names the keys and nobody recorded them: the keys of the bones that are selected count, and when none is, those of all rows that the timeline shows.
    /// </summary>
    private static IEnumerable<IEnumerable<PmmKey>> Rows(PmmDocument document)
    {
        var shown = EditRules.TracksShown(document).ToArray();
        var selected = shown.Where(t => t.Kind == TrackKind.Bone && document.Models[t.Owner].Now.Bones[t.Item].IsSelected).ToArray();
        return (selected.Length > 0 ? selected : shown).Select(t => (IEnumerable<PmmKey>)(t.Kind switch
        {
            TrackKind.Bone => document.Models[t.Owner].Bones[t.Item],
            TrackKind.Morph => document.Models[t.Owner].Morphs[t.Item],
            TrackKind.Display => document.Models[t.Owner].Display,
            TrackKind.Camera => document.Camera,
            TrackKind.Light => document.Light,
            TrackKind.SelfShadow => document.SelfShadow,
            TrackKind.Gravity => document.Gravity,
            _ => document.Accessories[t.Owner].Keys,
        }));
    }

    private static IEnumerable<int> Frames(IEnumerable<PmmKey> keys) => keys.Select(k => k.Frame);
}
