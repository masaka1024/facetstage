using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>What a project file says about a model besides its motion. MMD does not read a project without it.</summary>
public sealed class ModelInfo
{
    private const int WholeModel = -1;

    public ModelInfo(ModelData data)
    {
        Name = AsWritten(data.Name);
        // MMD shows this in place of a missing English name.
        NameEnglish = data.NameEnglish.Length > 0 ? data.NameEnglish : "Null_00";
        Bones = [.. data.Bones.Select(b => AsWritten(b.Name))];
        Morphs = [.. data.Morphs.Select(m => AsWritten(m.Name))];
        IkBones = data.IkOrder;
        // Seen in projects saved by MMD: the model itself, then every bone that can be moved or has IK.
        ParentableBones = [WholeModel, .. Enumerable.Range(0, data.Bones.Length).Where(i => (data.Bones[i].Flags & (BoneFlags.Movable | BoneFlags.Ik)) != 0)];
        SelectedMorphs = [.. Enumerable.Range(1, 4).Select(panel => Array.FindIndex(data.Morphs, m => m.Panel == panel))];
        FrameRows = data.DisplayFrames.Length + 1;
    }

    public static ModelInfo Load(string path) => new(ModelLoader.Load(path));

    public string Name { get; }
    public string NameEnglish { get; }
    public string[] Bones { get; }
    public string[] Morphs { get; }
    public int[] IkBones { get; }

    /// <summary>What can hang on a bone of another model: -1 for the whole model, or a bone.</summary>
    public int[] ParentableBones { get; }

    /// <summary>The first morph of each of the four panels.</summary>
    public int[] SelectedMorphs { get; }
    public int FrameRows { get; }

    /// <summary>With "?" for what Shift_JIS lacks: only the names of our own model for such names change.</summary>
    private static string AsWritten(string name) => ((Cp932Text)name).ForProject();

    public int Bone(string name) => Find(Bones, name);

    public int Morph(string name) => Find(Morphs, name);

    private int Find(string[] names, string name)
    {
        var index = Array.IndexOf(names, name);
        return index >= 0 ? index : throw new ArgumentException($"「{Name}」に「{name}」がありません。");
    }
}
