namespace FacetStage.Viewer;

/// <summary>トゥーンテクスチャ, see <see cref="ToonQuestion"/>: ten lists in two columns, as in MMD.</summary>
internal sealed class ToonForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, ListWidth = 200;
    private const int InColumn = 5;

    private readonly Label[] _names;
    private readonly ComboBox[] _lists;
    private readonly Label _hint = new() { UseMnemonic = false };
    private readonly Button _accept = new() { Text = Texts.OkButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    public ToonForm(ToonQuestion question)
    {
        Text = Texts.ToonsTitle;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        _names = [.. question.Names.Select((_, i) => new Label { Text = Texts.ToonLabel(i), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false })];
        _lists = [.. question.Names.Select((name, i) =>
        {
            var list = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = Texts.ToonLabel(i), Enabled = question.CanChange[i] };

            // What the file names stays there to be seen, also when it is no picture that could be chosen.
            list.Items.AddRange(question.Choices.Contains(name, StringComparer.OrdinalIgnoreCase) ? question.Choices : [name, .. question.Choices]);
            list.SelectedIndex = list.Items.Cast<string>().ToList().FindIndex(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
            return list;
        })];
        _hint.Text = question.CanChange.All(can => can) ? Texts.ToonsHint : Texts.Lines(Texts.ToonsHint, Texts.UnusedToons);
        Controls.AddRange([.. _names.Zip(_lists).SelectMany(row => new Control[] { row.First, row.Second }), _hint, _accept, _cancel]);
        Rescale(DeviceDpi);
    }

    public string[] Answer => [.. _lists.Select(list => (string)list.SelectedItem!)];

    internal ComboBox[] Lists => _lists;

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, button) = (Scaled(Around), Scaled(Gap), DialogButtons.SizeOf(Font, scale, _accept, _cancel));
        var (name, list, high) = (_names.Max(label => TextRenderer.MeasureText(label.Text, Font).Width) + gap, Scaled(ListWidth), _lists[0].PreferredHeight);
        for (var i = 0; i < _lists.Length; i++)
        {
            var (x, y) = (around + (i / InColumn * (name + list + (2 * gap))), around + (i % InColumn * (high + gap)));
            _names[i].Bounds = new Rectangle(x, y, name, high);
            _lists[i].Bounds = new Rectangle(x + name, y, list, high);
        }

        var width = _lists[^1].Right - around;
        _hint.Bounds = new Rectangle(new Point(around, _lists[InColumn - 1].Bottom + gap), TextRenderer.MeasureText(_hint.Text, Font, new Size(width, 0), TextFormatFlags.WordBreak) with { Width = width });
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _hint.Bottom + (2 * gap)), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }
}
