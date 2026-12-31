using System.Collections.Immutable;

namespace FacetStage.Viewer;

/// <summary>
/// The panels below the picture, side by side in MMD's order: some belong to the models, some to the camera and what is around them. When they need more room than there is, the row
/// scrolls. What is folded is saved with the project.
/// </summary>
internal sealed class PanelRow : Panel
{
    private const int Gap = 3;

    private static readonly PanelKind[] OfModels = [PanelKind.Curve, PanelKind.Model, PanelKind.Bone, PanelKind.Morph, PanelKind.View];
    private static readonly PanelKind[] OfCamera =
        [PanelKind.Curve, PanelKind.Model, PanelKind.Camera, PanelKind.Light, PanelKind.Shadow, PanelKind.Accessory, PanelKind.View];

    /// <summary>In the order of <see cref="Formats.PmmView.OpenPanels"/>.</summary>
    private static readonly PanelKind[] InTheFile = [PanelKind.Camera, PanelKind.Light, PanelKind.Accessory, PanelKind.Bone, PanelKind.Morph, PanelKind.Shadow];

    private readonly ImmutableArray<PanelBox> _boxes = [.. Enum.GetValues<PanelKind>().Select(kind => new PanelBox(kind))];
    private PanelKind[] _shown = OfModels;
    private float _scale = 1;
    private bool _isShowing;

    /// <summary>With the gaps, each rounded as it is placed: one pixel less, and it would scroll.</summary>
    private int Tall => Scaled(PanelBox.Tall) + (2 * Scaled(Gap));

    public PanelRow(CommandTable commands)
    {
        // Its parts are not all there yet.
        SuspendLayout();
        (AutoScroll, BackColor) = (true, SystemColors.ControlDark);
        foreach (var box in _boxes)
        {
            box.Folded += () =>
            {
                PerformLayout();
                if (!_isShowing)
                {
                    Changed?.Invoke();
                }
            };
        }

        (Bone, View) = (new BonePanel(commands, this[PanelKind.Bone].Body), new ViewPanel(commands, this[PanelKind.View].Body));
        (Curve, Model, Morph) = (new CurvePanel(commands, this[PanelKind.Curve].Body), new ModelPanel(commands, this[PanelKind.Model].Body), new MorphPanel(commands, this[PanelKind.Morph].Body));
        (Camera, Light) = (new CameraPanel(commands, this[PanelKind.Camera].Body), new LightPanel(commands, this[PanelKind.Light].Body));
        (Shadow, Accessory) = (new ShadowPanel(commands, this[PanelKind.Shadow].Body), new AccessoryPanel(commands, this[PanelKind.Accessory].Body));
        this[PanelKind.Camera].Body.Layout += (_, _) => Camera.Place(_scale);
        this[PanelKind.Light].Body.Layout += (_, _) => Light.Place(_scale);
        this[PanelKind.Shadow].Body.Layout += (_, _) => Shadow.Place(_scale);
        this[PanelKind.Accessory].Body.Layout += (_, _) => Accessory.Place(_scale);
        this[PanelKind.Curve].Body.Layout += (_, _) => Curve.Place(_scale);
        this[PanelKind.Model].Body.Layout += (_, _) => Model.Place(_scale);
        this[PanelKind.Morph].Body.Layout += (_, _) => Morph.Place(_scale);
        this[PanelKind.Bone].Body.Layout += (_, _) => Bone.Place(_scale);
        this[PanelKind.View].Body.Layout += (_, _) => View.Place(_scale);
        Controls.AddRange([.. _boxes]);
        ResumeLayout(performLayout: false);
        ShowFor(false);
    }

    /// <summary>The user has folded or opened one.</summary>
    public event Action? Changed;

    public ImmutableArray<PanelBox> Boxes => _boxes;

    public CurvePanel Curve { get; }

    public ModelPanel Model { get; }

    public CameraPanel Camera { get; }

    public LightPanel Light { get; }

    public ShadowPanel Shadow { get; }

    public AccessoryPanel Accessory { get; }

    public BonePanel Bone { get; }

    public MorphPanel Morph { get; }

    public ViewPanel View { get; }

    public PanelBox this[PanelKind kind] => _boxes[(int)kind];

    /// <summary>For the PMM.</summary>
    public ImmutableArray<bool> OpenPanels => [.. InTheFile.Select(kind => this[kind].IsOpen)];

    /// <summary>As the PMM says.</summary>
    public void Open(ImmutableArray<bool> panels)
    {
        _isShowing = true;
        foreach (var (kind, isOpen) in InTheFile.Zip(panels))
        {
            this[kind].Fold(!isOpen);
        }

        _isShowing = false;
    }

    /// <param name="isCamera">Whether the user works on the camera and what is around the models.</param>
    public void ShowFor(bool isCamera)
    {
        _shown = isCamera ? OfCamera : OfModels;
        foreach (var box in _boxes)
        {
            box.Visible = _shown.Contains(box.Kind);
        }

        View.ShowFor(isCamera);
        PerformLayout();
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        foreach (var box in _boxes)
        {
            box.Rescale(scale);
        }

        PerformLayout();
    }

    /// <summary>The height with which nothing has to be scrolled up and down.</summary>
    public int HeightFor(int width)
    {
        var needed = _shown.Sum(kind => this[kind].WantedSize.Width + Scaled(Gap)) + Scaled(Gap);
        return Tall + (needed > width ? SystemInformation.GetHorizontalScrollBarHeightForDpi(DeviceDpi) : 0);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        var (x, y) = (Scaled(Gap), Scaled(Gap));
        foreach (var kind in _shown)
        {
            var size = this[kind].WantedSize;
            this[kind].Bounds = new Rectangle(new Point(x + AutoScrollPosition.X, y + AutoScrollPosition.Y), size);
            x += size.Width + Scaled(Gap);
        }

        AutoScrollMinSize = new Size(x, Tall);
        base.OnLayout(levent);
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
