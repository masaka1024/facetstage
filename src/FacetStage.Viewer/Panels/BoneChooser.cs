using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>Two lists that belong together: a model, or none, and one of its bones. For what the camera follows and for the parent of an accessory.</summary>
/// <param name="none">What the first list says for no model.</param>
internal sealed class BoneChooser(PanelCombo models, PanelCombo bones, Func<string> none)
{
    /// <summary>The names in the list of the bones, kept as long as it is the same model with the same English names: an edit of those makes other <see cref="PmmModel.Data"/>.</summary>
    private ((ModelData? Data, ImmutableArray<Cp932Text> Bones, Language Language) Of, string[] Names) _names = ((null, [], Language.Japanese), []);

    /// <summary>What is meant when the user has chosen in the list of the models: first its センター, and what was when it is the same model or has no bones.</summary>
    /// <param name="chosen">0 for none.</param>
    public static PmmBoneRef Chosen(PmmDocument document, PmmBoneRef now, int chosen) => chosen == 0 ? PmmBoneRef.None
        : document.Models[chosen - 1] is var model && now.Model == model.Number || model.BoneNames.IsEmpty ? now : new PmmBoneRef(model.Number, EditingView.CentreOf(model));

    /// <param name="now">Null when there is nothing for which to choose.</param>
    public void Show(PmmDocument? document, PmmBoneRef? now, bool canEdit)
    {
        var place = now is { IsBone: true } bone ? document!.Models.Select(m => m.Number).ToList().IndexOf(bone.Model) : -1;
        var model = place < 0 ? null : document!.Models[place];
        var of = (model?.Data, model?.BoneNames ?? [], Speech.Current);
        if (_names.Of != of)
        {
            _names = (of, model is null ? [] : [.. SpokenNames.OfBones(model)]);
        }

        models.Show(now is null ? [] : [none(), .. document!.Models.Select(SpokenNames.Of)], now is null ? -1 : place + 1);
        models.Enabled = canEdit && now is not null;
        bones.Show(_names.Names, place >= 0 && now!.Value.Bone < _names.Names.Length ? now.Value.Bone : -1);
        bones.Enabled = canEdit && place >= 0;
    }
}
