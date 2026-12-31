using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>
/// フルスクリーン表示: the picture alone in a window without an edge, just as large as a screen, whose resolution stays as it is. It is not before all other windows, so whatever else comes up can be seen. It knows
/// no way to be stuck: to leave it waits for nobody, and it goes by itself when its screen does.
/// </summary>
/// <param name="stage">Comes here while it is on.</param>
/// <param name="keys">Gets the keys, also those that lead back.</param>
/// <param name="giveBack">Puts the picture where it was before. When it returns the whole screen is let go of.</param>
/// <param name="takesFocus">Off for tests, which must not disturb whoever sits at the PC.</param>
internal sealed class FullScreen(StageView stage, KeyTaker keys, Action<StageView> giveBack, bool takesFocus)
{
    /// <summary>
    /// The one place that says which marks are over the picture then: as decided, none for whoever works on the project. MMD shows some of them, its six at the lower right among these. The axes belong to the picture; they are
    /// in written ones, too. Menus, panels, strips and the rate of the pictures cannot be here at all, as they are parts of other windows.
    /// </summary>
    public const PictureMarks Marks = PictureMarks.Axes;

    /// <summary>The only word that can be over it, in the lower left corner and as long as <see cref="IsCalculating"/>: a picture that stands still would look as if the program did.</summary>
    private static string WhileCalculating => Texts.CalculatingInFull;

    /// <summary>Milliseconds between two looks at the mouse and at the screens.</summary>
    private const int LookPause = 100;

    private Cover? _cover;
    private bool _isCalculating;

    public bool IsOn => _cover is not null;

    /// <summary>The next picture takes long. Can be set also while it is off.</summary>
    public bool IsCalculating
    {
        get => _isCalculating;
        set
        {
            _isCalculating = value;
            _cover?.ShowWait(value);
        }
    }

    /// <summary>The window; null when it is off.</summary>
    public Form? Window => _cover;

    /// <summary>After such a rest the mouse pointer goes, until the mouse is moved.</summary>
    internal TimeSpan RestsAfter { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>For tests, which do not have the mouse for themselves.</summary>
    internal Func<Point> MouseAt { get; set; } = () => Cursor.Position;

    /// <summary>The places of all screens there are now.</summary>
    internal Func<IEnumerable<Rectangle>> Screens { get; set; } = () => Screen.AllScreens.Select(screen => screen.Bounds);

    /// <summary>The user wants to leave it, other than with a key; or its screen has gone.</summary>
    public event Action? LeaveAsked;

    public void Enter(Screen screen) => Enter(screen.Bounds);

    /// <param name="place">That of a screen.</param>
    public void Enter(Rectangle place)
    {
        if (_cover is not null)
        {
            return;
        }

        var cover = new Cover(this, place);
        cover.Take(stage);
        cover.ShowWait(_isCalculating);
        _cover = cover;
        cover.Show();

        // Windows can have made something else of it, for a screen with another scaling.
        cover.Bounds = place;
        cover.ActiveControl = stage.Picture;
    }

    public void Leave()
    {
        if (_cover is not { } cover)
        {
            return;
        }

        // First this: whatever comes of the rest, it is off.
        _cover = null;
        cover.ShowMouse(true);
        cover.ActiveControl = null;
        try
        {
            giveBack(stage);
        }
        finally
        {
            cover.Hide();
            cover.Dispose();
        }
    }

    private void Look(Cover cover)
    {
        if (!Screens().Contains(cover.Place))
        {
            LeaveAsked?.Invoke();
        }
        else
        {
            cover.LookAtMouse(MouseAt(), RestsAfter);
        }
    }

    private sealed class Cover : Form
    {
        private readonly FullScreen _owner;
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = LookPause };
        private readonly nint _nothing = NewEmptyCursor();
        private readonly Cursor _empty;
        private readonly Label _wait = new Label { AutoSize = true, UseMnemonic = false, Visible = false, BackColor = SystemColors.Info, ForeColor = SystemColors.InfoText }.Says(label => label.Text = WhileCalculating);
        private (Point At, long Since) _mouse;
        private StageView? _stage;

        public Cover(FullScreen owner, Rectangle place)
        {
            (_owner, Place, _empty) = (owner, place, new Cursor(_nothing));
            SuspendLayout();
            (AutoScaleMode, FormBorderStyle, StartPosition, ImeMode, KeyPreview) = (AutoScaleMode.None, FormBorderStyle.None, FormStartPosition.Manual, ImeMode.Disable, true);
            (BackColor, Bounds) = (Color.Black, place);
            this.Says(window => window.Text = Texts.FullScreenTitle);
            ResumeLayout(false);
            _mouse = (owner.MouseAt(), System.Diagnostics.Stopwatch.GetTimestamp());
            _timer.Tick += (_, _) => _owner.Look(this);
            _timer.Start();
        }

        /// <summary>That of the screen.</summary>
        public Rectangle Place { get; }

        protected override bool ShowWithoutActivation => !_owner.TakesFocus;

        public void Take(StageView stage)
        {
            // Its handle first: so the picture keeps its own.
            _ = Handle;
            _stage = stage;
            Controls.Add(stage);
            stage.Rescale(DeviceDpi / 96f);

            // Before the picture.
            _wait.Font = WindowFonts.For(DeviceDpi / 96f);
            _wait.Padding = new Padding(DeviceDpi / 24);
            Controls.Add(_wait);
            _wait.BringToFront();
            PerformLayout();
        }

        public void ShowWait(bool isShown) => _wait.Visible = isShown;

        public void LookAtMouse(Point at, TimeSpan restsAfter)
        {
            if (at != _mouse.At)
            {
                _mouse = (at, System.Diagnostics.Stopwatch.GetTimestamp());
                ShowMouse(true);
            }
            else if (System.Diagnostics.Stopwatch.GetElapsedTime(_mouse.Since) >= restsAfter)
            {
                ShowMouse(false);
            }
        }

        /// <summary>The pointer of this window alone. The parts in it have that of the window in which they are, so nothing has to be put right when they go.</summary>
        public void ShowMouse(bool isShown)
        {
            var wanted = isShown ? Cursors.Default : _empty;
            if (Cursor != wanted)
            {
                Cursor = wanted;
                if (isShown || ContainsMouse())
                {
                    // Windows asks for it only when the mouse is moved.
                    Cursor.Current = wanted;
                }
            }

            bool ContainsMouse() => Control.FromChildHandle(WindowFromPoint(Cursor.Position))?.FindForm() == this;
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (_stage is { } stage && stage.Parent == this)
            {
                stage.Bounds = ClientRectangle;
                _wait.Location = new Point(0, ClientSize.Height - _wait.Height);
            }
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            // It is as large as the screen, whatever the scaling is.
            e.Cancel = true;
            base.OnDpiChanged(e);
            Bounds = Place;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => _owner.Keys(this, ref msg, keyData) || base.ProcessCmdKey(ref msg, keyData);

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel && e.CloseReason != CloseReason.WindowsShutDown)
            {
                // Alt+F4: the picture goes back, and the program stays.
                e.Cancel = true;
                _owner.LeaveAsked?.Invoke();
            }
        }

        protected override void WndProc(ref Message m)
        {
            // There is no menu here, and none shall take the next key.
            if (!MenuKey.IsMeantBy(m) && !WindowsEnd.IsMeantBy(m))
            {
                base.WndProc(ref m);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Dispose();
                _empty.Dispose();
                DestroyCursor(_nothing);
            }

            base.Dispose(disposing);
        }

        private static nint NewEmptyCursor()
        {
            const int side = 32, bytes = side * side / 8;
            var (behind, over) = (new byte[bytes], new byte[bytes]);
            Array.Fill(behind, (byte)0xFF);
            return CreateCursor(0, 0, 0, side, side, behind, over);
        }

        [DllImport("user32.dll")]
        private static extern nint CreateCursor(nint program, int x, int y, int width, int height, byte[] behind, byte[] over);

        [DllImport("user32.dll")]
        private static extern bool DestroyCursor(nint cursor);

        [DllImport("user32.dll")]
        private static extern nint WindowFromPoint(Point point);
    }

    private bool TakesFocus => takesFocus;

    private KeyTaker Keys => keys;
}
