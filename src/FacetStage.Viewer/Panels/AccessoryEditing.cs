using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the accessories does to the one that it shows.</summary>
internal sealed class AccessoryEditing
{
    private readonly AccessoryPanel _panel;
    private readonly Editor _editor;
    private readonly BoneChooser _parent;

    /// <summary>Whose numbers are shown: the accessory by its number and file, as others can come and go before it.</summary>
    private (EditSession? Edit, int? Number, Cp932Text File) _shown;

    /// <param name="say">Tells the user something without a window in his way.</param>
    public AccessoryEditing(AccessoryPanel panel, CommandTable commands, Editor editor, Func<RegisterOptions> options, Action<string> say)
    {
        (_panel, _editor) = (panel, editor);
        panel.Accessories.Chosen += i => editor.Select(document => document with { AccessoryPanel = document.AccessoryPanel with { Selected = i } });

        // ASSUMED: with a model it is first its センター, as with what the camera follows.
        _parent = new BoneChooser(panel.Models, panel.Bones, () => Texts.ParentGround);
        panel.Models.Chosen += i => SetParent((document, now) => BoneChooser.Chosen(document, now, i));
        panel.Bones.Chosen += bone => SetParent((_, now) => now with { Bone = bone });
        for (var i = 0; i < 3; i++)
        {
            var axis = i;
            panel.Position[i].Entered += number => Set(Texts.EnteringNumber, now => now with { Position = With(now.Position, axis, number) });
            panel.Turn[i].Entered += number => Set(Texts.EnteringNumber, now => now with { Turn = With(now.Turn, axis, number * SceneEdits.Degree) });
        }

        panel.Scale.Entered += number => Set(Texts.EnteringNumber, now => now with { Size = number });
        panel.Opacity.Entered += number => Set(Texts.EnteringNumber, now => now with { Transparency = SceneEdits.TransparencyOf(number) });
        foreach (var box in panel.Boxes)
        {
            box.Refused += (least, most) => say(Texts.WrongNumber(least, most));
        }

        commands.Attach(Command.ShowAccessory, () => Set(Texts.ChangingAccessory, now => now with { IsVisible = !now.IsVisible }), HasOne);
        commands.Attach(Command.AccessoryShadow, () => Set(Texts.ChangingAccessory, now => now with { HasShadow = !now.HasShadow }), HasOne);
        commands.Attach(Command.AdditiveAccessory, () =>
        {
            var accessory = Shown!.Value;
            editor.Do(Texts.ChangingAccessory, document => SceneEdits.SetAdditive(document, accessory, !document.Accessories[accessory].IsAdditive));
        }, HasOne);
        commands.Attach(Command.RegisterAccessory, () =>
        {
            var accessory = Shown!.Value;
            editor.Do(Texts.Registering(Wording.Same(editor.Edit!.Document.Accessories[accessory].Name.Text)),
                document => KeyEdits.Register(document, [new TrackRef(TrackKind.Accessory, accessory, 0)], document.Settings.CurrentFrame, options()));
        }, HasOne);

        bool HasOne() => PanelEditing.IsForCamera(editor) && Shown is not null;

        static Vector3 With(Vector3 numbers, int axis, float number)
        {
            numbers[axis] = number;
            return numbers;
        }
    }

    private int? Shown => _editor.Edit is { Document: var document } ? SceneEdits.ShownAccessory(document) : null;

    public void Show(PmmDocument? document, bool canEdit)
    {
        var place = document is null ? null : SceneEdits.ShownAccessory(document);
        var accessory = place is { } shown ? document!.Accessories[shown] : null;
        if ((_editor.Edit, accessory?.Number, accessory?.File ?? "") is var whose && _shown != whose)
        {
            // What is half typed was meant for another one.
            _shown = whose;
            foreach (var box in _panel.Boxes)
            {
                box.Drop();
            }
        }

        var (now, isAble) = (accessory?.Now, canEdit && accessory is not null);
        _panel.Accessories.Show(document is null ? [] : [.. document.Accessories.Select(a => a.Name.Text)], place ?? -1);
        _panel.Accessories.Enabled = isAble;
        for (var i = 0; i < 3; i++)
        {
            _panel.Position[i].Show(now?.Position[i]);
            _panel.Turn[i].Show(now?.Turn[i] / SceneEdits.Degree);
        }

        _panel.Scale.Show(now?.Size);
        _panel.Opacity.Show(now is null ? null : 1 - (now.Transparency / 100f));
        foreach (var box in _panel.Boxes)
        {
            box.Enabled = isAble;
        }

        _panel[Command.ShowAccessory].IsPressed = now is { IsVisible: true };
        _panel[Command.AccessoryShadow].IsPressed = now is { HasShadow: true };
        _panel[Command.AdditiveAccessory].IsPressed = accessory is { IsAdditive: true };

        _parent.Show(document, now?.Parent, canEdit);
    }

    private void SetParent(Func<PmmDocument, PmmBoneRef, PmmBoneRef> parent)
    {
        if (Shown is { } accessory)
        {
            _editor.Do(Texts.ChangingAccessory, document => document.Accessories[accessory].Now is var now && parent(document, now.Parent) is var after && (after == now.Parent || (after.IsNone && now.Parent.IsNone))
                ? document : SceneEdits.SetAccessory(document, accessory, now with { Parent = after }));
        }

        // Where nothing has changed the list still has to go back.
        Show(_editor.Edit?.Document, _editor.CanEdit);
    }

    private void Set(Wording name, Func<PmmAccessoryKey, PmmAccessoryKey> change)
    {
        if (Shown is { } accessory)
        {
            _editor.Do(name, document => SceneEdits.SetAccessory(document, accessory, change(document.Accessories[accessory].Now)));
        }
    }
}
