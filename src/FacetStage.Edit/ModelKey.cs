using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// Which model of a project something is remembered for, whatever is edited, comes or goes. Its number would not do, as a new model gets that of a removed one, also with the same file. No edit
/// changes the list of its bones, undo brings the same one back, and every model that is added has one of its own.
/// </summary>
public readonly record struct ModelKey
{
    private readonly int _number;
    private readonly Cp932Text _file;
    private readonly ImmutableArray<Cp932Text> _bones;

    public ModelKey(PmmModel model) => (_number, _file, _bones) = (model.Number, model.File, model.BoneNames);
}
