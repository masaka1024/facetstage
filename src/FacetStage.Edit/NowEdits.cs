using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>What the panels show after keys have changed.</summary>
internal static class NowEdits
{
    /// <summary>
    /// After registering at the current frame the values are those of the keys. Only the marks go, 物理オフ is that of the key (recording register_auto_off,
    /// 左髪１; there no key is behind it, and that such a one with 物理オフ does not count is ASSUMED), and how long a parent holds is said anew.
    /// </summary>
    public static PmmDocument Registered(PmmDocument document, IReadOnlyCollection<TrackRef> tracks)
    {
        var motion = new NowValues(document);
        if (tracks.Any(t => t.Kind == TrackKind.Camera))
        {
            // A key has whole degrees.
            var viewAngle = motion.Camera(document.Settings.CurrentFrame).ViewAngle;
            document = viewAngle == document.View.ViewAngle ? document : document with { View = document.View with { ViewAngle = viewAngle } };
        }

        if (document.Settings.SelfShadowMode is not null && tracks.Any(t => t.Kind == TrackKind.SelfShadow))
        {
            document = document with { Settings = document.Settings with { SelfShadowMode = null } };
        }

        return EachModel(document, tracks, (place, model, its) =>
        {
            var now = model.Now;
            ImmutableArray<PmmBoneNow>.Builder? bones = null;
            foreach (var bone in its.Where(t => t.Kind == TrackKind.Bone).Select(t => t.Item))
            {
                var (old, isPhysicsOff) = (now.Bones[bone], model.Bones[bone][KeyEdits.FirstFrom(model.Bones[bone], document.Settings.CurrentFrame)].IsPhysicsOff);
                if (old.IsEdited || old.IsPhysicsOff != isPhysicsOff)
                {
                    (bones ??= now.Bones.ToBuilder())[bone] = old with { IsEdited = false, IsPhysicsOff = isPhysicsOff };
                }
            }

            now = bones is null ? now : now with { Bones = bones.MoveToImmutable() };

            if (its.Any(t => t.Kind == TrackKind.Display) && motion.Display(place, document.Settings.CurrentFrame).Parents is var parents && !parents.SequenceEqual(now.Parents))
            {
                now = now with { Parents = parents };
            }

            return ReferenceEquals(now, model.Now) ? model : model with { Now = now };
        });
    }

    /// <summary>After keys were deleted or moved all that the timeline shows is as the motion has it: <see cref="EditRules.AfterDeleting"/>.</summary>
    public static PmmDocument Shown(PmmDocument document)
    {
        var (motion, frame, place) = (new NowValues(document), document.Settings.CurrentFrame, document.View.SelectedModel);
        if (document.View.IsEditingCamera)
        {
            return motion.StageAt(frame);
        }

        var (old, model) = (document.Models[place].Now.Bones, motion.ModelAt(place, frame));
        return document with
        {
            Models = document.Models.SetItem(place, model with { Now = model.Now with { Bones = [.. model.Now.Bones.Zip(old, EditRules.AfterDeleting)] } }),
        };
    }

    /// <summary>
    /// After registering at another frame than the one shown, which MMD cannot do: what was shown as the motion had it is shown so again, and what was changed
    /// without a key stays.
    /// </summary>
    /// <param name="changed">The tracks that differ between the two.</param>
    public static PmmDocument Followed(PmmDocument before, PmmDocument after, IReadOnlyCollection<TrackRef> changed)
    {
        if (changed.Count == 0)
        {
            return after;
        }

        var frame = after.Settings.CurrentFrame;
        var (old, now) = (new NowValues(before), new NowValues(after));
        after = EachModel(after, changed, FollowModel);
        foreach (var track in changed)
        {
            after = track.Kind switch
            {
                TrackKind.Camera when now.Camera(frame) is var (camera, _, viewAngle) && IsSame(old.Camera(frame), after) =>
                    after with { CameraNow = camera, View = after.View with { ViewAngle = viewAngle } },
                TrackKind.Light when IsSame(old.Light(frame), after.LightNow) => after with { LightNow = now.Light(frame) },
                TrackKind.SelfShadow when EditRules.IsSame(old.SelfShadow(frame).Distance, after.Settings.SelfShadowDistance) =>
                    after with { Settings = after.Settings with { SelfShadowDistance = now.SelfShadow(frame).Distance } },
                TrackKind.Gravity when IsSame(old.Gravity(frame), after.GravityNow) => after with { GravityNow = now.Gravity(frame) },
                TrackKind.Accessory when after.Accessories[track.Owner] is var accessory && IsSame(old.Accessory(track.Owner, frame), accessory.Now) =>
                    after with { Accessories = after.Accessories.SetItem(track.Owner, accessory with { Now = now.Accessory(track.Owner, frame) }) },
                _ => after,
            };
        }

        return after;

        PmmModel FollowModel(int place, PmmModel model, IReadOnlyCollection<TrackRef> its)
        {
            var (bones, morphs) = (model.Now.Bones.ToBuilder(), model.Now.Morphs.ToBuilder());
            // Where a bone gets another parent it jumps, so the keys of the display count for it too.
            var isDisplay = its.Any(t => t.Kind == TrackKind.Display);
            var moved = its.Where(t => t.Kind == TrackKind.Bone).Select(t => t.Item).Concat(isDisplay ? model.ParentableBones.Where(b => (uint)b < (uint)bones.Count) : []);
            foreach (var bone in moved.Distinct())
            {
                bones[bone] = IsSame(old.Bone(place, bone, frame), bones[bone]) ? EditRules.Marked(now.Bone(place, bone, frame), bones[bone].IsEdited) : bones[bone];
            }

            foreach (var track in its.Where(t => t.Kind == TrackKind.Morph))
            {
                morphs[track.Item] = EditRules.IsSame(old.Morph(place, track.Item, frame), morphs[track.Item]) ? now.Morph(place, track.Item, frame) : morphs[track.Item];
            }

            var after = model with { Now = model.Now with { Bones = bones.ToImmutable(), Morphs = morphs.ToImmutable() } };
            if (!isDisplay || !IsSame(old, place, frame, model))
            {
                return after;
            }

            var (isVisible, ik, parents) = now.Display(place, frame);
            return after with { IsVisible = isVisible, Now = after.Now with { Ik = ik, Parents = parents } };
        }
    }

    /// <summary>Whether the panels show something that the motion does not say, which is lost when the frame changes.</summary>
    public static bool HasOwnValues(PmmDocument document)
    {
        var (frame, motion) = (document.Settings.CurrentFrame, new NowValues(document));
        return HasOwnCamera(document, motion)
            || !IsSame(motion.Light(frame), document.LightNow)
            || !EditRules.IsSame(motion.SelfShadow(frame).Distance, document.Settings.SelfShadowDistance)
            || (document.Settings.SelfShadowMode is { } mode && mode != motion.SelfShadow(frame).Mode)
            || !IsSame(motion.Gravity(frame), document.GravityNow)
            || document.Accessories.Index().Any(a => !IsSame(motion.Accessory(a.Index, frame), a.Item.Now))
            || document.Models.Index().Any(m => !IsSame(motion, m.Index, frame, m.Item)
                || m.Item.Now.Bones.Index().Any(b => !IsSame(motion.Bone(m.Index, b.Index, frame), b.Item))
                || m.Item.Now.Morphs.Index().Any(w => !EditRules.IsSame(motion.Morph(m.Index, w.Index, frame), w.Item)));
    }

    /// <summary>
    /// The camera of now as the motion has it: what MMD shows whenever カメラ編 is entered, so that a camera without a key is lost there (mouse_far, after_5). ASSUMED: only that. The same way
    /// was not recorded with a light, a shadow or an accessory without a key.
    /// </summary>
    /// <returns>The same project when nothing would be lost.</returns>
    public static PmmDocument WithoutOwnCamera(PmmDocument document)
    {
        var motion = new NowValues(document);
        return HasOwnCamera(document, motion) && motion.Camera(document.Settings.CurrentFrame) is var (now, _, viewAngle)
            ? document with { CameraNow = now, View = document.View with { ViewAngle = viewAngle } } : document;
    }

    private static bool HasOwnCamera(PmmDocument document, NowValues motion) => !IsSame(motion.Camera(document.Settings.CurrentFrame), document);

    private static PmmDocument EachModel(PmmDocument document, IReadOnlyCollection<TrackRef> tracks, Func<int, PmmModel, IReadOnlyCollection<TrackRef>, PmmModel> change)
    {
        var all = document.Models.ToBuilder();
        foreach (var its in tracks.Where(t => t.Kind is TrackKind.Bone or TrackKind.Morph or TrackKind.Display).GroupBy(t => t.Owner))
        {
            all[its.Key] = change(its.Key, all[its.Key], [.. its]);
        }

        return all.SequenceEqual(document.Models, ReferenceEqualityComparer.Instance) ? document : document with { Models = all.MoveToImmutable() };
    }

    /// <summary>The mark says nothing: MMD leaves it when the value has gone, as the recording delete shows.</summary>
    private static bool IsSame(PmmBoneNow motion, PmmBoneNow shown) =>
        EditRules.IsSame(motion.Move, shown.Move) && EditRules.IsSame(motion.Turn, shown.Turn);

    /// <summary>The values of the display. From when to when a parent holds is none of the user's.</summary>
    private static bool IsSame(NowValues motion, int place, int frame, PmmModel shown)
    {
        var (isVisible, ik, parents) = motion.Display(place, frame);
        return isVisible == shown.IsVisible && ik.SequenceEqual(shown.Now.Ik) && parents.Select(p => Plain(p.Parent)).SequenceEqual(shown.Now.Parents.Select(p => Plain(p.Parent)));
    }

    /// <summary>MMD can leave the number of a bone behind where there is none.</summary>
    private static PmmBoneRef Plain(PmmBoneRef bone) => bone.IsNone ? PmmBoneRef.None : bone.IsGround ? PmmBoneRef.Ground : bone;

    /// <summary>Of where the eye stands only the distance is a value of the panel, and that only when the camera follows nothing.</summary>
    private static bool IsSame((PmmCameraNow Now, float Distance, float ViewAngle) motion, PmmDocument shown) =>
        motion.Now is var its && shown.CameraNow is var now && EditRules.IsSame(its.Position, now.Position) && EditRules.IsSame(its.Angle, now.Angle)
        && its.IsPerspectiveOff == now.IsPerspectiveOff && Plain(its.Follow) == Plain(now.Follow) && (now.Follow.IsBone || EditRules.IsSame(motion.Distance, now.Eye.Z))
        && EditRules.IsSame(motion.ViewAngle, shown.View.ViewAngle);

    private static bool IsSame(PmmLightNow motion, PmmLightNow shown) => EditRules.IsSame(motion.Color, shown.Color) && EditRules.IsSame(motion.Direction, shown.Direction);

    private static bool IsSame(PmmGravityNow motion, PmmGravityNow shown) =>
        EditRules.IsSame(motion.Strength, shown.Strength) && EditRules.IsSame(motion.Direction, shown.Direction) && (motion.Noise, motion.UsesNoise) == (shown.Noise, shown.UsesNoise);

    private static bool IsSame(PmmAccessoryKey motion, PmmAccessoryKey shown) =>
        (motion.IsVisible, motion.Transparency, Plain(motion.Parent), motion.HasShadow) == (shown.IsVisible, shown.Transparency, Plain(shown.Parent), shown.HasShadow)
        && EditRules.IsSame(motion.Position, shown.Position) && EditRules.IsSame(motion.Turn, shown.Turn) && EditRules.IsSame(motion.Size, shown.Size);
}
