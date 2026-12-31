namespace FacetStage.Formats;

/// <summary>
/// What MMD 9.32 writes into a project of a model, from the model's own file. For a model that is put in, and for a project of version 0001, which does not say it. Held against the
/// projects of the recordings that MMD wrote, see ModelPanelTests.
/// </summary>
public static class ModelInProject
{
    /// <summary>What MMD writes for a PMX without an English name, whatever number the model has (pmx_rules: 2 to 5).</summary>
    public const string NoEnglishName = "Null_00";

    /// <summary>The marks for open and closed groups stand in this order: the first display frame, the row of the display, the other frames.</summary>
    private const int Display = 1;

    /// <summary>
    /// How many marks there are, and so <see cref="PmmModelPanel.FrameRows"/>: one for each display frame and one for the row of the display, but none for the frame of the expressions
    /// when it is empty (ダミーボーン.pmd, ik_bones, look_materials; nomorph and emptyexpr of pmx_rules). Other empty frames count (pmx_rules). The file has one byte for the number; nothing is lost but the marks of the frames behind.
    /// </summary>
    public static int FrameMarks(ModelData model) => Math.Min(model.DisplayFrames.Length + Display - (FrameWithoutMark(model) >= 0 ? 1 : 0), byte.MaxValue);

    /// <summary>Which mark a display frame has: its place in <see cref="PmmModelPanel.OpenFrames"/>. That of <see cref="FrameWithoutMark"/> has none.</summary>
    /// <param name="marks">How many there are. A project of version 0001, and one of an earlier FacetStage, can have one for each frame all the same.</param>
    public static int MarkOf(ModelData model, int frame, int marks) =>
        frame == 0 ? 0 : frame + Display - (FrameWithoutMark(model) is >= 0 and var none && none < frame && marks < model.DisplayFrames.Length + Display ? 1 : 0);

    /// <summary>
    /// The display frame for the expressions when nothing is in it, whether the model has expressions or not; else -1. ASSUMED: the same in a PMD that has expressions and shows none of them; of
    /// PMD only those without any were recorded.
    /// </summary>
    public static int FrameWithoutMark(ModelData model)
    {
        var expressions = Array.FindIndex(model.DisplayFrames, Math.Min(1, model.DisplayFrames.Length), f => f.Special);
        return expressions >= 0 && model.DisplayFrames[expressions].Elements.Length == 0 ? expressions : -1;
    }

    /// <summary>For a PMD without an English name MMD takes the other one (ik_bones, look_materials), for a PMX its own word (IA).</summary>
    public static Cp932Text NameEnglish(ModelData model) =>
        ((Cp932Text)(model.NameEnglish.Length > 0 ? model.NameEnglish : model.Format == ModelFormat.Pmd ? model.Name : NoEnglishName)).ForProject();

    /// <summary>
    /// What can hang on another model: the model itself, then every bone that has an IK, whatever else it is, and every one that can be moved, is seen and does not turn about one axis
    /// only (look_edge: 軸固定); but none that an IK turns or pulls, its links and its target (model_add, after_2: 足根, 足中 and 足先 are not there). Whether it can be turned or operated counts for
    /// nothing. All confirmed with a bone of each kind (pmx_rules) and v4x_hair.
    /// </summary>
    public static int[] ParentableBones(ModelData model)
    {
        var pulled = model.Bones.Where(b => b.Ik is not null).SelectMany(b => b.Ik!.Links.Select(l => l.Bone).Append(b.Ik.Target)).ToHashSet();
        return [-1, .. Enumerable.Range(0, model.Bones.Length).Where(i => CanHang(model.Bones[i].Flags) && !pulled.Contains(i))];

        static bool CanHang(BoneFlags flags) => (flags & BoneFlags.Ik) != 0 || (flags & (BoneFlags.Movable | BoneFlags.Visible | BoneFlags.FixedAxis)) == (BoneFlags.Movable | BoneFlags.Visible);
    }
}
