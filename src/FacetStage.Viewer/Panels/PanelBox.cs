using System.Collections.Frozen;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>The panels below the picture.</summary>
internal enum PanelKind { Curve, Model, Camera, Light, Shadow, Accessory, Bone, Morph, View }

/// <summary>
/// One of MMD's panels: a title and room for controls, which <see cref="Body"/> holds. Those that MMD can fold have its "－" at the upper left; folded they are a narrow strip with the
/// title.
/// </summary>
internal sealed class PanelBox : Panel
{
    /// <summary>Of a screen without scaling.</summary>
    public const int Tall = 164;

    private const int FoldedWidth = 24, Around = 3;

    /// <summary>Widths as in MMD, those for the English texts, and the colour of the title, which helps to find a panel. With both the row for the camera fits into the window as it is at first.</summary>
    private static readonly FrozenDictionary<PanelKind, (Func<string> Title, int Width, int EnglishWidth, Color Color, bool CanFold)> Looks = new Dictionary<PanelKind, (Func<string>, int, int, Color, bool)>
    {
        [PanelKind.Curve] = (() => Texts.CurvePanel, 214, 220, Color.FromArgb(72, 72, 78), false),
        [PanelKind.Model] = (() => Texts.ModelPanel, 140, 158, Color.FromArgb(122, 52, 52), false),
        [PanelKind.Camera] = (() => Texts.CameraPanel, 155, 150, Color.FromArgb(52, 62, 122), true),
        [PanelKind.Light] = (() => Texts.LightPanel, 179, 170, Color.FromArgb(38, 96, 52), true),
        [PanelKind.Shadow] = (() => Texts.ShadowPanel, 185, 184, Color.FromArgb(72, 72, 78), true),
        [PanelKind.Accessory] = (() => Texts.AccessoryPanel, 201, 221, Color.FromArgb(112, 82, 30), true),
        [PanelKind.Bone] = (() => Texts.BonePanel, 201, 235, Color.FromArgb(52, 62, 122), true),
        [PanelKind.Morph] = (() => Texts.MorphPanel, 280, 292, Color.FromArgb(38, 96, 52), true),
        [PanelKind.View] = (() => Texts.ViewPanel, 176, 160, Color.FromArgb(72, 72, 78), false),
    }.ToFrozenDictionary();

    private readonly TurnedLabel _title;
    private float _scale = 1;

    public PanelBox(PanelKind kind)
    {
        var look = Looks[kind];
        (Kind, CanFold, BackColor) = (kind, look.CanFold, look.Color);
        this.SaysName(look.Title);
        _title = new TurnedLabel { Text = look.Title(), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        FoldButton = new PanelButton(Texts.FoldMark);
        FoldButton.Visible = CanFold;
        FoldButton.Says(button => button.AccessibleName = Texts.FoldTip(look.Title()));
        FoldButton.Click += (_, _) => Fold(IsOpen);
        Controls.AddRange([_title, FoldButton, Body]);
    }

    /// <summary>The user has opened or folded it.</summary>
    public event Action? Folded;

    public PanelKind Kind { get; }

    public bool CanFold { get; }

    public bool IsOpen { get; private set; } = true;

    public PanelButton FoldButton { get; }

    /// <summary>For the controls of the panel.</summary>
    public Panel Body { get; } = new() { BackColor = SystemColors.Control };

    public Size WantedSize => new(Scaled(!IsOpen ? FoldedWidth : Speech.IsEnglish ? Looks[Kind].EnglishWidth : Looks[Kind].Width), Scaled(Tall));

    public void Fold(bool isFolded)
    {
        if (CanFold && IsOpen == isFolded)
        {
            IsOpen = !isFolded;
            FoldButton.Text = IsOpen ? Texts.FoldMark : Texts.UnfoldMark;
            Folded?.Invoke();
        }
    }

    /// <param name="scale">1 for a screen without scaling.</param>
    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var (around, line) = (Scaled(Around), WindowFonts.LineOf(Font) + Scaled(2));
        var fold = TextRenderer.MeasureText(Texts.UnfoldMark, Font).Width;
        FoldButton.Bounds = new Rectangle(0, 0, Math.Min(fold, ClientSize.Width), line);

        var title = Looks[Kind].Title();
        _title.Text = IsOpen ? title : Texts.Upright(title);
        _title.IsTurned = !IsOpen && Speech.IsEnglish;
        _title.TextAlign = IsOpen ? ContentAlignment.MiddleCenter : ContentAlignment.TopCenter;
        _title.Bounds = IsOpen
            ? new Rectangle(CanFold ? fold : 0, 0, Math.Max(ClientSize.Width - (CanFold ? 2 * fold : 0), 0), line)
            : new Rectangle(0, line, ClientSize.Width, Math.Max(ClientSize.Height - line, 0));
        Body.Visible = IsOpen;
        Body.Bounds = new Rectangle(around, line, Math.Max(ClientSize.Width - (2 * around), 0), Math.Max(ClientSize.Height - line - around, 0));
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
