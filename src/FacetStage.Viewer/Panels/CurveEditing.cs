using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the curves does. Which curve it shows, what was copied and 自動設定 are of the program: the PMM has no place for them.</summary>
internal sealed class CurveEditing
{
    private static readonly KeyCurve Straight = new(20, 20, 107, 107);

    private readonly CurvePanel _panel;
    private readonly CommandTable _commands;
    private readonly Editor _editor;
    private readonly Pull _pull;

    /// <summary>For the bones and for the camera. Both are 回転 when MMD starts.</summary>
    private CurveTarget _ofBones = CurveTarget.Rotation, _ofCamera = CurveTarget.Rotation;

    /// <summary>One curve for whatever is chosen when it is pasted; or when all were copied, each with what it is for.</summary>
    private ImmutableArray<(CurveTarget Target, KeyCurve Curve)> _copied = [];
    private (PmmDocument? Document, CurveTarget Target) _shown;

    public CurveEditing(CurvePanel panel, CommandTable commands, Editor editor)
    {
        (_panel, _commands, _editor, _pull) = (panel, commands, editor, new Pull(editor));
        panel.TargetChosen += target =>
        {
            (_ofBones, _ofCamera) = IsCamera ? (_ofBones, target) : (target, _ofCamera);
            Show(editor.Edit?.Document, editor.CanEdit);
            commands.Refresh();
        };
        panel.View.Grabbed += () => _pull.Begin(Texts.ChangingCurve);
        panel.View.Dragged += curve =>
        {
            var target = Target;
            _pull.Do(document => CurveEdits.Set(document, target, curve));
        };
        panel.View.LetGo += () => _pull.End(true);
        commands.Attach(Command.AutomaticCurves, () =>
        {
            SetsCurves = !SetsCurves;
            ShowSwitch();
        }, () => editor.CanEdit);
        commands.Attach(Command.CopyCurve, Copy, () => editor.CanEdit && ToCopy() is not []);
        commands.Attach(Command.PasteCurve, Paste, () => HasKeys() && _copied is not []);
        commands.Attach(Command.StraightCurve, () => Set(Texts.ChangingCurve, Target, Straight), HasKeys);
        ShowSwitch();

        bool HasKeys() => editor.CanEdit && panel.View.Curves is not [];
    }

    /// <summary>自動設定. On when the program starts, as in MMD.</summary>
    public bool SetsCurves { get; private set; } = true;

    private bool IsCamera => _editor.Edit is { Document: var document } && PanelEditing.ModelOf(document) is null;

    private CurveTarget Target => IsCamera ? _ofCamera : _ofBones;

    public void Show(PmmDocument? document, bool canEdit)
    {
        var target = Target;
        _panel.ShowTarget(IsCamera, target);

        // All keys are looked through for it, so only when it can be another.
        if (_shown.Target != target || !HasSameKeys(_shown.Document, document))
        {
            _panel.View.Show(document is null ? [] : CurveEdits.Of(document, target));
        }

        _shown = (document, target);
        _panel.Targets.Enabled = canEdit;
        _panel.View.Enabled = canEdit && _panel.View.Curves is not [];
    }

    public bool End(bool isKept) => _pull.End(isKept);

    private static bool HasSameKeys(PmmDocument? a, PmmDocument? b) => a == b || (a is not null && b is not null && a.View == b.View && a.Camera == b.Camera
        && a.Models.Length == b.Models.Length && ((uint)a.View.SelectedModel >= (uint)a.Models.Length || a.Models[a.View.SelectedModel].Bones == b.Models[b.View.SelectedModel].Bones));

    private void ShowSwitch() => _panel[Command.AutomaticCurves].IsPressed = SetsCurves;

    /// <returns>Nothing when the selected keys do not agree: nobody could say which one is meant.</returns>
    private ImmutableArray<(CurveTarget, KeyCurve)> ToCopy()
    {
        if (Target != CurveTarget.All)
        {
            return _panel.View.Curves is [var curve] ? [(Target, curve)] : [];
        }

        var document = _editor.Edit!.Document;
        var found = ImmutableArray.CreateBuilder<(CurveTarget, KeyCurve)>();
        foreach (var target in Enum.GetValues<CurveTarget>().Where(t => t < (IsCamera ? CurveTarget.All : CurveTarget.Distance)))
        {
            if (CurveEdits.Of(document, target) is not [var curve])
            {
                return [];
            }

            found.Add((target, curve));
        }

        return found.ToImmutable();
    }

    private void Copy()
    {
        _copied = ToCopy();
        _commands.Refresh();
    }

    private void Paste()
    {
        var (target, copied) = (Target, _copied);
        if (copied is [var (_, only)])
        {
            Set(Texts.PastingCurve, target, only);
        }
        else if (target == CurveTarget.All)
        {
            _editor.Do(Texts.PastingCurve, document => copied.Aggregate(document, (d, c) => CurveEdits.Set(d, c.Target, c.Curve)));
        }
        else if (copied.FirstOrDefault(c => c.Target == target) is (var its, var curve) && its == target)
        {
            Set(Texts.PastingCurve, target, curve);
        }
    }

    private void Set(Wording name, CurveTarget target, KeyCurve curve) => _editor.Do(name, document => CurveEdits.Set(document, target, curve));
}
