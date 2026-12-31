using System.Numerics;

namespace FacetStage.Scene;

/// <summary>A bone of another model that something hangs on: a bone, an accessory or the camera.</summary>
/// <param name="Model">Null for none.</param>
/// <param name="Bone">Position in the bones of <see cref="SceneModel.Data"/>; -1 is the model as a whole.</param>
public readonly record struct OutsideParent(SceneModel? Model, int Bone)
{
    public static readonly OutsideParent None = default;

    public bool IsNone => Model is null;
}

/// <summary>Says where a bone is in the current frame: its world matrix as <see cref="ObjectState.BoneWorlds"/> has it.</summary>
/// <param name="bone">As <see cref="OutsideParent.Bone"/>, so also -1.</param>
public delegate Matrix4x4 BoneWorldSource(SceneModel model, int bone);

public static class BoneWorlds
{
    /// <summary>Where the bones are since they were solved last.</summary>
    public static Matrix4x4 Solved(SceneModel model, int bone) => bone < 0 ? model.Root : model.Worlds[bone];

    /// <summary>All bones where the model file puts them.</summary>
    public static Matrix4x4 AtRest(SceneModel model, int bone) =>
        bone < 0 ? Matrix4x4.Identity : Matrix4x4.CreateTranslation(model.Data.Bones[bone].Position);
}
