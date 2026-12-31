namespace FacetStage.Viewer;

/// <summary>Asks where the user's MikuMikuDance is. It can only be closed with a folder in which MMD really is, or without one.</summary>
internal sealed class MmdFolderForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Wide = 560, Around = 16, Gap = 8;

    private readonly Label _text = new() { Text = Texts.AskMmdFolder, UseMnemonic = false };
    private readonly TextBox _folder = new() { AccessibleName = Texts.MmdFolderName, AutoCompleteMode = AutoCompleteMode.Suggest, AutoCompleteSource = AutoCompleteSource.FileSystemDirectories };
    private readonly Button _browse = new() { Text = Texts.BrowseButton, FlatStyle = FlatStyle.System };
    private readonly Label _problem = new() { UseMnemonic = false };
    private readonly Button _accept = new() { Text = Texts.AcceptButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.NotNowButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    /// <param name="folder">What stands there at first, or null.</param>
    public MmdFolderForm(string? folder)
    {
        Text = Texts.MmdFolderTitle;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        Controls.AddRange([_text, _folder, _browse, _problem, _accept, _cancel]);
        _folder.TextChanged += (_, _) => Check();
        _browse.Click += (_, _) => Browse();
        _folder.Text = folder ?? "";
        Check();
        Rescale(DeviceDpi);
    }

    /// <summary>What the user has chosen.</summary>
    public string Folder => MmdFolder.Problem(_folder.Text) is null ? Path.GetFullPath(_folder.Text.Trim()) : _folder.Text.Trim();

    internal string Problem => _problem.Text;

    internal bool CanAccept => _accept.Enabled;

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, width) = (Scaled(Around), Scaled(Gap), Scaled(Wide));
        var line = WindowFonts.LineOf(Font);
        var button = new Size(TextRenderer.MeasureText(Texts.BrowseButton, Font).Width + Scaled(20), line + Scaled(12));
        _text.Bounds = new Rectangle(around, around, width, TextRenderer.MeasureText(Texts.AskMmdFolder, Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak).Height + (line / 2));
        _folder.Bounds = new Rectangle(around, _text.Bottom + gap, width - button.Width - gap, _folder.PreferredHeight);
        _browse.Bounds = new Rectangle(_folder.Right + gap, _folder.Top + ((_folder.Height - button.Height) / 2), button.Width, button.Height);
        _problem.Bounds = new Rectangle(around, _browse.Bottom + gap, width, line * 2);
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _problem.Bottom + gap), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    private void Check()
    {
        var problem = MmdFolder.Problem(_folder.Text);
        _accept.Enabled = problem is null;
        _problem.Text = problem ?? Texts.MmdFound;
    }

    private void Browse()
    {
        using var dialog = new FolderBrowserDialog { Description = Texts.BrowseTitle, UseDescriptionForTitle = true };
        if (Directory.Exists(Folder))
        {
            dialog.InitialDirectory = Folder;
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _folder.Text = dialog.SelectedPath;
        }
    }
}
