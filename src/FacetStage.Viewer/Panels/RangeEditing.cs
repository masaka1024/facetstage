using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>範囲選択 below the timeline: whose keys are meant, from where to where, and the button.</summary>
internal sealed class RangeEditing
{
    private readonly TimelineButtons _buttons;
    private readonly Editor _editor;

    /// <summary>For 選択表情, by the model: the expression that the user chose last in this project.</summary>
    private readonly Dictionary<ModelKey, int> _morphs = [];
    private EditSession? _edited;

    /// <summary>
    /// The place in the list for the camera. MMD writes it into the file over that of the model that was last worked on (range_camera), which then has another one; so it stays in the window.
    /// </summary>
    private int _cameraTarget;

    /// <summary>By the model: the place of an entry that MMD does not have. The file gets the usual one instead, so this too stays in the window.</summary>
    private readonly Dictionary<ModelKey, int> _ownTargets = [];

    /// <summary>What the list has for a model, kept as long as that is the same: in a large one there are hundreds.</summary>
    private (ModelData? Data, ImmutableArray<Cp932Text> Bones, ImmutableArray<Cp932Text> Morphs, Language Language, Offer Offer) _offered = (null, default, default, Language.Japanese, new([], 0));

    public RangeEditing(TimelineButtons buttons, CommandTable commands, Editor editor)
    {
        (_buttons, _editor) = (buttons, editor);
        buttons.Target.Chosen += Choose;
        commands.Attach(Command.SelectRange, Select, () => editor.CanEdit);
    }

    /// <summary>The user has chosen an expression in the timeline or on the panel.</summary>
    /// <param name="morph">Position in <see cref="PmmModel.MorphNames"/>.</param>
    public void ChooseMorph(int morph)
    {
        if (_editor.Edit is { Document: var document } && PanelEditing.ModelOf(document) is { } model)
        {
            _morphs[new(document.Models[model])] = morph;
        }
    }

    public void ShowState()
    {
        if (_edited != _editor.Edit)
        {
            _edited = _editor.Edit;
            _morphs.Clear();
            _ownTargets.Clear();
            _cameraTarget = 0;
        }

        (_buttons.Target.Enabled, _buttons.FromBox.Enabled, _buttons.ToBox.Enabled) = (_editor.CanEdit, _editor.CanEdit, _editor.CanEdit);
        if (_edited is not { Document: var document })
        {
            _buttons.Target.Show([], -1);
            return;
        }

        var offer = OfferOf(document);
        _buttons.Target.Show(offer.Names, PlaceOfChosen(document, offer));
    }

    private void Select() => _editor.Select(document =>
    {
        var morph = PanelEditing.ModelOf(document) is { } model && _morphs.TryGetValue(new(document.Models[model]), out var chosen) ? chosen : (int?)null;
        var targets = KeyRanges.Targets(document, morph);
        return KeyRanges.Select(document, targets[PlaceOfChosen(document, OfferOf(document))], (int)_buttons.FromBox.Value, (int)_buttons.ToBox.Value);
    });

    private void Choose(int place)
    {
        if (_editor.Edit is not { Document: var document })
        {
            return;
        }

        if (PanelEditing.ModelOf(document) is not { } model)
        {
            _cameraTarget = place;
            return;
        }

        var isInMmd = place < OfferOf(document).InMmd;
        if (isInMmd)
        {
            _ownTargets.Remove(new(document.Models[model]));
        }
        else
        {
            _ownTargets[new(document.Models[model])] = place;
        }

        // It goes into the file, as with MMD, but is no change that has to be saved.
        _editor.Select(d => d with { Settings = d.Settings with { Ranges = [.. d.Models.Select((m, i) => (m.Number, i != model ? Known(d, i) : isInMmd ? place : KeyRanges.UsualTarget))] } });
    }

    /// <summary>That of another model, which is written along with it. A number that MMD does not know is not passed on.</summary>
    private static int Known(PmmDocument document, int model)
    {
        var place = PlaceInFile(document, model);
        var targets = KeyRanges.Targets(document with { View = document.View with { SelectedModel = model } });
        return (uint)place < (uint)targets.Length && targets[place].IsInMmd ? place : KeyRanges.UsualTarget;
    }

    private static int PlaceInFile(PmmDocument document, int model) =>
        (document.Settings.Ranges ?? []).FirstOrDefault(range => range.Model == document.Models[model].Number, (Model: 0, Range: KeyRanges.UsualTarget)).Range;

    /// <summary>A file can name an entry that is not there, as after the model was exchanged. Behind MMD's entries it never means one of ours.</summary>
    private int PlaceOfChosen(PmmDocument document, Offer offer)
    {
        if (PanelEditing.ModelOf(document) is not { } model)
        {
            return _cameraTarget < offer.Names.Length ? _cameraTarget : 0;
        }

        return _ownTargets.TryGetValue(new(document.Models[model]), out var own) && own < offer.Names.Length ? own
            : PlaceInFile(document, model) is >= 0 and var place && place < offer.InMmd ? place : KeyRanges.UsualTarget;
    }

    private Offer OfferOf(PmmDocument document)
    {
        if (PanelEditing.ModelOf(document) is not { } place)
        {
            return New();
        }

        var model = document.Models[place];
        if (!ReferenceEquals(_offered.Data, model.Data) || _offered.Bones != model.BoneNames || _offered.Morphs != model.MorphNames || _offered.Language != Speech.Current)
        {
            _offered = (model.Data, model.BoneNames, model.MorphNames, Speech.Current, New());
        }

        return _offered.Offer;

        Offer New()
        {
            var targets = KeyRanges.Targets(document);
            return new([.. targets.Select(target => target.Name)], targets.Count(target => target.IsInMmd));
        }
    }

    /// <param name="InMmd">So many of them, from the first on, has MMD too.</param>
    private sealed record Offer(string[] Names, int InMmd);
}
