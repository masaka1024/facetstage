using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the panel for the self shadow does.</summary>
internal sealed class ShadowEditing
{
    private static readonly TrackRef Row = new(TrackKind.SelfShadow, 0, 0);

    private readonly ShadowPanel _panel;
    private readonly Editor _editor;
    private readonly Pull _pull;
    private EditSession? _shown;

    /// <param name="say">Tells the user something without a window in his way.</param>
    public ShadowEditing(ShadowPanel panel, CommandTable commands, Editor editor, Func<RegisterOptions> options, Action<string> say)
    {
        (_panel, _editor, _pull) = (panel, editor, new Pull(editor));
        panel.Range.Bind(editor, _pull, Texts.ChangingSelfShadow, document => SceneEdits.ShadowRange(document.Settings.SelfShadowDistance),
            (document, range) => SceneEdits.SetSelfShadow(document, SceneEdits.ShadowMode(document), SceneEdits.ShadowDistance((int)MathF.Round(range))),
            () => Show(editor.Edit?.Document, editor.CanEdit), say);
        foreach (var (mode, command) in ShadowPanel.Modes.Index())
        {
            commands.Attach(command, () => editor.Do(Texts.ChangingSelfShadow, document => SceneEdits.SetSelfShadow(document, mode, document.Settings.SelfShadowDistance)),
                () => PanelEditing.IsForCamera(editor));
        }

        commands.Attach(Command.RegisterSelfShadow, () => editor.Do(Texts.Registering(Texts.SelfShadowRow),
            document => KeyEdits.Register(document, [Row], document.Settings.CurrentFrame, options())), () => PanelEditing.IsForCamera(editor));
    }

    public void Show(PmmDocument? document, bool canEdit)
    {
        if (_shown != _editor.Edit)
        {
            // What is half typed was meant for another project.
            _shown = _editor.Edit;
            _panel.Range.Box.Drop();
        }

        _panel.Range.Show(document is null ? null : SceneEdits.ShadowRange(document.Settings.SelfShadowDistance), canEdit);
        var shown = document is null ? -1 : SceneEdits.ShadowMode(document);
        foreach (var (mode, command) in ShadowPanel.Modes.Index())
        {
            _panel[command].IsPressed = mode == shown;
        }
    }

    public bool End(bool isKept) => _pull.End(isKept);
}
