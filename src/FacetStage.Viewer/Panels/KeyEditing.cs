using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// Copying keys, and all that changes many of them at once: the buttons below the timeline and the greater part of the menu 編集. What it does to the project is in <see cref="KeyClipboard"/>,
/// <see cref="KeyBatches"/>, <see cref="KeyCorrections"/>, <see cref="KeyRanges"/>, <see cref="MorphEdits"/> and <see cref="PhysicsKeys"/>; here is what the user is asked and told. 範囲選択 has its own part.
/// </summary>
internal sealed class KeyEditing
{
    private readonly Editor _editor;
    private readonly IMainDialogs _dialogs;
    private readonly IWin32Window _owner;
    private readonly NumberAsking _asking;
    private readonly Action<string> _say;

    /// <summary>What コピー took last. It outlives the project, as another one can have the same bones.</summary>
    private KeyClipboard? _copied;

    /// <param name="owner">Of the small windows that tell something.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public KeyEditing(CommandTable commands, Editor editor, IMainDialogs dialogs, IWin32Window owner, NumberAsking asking, Action<string> say)
    {
        (_editor, _dialogs, _owner, _asking, _say) = (editor, dialogs, owner, asking, say);
        AttachCopying(commands);
        AttachFrames(commands);
        AttachSelecting(commands);
        AttachCorrections(commands);
        AttachKinds(commands);
    }

    private PmmDocument Document => _editor.Edit!.Document;

    private bool IsForModel => _editor.CanEdit && PanelEditing.ModelOf(Document) is not null;

    private bool IsForCamera => _editor.CanEdit && PanelEditing.ModelOf(Document) is null;

    private void AttachCopying(CommandTable commands)
    {
        commands.Attach(Command.Copy, Copy, () => _editor.CanEdit);
        commands.Attach(Command.Paste, () => Paste(Texts.PastingKeys, PasteKind.Same), () => _editor.CanEdit);
        commands.Attach(Command.PasteMirrored, () => Paste(Texts.PastingKeysMirrored, PasteKind.Mirrored), () => IsForModel);
        commands.Attach(Command.PasteToFrame, () => Paste(Texts.PastingKeysToFrame, PasteKind.OtherTrack), () => IsForModel);
    }

    private void AttachFrames(CommandTable commands)
    {
        Frame(Command.InsertFrame, Texts.InsertingFrame, KeyBatches.InsertFrame, KeyParts.Bones);
        Frame(Command.RemoveFrame, Texts.RemovingFrame, KeyBatches.RemoveFrame, KeyParts.Bones);
        Frame(Command.InsertMorphFrame, Texts.InsertingMorphFrame, KeyBatches.InsertFrame, KeyParts.Morphs);
        Frame(Command.RemoveMorphFrame, Texts.RemovingMorphFrame, KeyBatches.RemoveFrame, KeyParts.Morphs);
        commands.Attach(Command.ScaleRange, Scale, () => _editor.CanEdit);
        commands.Attach(Command.RemoveNeedlessKeys, RemoveNeedless, () => _editor.CanEdit);

        void Frame(Command command, Wording name, Func<PmmDocument, int, KeyParts, PmmDocument> change, KeyParts parts) =>
            commands.Attach(command, () => Do(name, document => change(document, document.Settings.CurrentFrame, parts), Texts.NothingToMove), () => _editor.CanEdit);
    }

    private void AttachSelecting(CommandTable commands)
    {
        commands.Attach(Command.SelectColumns, () => _editor.Select(KeyRanges.SelectColumns), () => _editor.CanEdit);
        All(Command.SelectBoneKeys, TrackKind.Bone, () => IsForModel);
        All(Command.SelectMorphKeys, TrackKind.Morph, () => IsForModel);
        All(Command.SelectDisplayKeys, TrackKind.Display, () => IsForModel);
        All(Command.SelectCameraKeys, TrackKind.Camera, () => IsForCamera);
        All(Command.SelectLightKeys, TrackKind.Light, () => IsForCamera);
        All(Command.SelectSelfShadowKeys, TrackKind.SelfShadow, () => IsForCamera);
        All(Command.SelectGravityKeys, TrackKind.Gravity, () => IsForCamera);
        All(Command.SelectAccessoryKeys, TrackKind.Accessory, () => IsForCamera);

        void All(Command command, TrackKind kind, Func<bool> isPossible) =>
            commands.Attach(command, () => _editor.Select(document => KeyRanges.SelectAll(document, track => track.Kind == kind)), isPossible);
    }

    private void AttachCorrections(CommandTable commands)
    {
        commands.Attach(Command.CorrectBoneKeys, CorrectBones, () => IsForModel);
        commands.Attach(Command.CorrectMorphKeys, CorrectMorphs, () => IsForModel);
        commands.Attach(Command.CorrectCameraKeys, CorrectCamera, () => IsForCamera);
        commands.Attach(Command.AddCentreBias, AddBias, () => IsForModel);
    }

    /// <summary>Which expressions are lips and which bones physics moves only the file of the model says: without it all of these are grey.</summary>
    private void AttachKinds(CommandTable commands)
    {
        foreach (var (command, part, kind) in new[] { (Command.RemoveBrowKeys, 0, Texts.Brows), (Command.RemoveEyeKeys, 1, Texts.Eyes), (Command.RemoveLipKeys, 2, Texts.Lips) })
        {
            commands.Attach(command, () => RemoveMorphKeys(part, kind), HasFile);
        }

        commands.Attach(Command.SelectPhysicsBones, () => SelectPhysics(PhysicsKeys.SelectBones), HasFile);
        commands.Attach(Command.SelectPhysicsKeys, () =>
        {
            SelectPhysics(PhysicsKeys.SelectKeys);
            var model = Document.Models[PanelEditing.ModelOf(Document)!.Value];
            if (!PhysicsKeys.BonesOf(model).IsEmpty && !PhysicsKeys.HasActive(model))
            {
                _say(Texts.NoPhysicsKeyIsOn);
            }
        }, HasFile);
        commands.Attach(Command.ConvertPhysicsKeys, ConvertPhysics, HasFile);

        bool HasFile() => IsForModel && Document.Models[PanelEditing.ModelOf(Document)!.Value].Data is not null;
    }

    private void Copy()
    {
        var copied = KeyClipboard.Copy(Document);
        if (copied.IsEmpty)
        {
            _say(Texts.NothingToCopy);
            return;
        }

        _copied = copied;
    }

    private void Paste(Wording name, PasteKind kind)
    {
        IReadOnlyCollection<string> missing = [], loose = [];
        _editor.Do(name, document =>
        {
            // Without a copy the empty one says why nothing happens.
            var after = (_copied ?? KeyClipboard.Copy(KeySelection.None(document))).Paste(document, document.Settings.CurrentFrame, kind, out var names, out var followers);
            (missing, loose) = (names, followers);
            return after;
        });
        string?[] lines = [missing.Count == 0 ? null : IsForCamera ? Texts.AccessoriesNotPasted(missing) : Texts.NotPasted(missing), loose.Count == 0 ? null : Texts.FollowsNothing(loose)];
        if (lines.Any(line => line is not null))
        {
            _say(string.Join(Environment.NewLine, lines.Where(line => line is not null)));
        }
    }

    private void Scale()
    {
        string[] parts = IsForModel ? [Texts.ScaleBones, Texts.ScaleMorphs, Texts.ScaleDisplay] : [Texts.ScaleCamera, Texts.ScaleLight, Texts.ScaleOthers];
        var frame = new NumberField("", 0, 0, KeyEdits.LastFrame, IsWhole: true);
        var question = new NumbersQuestion(Texts.ScaleTitle,
            [new(Texts.ScaleFrames, frame, frame with { Mark = Texts.RangeMark }), new(Texts.ScaleFactor, new NumberField("", 1.0m, 0.0001m, KeyEdits.LastFrame))], parts);
        if (_asking.Ask(question) is not { Numbers: [var from, var to, var factor], Marks: [var bones, var morphs, var display] })
        {
            return;
        }

        var chosen = (bones ? KeyParts.Bones : 0) | (morphs ? KeyParts.Morphs : 0) | (display ? KeyParts.Display : 0);
        Do(Texts.ScalingRange, document => KeyBatches.Scale(document, (int)from, (int)to, factor, chosen), Texts.NothingToScale);
    }

    /// <summary>MMD does not ask, and says in a small window how many there were.</summary>
    private void RemoveNeedless()
    {
        int? removed = null;
        _editor.Do(Texts.RemovingNeedless, document =>
        {
            var after = KeyBatches.RemoveNeedless(document, out var count);
            removed = count;
            return after;
        });
        if (removed is { } number)
        {
            _dialogs.Tell(_owner, Texts.NeedlessTitle, Texts.NeedlessRemoved(number));
        }
    }

    private void CorrectBones()
    {
        if (HasChosen(TrackKind.Bone) && _asking.Ask(new(Texts.BoneCorrectionTitle, [.. Rows(Texts.BonePlace), .. Rows(Texts.Angle)])) is { Numbers: var n })
        {
            Do(Texts.CorrectingBones, document => KeyCorrections.Correct(document, Vector(n, 0), Vector(n, 1), Vector(n, 6), Vector(n, 7)), Texts.NoKeyChosen, isAlwaysMeant: false);
        }
    }

    private void CorrectMorphs()
    {
        if (HasChosen(TrackKind.Morph) && _asking.Ask(new(Texts.MorphCorrectionTitle, [Row(Texts.Weight)])) is { Numbers: [var times, var plus] })
        {
            Do(Texts.CorrectingMorphs, document => KeyCorrections.CorrectMorphs(document, (float)times, (float)plus), Texts.NoKeyChosen, isAlwaysMeant: false);
        }
    }

    private void CorrectCamera()
    {
        if (HasChosen(TrackKind.Camera)
            && _asking.Ask(new(Texts.CameraCorrectionTitle, [.. Rows(Texts.CameraCentre), .. Rows(Texts.Angle), Row(Texts.Distance), Row(Texts.ViewAngle)])) is { Numbers: var n })
        {
            var by = new CameraCorrection((Vector(n, 0), Vector(n, 1)), (Vector(n, 6), Vector(n, 7)), ((float)n[12], (float)n[13]), ((float)n[14], (float)n[15]));
            Do(Texts.CorrectingCamera, document => KeyCorrections.CorrectCamera(document, by), Texts.NoKeyChosen, isAlwaysMeant: false);
        }
    }

    private void AddBias()
    {
        if (HasChosen(TrackKind.Bone) && _asking.Ask(new(Texts.BiasTitle, Array.ConvertAll(Texts.Axes, axis => new NumberRow(axis, new NumberField("", 0.0m))))) is { Numbers: [var x, var y, var z] numbers })
        {
            Do(Texts.AddingBias, document => KeyCorrections.AddCentreBias(document, new Vector3((float)x, (float)y, (float)z)), Texts.NothingToBias, isAlwaysMeant: numbers.Any(n => n != 0));
        }
    }

    /// <summary>
    /// MMD asks first, as it cannot take it back; here it is one step like any other, and only what is true is asked. Where nothing is to be removed there is no question.
    /// </summary>
    /// <param name="part">As for <see cref="MorphEdits.OfPart"/>.</param>
    /// <param name="kind">What MMD calls them.</param>
    private void RemoveMorphKeys(int part, Wording kind)
    {
        var (before, model) = (Document, PanelEditing.ModelOf(Document)!.Value);
        if (ReferenceEquals(MorphEdits.RemoveKeys(before, model, part), before))
        {
            _say(Texts.NoMorphKeys(kind));
        }
        else if (_asking.Ask(Texts.AskRemovingMorphs(kind), Texts.AcceptButton))
        {
            _editor.Do(Texts.RemovingMorphs(kind), document => MorphEdits.RemoveKeys(document, model, part));
        }
    }

    private void SelectPhysics(Func<PmmDocument, int, PmmDocument> select)
    {
        var model = PanelEditing.ModelOf(Document)!.Value;
        if (PhysicsKeys.BonesOf(Document.Models[model]).IsEmpty)
        {
            _say(Texts.NoPhysicsBones);
            return;
        }

        _editor.Select(document => select(document, model));
    }

    /// <summary>MMD's window begins with ON each time.</summary>
    private void ConvertPhysics()
    {
        var model = PanelEditing.ModelOf(Document)!.Value;
        if (!PhysicsKeys.HasSelected(Document, model))
        {
            _say(Texts.NoPhysicsKeyChosen);
        }
        else if (_asking.Ask(new(Texts.ConvertTitle, []) { Choice = new(Texts.ConvertTo, [Texts.PhysicsOn, Texts.PhysicsOff]), Note = Texts.ConvertNote }) is { Choice: var choice })
        {
            Do(Texts.ConvertingPhysics, document => PhysicsKeys.Convert(document, model, isOff: choice == 1), Texts.AlreadyConverted);
        }
    }

    /// <summary>To be multiplied and added, as MMD has them side by side.</summary>
    private static NumberRow Row(string name) => new(name, new NumberField(Texts.Times, 1.0m), new NumberField(Texts.Plus, 0.0m));

    private static IEnumerable<NumberRow> Rows(string name) => Texts.Axes.Select(axis => Row($"{name} {axis}"));

    /// <summary>Of three rows below each other.</summary>
    private static Vector3 Vector(decimal[] numbers, int first) => new((float)numbers[first], (float)numbers[first + 2], (float)numbers[first + 4]);

    /// <summary>Said before the user types numbers for nothing.</summary>
    private bool HasChosen(TrackKind kind)
    {
        if (KeyCorrections.HasSelected(Document, kind))
        {
            return true;
        }

        _say(Texts.NoKeyChosen);
        return false;
    }

    /// <param name="nothing">What is said when nothing was changed.</param>
    /// <param name="isAlwaysMeant">Whether the user expects a change at all: numbers that change nothing are no mistake.</param>
    private void Do(Wording name, Func<PmmDocument, PmmDocument> change, string nothing, bool isAlwaysMeant = true)
    {
        var isSame = false;
        _editor.Do(name, document =>
        {
            var after = change(document);
            isSame = ReferenceEquals(after, document);
            return after;
        });
        if (isSame && isAlwaysMeant)
        {
            _say(nothing);
        }
    }
}
