using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// Models and accessories come into the project and go, in which order they are drawn and calculated, and 外部親. Each is one step. Files are read on a thread of their own, and nothing changes before all
/// is read and the user has seen what the author says.
/// </summary>
internal sealed class ObjectEditing
{
    private readonly Editor _editor;
    private readonly NumberAsking _asking;
    private readonly IMainDialogs _dialogs;
    private readonly IWin32Window _owner;
    private readonly FileAsking _files;
    private readonly Func<RegisterOptions> _options;
    private readonly Func<PmmDocument, PoseState?> _poseOf;
    private readonly Action<string> _say;

    /// <param name="options">自動設定 and 物理, for what 外部親 registers.</param>
    /// <param name="poseOf">How the project stands; null when no picture says so yet.</param>
    /// <param name="models">Asks about what was changed of a model before that goes.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public ObjectEditing(CommandTable commands, Editor editor, FileAsking files, NumberAsking asking, IMainDialogs dialogs, IWin32Window owner, Func<RegisterOptions> options,
        Func<PmmDocument, PoseState?> poseOf, ModelSaving models, Action<string> say)
    {
        (_editor, _files, _asking, _dialogs, _owner, _options, _poseOf, _say) = (editor, files, asking, dialogs, owner, options, poseOf, say);
        commands.Attach(Command.LoadModel, async () =>
        {
            if (files.Open("Model", Texts.ModelTitle, Texts.ModelFilter) is { } file)
            {
                await AddModel(file);
            }
        }, () => CanDo);
        commands.Attach(Command.LoadAccessory, async () =>
        {
            if (files.Open("Accessory", Texts.AccessoryTitle, Texts.AccessoryFilter) is { } file)
            {
                await AddAccessory(file);
            }
        }, () => CanDo && PanelEditing.IsForCamera(editor));
        commands.Attach(Command.RemoveModel, () =>
        {
            var place = Model!.Value;
            // The question about its changes can bring something else, as each question.
            if (_asking.Ask(Texts.AskRemovingModel(SpokenNames.Of(Document.Models[place])), Texts.RemoveButton) && Document is var asked && models.MayRemove(editor.Project!, place) && CanDo && ReferenceEquals(asked, Document))
            {
                Do(Texts.RemovingModel, document => ModelEdits.RemoveModel(document, place));
            }
        }, () => CanDo && Model is not null);
        commands.Attach(Command.RemoveAccessory, () =>
        {
            var place = Accessory!.Value;
            if (_asking.Ask(Texts.AskRemovingAccessory(Document.Accessories[place].Name.Text), Texts.RemoveButton))
            {
                Do(Texts.RemovingAccessory, document => ModelEdits.RemoveAccessory(document, place));
            }
        }, () => CanDo && PanelEditing.IsForCamera(editor) && Accessory is not null);
        commands.Attach(Command.DrawOrder, () => Order(Texts.DrawOrderTitle, Texts.ChangingDrawOrder, model => model.DrawOrder, ModelEdits.SetDrawOrder), HasModels);
        commands.Attach(Command.CalculationOrder, () => Order(Texts.CalculationOrderTitle, Texts.ChangingCalculationOrder, model => model.CalculationOrder, ModelEdits.SetCalculationOrder), HasModels);
        commands.Attach(Command.EditAccessories, EditAccessories, () => CanDo && !Document.Accessories.IsEmpty);
        commands.Attach(Command.OuterParent, HangOn, () => CanDo && Model is { } model && !Document.Models[model].ParentableBones.IsEmpty);

        bool HasModels() => CanDo && !Document.Models.IsEmpty;
    }

    private bool CanDo => _files.CanDo;

    private PmmDocument Document => _editor.Edit!.Document;

    private int? Model => PanelEditing.ModelOf(Document);

    private int? Accessory => SceneEdits.ShownAccessory(Document);

    /// <summary>A model from a file. What comes of it stands in the window.</summary>
    /// <returns>Whether the project has it now.</returns>
    public async Task<bool> AddModel(string file)
    {
        if (!CanDo || !_files.CanCome(file) || await _files.Read(file, _ => ModelLoader.Load(file)) is not { } data)
        {
            return false;
        }

        if (data.IsAccessory)
        {
            _say(Texts.NotLoaded(Path.GetFileName(file), Texts.IsNoModel));
            return false;
        }

        // It can say who may use the model, and for what: so it comes first.
        if (_asking.Answer(() => _dialogs.AskComment(_owner, data.Name, data.Comment) ? data : null) is null)
        {
            return false;
        }

        return Do(Texts.LoadingModel, document => ModelEdits.AddModel(document, file, data));
    }

    /// <summary>The same for an accessory: a .x, or a .vac, which says where it hangs.</summary>
    /// <inheritdoc cref="AddModel"/>
    public async Task<bool> AddAccessory(string file)
    {
        if (!CanDo || !_files.CanCome(file) || await _files.Read(file, project => project.ReadAccessory(file)) is not { } read)
        {
            return false;
        }

        if (!read.Data.IsAccessory)
        {
            _say(Texts.NotLoaded(Path.GetFileName(file), Texts.IsNoAccessory));
            return false;
        }

        return CanDo && Do(Texts.LoadingAccessory, document => ModelEdits.AddAccessory(document, file, read.Data, read.Place));
    }

    /// <summary>Also what it means for the effects.</summary>
    /// <returns>False when it was refused, which was said.</returns>
    private bool Do(Wording name, Func<PmmDocument, PmmDocument> change)
    {
        _editor.Settle();
        var (notes, mmd) = (new List<string>(), _editor.Project!.Mmd);
        var before = _editor.Edit!.Document;
        _editor.Do(name, (ProjectContent content) => ModelEdits.Do(content, change, mmd, notes));
        if (notes.Count > 0)
        {
            _say(Texts.Lines([.. notes]));
        }

        return !ReferenceEquals(_editor.Edit.Document, before);
    }

    private void Order(string title, Wording step, Func<PmmModel, int> orderOf, Func<PmmDocument, IReadOnlyList<int>, PmmDocument> change)
    {
        int[] places = [.. Document.Models.Index().OrderBy(m => orderOf(m.Item)).Select(m => m.Index)];
        var question = new OrderQuestion(title, [.. places.Select(place => SpokenNames.Of(Document.Models[place]))]);
        if (_asking.Answer(() => _dialogs.AskOrder(_owner, question)) is { } answer)
        {
            Do(step, document => change(document, [.. answer.Order.Select(item => places[item.Place])]));
        }
    }

    private void EditAccessories()
    {
        int[] places = [.. Document.Accessories.Index().OrderBy(a => a.Item.DrawOrder).Select(a => a.Index)];
        var question = new OrderQuestion(Texts.AccessoriesTitle, [.. places.Select(place => Document.Accessories[place].Name.Text)])
        {
            CanRename = true, BeforeModels = Document.Settings.FirstAccessoryAfterModels,
        };
        if (_asking.Answer(() => _dialogs.AskOrder(_owner, question)) is { } answer)
        {
            Do(Texts.ChangingAccessories, document => ModelEdits.SetAccessories(document, [.. answer.Order.Select(item => (places[item.Place], item.Name))], answer.BeforeModels));
        }
    }

    /// <summary>ASSUMED: the window begins with the bone that is selected, when that can hang on something, else with the first that can.</summary>
    private void HangOn()
    {
        var (document, place) = (Document, Model!.Value);
        var (model, pose) = (document.Models[place], _poseOf(document));
        int[] others = [.. Enumerable.Range(0, document.Models.Length).Where(i => i != place)];
        var names = SpokenNames.OfBones(model);
        var question = new ParentQuestion(
            [.. model.ParentableBones.Select(bone => bone < 0 ? Texts.WholeModel : names[bone])],
            KeySelection.ShownBone(model) is { } shown ? Math.Max(model.ParentableBones.IndexOf(shown), 0) : 0,
            [
                new(Texts.FollowsNone, [], -1), new(Texts.ParentGround, [], -1),
                .. others.Select(i => document.Models[i]).Select(other => new ParentChoice(SpokenNames.Of(other), [.. SpokenNames.OfBones(other)], EditingView.CentreOf(other))),
            ],
            bone => model.Now.Parents[bone].Parent is var now && now.IsBone && Array.FindIndex(others, i => document.Models[i].Number == now.Model) is >= 0 and var at ? (at + 2, now.Bone)
                : (now == PmmBoneRef.Ground ? 1 : 0, -1),
            answer => pose is not null && ModelEdits.KeptOn(document, place, model.ParentableBones[answer.Bone], Meant(answer), pose) is var (move, turn) ? (move, BoneAngles.Of(turn)) : null);
        if (_asking.Answer(() => _dialogs.AskParent(_owner, question) is { } chosen ? (object)chosen : null) is ParentAnswer answer)
        {
            Do(answer.KeepsThePlace ? Texts.HangingOnInPlace : Texts.HangingOn,
                now => ModelEdits.SetParent(now, place, model.ParentableBones[answer.Bone], Meant(answer), answer.KeepsThePlace ? pose : null, _options()));
        }

        PmmBoneRef Meant(ParentAnswer answer) => answer.Parent switch
        {
            0 => PmmBoneRef.None,
            1 => PmmBoneRef.Ground,
            _ => new PmmBoneRef(document.Models[others[answer.Parent - 2]].Number, answer.ParentBone),
        };
    }
}
