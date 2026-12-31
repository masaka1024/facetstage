using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>What an edit makes of one track. The same array means that nothing changes.</summary>
internal interface ITrackEdit
{
    ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey;
}

/// <summary>Applies an edit to tracks of any kind. What does not change stays the same object.</summary>
internal static class Tracks
{
    /// <summary>In the order of kind, owner and item, each once, whatever stands in the fields that mean nothing.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no such track.</exception>
    public static TrackRef[] InOrder(IEnumerable<TrackRef> tracks) =>
    [
        .. tracks.Select(t => t.Kind switch
        {
            <= TrackKind.Display or TrackKind.Accessory when t.Owner < 0 => throw new ArgumentOutOfRangeException(nameof(tracks), t, null),
            TrackKind.Bone or TrackKind.Morph => t,
            TrackKind.Display or TrackKind.Accessory => t with { Item = 0 },
            _ => t with { Owner = 0, Item = 0 },
        }).Distinct().OrderBy(t => t.Kind).ThenBy(t => t.Owner).ThenBy(t => t.Item),
    ];

    /// <param name="tracks">Each once.</param>
    /// <param name="changed">Those in which something changed.</param>
    public static PmmDocument Edit(PmmDocument document, IEnumerable<TrackRef> tracks, ITrackEdit edit, out List<TrackRef> changed)
    {
        var found = new List<TrackRef>();
        PmmModel[]? models = null;
        PmmAccessory[]? accessories = null;
        var after = document;
        foreach (var group in tracks.GroupBy(t => t.Kind is TrackKind.Bone or TrackKind.Morph or TrackKind.Display ? t.Owner : -1))
        {
            if (group.Key >= 0)
            {
                var model = EditModel(document.Models[group.Key], group);
                if (!ReferenceEquals(model, document.Models[group.Key]))
                {
                    (models ??= [.. document.Models])[group.Key] = model;
                }

                continue;
            }

            foreach (var track in group)
            {
                switch (track.Kind)
                {
                    case TrackKind.Camera when Changes(track, document.Camera, out var keys):
                        after = after with { Camera = keys };
                        break;
                    case TrackKind.Light when Changes(track, document.Light, out var keys):
                        after = after with { Light = keys };
                        break;
                    case TrackKind.SelfShadow when Changes(track, document.SelfShadow, out var keys):
                        after = after with { SelfShadow = keys };
                        break;
                    case TrackKind.Gravity when Changes(track, document.Gravity, out var keys):
                        after = after with { Gravity = keys };
                        break;
                    case TrackKind.Accessory when Changes(track, document.Accessories[track.Owner].Keys, out var keys):
                        (accessories ??= [.. document.Accessories])[track.Owner] = document.Accessories[track.Owner] with { Keys = keys };
                        break;
                }
            }
        }

        changed = found;
        after = models is null ? after : after with { Models = [.. models] };
        return accessories is null ? after : after with { Accessories = [.. accessories] };

        PmmModel EditModel(PmmModel model, IEnumerable<TrackRef> its)
        {
            ImmutableArray<PmmBoneKey>[]? bones = null;
            ImmutableArray<PmmMorphKey>[]? morphs = null;
            var (display, last, count) = (model.Display, model.LastFrame, found.Count);
            foreach (var track in its)
            {
                switch (track.Kind)
                {
                    case TrackKind.Bone when Changes(track, model.Bones[track.Item], out var keys):
                        (bones ??= [.. model.Bones])[track.Item] = keys;
                        last = EditRules.LastFrame(last, keys[^1].Frame);
                        break;
                    case TrackKind.Morph when Changes(track, model.Morphs[track.Item], out var keys):
                        (morphs ??= [.. model.Morphs])[track.Item] = keys;
                        last = EditRules.LastFrame(last, keys[^1].Frame);
                        break;
                    case TrackKind.Display when Changes(track, model.Display, out display):
                        last = EditRules.LastFrame(last, display[^1].Frame);
                        break;
                }
            }

            return found.Count == count ? model : model with
            {
                Bones = bones is null ? model.Bones : [.. bones],
                Morphs = morphs is null ? model.Morphs : [.. morphs],
                Display = display,
                LastFrame = last,
            };
        }

        bool Changes<T>(TrackRef track, ImmutableArray<T> keys, out ImmutableArray<T> after) where T : PmmKey
        {
            after = edit.Apply(track, keys);
            if (after == keys)
            {
                return false;
            }

            found.Add(track);
            return true;
        }
    }
}
