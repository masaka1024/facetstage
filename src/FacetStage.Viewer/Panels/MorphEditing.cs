using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the expressions does, and the two commands of the menu 表情 for all of them.</summary>
internal sealed class MorphEditing
{
    private readonly MorphPanel _panel;
    private readonly Editor _editor;
    private readonly Pull _pull;
    private readonly Func<RegisterOptions> _options;

    /// <summary>Of each part of the panel: what its list offers, kept as long as the model is the same.</summary>
    private readonly (ImmutableArray<int> Morphs, string[] Names)[] _offered;
    private (ModelData? Data, ImmutableArray<Cp932Text> Names, Language Language) _model;

    public MorphEditing(MorphPanel panel, CommandTable commands, Editor editor, Func<RegisterOptions> options, Action<string> say)
    {
        (_panel, _editor, _pull, _options) = (panel, editor, new Pull(editor), options);
        _offered = [.. panel.Parts.Select(_ => (ImmutableArray<int>.Empty, Array.Empty<string>()))];
        for (var i = 0; i < panel.Parts.Length; i++)
        {
            var (part, its) = (panel.Parts[i], i);
            part.Chosen += to =>
            {
                if (Model is { } model && to < _offered[its].Morphs.Length)
                {
                    var morph = _offered[its].Morphs[to];
                    editor.Select(document => KeySelection.Morph(document, model, morph));
                    Chosen?.Invoke(morph);
                }
            };
            part.Box.Entered += weight => Set(its, _ => weight, change => editor.Do(Texts.ChangingMorph, change));
            part.Box.Refused += (least, most) => say(Texts.WrongNumber(least, most));
            part.Slider.Grabbed += () => _pull.Begin(Texts.ChangingMorph);

            // Back at the step where it stood it is the weight that it was, and with that nothing was done.
            part.Slider.Moved += step => Set(its, before => MorphPart.StepOf(before) == step ? before : step / (float)MorphPart.Steps, _pull.Do);
            part.Slider.LetGo += () =>
            {
                _pull.End(true);

                // While it was held it stood where the mouse was, also after that was given up.
                Show(editor.Edit?.Document, editor.CanEdit);
            };
            commands.Attach(part.Command, () => Register(its), () => editor.CanEdit && Shown(its) is not null);
        }

        commands.Attach(Command.RegisterMorphs, () => WithModel(Texts.RegisteringMorphs, (document, model) => MorphEdits.RegisterAll(document, model, options())), HasMorphs);
        commands.Attach(Command.ResetMorphs, () => WithModel(Texts.ResettingMorphs, MorphEdits.Reset), HasMorphs);

        bool HasMorphs() => editor.CanEdit && Model is { } model && !MorphEdits.All(editor.Edit!.Document, model).IsEmpty;
    }

    /// <summary>By the user, in the model that is worked on: a position in <see cref="PmmModel.MorphNames"/>.</summary>
    public event Action<int>? Chosen;

    private int? Model => _editor.Edit is { Document: var document } ? PanelEditing.ModelOf(document) : null;

    public void Show(PmmDocument? document, bool canEdit)
    {
        var model = document is not null && PanelEditing.ModelOf(document) is { } place ? document.Models[place] : null;
        if (_model != (model?.Data, model?.MorphNames ?? default, Speech.Current))
        {
            _model = (model?.Data, model?.MorphNames ?? default, Speech.Current);
            var names = model is null ? [] : SpokenNames.OfMorphs(model);
            for (var i = 0; i < _offered.Length; i++)
            {
                var morphs = model is null ? [] : MorphEdits.OfPart(model, _panel.Parts[i].Part);
                _offered[i] = (morphs, [.. morphs.Select(morph => names[morph])]);
            }
        }

        for (var i = 0; i < _offered.Length; i++)
        {
            var chosen = model is null ? -1 : PlaceOfChosen(model, i);
            _panel.Parts[i].Show(_offered[i].Names, chosen, chosen < 0 ? null : model!.Now.Morphs[_offered[i].Morphs[chosen]], canEdit);
        }
    }

    public bool End(bool isKept) => _pull.End(isKept);

    /// <summary>In the list of this part. When the file names none of them it is the first.</summary>
    private int PlaceOfChosen(PmmModel model, int part)
    {
        var (morphs, inFile) = (_offered[part].Morphs, _panel.Parts[part].Part);
        return morphs.IsEmpty ? -1 : Math.Max(inFile < model.Panel.SelectedMorphs.Length ? morphs.IndexOf(model.Panel.SelectedMorphs[inFile]) : 0, 0);
    }

    /// <summary>What this part shows.</summary>
    private (int Model, int Morph)? Shown(int part) =>
        Model is { } model && PlaceOfChosen(_editor.Edit!.Document.Models[model], part) is >= 0 and var place ? (model, _offered[part].Morphs[place]) : null;

    /// <param name="weight">Of the one that was.</param>
    private void Set(int part, Func<float, float> weight, Action<Func<PmmDocument, PmmDocument>> edit)
    {
        if (Shown(part) is var (model, morph))
        {
            edit(document => document.Models[model].Now.Morphs[morph] is var before && weight(before) is var after && after == before ? document : PoseEdits.SetMorph(document, model, morph, after));
        }
    }

    private void Register(int part)
    {
        var (model, morph) = Shown(part)!.Value;
        var its = _editor.Edit!.Document.Models[model];
        _editor.Do(Texts.Registering(Wording.Of(() => SpokenNames.OfMorph(its, morph))),
            document => KeyEdits.Register(document, [new TrackRef(TrackKind.Morph, model, morph)], document.Settings.CurrentFrame, _options()));
    }

    private void WithModel(Wording name, Func<PmmDocument, int, PmmDocument> change)
    {
        var model = Model!.Value;
        _editor.Do(name, document => change(document, model));
    }
}
