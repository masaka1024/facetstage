using System.Numerics;

namespace FacetStage.Viewer;

/// <summary>What one of the windows for a file is for.</summary>
/// <param name="Folder">Where to begin; null for where Windows was the last time.</param>
internal sealed record FileQuestion(string Title, string Filter, string? Folder)
{
    /// <summary>What to propose where a file is to be written.</summary>
    public string Name { get; init; } = "";

    /// <summary>For each kind of the filter the endings that a name can have, the usual one first. Empty where the name stays as the user has written it.</summary>
    public string[][] Endings { get; init; } = [];
}

/// <summary>Where a file is to be written.</summary>
/// <param name="Kind">The place in the filter of the kind that was chosen, from 0 on.</param>
internal sealed record FileAnswer(string File, int Kind);

/// <summary>In which order things come: モデル描画順, モデル計算順 and アクセサリ編集.</summary>
/// <param name="Names">In their present order.</param>
internal sealed record OrderQuestion(string Title, string[] Names)
{
    /// <summary>Whether they can get other names here.</summary>
    public bool CanRename { get; init; }

    /// <summary>How many of them come before the models; null when that is not asked.</summary>
    public int? BeforeModels { get; init; }
}

/// <param name="Order">The first comes first: where it stood in <see cref="OrderQuestion.Names"/>, and its name.</param>
internal sealed record OrderAnswer((int Place, string Name)[] Order, int BeforeModels);

/// <summary>What something can hang on.</summary>
/// <param name="Bones">Empty when there is nothing to choose.</param>
/// <param name="First">The bone with which it begins when this is chosen.</param>
internal sealed record ParentChoice(string Name, string[] Bones, int First);

/// <summary>外部親設定.</summary>
/// <param name="Bones">Those that can hang on another model.</param>
/// <param name="First">Which of them is shown at first.</param>
/// <param name="Parents">First none, then the ground, then the other models.</param>
/// <param name="Now">What the bone hangs on now: places in <paramref name="Parents"/> and in its bones.</param>
/// <param name="Kept">対象ボーンの相対位置角度(自動計算): place and degrees with which the bone stays where it is; null when nobody can say.</param>
internal sealed record ParentQuestion(string[] Bones, int First, ParentChoice[] Parents, Func<int, (int Parent, int Bone)> Now, Func<ParentAnswer, (Vector3 Place, Vector3 Angles)?> Kept);

/// <param name="Bone">Place in <see cref="ParentQuestion.Bones"/>.</param>
/// <param name="Parent">Place in <see cref="ParentQuestion.Parents"/>.</param>
/// <param name="ParentBone">Place in its bones; -1 when it has none.</param>
/// <param name="KeepsThePlace">フレーム登録 instead of 外親登録.</param>
internal readonly record struct ParentAnswer(int Bone, int Parent, int ParentBone, bool KeepsThePlace);
