using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <param name="SetsCurves">MMD's 自動設定 of the panel for the curves.</param>
/// <param name="WithPhysics">MMD's button 物理: bones that physics moves go on being moved from this key on.</param>
public sealed record RegisterOptions(bool SetsCurves, bool WithPhysics);

/// <summary>
/// Sets, deletes and moves keys. Each function gives a new project, or the same one when nothing changes. What is not known yet of how MMD does it stands in
/// EditRules. In each track the keys stay in the order of their frames, never two on one frame, from 0 to <see cref="LastFrame"/>, and one stays at the beginning.
/// </summary>
public static class KeyEdits
{
    /// <summary>The last frame that MMD can have a key on (readme.txt, version 8.00).</summary>
    public const int LastFrame = 600_000;

    /// <summary>Sets a key on each track with what the panels show now.</summary>
    /// <param name="frame">Normally the current one.</param>
    /// <exception cref="EditException">The frame lies outside.</exception>
    public static PmmDocument Register(PmmDocument document, IReadOnlyCollection<TrackRef> tracks, int frame, RegisterOptions options)
    {
        CheckFrame(frame, Speech.Say("キーを登録できません", "register keys at"));
        if (tracks.Count == 0)
        {
            return document;
        }

        var registered = Tracks.InOrder(tracks);
        var shown = EditRules.RegisteringSelects ? EditRules.TracksShown(document).ToHashSet() : [];
        var after = Tracks.Edit(document, Tracks.InOrder([.. registered, .. shown]), new Registering(document, frame, options, [.. registered], shown), out var changed);
        after = frame == document.Settings.CurrentFrame ? NowEdits.Registered(after, registered) : NowEdits.Followed(document, after, [.. changed.Intersect(registered)]);
        return EditRules.WithReach(document, after, frame);
    }

    /// <summary>Deletes the selected keys that the timeline shows, with 自動設定 on as MMD starts.</summary>
    public static PmmDocument Delete(PmmDocument document) => Delete(document, setsCurves: true);

    /// <summary>Deletes the selected keys that the timeline shows. What was changed without a key is lost.</summary>
    /// <param name="setsCurves">See <see cref="RegisterOptions.SetsCurves"/>.</param>
    public static PmmDocument Delete(PmmDocument document, bool setsCurves) => EditShown(document, new Deleting(setsCurves));

    /// <summary>
    /// Moves the selected keys that the timeline shows, all by the same number of frames unless another key stops them: <see cref="EditRules.MovedTo"/>. No key is
    /// lost. What was changed without a key is, once one has moved.
    /// </summary>
    /// <param name="frames">To the left when negative.</param>
    /// <exception cref="EditException">One would come behind the last frame.</exception>
    public static PmmDocument Move(PmmDocument document, int frames)
    {
        var moving = new Moving(frames);
        var after = EditShown(document, moving);
        if (moving.TooFar is not { } frame)
        {
            // What was moved is still selected.
            return EditRules.WithReach(document, after, document.View.IsEditingCamera ? LastSelected(after) : 0);
        }

        var reason = Speech.Say($"選択中のキー（フレーム {frame:N0}）が、フレーム {LastFrame:N0} より後になります。", $"The selected key of frame {frame:N0} would come after frame {LastFrame:N0}. ");
        throw new EditException(Speech.Say($"{reason}キーは動かしませんでした。", $"{reason}No keys were moved.")) { Reason = reason };
    }

    /// <summary>
    /// What <see cref="Move"/> makes of some tracks, for a picture of them while the user still drags: in a large project it takes a tenth of the time. The rest, also what the models show, is
    /// as before.
    /// </summary>
    public static PmmDocument MoveOnly(PmmDocument document, int frames, IEnumerable<TrackRef> tracks) => Tracks.Edit(document, tracks.Distinct(), new Moving(frames), out _);

    /// <summary>Throws what <see cref="Move"/> would throw.</summary>
    /// <exception cref="EditException">A key would come behind the last frame that there can be.</exception>
    public static void CheckMove(PmmDocument document, int frames)
    {
        // No key ever goes further than so many frames, so mostly the last one says all.
        if (frames > 0 && LastSelected(document) + (long)frames > LastFrame)
        {
            Move(document, frames);
        }
    }

    internal static void CheckFrame(int frame, string refusal)
    {
        if (frame is < 0 or > LastFrame)
        {
            throw new EditException(Speech.Say($"フレーム {frame:N0} には{refusal}。フレームは0から{LastFrame:N0}までです。", $"It is not possible to {refusal} frame {frame:N0}. Frames go from 0 to {LastFrame:N0}."));
        }
    }

    /// <summary>The position of the first key that is not before a frame.</summary>
    internal static int FirstFrom<T>(ImmutableArray<T> keys, int frame) where T : PmmKey
    {
        var (low, high) = (0, keys.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = keys[middle].Frame < frame ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    internal static PmmDocument EditShown(PmmDocument document, ITrackEdit edit)
    {
        return EditShown(document, EditRules.TracksShown(document), edit);
    }

    /// <summary>For an edit of keys that the timeline shows, after which the panels show the motion.</summary>
    /// <param name="tracks">Of those shown, each once.</param>
    internal static PmmDocument EditShown(PmmDocument document, IEnumerable<TrackRef> tracks, ITrackEdit edit)
    {
        var after = Tracks.Edit(document, tracks, edit, out var changed);
        return changed.Count == 0 ? document : NowEdits.Shown(after);
    }

    /// <summary>The frame of the last key that a move would mean; -1 without any.</summary>
    private static int LastSelected(PmmDocument document)
    {
        var find = new FindingLast();
        Tracks.Edit(document, EditRules.TracksShown(document), find, out _);
        return find.Frame;
    }

    internal static bool HasSelected<T>(ImmutableArray<T> keys) where T : PmmKey
    {
        foreach (var key in keys)
        {
            if (key.IsSelected)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The same with no key selected but perhaps one.</summary>
    /// <param name="except">The position of that one, or -1.</param>
    internal static ImmutableArray<T> Unselected<T>(ImmutableArray<T> keys, int except) where T : PmmKey
    {
        ImmutableArray<T>.Builder? after = null;
        for (var i = 0; i < keys.Length; i++)
        {
            if (keys[i].IsSelected && i != except)
            {
                (after ??= keys.ToBuilder())[i] = (T)((PmmKey)keys[i] with { IsSelected = false });
            }
        }

        return after?.MoveToImmutable() ?? keys;
    }

    /// <summary>
    /// Sets the curves around a key as <see cref="EditRules.SmoothCurvesAround"/> has it. Other keys than those of bones stay, and so do those that have them already.
    /// </summary>
    private static void SetCurves<T>(T[] keys, int at) where T : PmmKey
    {
        if (keys is not PmmBoneKey[] bone)
        {
            return;
        }

        var (front, own, behind) = EditRules.SmoothCurvesAround(bone, at);
        Set(at - 1, front);
        Set(at, own);
        Set(at + 1, behind);

        void Set(int index, ImmutableArray<byte> its)
        {
            if (index >= 0 && index < bone.Length && !bone[index].Interpolation.AsSpan().SequenceEqual(its.AsSpan()))
            {
                bone[index] = bone[index] with { Interpolation = its };
            }
        }
    }

    /// <param name="registered">Those that get a key.</param>
    /// <param name="shown">Those in which nothing else stays selected.</param>
    private sealed class Registering(PmmDocument document, int frame, RegisterOptions options, HashSet<TrackRef> registered, HashSet<TrackRef> shown) : ITrackEdit
    {
        private readonly Dictionary<int, bool[]?> _moved = [];

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            if (!registered.Contains(track))
            {
                return Unselected(keys, -1);
            }

            var at = FirstFrom(keys, frame);
            var old = at < keys.Length && keys[at].Frame == frame ? keys[at] : null;
            keys = shown.Contains(track) ? Unselected(keys, old is null ? -1 : at) : keys;
            var key = (T)(NowKey(track, old) with { Frame = frame, IsSelected = EditRules.RegisteringSelects, Place = old?.Place ?? KeyPlaces.Next() });
            T[] after = old is null ? [.. keys[..at], key, .. keys[at..]] : [.. keys];
            if (old is null)
            {
                for (var i = 0; i < Math.Min(after.Length, 2); i++)
                {
                    after[i] = KeyPlaces.At(after[i], i);
                }
            }
            else if (key != old)
            {
                after[at] = key;
            }

            if (options.SetsCurves)
            {
                SetCurves(after, at);
            }

            var isSame = old is not null && Enumerable.Range(at - 1, 3).All(i => i < 0 || i >= after.Length || ReferenceEquals(after[i], keys[i]));
            return isSame ? keys : ImmutableCollectionsMarshal.AsImmutableArray(after);
        }

        /// <summary>What the panels show, as a key.</summary>
        /// <param name="old">The key that it replaces, or null.</param>
        private PmmKey NowKey(TrackRef track, PmmKey? old)
        {
            switch (track.Kind)
            {
                case TrackKind.Bone:
                    var bone = document.Models[track.Owner].Now.Bones[track.Item];
                    var curves = EditRules.CurvesWithoutSetting((old as PmmBoneKey)?.Interpolation, isCamera: false);
                    return new PmmBoneKey(frame, bone.Move, bone.Turn, curves, IsPhysicsOff(track, bone), false);
                case TrackKind.Morph:
                    return new PmmMorphKey(frame, document.Models[track.Owner].Now.Morphs[track.Item], false);
                case TrackKind.Display:
                    var model = document.Models[track.Owner];
                    ImmutableArray<PmmBoneRef> parents = [.. model.Now.Parents.Select(p => p.Parent)];
                    // The arrays of the old key where they say the same, so that the two are equal then.
                    return old is PmmDisplayKey display && display.Ik.SequenceEqual(model.Now.Ik) && display.Parents.SequenceEqual(parents)
                        ? display with { IsVisible = model.IsVisible }
                        : new PmmDisplayKey(frame, model.IsVisible, model.Now.Ik, parents, false);
                case TrackKind.Camera:
                    var camera = document.CameraNow;
                    // That of the frame where the user sees it, wherever the key goes.
                    var motion = new NowValues(document).Camera(document.Settings.CurrentFrame);
                    var distance = EditRules.CameraDistance(camera, motion.Now, motion.Distance);
                    return new PmmCameraKey(
                        frame, distance, camera.Position, camera.Angle, camera.Follow, EditRules.CurvesWithoutSetting((old as PmmCameraKey)?.Interpolation, isCamera: true),
                        camera.IsPerspectiveOff, SceneEdits.Rounded(document.View.ViewAngle), false);
                case TrackKind.Light:
                    return new PmmLightKey(frame, document.LightNow.Color, document.LightNow.Direction, false);
                case TrackKind.SelfShadow:
                    return new PmmSelfShadowKey(frame, document.Settings.SelfShadowMode ?? new NowValues(document).SelfShadow(frame).Mode, document.Settings.SelfShadowDistance, false);
                case TrackKind.Gravity:
                    var gravity = document.GravityNow;
                    return new PmmGravityKey(frame, gravity.UsesNoise, gravity.Noise, gravity.Strength, gravity.Direction, false);
                case TrackKind.Accessory:
                    return document.Accessories[track.Owner].Now;
                default:
                    throw new ArgumentOutOfRangeException(nameof(track), track, null);
            }
        }

        private bool IsPhysicsOff(TrackRef track, PmmBoneNow bone)
        {
            if (!_moved.TryGetValue(track.Owner, out var moved))
            {
                _moved.Add(track.Owner, moved = ProjectBones.MovedByPhysics(document.Models[track.Owner]));
            }

            return EditRules.IsPhysicsOff(options.WithPhysics, moved?[track.Item], bone.IsPhysicsOff);
        }
    }

    private sealed class Deleting(bool setsCurves) : ITrackEdit
    {
        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            if (!HasSelected(keys))
            {
                return keys;
            }

            var left = new List<T>(keys.Length) { keys[0].IsSelected ? EditRules.DeletedFirstKey(keys[0]) : keys[0] };
            var next = new List<int>();
            for (var i = 1; i < keys.Length; i++)
            {
                if (keys[i].IsSelected)
                {
                    next.Add(left.Count);
                }
                else
                {
                    left.Add(keys[i]);
                }
            }

            if (keys[0].IsSelected && left.Count > 1)
            {
                next.Insert(0, 1);
            }

            var after = left.ToArray();
            foreach (var at in setsCurves ? EditRules.SetAnewAfterDeleting(after.Length, next) : [])
            {
                SetCurves(after, at);
            }

            return ImmutableCollectionsMarshal.AsImmutableArray(after);
        }
    }

    /// <summary>Changes nothing.</summary>
    private sealed class FindingLast : ITrackEdit
    {
        public int Frame { get; private set; } = -1;

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            for (var i = keys.Length - 1; i >= 0 && keys[i].Frame > Frame; i--)
            {
                if (keys[i].IsSelected)
                {
                    Frame = keys[i].Frame;
                }
            }

            return keys;
        }
    }

    private sealed class Moving(int frames) : ITrackEdit
    {
        /// <summary>The last of the keys that would come behind <see cref="LastFrame"/>, or null. They are left where they are.</summary>
        public int? TooFar { get; private set; }

        public ImmutableArray<T> Apply<T>(TrackRef track, ImmutableArray<T> keys) where T : PmmKey
        {
            if (frames == 0 || !HasSelected(keys))
            {
                return keys;
            }

            ImmutableArray<T>.Builder? after = null;
            // Beginning with those in front, so that each finds the next one where it will be.
            var way = Math.Sign(frames);
            for (var i = way > 0 ? keys.Length - 1 : 1; i > 0 && i < keys.Length; i -= way)
            {
                var key = keys[i];
                if (!key.IsSelected)
                {
                    continue;
                }

                var next = i + way < keys.Length ? (after is null ? keys[i + way] : after[i + way]).Frame : (int?)null;
                var frame = EditRules.MovedTo(key.Frame, frames, next);
                // To the left also a key can go that came with the file and is too far behind.
                if (frame > LastFrame && way > 0 && frame != key.Frame)
                {
                    TooFar = Math.Max(TooFar ?? 0, key.Frame);
                }
                else if (frame != key.Frame)
                {
                    (after ??= keys.ToBuilder())[i] = (T)((PmmKey)key with { Frame = (int)frame });
                }
            }

            return after?.MoveToImmutable() ?? keys;
        }
    }
}
