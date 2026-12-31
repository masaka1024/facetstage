using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What the panels below the picture do to the project. Each has its own part; here is what they share.</summary>
internal sealed class PanelEditing
{
    private readonly Editor _editor;
    private readonly CurveEditing _curves;
    private readonly BoneEditing _bones;
    private readonly MorphEditing _morphs;
    private readonly ModelEditing _models;
    private readonly CameraEditing _camera;
    private readonly LightEditing _light;
    private readonly ShadowEditing _shadow;
    private readonly AccessoryEditing _accessories;
    private EditSession? _edited;

    /// <param name="rows">Those of the timeline, for going from bone to bone.</param>
    /// <param name="poseOf">How the project stands; null when no picture says so yet.</param>
    /// <param name="say">Tells the user something without a window in his way.</param>
    public PanelEditing(
        PanelRow panels, ValueStrip values, CommandTable commands, Editor editor, Func<IEnumerable<TimelineRow>> rows, Func<PmmDocument, PoseState?> poseOf, Action<string> say)
    {
        _editor = editor;
        _curves = new CurveEditing(panels.Curve, commands, editor);
        _bones = new BoneEditing(panels.Bone, values, commands, editor, rows, say);
        _morphs = new MorphEditing(panels.Morph, commands, editor, () => Options, say);
        _models = new ModelEditing(panels.Model, commands, editor, () => Options);
        _camera = new CameraEditing(panels.Camera, values, commands, editor, () => Options, poseOf, say);
        _light = new LightEditing(panels.Light, commands, editor, () => Options, say);
        _shadow = new ShadowEditing(panels.Shadow, commands, editor, () => Options, say);
        _accessories = new AccessoryEditing(panels.Accessory, commands, editor, () => Options, say);

        // Something else is done in the middle of a pull: it comes after it.
        commands.Running += () => End(true);
    }

    /// <inheritdoc cref="MorphEditing.Chosen"/>
    public event Action<int>? MorphChosen
    {
        add => _morphs.Chosen += value;
        remove => _morphs.Chosen -= value;
    }

    /// <summary>自動設定 and 物理, as the panels have them.</summary>
    public RegisterOptions Options => new(_curves.SetsCurves, _bones.WithPhysics);

    /// <summary>Those of the bone that is shown, as its boxes have them.</summary>
    public TypedAngles Angles => _bones.Angles;

    /// <summary>The one that is worked on; null in camera mode.</summary>
    public static int? ModelOf(PmmDocument document) => document.View is { IsEditingCamera: false, SelectedModel: var model } && model < document.Models.Length ? model : null;

    /// <summary>Whether the camera and what is around the models can be edited now.</summary>
    public static bool IsForCamera(Editor editor) => editor is { CanEdit: true, Edit.Document: var document } && ModelOf(document) is null;

    /// <summary>All goes back to where it was when the mouse took hold of a slider or a point.</summary>
    /// <returns>Whether there was something to give up.</returns>
    public bool GiveUp() => End(false);

    /// <summary>The project is another, or can be edited no more, or again.</summary>
    public void ShowState()
    {
        if (_edited != _editor.Edit || !_editor.CanEdit)
        {
            _edited = _editor.Edit;
            End(true);
            _models.Forget(_edited);
        }

        var (document, canEdit) = (_edited?.Document, _editor.CanEdit);
        _curves.Show(document, canEdit);
        _bones.Show(document, canEdit);
        _morphs.Show(document, canEdit);
        _models.Show(document, canEdit);
        _camera.Show(document, canEdit);
        _light.Show(document, canEdit);
        _shadow.Show(document, canEdit);
        _accessories.Show(document, canEdit);
    }

    private bool End(bool isKept) => _curves.End(isKept) | _morphs.End(isKept) | _camera.End(isKept) | _light.End(isKept) | _shadow.End(isKept);
}
