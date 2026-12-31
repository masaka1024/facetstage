using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>The place of the picture: as large as it fits in the shape that the project has, and without a project a text and a button to open one.</summary>
internal sealed class StageView : Panel
{
    private const int Side = 16, ButtonWide = 40, ButtonHigh = 16;

    private readonly Panel _start = new() { BackColor = SystemColors.Control };
    private readonly Label _text = new() { TextAlign = ContentAlignment.BottomCenter, UseMnemonic = false };
    private readonly Button _button = new Button { FlatStyle = FlatStyle.System }.Says(button => button.Text = Texts.StartButton);
    private readonly Size? _fixedSize;

    /// <summary>Why there is no picture; null when it was never said.</summary>
    private Wording? _why;

    /// <summary>For the drawing thread: width and height of the picture in one number, 0 when there is none.</summary>
    private long _seen;

    /// <summary>Width by height.</summary>
    private float _shape = 16f / 9;
    private float _scale = 1;

    /// <summary>The handle of <see cref="Picture"/>, for the drawing thread.</summary>
    private nint _window;

    /// <param name="fixedSize">Of the picture, when it shall not follow the window.</param>
    public StageView(Size? fixedSize)
    {
        _fixedSize = fixedSize;
        _text.Says(label => label.Text = _why ?? Texts.StartHint);
        BackColor = Color.Black;
        _start.Controls.AddRange([_text, _button]);
        Controls.AddRange([Picture, _start]);
        _button.Click += (_, _) => OpenAsked?.Invoke();
        Picture.HandleCreated += (_, _) => Volatile.Write(ref _window, Picture.Handle);
        Picture.HandleDestroyed += (_, _) => Volatile.Write(ref _window, 0);
    }

    /// <summary>The button was pressed.</summary>
    public event Action? OpenAsked;

    public PictureArea Picture { get; } = new PictureArea { TabStop = false, Visible = false }.Says(picture => picture.AccessibleName = Texts.PictureName);

    public bool HasPicture { get; private set; }

    /// <summary>The handle of <see cref="Picture"/>, 0 while it has none. For any thread.</summary>
    public nint PictureHandle => Volatile.Read(ref _window);

    /// <summary>What stands in place of the picture.</summary>
    public string StartText => HasPicture ? "" : _text.Text;

    /// <param name="shape">Width by height.</param>
    public void ShowPicture(float shape)
    {
        (_shape, HasPicture, Picture.Visible, _start.Visible) = (shape, true, true, false);
        PerformLayout();
    }

    /// <summary>The project asks for another shape now.</summary>
    /// <param name="shape">Width by height.</param>
    public void Reshape(float shape)
    {
        if (_shape != shape)
        {
            _shape = shape;
            PerformLayout();
        }
    }

    /// <param name="text">Why there is no picture.</param>
    public void ShowText(Wording text, bool canOpen)
    {
        (_why, _text.Text, _button.Visible) = (text, text, canOpen);
        (HasPicture, Picture.Visible, _start.Visible) = (false, false, true);
        PerformLayout();
    }

    public void Rescale(float scale)
    {
        _scale = scale;
        PerformLayout();
    }

    /// <summary>
    /// The size of the picture, empty when nobody can see it. For any thread. Whether the window is minimised is asked of Windows each time: what the window is told of it can come while it
    /// cannot take it in.
    /// </summary>
    public Size SeenSize()
    {
        var window = PictureHandle;
        if (window == 0 || WindowWatch.IsMinimised(window))
        {
            return Size.Empty;
        }

        var seen = Volatile.Read(ref _seen);
        return new Size((int)(seen >> 32), (int)seen);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        Picture.Bounds = _fixedSize is { } size ? new Rectangle((Width - size.Width) / 2, (Height - size.Height) / 2, size.Width, size.Height) : Inside(ClientSize, _shape);
        _start.Bounds = ClientRectangle;
        var button = TextRenderer.MeasureText(_button.Text, Font) + new Size(Scaled(ButtonWide), Scaled(ButtonHigh));
        var middle = Height / 2;
        _text.Bounds = new Rectangle(Scaled(Side), 0, Math.Max(Width - Scaled(2 * Side), 0), Math.Max(middle - Scaled(Side), 0));
        _button.Bounds = new Rectangle((Width - button.Width) / 2, middle, button.Width, button.Height);
        PassSize();
    }

    /// <summary>The largest place of this shape, in the middle.</summary>
    private static Rectangle Inside(Size room, float shape)
    {
        var width = Math.Clamp((int)Math.Round(room.Height * shape), 1, Math.Max(room.Width, 1));
        var height = Math.Clamp((int)Math.Round(width / shape), 1, Math.Max(room.Height, 1));
        return new Rectangle((room.Width - width) / 2, (room.Height - height) / 2, width, height);
    }

    private void PassSize()
    {
        var size = !HasPicture ? Size.Empty : Picture.ClientSize;
        Volatile.Write(ref _seen, ((long)size.Width << 32) | (uint)size.Height);
    }

    private int Scaled(int length) => (int)Math.Round(length * _scale);
}
