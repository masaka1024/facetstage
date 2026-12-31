namespace FacetStage.Viewer;

/// <summary>How far a film or a bake is, and 中止. It closes by itself when that has ended; until then to close it means 中止.</summary>
internal sealed class ExportProgressForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, Wide = 380, BarHeight = 18;

    /// <summary>Windows asks whether it may end. That can still come to nothing.</summary>
    private const int QueryEndSession = 0x11;

    /// <summary>Milliseconds between two looks.</summary>
    private const int LookPause = 100;

    private readonly RunningExport _export;
    private readonly bool _isBake;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = LookPause };
    private readonly Label _file = new() { UseMnemonic = false, AutoEllipsis = true };
    private readonly Label _state = new() { UseMnemonic = false };
    private readonly ProgressBar _bar = new();

    /// <summary>Never has the focus: a film cannot go on where it was stopped, so an Enter or a space that was meant for something else must not do it.</summary>
    private readonly Button _stop = new() { Text = Texts.StopExport, FlatStyle = FlatStyle.System, TabStop = false };

    public ExportProgressForm(RunningExport export, bool isBake = false)
    {
        (_export, _isBake) = (export, isBake);
        (Text, _file.Text, _bar.Maximum) = (isBake ? Texts.BakeRuns : Texts.ExportRuns, Path.GetFileName(export.File), Math.Max(export.Progress.Count, 1));
        _bar.AccessibleName = Text;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        CancelButton = _stop;
        Controls.AddRange([_file, _bar, _state, _stop]);
        _stop.Click += (_, _) => Stop();
        _timer.Tick += (_, _) =>
        {
            if (_export.Task.IsCompleted)
            {
                Close();
            }
            else
            {
                ShowState();
            }
        };
        ShowState();
        Rescale(DeviceDpi);
    }

    internal string State => _state.Text;

    internal bool CanStop => _stop.Enabled;

    internal void Stop()
    {
        _export.Cancel();
        (_stop.Enabled, _stop.Text) = (false, Texts.ExportStops);
    }

    internal void ShowState()
    {
        var progress = _export.Progress;
        _bar.Value = Math.Min(progress.Done, _bar.Maximum);

        if (_isBake)
        {
            _state.Text = Texts.BakeState(progress.Done, progress.Count, _export.Elapsed, _export.Remaining);
            return;
        }

        // Behind the text that says it is preparing: nothing is written yet.
        _state.Text = Texts.ExportState(progress.Done, progress.Count, _export.Elapsed, _export.Remaining) + (progress.Prepared is { } percent ? $" {percent}%" : "");
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, line, width) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font), Scaled(Wide));
        _file.Bounds = new Rectangle(around, around, width, line + gap);
        _bar.Bounds = new Rectangle(around, _file.Bottom + gap, width, Scaled(BarHeight));
        _state.Bounds = new Rectangle(around, _bar.Bottom + gap, width, (line * 3) + gap);

        // Room for both of its texts.
        using var other = new Button { Text = Texts.ExportStops };
        var button = DialogButtons.SizeOf(Font, scale, _stop, other);
        _stop.Bounds = new Rectangle(new Point(around + width - button.Width, _state.Bottom + gap), button);
        ClientSize = new Size(width + (2 * around), _stop.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    /// <summary>Whether it stays open; then the film is stopped now, if it was not before.</summary>
    internal bool Refuses(CloseReason reason)
    {
        // The window behind it asks as well when Windows ends, and decides by itself.
        if (_export.Task.IsCompleted || reason is CloseReason.WindowsShutDown or CloseReason.FormOwnerClosing)
        {
            return false;
        }

        Stop();
        return true;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _timer.Start();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        e.Cancel |= Refuses(e.CloseReason);
    }

    /// <summary>Closed all the same: then Windows really ends, and the film as well.</summary>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (!_export.Task.IsCompleted)
        {
            _export.Cancel();
        }

        base.OnFormClosed(e);
    }

    protected override void WndProc(ref Message m)
    {
        // A dialog would close with the question alone.
        if (m.Msg == QueryEndSession)
        {
            m.Result = 1;
            return;
        }

        base.WndProc(ref m);
    }

    /// <summary>An arrow would give the focus to 中止, as no other control can have it, and the next Enter would stop the film.</summary>
    protected override bool ProcessDialogKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.ProcessDialogKey(keyData);

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }
}
