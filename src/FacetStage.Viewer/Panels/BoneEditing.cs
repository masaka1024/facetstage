using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What the panel for the bones and the numbers below the picture do. What the mouse does with bones is in <see cref="PictureEditing"/>.</summary>
internal sealed class BoneEditing
{
    private readonly BonePanel _panel;
    private readonly ValueStrip _values;
    private readonly Editor _editor;
    private readonly Func<IEnumerable<TimelineRow>> _rows;
    private readonly Action<string> _say;
    private PoseCopy? _copy;

    /// <summary>Whose numbers are shown.</summary>
    private (EditSession? Edit, int? Model, int? Bone) _shown;

    /// <summary>The angles before a number that has counted while it was half typed.</summary>
    private Vector3 _before;

    public BoneEditing(BonePanel panel, ValueStrip values, CommandTable commands, Editor editor, Func<IEnumerable<TimelineRow>> rows, Action<string> say)
    {
        (_panel, _values, _editor, _rows, _say) = (panel, values, editor, rows, say);
        for (var i = 0; i < values.Place.Length; i++)
        {
            var axis = i;
            values.Place[i].Entered += number => Enter((now, _) => (With(now.Move, axis, number), now.Turn));
            var box = values.Angle[i];
            box.Entered += number => Enter((now, only) =>
            {
                // Where a turn keeps to an axis, half a number has changed all three.
                _before = box.GoesOn && Angles.AreFor(now.Turn) ? _before : Angles.Of(now.Turn);
                return (now.Move, Angles.Take(With(_before, axis, number), only));
            });
        }

        foreach (var box in values.Place.Concat(values.Angle))
        {
            box.Refused += (least, most) => say(Texts.WrongNumber(least, most));
        }

        commands.Attach(Command.CopyPose, () =>
        {
            _copy = PoseCopy.Of(editor.Edit!.Document, Model!.Value, Selected);
            commands.Refresh();
        }, HasSelected);
        commands.Attach(Command.PastePose, () => Paste(Texts.PastingPose, false), () => HasModel() && _copy is not null);
        commands.Attach(Command.PastePoseMirrored, () => Paste(Texts.PastingMirrored, true), () => HasModel() && _copy is not null);
        commands.Attach(Command.ResetBones, () =>
        {
            var (model, bones) = (Model!.Value, Selected);
            editor.Do(Texts.ResettingBones, document => PoseEdits.Reset(document, model, bones));
        }, HasSelected);
        commands.Attach(Command.WithPhysics, () =>
        {
            WithPhysics = !WithPhysics;
            ShowSwitch();
        }, HasModel);
        commands.Attach(Command.SelectAllBones, () => Select(KeySelection.AllBones), HasModel);
        commands.Attach(Command.SelectUnregistered, () => Select(KeySelection.Unregistered), HasModel);
        commands.Attach(Command.BoneAbove, () => Step(-1), HasModel);
        commands.Attach(Command.BoneBelow, () => Step(1), HasModel);
        ShowSwitch();

        bool HasModel() => editor.CanEdit && Model is not null;

        bool HasSelected() => HasModel() && Selected.Length > 0;

        void Select(Func<PmmDocument, int, PmmDocument> change)
        {
            var model = Model!.Value;
            editor.Select(document => change(document, model));
        }
    }

    /// <summary>物理. On when the program starts, as in MMD.</summary>
    public bool WithPhysics { get; private set; } = true;

    /// <summary>What the boxes show.</summary>
    public TypedAngles Angles { get; } = new();

    private int? Model => _editor.Edit is { Document: var document } ? PanelEditing.ModelOf(document) : null;

    private int[] Selected => Model is { } model ? [.. _editor.Edit!.Document.Models[model].Now.Bones.Index().Where(b => b.Item.IsSelected).Select(b => b.Index)] : [];

    public void Show(PmmDocument? document, bool canEdit)
    {
        var place = document is null ? null : PanelEditing.ModelOf(document);
        var model = place is { } p ? document!.Models[p] : null;
        var bone = model is null ? null : KeySelection.ShownBone(model);
        var isOther = _shown != (_editor.Edit, place, bone);
        _shown = (_editor.Edit, place, bone);
        PmmBoneNow? now = bone is { } b ? model!.Now.Bones[b] : null;
        Fill(_values.Place, now?.Move, moves: true);
        Fill(_values.Angle, now is null ? null : Angles.Of(now.Turn), moves: false);

        void Fill(ValueBox[] boxes, Vector3? numbers, bool moves)
        {
            var isAble = canEdit && bone is { } its && BoneDrags.Can(model!, its, moves);
            for (var i = 0; i < boxes.Length; i++)
            {
                if (isOther)
                {
                    // What is half typed was meant for another bone.
                    boxes[i].Drop();
                }

                boxes[i].Show(numbers?[i]);
                boxes[i].Enabled = isAble;
            }
        }
    }

    private static Vector3 With(Vector3 numbers, int axis, float number)
    {
        numbers[axis] = number;
        return numbers;
    }

    private void ShowSwitch() => _panel[Command.WithPhysics].IsPressed = WithPhysics;

    /// <summary>For the bone that is shown alone. ASSUMED: with several selected ones MMD could mean them all, but nobody sees where those stand.</summary>
    /// <param name="change">Gets the only axis about which the bone turns, or null, too.</param>
    private void Enter(Func<PmmBoneNow, Vector3?, (Vector3 Move, Quaternion Turn)> change)
    {
        if (_shown is ({ } edit, { } model, { } bone) && edit == _editor.Edit)
        {
            _editor.Do(Texts.EnteringNumber, document =>
            {
                var (move, turn) = change(document.Models[model].Now.Bones[bone], BoneDrags.OnlyAxis(document.Models[model], bone));
                return PoseEdits.SetBone(document, model, bone, move, turn);
            });
        }
    }

    private void Paste(Wording name, bool isMirrored)
    {
        var (copy, model) = (_copy!, Model!.Value);
        IReadOnlyCollection<string> missing = [];
        _editor.Do(name, document =>
        {
            var after = copy.Paste(document, model, isMirrored, out var names);
            missing = names;
            return after;
        });
        if (missing.Count > 0)
        {
            _say(Texts.PosesNotPasted(missing));
        }
    }

    /// <summary>To the bone in the next row of the timeline that is one bone. ASSUMED: at the end it stays.</summary>
    private void Step(int by)
    {
        var model = Model!.Value;
        int[] bones = [.. _rows().Where(row => row is { IsGroup: false, Tracks: [{ Kind: TrackKind.Bone }] }).Select(row => row.Tracks[0].Item)];
        var at = KeySelection.ShownBone(_editor.Edit!.Document.Models[model]) is { } shown ? Array.IndexOf(bones, shown) : -1;
        var to = at < 0 ? (by > 0 ? 0 : bones.Length - 1) : at + by;
        if ((uint)to < (uint)bones.Length)
        {
            _editor.Select(document => KeySelection.Bones(document, model, [bones[to]], SelectMode.Only));
        }
    }
}
