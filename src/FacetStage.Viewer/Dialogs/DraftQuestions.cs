using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>英語名編集.</summary>
/// <param name="Model">As its file has it; for the Japanese names.</param>
/// <param name="Names">Those of now.</param>
internal sealed record EnglishNamesQuestion(ModelData Model, EnglishNames Names)
{
    /// <summary>Why a text cannot be a name, for the user; null when it can. What was there before always can.</summary>
    /// <param name="index">Which of its kind.</param>
    public string? Refusal(EnglishNameKind kind, int index, string text) => text == Of(kind, index) ? null : ModelDraftEdits.NameRefusal(Model, kind, index, text);

    private string Of(EnglishNameKind kind, int index) => kind switch
    {
        EnglishNameKind.Model => Names.Model,
        EnglishNameKind.Comment => Names.Comment,
        EnglishNameKind.Bone => Names.Bones[index],
        EnglishNameKind.Morph => Names.Morphs[index],
        _ => Names.Frames[index],
    };
}

/// <summary>ﾄｩｰﾝﾃｸｽﾁｬ変更.</summary>
/// <param name="Names">The ten of now.</param>
/// <param name="CanChange">For each whether another one would be seen anywhere.</param>
/// <param name="Choices">What each can be.</param>
internal sealed record ToonQuestion(string[] Names, bool[] CanChange, string[] Choices);
