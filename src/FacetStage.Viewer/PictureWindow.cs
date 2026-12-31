using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>Takes a key that a window got. See <see cref="MainForm.TakeKey"/>.</summary>
/// <returns>Whether nobody else shall get it.</returns>
internal delegate bool KeyTaker(Form from, ref Message message, Keys key);

/// <summary>
/// 別窓: the picture with the strips above and below it, in a window of its own. It belongs to no other window, so that it stays when the main one is minimised. Keys and dropped files go to the main window. Its cross only
/// asks: whoever owns it takes the parts back first, and then lets go of it.
/// </summary>
internal sealed class PictureWindow : Form
{
    /// <summary>Of a screen without scaling: where and as large as that of MMD, and the smallest, in which the picture is still to be seen.</summary>
    private const int UsualLeft = 92, UsualTop = 69, UsualWidth = 786, UsualHeight = 519, SmallestWidth = 320, SmallestHeight = 240, SmallestStage = 60;

    private readonly HeadStrip _head;
    private readonly ValueStrip _values;
    private readonly KeyTaker _keys;
    private readonly bool _takesFocus;
    private StageView? _stage;
    private bool _isOnTop, _hasStrips = true;

    /// <param name="takesFocus">Off for tests, which must not disturb whoever sits at the PC.</param>
    public PictureWindow(HeadStrip head, ValueStrip values, KeyTaker keys, bool takesFocus)
    {
        (_head, _values, _keys, _takesFocus) = (head, values, keys, takesFocus);
        SuspendLayout();
        (AutoScaleMode, KeyPreview, AllowDrop, StartPosition, ImeMode) = (AutoScaleMode.None, true, true, FormStartPosition.Manual, ImeMode.Disable);
        BackColor = Color.Black;
        this.Says(window => window.Text = Texts.PictureWindowTitle);
        ResumeLayout(false);
    }

    /// <summary>The user wants it closed.</summary>
    public event Action? CloseAsked;

    /// <summary>It was moved or has another size, and the user has let go of it.</summary>
    public event Action? Placed;

    /// <summary>It is on a screen with another scaling now.</summary>
    public event Action? Rescaled;

    /// <summary>What happens in it with files, for the main window.</summary>
    public event Action<DragEventArgs>? FilesEnter, FilesDropped;

    /// <summary>別窓最前列表示: it stays before the windows of all programs. This gives it neither the keys nor takes them.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsOnTop
    {
        get => _isOnTop;
        set
        {
            _isOnTop = value;
            Raise(value);
        }
    }

    /// <summary>Off when the main window shows neither of them itself: without the panels.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool HasStrips
    {
        get => _hasStrips;
        set
        {
            _hasStrips = value;
            PerformLayout();
        }
    }

    /// <summary>1 for a screen without scaling.</summary>
    public float Factor { get; private set; } = 1;

    /// <summary>Where it is, or comes back to when it is minimised or as large as the screen.</summary>
    public Rectangle Place => WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;

    protected override bool ShowWithoutActivation => !_takesFocus;

    /// <summary>From now on the picture is here, and with it the strips.</summary>
    public void Take(StageView stage)
    {
        // Its handle first: so the parts keep theirs, and with it what draws there.
        _ = Handle;
        _stage = stage;
        Put(_head, 0);
        Put(stage, 1);
        Put(_values, 2);
        Rescale(DeviceDpi);

        void Put(Control part, int place)
        {
            if (part.Parent != this)
            {
                Controls.Add(part);
            }

            Controls.SetChildIndex(part, place);
        }
    }

    /// <summary>The picture goes somewhere else. The strips are for whoever takes them.</summary>
    public StageView Return()
    {
        var stage = _stage ?? throw new InvalidOperationException("The picture is not here.");
        _stage = null;
        ActiveControl = null;
        return stage;
    }

    /// <summary>The usual size at the upper left of a screen, as MMD has it.</summary>
    public static Rectangle UsualPlace(Rectangle room, float scale)
    {
        var size = new Size(Math.Min((int)(UsualWidth * scale), room.Width), Math.Min((int)(UsualHeight * scale), room.Height));
        return new Rectangle(room.X + Math.Min((int)(UsualLeft * scale), room.Width - size.Width), room.Y + Math.Min((int)(UsualTop * scale), room.Height - size.Height), size.Width, size.Height);
    }

    /// <summary>Not raised over a question: that belongs to the main window, and nobody would see it. Whoever asks sets <see cref="IsOnTop"/> again.</summary>
    public void Raise(bool isRaised)
    {
        const nint top = -1, notTop = -2;
        const uint noSize = 1, noMove = 2, noFocus = 0x10;
        SetWindowPos(Handle, isRaised ? top : notTop, 0, 0, 0, 0, noSize | noMove | noFocus);
    }

    /// <summary>It is not to be seen, also not in the taskbar, until <see cref="BringBack"/>. All else stays: its place, its size, and whether it is on top.</summary>
    public void PutAway() => ShowWindow(Handle, 0);

    /// <summary>Just as it was, but without the keys.</summary>
    public void BringBack()
    {
        const int asItIs = 8;
        ShowWindow(Handle, asItIs);
    }

    /// <summary>Windows gives it no key and no click while something is asked: such a question stops only the main window by itself.</summary>
    public void Stop(bool isStopped) => EnableWindow(Handle, !isStopped);

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        Factor = dpi / 96f;
        Font = WindowFonts.For(Factor);
        if (WindowState != FormWindowState.Minimized)
        {
            MinimumSize = new Size((int)(SmallestWidth * Factor), (int)(SmallestHeight * Factor));
        }

        _head.Rescale(Factor);
        _values.Rescale(Factor);
        _stage?.Rescale(Factor);
        PerformLayout();
        Rescaled?.Invoke();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (IsHandleCreated && WindowWatch.IsMinimised(Handle))
        {
            return;
        }

        var (width, top, bottom) = (ClientSize.Width, 0, ClientSize.Height);

        if (_hasStrips && _head.Parent == this)
        {
            _head.Bounds = new Rectangle(0, 0, width, _head.WantedHeight);
            top = _head.Bottom;
        }

        if (_hasStrips && _values.Parent == this)
        {
            var high = Math.Min(_values.HeightFor(width), Math.Max(bottom - top - (int)(SmallestStage * Factor), _values.OneLine));
            bottom -= high;
            _values.Bounds = new Rectangle(0, bottom, width, high);
        }

        if (_stage is { } stage && stage.Parent == this)
        {
            stage.Bounds = new Rectangle(0, top, width, Math.Max(bottom - top, 0));
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Rescale(e.DeviceDpiNew);

        // As in the main window: Windows tells the parts only after this.
        BeginInvoke(() => Rescale(e.DeviceDpiNew));
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        Placed?.Invoke();
    }

    protected override void OnDragEnter(DragEventArgs drgevent)
    {
        base.OnDragEnter(drgevent);
        FilesEnter?.Invoke(drgevent);
    }

    protected override void OnDragDrop(DragEventArgs drgevent)
    {
        base.OnDragDrop(drgevent);
        FilesDropped?.Invoke(drgevent);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => _keys(this, ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel && e.CloseReason != CloseReason.WindowsShutDown)
        {
            // The parts in it are still needed. It does not close by itself, but is let go of.
            e.Cancel = true;
            CloseAsked?.Invoke();
        }
    }

    protected override void WndProc(ref Message m)
    {
        // There is no menu here. Else the Alt key would take the next key away from the project, and Windows would make a sound.
        if ((!MenuKey.IsMeantBy(m) || m.LParam == ' ') && !WindowsEnd.IsMeantBy(m))
        {
            base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(nint window, bool isEnabled);
}

/// <summary>
/// What every window hears when Windows really ends. Windows Forms would let go of the window at once, with all parts in it, while the picture is still drawn there. So those that only have parts of the main window
/// leave it to that one, which hears it too, and takes them back first.
/// </summary>
internal static class WindowsEnd
{
    private const int EndSession = 0x16;

    public static bool IsMeantBy(in Message message) => message.Msg == EndSession && message.WParam != 0;
}

/// <summary>What Windows says when Alt or F10 was pressed and let go: that the menu bar shall have the keys.</summary>
internal static class MenuKey
{
    private const int SystemCommand = 0x112, ByKey = 0xF100;

    /// <summary>The second number of the message is the letter that was pressed with Alt, 0 for none.</summary>
    public static bool IsMeantBy(in Message message) => message.Msg == SystemCommand && ((int)message.WParam & 0xFFF0) == ByKey;
}
