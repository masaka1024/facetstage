using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>The bones that a project means by numbers, in the model files that are there.</summary>
public sealed class ProjectBones(PmmDocument document)
{
    /// <returns>
    /// The position in <see cref="PmmDocument.Models"/> and that in the bones of <see cref="PmmModel.Data"/>, -1 for the whole model; null when the reference
    /// is none or the ground, or the model or the bone is not there.
    /// </returns>
    public (int Model, int Bone)? Find(PmmBoneRef reference) => Match(reference) is var (model, bone, _) ? (model, bone) : null;

    /// <summary>The same, and whether nobody can be sure that it is this bone: see <see cref="NameMap.Match"/>.</summary>
    public (int Model, int Bone, bool IsGuess)? Match(PmmBoneRef reference)
    {
        if (!reference.IsBone || document.FindModel(reference.Model) is not { Data: not null } source)
        {
            return null;
        }

        var model = document.Models.IndexOf(source);
        if (reference.Bone == -1)
        {
            return (model, -1, false);
        }

        var bones = NameMap.OfBones(source.BoneNames, source.Data);
        return (uint)reference.Bone < (uint)bones.Places.Length && bones.Places[reference.Bone] is >= 0 and var place ? (model, place, bones.IsGuess[reference.Bone]) : null;
    }

    /// <summary>For each entry of <see cref="PmmModel.BoneNames"/>, whether physics moves it; null when the model file is missing.</summary>
    public static bool[]? MovedByPhysics(PmmModel model)
    {
        if (model.Data is not { } data)
        {
            return null;
        }

        var moved = MovedIn(data);
        return [.. Places(model, data).Select(b => b >= 0 && moved.Contains(b))];
    }

    /// <summary>
    /// The IKs that have a bone in their chain that physics moves, at least one: positions in <see cref="PmmModel.IkBones"/>. While physics moves it they leave the chain alone
    /// (<see cref="MmdAssumptions.IkOnSwinging"/>), but not when keys do. None when the model file is missing.
    /// </summary>
    public static ImmutableArray<int> IkOnPhysics(PmmModel model)
    {
        if (model.Data is not { } data)
        {
            return [];
        }

        var (places, moved) = (Places(model, data), MovedIn(data));
        return [.. model.IkBones.Index().Where(ik => (uint)ik.Item < (uint)places.Length && places[ik.Item] >= 0 && IsOnPhysics(data.Bones[places[ik.Item]], moved)).Select(ik => ik.Index)];
    }

    /// <summary>
    /// The bones that may need keys for the swing to be there without physics: those that physics moves, and the others in the chains of <see cref="IkOnPhysics"/>. None when the model file is missing.
    /// </summary>
    /// <returns>
    /// Position in <see cref="PmmModel.BoneNames"/> and in the file. Iks is null for a bone that physics moves; for another it has the bones of the file whose IK turns it, and only when one of
    /// these works it needs keys.
    /// </returns>
    public static ImmutableArray<(int Bone, int Place, int[]? Iks)> InSwing(PmmModel model)
    {
        if (model.Data is not { } data)
        {
            return [];
        }

        var (places, moved) = (Places(model, data), MovedIn(data));
        var iks = IkOnPhysics(model).Select(ik => places[model.IkBones[ik]]).ToArray();
        return [.. places.Index().Where(b => b.Item >= 0)
            .Select(b => (Bone: b.Index, Place: b.Item, Iks: moved.Contains(b.Item) ? null : iks.Where(ik => data.Bones[ik].Ik!.Links.Any(link => link.Bone == b.Item)).ToArray()))
            .Where(b => b.Iks is not { Length: 0 })];
    }

    /// <summary>The bones that physics moves and that the project does not know, so that nothing can give them a key: positions in the file. None when the model file is missing.</summary>
    public static ImmutableArray<int> SwingNotInProject(PmmModel model) =>
        model.Data is { } data ? [.. MovedIn(data).Where(bone => (uint)bone < (uint)data.Bones.Length).Except(Places(model, data)).Order()] : [];

    /// <param name="moved">See <see cref="MovedIn"/>.</param>
    internal static bool IsOnPhysics(Bone ik, HashSet<int> moved) => ik.Ik?.Links.Any(link => moved.Contains(link.Bone)) == true;

    /// <summary>The bones of a file that have a body which physics moves.</summary>
    internal static HashSet<int> MovedIn(ModelData data)
    {
        const byte followsItsBone = 0;
        return [.. data.RigidBodies.Where(b => b.Mode != followsItsBone).Select(b => b.Bone)];
    }

    /// <summary>
    /// For each entry of <see cref="PmmModel.BoneNames"/> and <see cref="PmmModel.MorphNames"/> its position in <see cref="PmmModel.Data"/>, -1 for one that is not there; null when the
    /// model file is missing. Both are kept for the next one who asks, and not to be changed.
    /// </summary>
    public static (int[] Bones, int[] Morphs)? PlacesInFile(PmmModel model) =>
        model.Data is not { } data ? null : (Places(model, data), ImmutableCollectionsMarshal.AsArray(NameMap.OfMorphs(model.MorphNames, data).Places)!);

    private static int[] Places(PmmModel model, ModelData data) => ImmutableCollectionsMarshal.AsArray(NameMap.OfBones(model.BoneNames, data).Places)!;
}
