using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>All expressions of a model at once, and which of them a part of the panel offers.</summary>
public static class MorphEdits
{
    /// <summary>The first morph of a PMD, on which the others are built. It is no expression, and MMD never registers it.</summary>
    private const string Base = "base";

    /// <summary>For <see cref="OfPart"/>: リップ.</summary>
    internal const int Lips = 2;

    /// <summary>Those that 全ての表情フレーム登録 means.</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static ImmutableArray<TrackRef> All(PmmDocument document, int place) =>
        [.. document.Models[place].MorphNames.Index().Where(m => m.Index > 0 || m.Item.Text != Base).Select(m => new TrackRef(TrackKind.Morph, place, m.Index))];

    /// <summary>
    /// 全ての表情フレーム登録 at the current frame. Confirmed by the recording register_all_morphs: bones and the display then stand as the motion has them, so what was changed there without a
    /// key is lost, but the marks stay.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    public static PmmDocument RegisterAll(PmmDocument document, int place, RegisterOptions options) =>
        All(document, place) is { IsEmpty: false } morphs ? NowEdits.Shown(KeyEdits.Register(document, morphs, document.Settings.CurrentFrame, options)) : document;

    /// <summary>全ての表情リセット: the values of now are 0, and no key changes (register_all_morphs, after_2).</summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>.</param>
    public static PmmDocument Reset(PmmDocument document, int place)
    {
        var model = document.Models[place];
        return model.Now.Morphs.All(weight => weight == 0) ? document
            : document with { Models = document.Models.SetItem(place, model with { Now = model.Now with { Morphs = [.. new float[model.Now.Morphs.Length]] } }) };
    }

    /// <summary>The expressions that one part of the panel offers: none when the file of the model is missing, as only that says it.</summary>
    /// <param name="part">Position in <see cref="PmmModelPanel.SelectedMorphs"/>: まゆ, 目, リップ, その他.</param>
    /// <returns>Positions in <see cref="PmmModel.MorphNames"/>.</returns>
    public static ImmutableArray<int> OfPart(PmmModel model, int part) => model.Data is not { } data || ProjectBones.PlacesInFile(model) is not var (_, places) ? []
        : [.. Enumerable.Range(0, places.Length).Where(i => places[i] >= 0 && data.Morphs[places[i]].Panel == part + 1)];

    /// <summary>
    /// リップフレーム全て削除 and the same for 目 and まゆ: all keys of the expressions that this part of the panel offers go, selected or not. The first one stays with 0, as with
    /// <see cref="KeyEdits.Delete(PmmDocument)"/>, and what was changed without a key is lost. Confirmed by the recording morph_remove.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <param name="part">As for <see cref="OfPart"/>.</param>
    /// <returns>The same project when there is nothing to remove.</returns>
    public static PmmDocument RemoveKeys(PmmDocument document, int place, int part) =>
        KeyEdits.EditShown(document, OfPart(document.Models[place], part).Select(morph => new TrackRef(TrackKind.Morph, place, morph)), new Removing());

    /// <summary>
    /// Sets many keys of expressions at once, wherever they are, and selects them. Those on other frames stay as they are. What the panels show is left to whoever calls this.
    /// </summary>
    /// <param name="place">Position in <see cref="PmmDocument.Models"/>: the one that is worked on.</param>
    /// <param name="keys">For positions in <see cref="PmmModel.MorphNames"/>: frames that there can be, and what stands there.</param>
    /// <returns>The same project when all of them are there already.</returns>
    internal static PmmDocument SetKeys(PmmDocument document, int place, IReadOnlyDictionary<int, Dictionary<int, float>> keys)
    {
        var setting = new Setting(keys);
        var after = Tracks.Edit(document, keys.Keys.Select(morph => new TrackRef(TrackKind.Morph, place, morph)), setting, out _);
        return setting.HasSet ? EditRules.WithReach(document, after) : document;
    }

    private sealed class Setting(IReadOnlyDictionary<int, Dictionary<int, float>> set) : ITrackEdit
    {
        /// <summary>Whether a key is new or says something else. To be selected alone is no edit.</summary>
        public bool HasSet { get; private set; }

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            var after = new List<T>(keys.Length + set[track.Item].Count);
            var (at, isSame) = (0, true);
            foreach (var (frame, weight) in set[track.Item].OrderBy(key => key.Key))
            {
                while (at < keys.Length && keys[at].Frame < frame)
                {
                    after.Add(keys[at++]);
                }

                var old = at < keys.Length && keys[at].Frame == frame ? keys[at++] : null;
                var isKept = old is PmmMorphKey { Weight: var before } && before == weight;
                HasSet |= !isKept;
                if (isKept && old!.IsSelected)
                {
                    after.Add(old);
                    continue;
                }

                isSame = false;
                after.Add(KeyPlaces.At((T)(PmmKey)new PmmMorphKey(frame, weight, true) { Place = old?.Place ?? KeyPlaces.Next() }, after.Count));
            }

            return isSame ? keys : [.. after, .. keys.AsSpan()[at..]];
        }
    }

    private sealed class Removing : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey => keys is [PmmMorphKey { Weight: 0 }] ? keys : [EditRules.DeletedFirstKey(keys[0])];
    }
}
