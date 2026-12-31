using System.Collections.Immutable;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>What of a baked model goes into its motion.</summary>
public enum BakedPart
{
    /// <summary>The bones that got keys, and the display with the IKs. The rest of the model keeps the motion that it has where this is loaded.</summary>
    SwingOnly,

    /// <summary>All bones and expressions as well.</summary>
    Everything,
}

/// <summary>
/// A model of a project of <see cref="BakeEdits.Apply"/> as a motion, with all keys, also those behind the last baked frame. Frame 0 is that of the project. A bone that has the name of another one in the
/// file is left out, also when only this other one is not written: who loads it would move that one.
/// </summary>
public static class BakedMotions
{
    /// <summary>What is not longer is no more than the difference from MMD that is allowed for a baked bone, and nobody sees it.</summary>
    private const float LeastMove = 0.001f;

    /// <param name="baked">After <see cref="BakeEdits.Apply"/>.</param>
    /// <exception cref="EditException">It is so large that it could not be read again; ask <see cref="SizeOf"/> before.</exception>
    public static VmdData Of(PmmDocument baked, BakedModel model, BakedPart part) =>
        MotionFiles.SaveMotion(Selected(baked, model.Model, [.. model.Bones.Select(track => track.Bone)], part, withAlike: false), model.Model, first: 0);

    /// <summary>What the motion cannot say, or says so that it is changed when it is loaded, for the user; empty when all is well. Nothing has to be baked for it.</summary>
    /// <param name="document">The project that is to be baked.</param>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    public static ImmutableArray<string> Lost(PmmDocument document, int model, BakedPart part)
    {
        var (source, swing) = (document.Models[model], Swing(document.Models[model]));
        var isChanged = MotionFiles.ChangedWhenLoaded(source);
        var (bones, _, _, ik) = MotionFiles.InMotion(source);

        // How the swing will turn nobody knows yet. Of the others the keys are there.
        var turned = source.Bones.Index().Where(b => bones.Contains(b.Index) && (swing.Contains(b.Index) ? isChanged(b.Index, null) : part == BakedPart.Everything && b.Item.Any(key => isChanged(b.Index, key.Turn))))
            .Select(b => b.Index).ToArray();
        List<string> lost = [.. MotionFiles.LostWhenSaved(Selected(document, model, swing, part, withAlike: true), model, isPose: false, bone => part == BakedPart.SwingOnly && !swing.Contains(bone))];
        var names = ItemNames.OfBones(source);
        if (ProjectBones.IkOnPhysics(source).Where(cut => !ik.Contains(cut)).ToArray() is { Length: > 0 } on)
        {
            lost.Add(MotionTexts.SwingWithIk([.. on.Select(cut => TimelineRows.Shown(names[source.IkBones[cut]]))]));
        }

        if (turned.Length > 0)
        {
            lost.Add(MotionTexts.OneAxis([.. turned.Select(bone => names[bone])]));
        }

        return lost.Count == 0 ? [] : [.. lost, MotionTexts.RatherProject];
    }

    /// <summary>What MMD leaves out when it loads the motion, for the user; null when that is nothing. Nothing is left out of the file for it, as FacetStage reads all.</summary>
    /// <param name="model">For which the motion was made.</param>
    public static string? LostInMmd(PmmModel model, VmdData motion)
    {
        var lost = MovesLostInMmd(model, motion);
        if (lost.IsEmpty)
        {
            return null;
        }

        var names = ItemNames.OfBones(model);
        return MotionTexts.OnlyTurnedInMmd([.. lost.Select(bone => TimelineRows.Shown(names[bone.Bone]))], lost[0].Length) + Speech.Say("", " ") + MotionTexts.RatherProject;
    }

    /// <summary>
    /// The bones whose moves MMD does not take from the motion (<see cref="MmdAssumptions.TakesMoveFromMotion"/>) although they are longer than <see cref="LeastMove"/>, and how long the longest of each is;
    /// the longest first. None when the file of the model is missing.
    /// </summary>
    internal static ImmutableArray<(int Bone, float Length)> MovesLostInMmd(PmmModel model, VmdData motion)
    {
        if (model.Data is not { } data)
        {
            return [];
        }

        var (places, takes) = (ProjectBones.PlacesInFile(model)!.Value.Bones, MmdAssumptions.TakesMoveFromMotion(data));
        return [.. MotionFiles.Fitting(model, motion).Where(t => places[t.Bone] >= 0 && !takes[places[t.Bone]])
            .Select(t => (t.Bone, Length: t.Track.Keys.Max(key => key.Move.Length()))).Where(b => b.Length > LeastMove).OrderByDescending(b => b.Length)];
    }

    /// <summary>
    /// How many bytes the file will have, before anything is baked. It can be less when an IK that has a bone of physics in its chain turns others as well: whether these need keys is known only
    /// afterwards. More than <see cref="VmdReader.MaxSize"/> nobody can read here.
    /// </summary>
    /// <param name="document">The project that is to be baked.</param>
    /// <param name="model">Position in <see cref="PmmDocument.Models"/>.</param>
    /// <param name="last">The last frame to be baked.</param>
    public static long SizeOf(PmmDocument document, int model, int last, BakedPart part)
    {
        var (source, swing) = (document.Models[model], Swing(document.Models[model]));
        var (bones, _, morphs, ik) = MotionFiles.InMotion(source);
        var ofBones = bones.Sum(bone => swing.Contains(bone) ? last + 1L + source.Bones[bone].Count(key => key.Frame > last) : part == BakedPart.Everything ? source.Bones[bone].Length : 0);
        long display = BakeEdits.CountDisplay(document, model, last);
        return VmdWriter.SizeOf(ofBones, part == BakedPart.Everything ? morphs.Sum(morph => (long)source.Morphs[morph].Length) : 0, 0, 0, 0, display, display * ik.Count);
    }

    /// <summary>All that may get keys.</summary>
    private static HashSet<int> Swing(PmmModel model) => [.. ProjectBones.InSwing(model).Select(bone => bone.Bone)];

    /// <summary>The project with just these keys of the model selected, whatever the user has selected.</summary>
    /// <param name="swing">The bones that have keys of the swing.</param>
    /// <param name="withAlike">For what is said to the user: also the bones that cannot be told from another in the file, and that other one, even if it is not to be written.</param>
    private static PmmDocument Selected(PmmDocument document, int model, HashSet<int> swing, BakedPart part, bool withAlike)
    {
        var source = document.Models[model];
        var (inFile, alike, _, _) = MotionFiles.InMotion(source);
        HashSet<int> bones = part == BakedPart.Everything ? [.. Enumerable.Range(0, source.Bones.Length)] : swing;
        bones = withAlike ? [.. bones, .. bones.Where(alike.ContainsKey).Select(bone => alike[bone])] : [.. bones.Where(inFile.Contains)];
        return document with
        {
            Models = document.Models.SetItem(model, source with
            {
                Bones = [.. source.Bones.Select((keys, bone) => With(keys, bones.Contains(bone)))],
                Morphs = [.. source.Morphs.Select(keys => With(keys, part == BakedPart.Everything))],
                Display = With(source.Display, true),
            }),
        };

        static ImmutableArray<T> With<T>(ImmutableArray<T> keys, bool isSelected) where T : PmmKey =>
            keys.All(key => key.IsSelected == isSelected) ? keys : [.. keys.Select(key => key.IsSelected == isSelected ? key : (T)((PmmKey)key with { IsSelected = isSelected }))];
    }
}
