using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>A window with the picture of a scene, and the warnings below it. Nothing can be edited.</summary>
internal sealed class ViewerForm : Form
{
    private const int StartWidth = 1280;
    private const int StartHeight = 720;
    private const int WarningRows = 5;

    private const string Hint = "右ドラッグ: 回転　中ドラッグ: 移動　ホイール: 拡大・縮小　Homeキー: 場面のカメラに戻す";

    private readonly FrameState _scene;
    private readonly bool _takesFocus;
    private readonly PictureArea _picture = new() { Dock = DockStyle.Fill };
    private readonly Label _hint = new() { Dock = DockStyle.Top, AutoEllipsis = true, Text = "準備しています。初めての場面では時間がかかります。" };
    private readonly ListBox _warnings = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

    /// <summary>Takes the place of the picture when nothing can be drawn any more.</summary>
    private readonly Label _message = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false };

    private readonly Panel _bottom = new() { Dock = DockStyle.Bottom };

    /// <param name="gpu">Used by nobody else until the window is closed.</param>
    /// <param name="name">Of the scene, for the title.</param>
    /// <param name="createSession">For tests and measurements; gets the handle to draw to.</param>
    /// <param name="takesFocus">Off for measurements and tests, which must not disturb whoever sits at the PC.</param>
    public ViewerForm(Gpu gpu, FrameState scene, string name, Func<IntPtr, ViewerSession>? createSession = null, bool takesFocus = true)
    {
        _takesFocus = takesFocus;
        _scene = scene;
        Text = $"{name} - {ProgramName.Shown}";

        // A pixel of the picture is one of the screen, however large Windows shows everything else.
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        _hint.Height = _hint.PreferredHeight + 6;
        _bottom.Height = _hint.Height + (_warnings.ItemHeight * WarningRows) + 6;
        _bottom.Controls.AddRange([_warnings, _hint]);
        Controls.AddRange([_picture, _message, _bottom]);

        // Makes the handles, too.
        Session = createSession?.Invoke(_picture.Handle) ?? new ViewerSession(gpu, scene, _picture.Handle);
        Session.Warned += warnings => BeginInvoke(() => Show(warnings));
        Session.Ended += () => BeginInvoke(End);
        Session.Mouse.Follow(_picture);
        _picture.Dragged += Drag;
        _picture.Turned += amount => Session.View = Session.View.Zoomed((float)amount / SystemInformation.MouseWheelScrollDelta);
        _picture.SizeChanged += (_, _) => PassSize();
    }

    public ViewerSession Session { get; }

    internal PictureArea Picture => _picture;

    internal IEnumerable<string> Lines => _warnings.Items.Cast<string>();

    internal string Message => _message.Visible ? _message.Text : "";

    protected override bool ShowWithoutActivation => !_takesFocus;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ClientSize = new Size(StartWidth, StartHeight + _bottom.Height);
        CenterToScreen();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        PassSize();
        Session.Start();
    }

    /// <summary>Minimising does not change the size of the picture.</summary>
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        PassSize();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Home)
        {
            Session.View = ViewPoint.Of(_scene.Camera);
            e.Handled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel)
        {
            // The first picture of a scene can take a while; nobody has to look at a window that does not answer.
            Hide();
            Session.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Also after an error in this window, which skips the closing.
            Session.Dispose();
        }

        base.Dispose(disposing);
    }

    private void PassSize() => Session?.Resize(WindowState == FormWindowState.Minimized ? Size.Empty : _picture.ClientSize);

    private void Drag(MouseButtons button, int dx, int dy) =>
        Session.View = button == MouseButtons.Right ? Session.View.Rotated(dx, dy) : Session.View.Moved(dx, dy, _picture.ClientSize.Height);

    private void Show(string[] warnings)
    {
        _picture.HandOver();
        _hint.Text = Hint;
        _warnings.Items.Clear();
        _warnings.Items.AddRange(warnings.Length > 0 ? [.. warnings.Select(warning => $"警告: {warning}")] : ["警告はありません。"]);
    }

    private void End()
    {
        if (Session.Measure is not null || Session.Failure is null || !Program.IsExpected(Session.Failure))
        {
            Close();
            return;
        }

        _message.Text = $"描画を続けられません。{Environment.NewLine}{Session.Failure.Message}{Environment.NewLine}この窓を閉じて、もう一度開いてください。";
        _message.Visible = true;
        _picture.Visible = false;
        _hint.Text = "描画は止まっています。";
    }
}
