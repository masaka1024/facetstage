using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>A key as it stands in a PMM: with the number of the next one of its track, 0 at the end.</summary>
internal readonly record struct PmmLinkedKey<T>(int Next, T Key) where T : PmmKey;

/// <summary>
/// The keys of some tracks (all bones of a model, or the camera alone). The first key of each track has the number of its track;
/// all others say their number themselves and stand in any order.
/// </summary>
internal sealed class PmmKeyTable<T>(PmmLinkedKey<T>[] firsts, int[] numbers, PmmLinkedKey<T>[] others) where T : PmmKey
{
    /// <summary>
    /// Follows each track. Where the chain is broken the track ends. A key belongs to one track only, so each is visited once at
    /// most; with <see cref="NumberIndex"/> the whole takes n log n steps for n keys, whatever their numbers are.
    /// </summary>
    /// <param name="name">Of a track, for the user.</param>
    /// <param name="change">Applied to each key with its number.</param>
    public ImmutableArray<ImmutableArray<T>> Follow(Func<int, string> name, WarningList warnings, Func<int, T, T>? change = null)
    {
        change ??= (_, key) => key;
        var places = new NumberIndex(numbers);
        var isCut = false;
        for (var i = 0; i < numbers.Length; i++)
        {
            // Of several keys with one number the first counts.
            if (numbers[i] < firsts.Length || places.Find(numbers[i]) != i)
            {
                var number = numbers[i];
                isCut = true;
                warnings.AddLoss(() => $"{name(0)}など: キーの番号 {number} が正しくありません。そのキーは使いません。");
            }
        }

        var usedBy = new int[others.Length];    // the track, from 1
        var used = 0;
        var tracks = ImmutableArray.CreateBuilder<ImmutableArray<T>>(firsts.Length);
        var keys = ImmutableArray.CreateBuilder<T>();
        for (var i = 0; i < firsts.Length; i++)
        {
            var track = i;
            keys.Clear();
            keys.Add(change(i, firsts[i].Key));
            for (var next = firsts[i].Next; next != 0;)
            {
                var place = next < firsts.Length ? -1 : places.Find(next);
                var reason =
                    place < 0 ? $"次の番号 {next} が範囲外です"
                    : usedBy[place] == track + 1 ? "つながりが輪になっています"
                    : usedBy[place] != 0 ? "ほかの列のキーにつながっています"
                    : others[place].Key.Frame <= keys[^1].Frame ? $"フレーム {others[place].Key.Frame} へ戻っています"
                    : null;
                if (reason is not null)
                {
                    var last = keys[^1].Frame;
                    warnings.AddLoss(() => $"{name(track)}: キーのつながりが壊れています（{reason}）。フレーム {last} より後のキーは使いません。");
                    isCut = true;
                    break;
                }

                usedBy[place] = track + 1;
                used++;
                keys.Add(change(next, others[place].Key with { Place = next }));
                next = others[place].Next;
            }

            tracks.Add(keys.ToImmutable());
        }

        if (!isCut && used < others.Length)
        {
            warnings.AddLoss(() => $"{name(0)}など: どこからもつながっていないキーが {others.Length - used} 個あります。使いません。");
        }

        return tracks.MoveToImmutable();
    }
}
