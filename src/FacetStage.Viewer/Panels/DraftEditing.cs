using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>モデル拡張: 英語名編集, ﾄｩｰﾝﾃｸｽﾁｬ変更 and 拡張モデル保存, for the model that is worked on.</summary>
internal sealed class DraftEditing
{
    private readonly Editor _editor;
    private readonly NumberAsking _asking;
    private readonly IMainDialogs _dialogs;
    private readonly IWin32Window _owner;
    private readonly Action<string> _say;

    /// <param name="hasPicture">False when the drawing is over; then models can still be saved.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public DraftEditing(CommandTable commands, Editor editor, FileAsking files, NumberAsking asking, IMainDialogs dialogs, IWin32Window owner, ModelSaving saving, Func<bool> hasPicture, Action<string> say)
    {
        (_editor, _asking, _dialogs, _owner, _say) = (editor, asking, dialogs, owner, say);
        commands.Attach(Command.EnglishNames, EditNames, () => files.CanDo && Model is not null);
        commands.Attach(Command.ToonTextures, EditToons, () => files.CanDo && Model is not null);
        commands.Attach(Command.SaveExtendedModel, () => saving.Save(editor.Project!, Model!.Value), () => editor.Project is not null && Model is not null && (files.CanDo || !hasPicture()));
    }

    /// <summary>One whose file is there.</summary>
    private int? Model => _editor.Edit?.Document is { } document && PanelEditing.ModelOf(document) is { } place && document.Models[place].Data is not null ? place : null;

    /// <summary>Said before a window opens for nothing.</summary>
    private bool CanChange(int place)
    {
        if (ModelDraftEdits.Refusal(_editor.Edit!.Content, place) is not { } refusal)
        {
            return true;
        }

        _say(refusal);
        return false;
    }

    private void EditNames()
    {
        var place = Model!.Value;
        if (!CanChange(place))
        {
            return;
        }

        var data = _editor.Edit!.Document.Models[place].Data!;
        if (_asking.Answer(() => _dialogs.AskEnglishNames(_owner, new EnglishNamesQuestion(data.Original, EnglishNames.Of(data)))) is { } names)
        {
            Do(Texts.ChangingEnglishNames, place, content => ModelDraftEdits.SetNames(content, place, names));
        }
    }

    private void EditToons()
    {
        var place = Model!.Value;
        if (!CanChange(place))
        {
            return;
        }

        var (content, model) = (_editor.Edit!.Content, _editor.Edit.Document.Models[place].Data!.Original);
        var used = ModelToons.NumberOfMaterials(model);
        string[] names = [.. ModelDraftEdits.Of(content, place).Toons ?? ModelToons.Of(model)], all = [.. Enumerable.Range(0, ModelToons.Count).Select(ModelToons.NameOf), .. ModelToons.PicturesBeside(model)];
        bool[] canChange = [.. Enumerable.Range(0, ModelToons.Count).Select(i => model.Format == ModelFormat.Pmd || used.Contains(i))];
        if (_asking.Answer(() => _dialogs.AskToons(_owner, new ToonQuestion(names, canChange, all))) is { } toons)
        {
            Do(Texts.ChangingToons, place, now => ModelDraftEdits.SetToons(now, place, [.. toons]));
        }
    }

    private void Do(Wording name, int place, Func<ProjectContent, ProjectContent> change)
    {
        _editor.Settle();
        var edit = _editor.Edit!;
        var before = edit.Content.Drafts;
        _editor.Do(name, change);
        if (!ReferenceEquals(edit.Content.Drafts, before) && edit.UnsavedModels.Contains(place))
        {
            _say(Texts.ModelChanged(SpokenNames.Of(edit.Document.Models[place])));
        }
    }
}
