using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>ベイク: makes a project whose swing is in its keys, so that it needs no physics, of what was taken down while physics played it.</summary>
public static class BakeEdits
{
    /// <summary>Numbers of MMD's menu 物理演算, see <see cref="PmmSettings.PhysicsMode"/>.</summary>
    private const int Off = 0, Always = 1, OnOff = 2, Trace = 3;

    /// <summary>
    /// Another project, in which the bones have a key at every frame from 0 to the last one instead of those that they had there, and the IKs that would turn these bones are off as long. What they had behind that
    /// stays, but with 物理オフ, or they would begin to swing there while other models do. Models that are not among the baked ones go on swinging.
    /// </summary>
    /// <param name="last">The last frame that was baked.</param>
    /// <param name="mode">With which it was calculated: as <see cref="PmmSettings.PhysicsMode"/>, but not always that of the project.</param>
    /// <exception cref="ArgumentException">A bone has more or fewer poses than there are frames.</exception>
    public static PmmDocument Apply(PmmDocument document, ImmutableArray<BakedModel> baked, int last, int mode)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(last);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(last, KeyEdits.LastFrame);
        var curves = EditRules.CurvesWithoutSetting(null, isCamera: false);
        var goesOn = HasKeyBehind(document, last);
        var keys = new Dictionary<TrackRef, PmmKey[]>();
        foreach (var (index, tracks, ikOff) in baked)
        {
            foreach (var track in tracks)
            {
                if (track.Poses.Length != last + 1)
                {
                    throw new ArgumentException($"There are {track.Poses.Length} poses for {last + 1} frames.", nameof(baked));
                }

                keys[new TrackRef(TrackKind.Bone, index, track.Bone)] =
                [
                    .. track.Poses.Select((pose, frame) => new PmmBoneKey(frame, pose.Move, pose.Turn, curves, IsPhysicsOff: true, IsSelected: false)),
                    .. document.Models[index].Bones[track.Bone].Where(key => key.Frame > last).Select(key => key with { IsPhysicsOff = true }),
                ];
            }

            if (!ikOff.IsEmpty)
            {
                keys[new TrackRef(TrackKind.Display, index, 0)] = [.. DisplayKeys(document.Models[index].Display, ikOff, last, goesOn)];
            }
        }

        var after = Tracks.Edit(document, keys.Keys, new KeyPasting(keys, keepsSelection: true), out _);
        var isBaked = baked.Where(model => !model.Bones.IsEmpty).Select(model => model.Model).ToHashSet();
        var swings = Enumerable.Range(0, after.Models.Length).Where(i => !isBaked.Contains(i) && CanSwing(after.Models[i])).ToArray();
        if (mode == Always)
        {
            // These marks did not count, and with the other mode they would.
            after = after with { Models = [.. after.Models.Select((model, i) => swings.Contains(i) ? WithoutMarks(model) : model)] };
        }

        var now = new NowValues(after);
        return EditRules.WithReach(document, after with
        {
            Models = [.. after.Models.Select((model, i) => isBaked.Contains(i) ? now.ModelAt(i, document.Settings.CurrentFrame) : model)],
            Settings = after.Settings with { PhysicsMode = swings.Length == 0 ? Off : mode == Trace ? Trace : OnOff },
        });
    }

    /// <summary>
    /// Whether the swing of a model is in its keys: all bones that physics moves have a key with 物理オフ at the frames 0 and 1. The keys behind do not count, as the user may have changed them since.
    /// Not when the file of the model is missing.
    /// </summary>
    public static bool IsBaked(PmmModel model) =>
        PhysicsKeys.BonesOf(model) is { IsEmpty: false } bones && bones.All(bone => model.Bones[bone] is [{ Frame: 0, IsPhysicsOff: true }, { Frame: 1, IsPhysicsOff: true }, ..]);

    /// <summary>
    /// Whether loading a motion brings keys with 物理オフ to bones that physics moves, while the project is set to 常に演算: these marks do not count there, and the swing would be calculated anew instead of
    /// taken from the keys. Not when the file of the model is missing.
    /// </summary>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>: the one that is to get the motion.</param>
    public static bool NeedsOnOffMode(PmmDocument document, int model, VmdData motion) =>
        document.Settings.PhysicsMode == Always && PhysicsKeys.BonesOf(document.Models[model]) is { IsEmpty: false } moved && MotionFiles.MarkedBones(document.Models[model], motion).Any(moved.Contains);

    /// <summary>Whether another model has a key with 物理オフ on a bone that physics moves. With 常に演算 it does not count, and with <see cref="WithOnOffMode"/> this model may swing in another way.</summary>
    /// <param name="model">The one that does not matter: position in <see cref="PmmDocument.Models"/>.</param>
    public static bool HasMarksElsewhere(PmmDocument document, int model) =>
        document.Models.Index().Any(m => m.Index != model && PhysicsKeys.BonesOf(m.Item).Any(bone => m.Item.Bones[bone].Any(key => key.IsPhysicsOff)));

    /// <summary>The project with オン/オフモード, in which the marks of all models count.</summary>
    public static PmmDocument WithOnOffMode(PmmDocument document) => document with { Settings = document.Settings with { PhysicsMode = OnOff } };

    /// <summary>How many keys the display of a model has after <see cref="Apply"/>, before anything was calculated.</summary>
    internal static int CountDisplay(PmmDocument document, int model, int last)
    {
        var (keys, ikOff) = (document.Models[model].Display, ProjectBones.IkOnPhysics(document.Models[model]));
        return ikOff.IsEmpty ? keys.Length : DisplayKeys(keys, ikOff, last, HasKeyBehind(document, last)).Count() + keys.Count(key => key.Frame > last);
    }

    /// <summary>The keys up to the last baked frame with these IKs off, and one behind it that has them again as they were, when the project goes on.</summary>
    private static IEnumerable<PmmDisplayKey> DisplayKeys(ImmutableArray<PmmDisplayKey> keys, ImmutableArray<int> ikOff, int last, bool goesOn)
    {
        var then = keys[0];
        if (then.Frame > 0)
        {
            // In front of its first key the track has the value of that one.
            yield return Without(then) with { Frame = 0, IsSelected = false };
        }

        foreach (var key in keys.TakeWhile(key => key.Frame <= last))
        {
            then = key;
            yield return Without(key);
        }

        // One of the project that is there already is not among those that are pasted, and stays.
        if (goesOn && !keys.Any(key => key.Frame == last + 1))
        {
            yield return then with { Frame = last + 1, IsSelected = false };
        }

        PmmDisplayKey Without(PmmDisplayKey key) => key with { Ik = [.. key.Ik.Select((isOn, ik) => isOn && !ikOff.Contains(ik))] };
    }

    /// <summary>Also with bones that only the file of the model has: they get no keys, but physics moves them. Without the file nobody knows.</summary>
    private static bool CanSwing(PmmModel model) => model.Data is null || !PhysicsKeys.BonesOf(model).IsEmpty || !ProjectBones.SwingNotInProject(model).IsEmpty;

    private static PmmModel WithoutMarks(PmmModel model)
    {
        var (bones, now) = (model.Bones.ToBuilder(), model.Now.Bones.ToBuilder());
        foreach (var bone in PhysicsKeys.BonesOf(model))
        {
            if (bones[bone].Any(key => key.IsPhysicsOff))
            {
                bones[bone] = [.. bones[bone].Select(key => key.IsPhysicsOff ? key with { IsPhysicsOff = false } : key)];
            }

            now[bone] = now[bone].IsPhysicsOff ? now[bone] with { IsPhysicsOff = false } : now[bone];
        }

        return model with { Bones = bones.MoveToImmutable(), Now = model.Now with { Bones = now.MoveToImmutable() } };
    }

    /// <summary>Whether anything in the project still changes after a frame.</summary>
    private static bool HasKeyBehind(PmmDocument document, int frame)
    {
        return document.Models.Any(m => IsBehind(m.Display) || m.Bones.Any(IsBehind) || m.Morphs.Any(IsBehind)) || document.Accessories.Any(a => IsBehind(a.Keys))
            || IsBehind(document.Camera) || IsBehind(document.Light) || IsBehind(document.SelfShadow) || IsBehind(document.Gravity);

        bool IsBehind<T>(ImmutableArray<T> keys) where T : PmmKey => keys[^1].Frame > frame;
    }
}
