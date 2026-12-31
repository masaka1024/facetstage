using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// Numbers for <see cref="PmmKey.Place"/> of keys that are set now. MMD numbers keys as they are set, and <see cref="PmmWriter"/> writes them in that order
/// without gaps. So a new number only has to be larger than those before, and than any that a file has: no file has so many keys.
/// </summary>
internal static class KeyPlaces
{
    private static int _last = 1 << 30;

    public static int Next() => Interlocked.Increment(ref _last);

    /// <summary>The first key of a track has the number 0, and only that one.</summary>
    public static T At<T>(T key, int index) where T : PmmKey => (index == 0, key.Place) switch
    {
        (true, not 0) => (T)((PmmKey)key with { Place = 0 }),
        (false, <= 0) => (T)((PmmKey)key with { Place = Next() }),
        _ => key,
    };
}
