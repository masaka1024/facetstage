using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>Which curves of a key are meant. A bone has the first four, the camera all; those before <see cref="All"/> stand in the order of the bytes.</summary>
public enum CurveTarget { X, Y, Z, Rotation, Distance, ViewAngle, All }

/// <summary>
/// The curves of the selected keys. A curve belongs to the key at its end, so it says how the movement comes there. Confirmed by the recordings curve_linear, curve_copy and curve_drag: all
/// selected keys get the same curve, that at frame 0 too, and the other curves stay.
/// </summary>
public static class CurveEdits
{
    private const byte Largest = 127;

    /// <summary>So many different curves are enough to see that there are many.</summary>
    private const int MostShown = 100;

    /// <summary>
    /// Gives the selected keys that the timeline shows this curve. Bones and the camera then stand as the motion has them, unless they were changed without a key: so the picture follows
    /// while a point is dragged. MMD shows it only when the frame changes.
    /// </summary>
    /// <param name="curve">What lies outside goes to the edge.</param>
    /// <returns>The same project when no selected key has such a curve, or all have it already.</returns>
    public static PmmDocument Set(PmmDocument document, CurveTarget target, KeyCurve curve)
    {
        curve = new KeyCurve(Math.Min(curve.X1, Largest), Math.Min(curve.Y1, Largest), Math.Min(curve.X2, Largest), Math.Min(curve.Y2, Largest));
        var after = Tracks.Edit(document, WithCurves(document), new Setting(target, [curve.X1, curve.Y1, curve.X2, curve.Y2]), out var changed);
        return changed.Count == 0 ? document : NowEdits.Followed(document, after, changed);
    }

    /// <summary>What the selected keys have, each different curve once, and not more than a hundred.</summary>
    public static ImmutableArray<KeyCurve> Of(PmmDocument document, CurveTarget target)
    {
        var found = new HashSet<KeyCurve>();
        if (document.View.IsEditingCamera)
        {
            Add(document.Camera);
        }
        else if ((uint)document.View.SelectedModel < (uint)document.Models.Length)
        {
            foreach (var keys in document.Models[document.View.SelectedModel].Bones)
            {
                Add(keys);
            }
        }

        return [.. found];

        void Add<T>(ImmutableArray<T> keys) where T : PmmKey
        {
            foreach (var key in keys)
            {
                if (!key.IsSelected || found.Count >= MostShown)
                {
                    continue;
                }

                var bytes = BytesOf(key);
                var (from, to) = Range(target, bytes.Length);
                for (var i = from; i < to && found.Count < MostShown; i += 4)
                {
                    found.Add(new KeyCurve(bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]));
                }
            }
        }
    }

    private static IEnumerable<TrackRef> WithCurves(PmmDocument document) => EditRules.TracksShown(document).Where(t => t.Kind is TrackKind.Bone or TrackKind.Camera);

    private static ImmutableArray<byte> BytesOf(PmmKey key) => key switch { PmmBoneKey bone => bone.Interpolation, PmmCameraKey camera => camera.Interpolation, _ => [] };

    /// <summary>Where the bytes of a target stand; nothing when the key has no such curve.</summary>
    private static (int From, int To) Range(CurveTarget target, int length) => target == CurveTarget.All ? (0, length) : (4 * (int)target, Math.Min(4 * ((int)target + 1), length));

    private sealed class Setting(CurveTarget target, byte[] curve) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            ImmutableArray<T>.Builder? after = null;
            for (var i = 0; i < keys.Length; i++)
            {
                if (keys[i].IsSelected && Changed(BytesOf(keys[i])) is { } bytes)
                {
                    (after ??= keys.ToBuilder())[i] = (T)((PmmKey)keys[i] switch
                    {
                        PmmBoneKey bone => bone with { Interpolation = bytes },
                        PmmCameraKey camera => camera with { Interpolation = bytes },
                        var other => other,
                    });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }

        /// <returns>Null when they are so already.</returns>
        private ImmutableArray<byte>? Changed(ImmutableArray<byte> bytes)
        {
            byte[]? after = null;
            var (from, to) = Range(target, bytes.Length);
            for (var i = from; i < to; i++)
            {
                if (bytes[i] != curve[i % 4])
                {
                    (after ??= [.. bytes])[i] = curve[i % 4];
                }
            }

            return after is null ? null : ImmutableCollectionsMarshal.AsImmutableArray(after);
        }
    }
}
