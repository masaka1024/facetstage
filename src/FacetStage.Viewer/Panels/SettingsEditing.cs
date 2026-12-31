using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The items of 表示, 背景 and 物理演算 that MMD saves with the project: each is one step of undo and shows at once. What is of the program is in <see cref="OptionEditing"/>. How they look is
/// compared with MMD's pictures; its windows for the numbers were not recorded, so their limits are ASSUMED.
/// </summary>
internal sealed class SettingsEditing
{
    /// <summary>ASSUMED: 1 is as it is at first, and no recording says how far MMD goes. What a project has beyond that stays possible.</summary>
    private const int MostShadow = 2, MostEdge = 10;

    /// <summary>ASSUMED: what MMD writes for fps無制限 was not recorded. So many pictures no screen shows, whoever reads it as a limit.</summary>
    private const float Unlimited = 1000;

    private readonly CommandTable _commands;
    private readonly Editor _editor;
    private readonly NumberAsking _asking;

    public SettingsEditing(CommandTable commands, Editor editor, NumberAsking asking)
    {
        (_commands, _editor, _asking) = (commands, editor, asking);
        Switch(Command.ShowInformation, s => s with { ShowsInformation = !s.ShowsInformation });
        Switch(Command.ShowAxes, s => s with { ShowsAxes = !s.ShowsAxes });
        Switch(Command.ShowGroundShadow, s => s with { ShowsGroundShadow = !s.ShowsGroundShadow });
        Switch(Command.GroundShadowTransparent, s => s with { IsGroundShadowTransparent = !s.IsGroundShadowTransparent });
        Switch(Command.ShowSelfShadow, s => s with { ShowsSelfShadow = !s.ShowsSelfShadow });
        Switch(Command.BlackBackground, s => s with { HasBlackBackground = !s.HasBlackBackground });
        Switch(Command.PhysicsFloor, s => s with { HasPhysicsFloor = !s.HasPhysicsFloor });

        // An unlimited project from elsewhere keeps its own number for that.
        Choose(Command.RateUnlimited, Texts.ChangingRate, s => s.FrameRate is <= 0 or > 60 ? s : s with { FrameRate = Unlimited });
        Choose(Command.Rate30, Texts.ChangingRate, s => s with { FrameRate = 30 });
        Choose(Command.Rate60, Texts.ChangingRate, s => s with { FrameRate = 60 });
        Choose(Command.CaptureOff, Texts.ChangingCapture, s => s with { ScreenCapture = 0 });
        Choose(Command.Capture1, Texts.ChangingCapture, s => s with { ScreenCapture = 1 });
        Choose(Command.Capture2, Texts.ChangingCapture, s => s with { ScreenCapture = 2 });
        Choose(Command.PhysicsNone, Texts.ChangingPhysics, s => s with { PhysicsMode = 0 });
        Choose(Command.PhysicsAlways, Texts.ChangingPhysics, s => s with { PhysicsMode = 1 });
        Choose(Command.PhysicsOnOff, Texts.ChangingPhysics, s => s with { PhysicsMode = 2 });
        Choose(Command.PhysicsTrace, Texts.ChangingPhysics, s => s with { PhysicsMode = 3 });

        commands.Attach(Command.OutputSize, AskSize, () => editor.CanEdit);
        commands.Attach(Command.GroundShadowColor, AskShadow, () => editor.CanEdit);
        commands.Attach(Command.EdgeColor, AskColor, () => editor.CanEdit);

        // The readme: each model has its own.
        commands.Attach(Command.EdgeSize, AskEdge, () => editor.CanEdit && PanelEditing.ModelOf(editor.Edit!.Document) is not null);
    }

    private PmmDocument Document => _editor.Edit!.Document;

    private void Switch(Command command, Func<PmmSettings, PmmSettings> change) => Choose(command, Texts.Switching(command), change);

    private void Choose(Command command, Wording name, Func<PmmSettings, PmmSettings> change) =>
        _commands.Attach(command, () => _editor.Do(name, document => SceneEdits.SetSettings(document, change)), () => _editor.CanEdit);

    private void AskSize()
    {
        var view = Document.View;
        if (Ask(Command.OutputSize, "", new(Texts.PictureWidth, Whole(view.Width, 1, Project.LargestSize)), new(Texts.PictureHeight, Whole(view.Height, 1, Project.LargestSize))) is [var width, var height])
        {
            _editor.Do(Texts.Changing(Command.OutputSize), document => SceneEdits.SetOutputSize(document, (int)width, (int)height));
        }
    }

    private void AskShadow()
    {
        var before = Document.Settings.GroundShadowStrength;
        if (AskOne(Command.GroundShadowColor, Texts.Brightness, before, MostShadow, Texts.AboutShadowColor) is { } strength)
        {
            _editor.Do(Texts.Changing(Command.GroundShadowColor), document => SceneEdits.SetSettings(document, s => s with { GroundShadowStrength = strength }));
        }
    }

    private void AskEdge()
    {
        var model = PanelEditing.ModelOf(Document)!.Value;
        if (AskOne(Command.EdgeSize, Wording.Of(() => SpokenNames.Of(Document.Models[model])), Document.Models[model].EdgeSize, MostEdge, "") is { } size)
        {
            _editor.Do(Texts.Changing(Command.EdgeSize), document => ModelEdits.SetEdgeSize(document, model, size));
        }
    }

    private void AskColor()
    {
        var (red, green, blue) = Document.Settings.EdgeColor;
        if (Ask(Command.EdgeColor, Texts.AboutEdgeColor, new(Texts.Red, Whole(red, 0, 255)), new(Texts.Green, Whole(green, 0, 255)), new(Texts.Blue, Whole(blue, 0, 255))) is [var r, var g, var b])
        {
            _editor.Do(Texts.Changing(Command.EdgeColor), document => SceneEdits.SetSettings(document, s => s with { EdgeColor = ((int)r, (int)g, (int)b) }));
        }
    }

    /// <returns>Null when nothing was typed over: a float is another number than the one in the box.</returns>
    private float? AskOne(Command command, string name, float value, int most, string note)
    {
        var start = (decimal)(float.IsFinite(value) ? Math.Clamp(value, 0, 1e6f) : 0);
        return Ask(command, note, new NumberRow(name, new NumberField("", start, 0, Math.Max(most, start)))) is [var typed] && typed != start ? (float)typed : null;
    }

    private decimal[]? Ask(Command command, string note, params NumberRow[] rows) =>
        _asking.Ask(new NumbersQuestion(Texts.PlainName(command), rows) { NeedsMark = false, Note = note })?.Numbers;

    private static NumberField Whole(int value, int least, int most) => new("", Math.Clamp(value, least, most), least, most, IsWhole: true);
}
