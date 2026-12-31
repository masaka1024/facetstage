using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the models does.</summary>
internal sealed class ModelEditing
{
    private readonly ModelPanel _panel;
    private readonly Editor _editor;

    /// <summary>For each model that was looked at, which IK the list shows. The PMM has no place for it.</summary>
    private readonly Dictionary<ModelKey, int> _iks = [];
    private EditSession? _edited;

    public ModelEditing(ModelPanel panel, CommandTable commands, Editor editor, Func<RegisterOptions> options)
    {
        (_panel, _editor) = (panel, editor);

        // First the camera, then the models.
        panel.Models.Chosen += i => editor.WorkOn(i == 0 ? null : i - 1);
        panel.Iks.Chosen += i =>
        {
            if (Model is { } model)
            {
                _iks[KeyOf(model)] = i;
                Show(editor.Edit?.Document, editor.CanEdit);
                commands.Refresh();
            }
        };
        Switch(Command.ShowModel, Texts.ShowingModel, (document, model) => ModelEdits.Show(document, model, !document.Models[model].IsVisible));
        Switch(Command.ModelShadow, Texts.SwitchingShadow, (document, model) => ModelEdits.SetSelfShadow(document, model, !document.Models[model].HasSelfShadow));
        Switch(Command.AdditiveModel, Texts.SwitchingAdditive, (document, model) => ModelEdits.SetAdditive(document, model, !document.Models[model].IsAdditive));
        SwitchIk(Command.IkOn, true);
        SwitchIk(Command.IkOff, false);
        Switch(Command.RegisterDisplay, Texts.RegisteringDisplay, (document, model) =>
            KeyEdits.Register(document, [new TrackRef(TrackKind.Display, model, 0)], document.Settings.CurrentFrame, options()));

        bool HasModel() => editor.CanEdit && Model is not null;

        void Switch(Command command, Wording name, Func<PmmDocument, int, PmmDocument> change) => commands.Attach(command, () =>
        {
            var model = Model!.Value;
            editor.Do(name, document => change(document, model));
        }, HasModel);

        void SwitchIk(Command command, bool isOn) => commands.Attach(command, () =>
        {
            var (model, ik) = (Model!.Value, IkOf(Model!.Value)!.Value);
            editor.Do(Texts.SwitchingIk, document => ModelEdits.SetIk(document, model, ik, isOn));
        }, () => HasModel() && IkOf(Model!.Value) is not null);
    }

    private int? Model => _editor.Edit is { Document: var document } ? PanelEditing.ModelOf(document) : null;

    /// <param name="edit">When it is another one than before, its models are others too.</param>
    public void Forget(EditSession? edit)
    {
        if (_edited != edit)
        {
            _edited = edit;
            _iks.Clear();
        }
    }

    public void Show(PmmDocument? document, bool canEdit)
    {
        var place = document is null ? null : PanelEditing.ModelOf(document);
        _panel.Models.Show(document is null ? [] : [Texts.CameraMode, .. document.Models.Select(SpokenNames.Of)], document is null ? -1 : place + 1 ?? 0);
        _panel.Models.Enabled = canEdit;
        var (model, ik) = place is { } p ? (document!.Models[p], IkOf(p)) : (null, null);
        _panel.Iks.Show(model is null ? [] : SpokenNames.OfBones(model) is var names ? [.. model.IkBones.Select(bone => names[bone])] : [], ik ?? -1);
        _panel.Iks.Enabled = canEdit && ik is not null;
        _panel[Command.ShowModel].IsPressed = model is { IsVisible: true };
        _panel[Command.ModelShadow].IsPressed = model is { HasSelfShadow: true };
        _panel[Command.AdditiveModel].IsPressed = model is { IsAdditive: true };
        _panel[Command.IkOn].IsPressed = ik is { } on && model!.Now.Ik[on];
        _panel[Command.IkOff].IsPressed = ik is { } off && !model!.Now.Ik[off];
    }

    private ModelKey KeyOf(int model) => new(_editor.Edit!.Document.Models[model]);

    private int? IkOf(int model)
    {
        var count = _editor.Edit!.Document.Models[model].Now.Ik.Length;
        return count == 0 ? null : Math.Min(_iks.GetValueOrDefault(KeyOf(model)), count - 1);
    }
}
