using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Sets keys into tracks: what stood on their frames is replaced, and just they are selected if they say so. For ペースト, and for motions from files.</summary>
/// <param name="pasted">For each track that gets some; a later one on the same frame wins.</param>
/// <param name="keepsSelection">What was selected stays so.</param>
internal sealed class KeyPasting(Dictionary<TrackRef, PmmKey[]> pasted, bool keepsSelection = false) : ITrackEdit
{
    public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
    {
        if (!pasted.TryGetValue(track, out var its))
        {
            return keepsSelection ? keys : KeyEdits.Unselected(keys, -1);
        }

        var byFrame = new SortedDictionary<int, T>();
        foreach (var key in its)
        {
            byFrame[key.Frame] = (T)key;
        }

        var after = new List<T>(keys.Length + byFrame.Count);
        var (old, isSame) = (0, true);
        foreach (var key in byFrame.Values)
        {
            for (; old < keys.Length && keys[old].Frame < key.Frame; old++)
            {
                Keep(keys[old]);
            }

            var replaced = old < keys.Length && keys[old].Frame == key.Frame ? keys[old++] : null;
            var put = (T)((PmmKey)key with { Place = replaced?.Place ?? KeyPlaces.Next() });
            isSame &= put == replaced;
            after.Add(put);
        }

        for (; old < keys.Length; old++)
        {
            Keep(keys[old]);
        }

        if (isSame)
        {
            return keys;
        }

        var all = after.ToArray();
        for (var i = 0; i < Math.Min(all.Length, 2); i++)
        {
            all[i] = KeyPlaces.At(all[i], i);
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(all);

        void Keep(T key)
        {
            isSame &= keepsSelection || !key.IsSelected;
            after.Add(key.IsSelected && !keepsSelection ? (T)((PmmKey)key with { IsSelected = false }) : key);
        }
    }
}
