namespace FacetStage.Viewer;

/// <summary>A list whose entries can be moved up and down, for <see cref="OrderQuestion"/>.</summary>
internal sealed class OrderForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Wide = 300, High = 220, Around = 16, Gap = 8;

    /// <summary>What the file has room for, see <see cref="Edit.ModelEdits.SetAccessories"/>.</summary>
    private const int LongestName = 99;

    private readonly List<(int Place, string Name)> _order;
    private readonly ListBox _list = new() { IntegralHeight = false };
    private readonly Button _up = new() { Text = Texts.UpButton, FlatStyle = FlatStyle.System }, _down = new() { Text = Texts.DownButton, FlatStyle = FlatStyle.System };
    private readonly Label? _nameLabel, _countLabel;
    private readonly Button _accept = new() { Text = Texts.OkButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    /// <summary>The list is being changed by this window itself.</summary>
    private bool _isShowing;

    public OrderForm(OrderQuestion question)
    {
        _order = [.. question.Names.Select((name, i) => (i, name))];
        (Text, _list.AccessibleName) = (question.Title, question.Title);
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        Controls.AddRange([_list, _up, _down]);
        if (question.CanRename)
        {
            _nameLabel = new Label { Text = Texts.AccessoryNameLabel, UseMnemonic = false };
            NameBox = new TextBox { AccessibleName = Texts.AccessoryNameLabel, MaxLength = LongestName };
            NameBox.TextChanged += (_, _) => Rename();
            Controls.AddRange([_nameLabel, NameBox]);
        }

        if (question.BeforeModels is { } count)
        {
            // A file can have any number.
            CountBox = new NumericUpDown { Maximum = Math.Max(255, count), Minimum = Math.Min(0, count), Value = count, AccessibleName = Texts.AfterModels };
            _countLabel = new Label { Text = Texts.AfterModels, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            Controls.AddRange([CountBox, _countLabel]);
        }

        Controls.AddRange([_accept, _cancel]);
        _list.Items.AddRange([.. question.Names]);
        _list.SelectedIndexChanged += (_, _) => ShowChosen();
        _up.Click += (_, _) => Shift(-1);
        _down.Click += (_, _) => Shift(1);
        _list.SelectedIndex = question.Names.Length > 0 ? 0 : -1;
        ShowChosen();
        Rescale(DeviceDpi);
    }

    public OrderAnswer Answer => new([.. _order], (int)(CountBox?.Value ?? 0));

    internal ListBox List => _list;

    internal Button Up => _up;

    internal Button Down => _down;

    /// <summary>Null when the names stay.</summary>
    internal TextBox? NameBox { get; }

    internal NumericUpDown? CountBox { get; }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, line, button) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font), DialogButtons.SizeOf(Font, scale, _accept, _cancel));
        var count = CountBox is null ? 0 : Scaled(60);
        var width = Math.Max(Scaled(Wide), _countLabel is null ? 0 : count + gap + TextRenderer.MeasureText(_countLabel.Text, Font).Width + gap);
        _list.Bounds = new Rectangle(around, around, width - button.Width - gap, Scaled(High));
        _up.Bounds = new Rectangle(new Point(_list.Right + gap, around), button);
        _down.Bounds = new Rectangle(new Point(_up.Left, _up.Bottom + gap), button);
        var y = _list.Bottom + gap;
        if (NameBox is not null)
        {
            _nameLabel!.Bounds = new Rectangle(around, y, width, line + (gap / 4));
            NameBox.Bounds = new Rectangle(around, _nameLabel.Bottom, width, NameBox.PreferredHeight);
            y = NameBox.Bottom + gap;
        }

        if (CountBox is not null)
        {
            CountBox.Bounds = new Rectangle(around, y, count, CountBox.PreferredHeight);
            _countLabel!.Bounds = new Rectangle(CountBox.Right + gap, y, width - count - gap, CountBox.Height);
            y = CountBox.Bottom + gap;
        }

        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, y + gap), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    private void Shift(int by)
    {
        var (from, to) = (_list.SelectedIndex, _list.SelectedIndex + by);
        if (from < 0 || to < 0 || to >= _order.Count)
        {
            return;
        }

        (_order[from], _order[to]) = (_order[to], _order[from]);
        _isShowing = true;
        (_list.Items[from], _list.Items[to]) = (_order[from].Name, _order[to].Name);
        _isShowing = false;
        _list.SelectedIndex = to;
    }

    /// <summary>With every letter: whoever presses OK need not confirm it first.</summary>
    private void Rename()
    {
        if (!_isShowing && _list.SelectedIndex is >= 0 and var at)
        {
            _isShowing = true;
            _order[at] = _order[at] with { Name = NameBox!.Text };
            _list.Items[at] = NameBox.Text;
            _isShowing = false;
        }
    }

    private void ShowChosen()
    {
        if (_isShowing)
        {
            return;
        }

        var at = _list.SelectedIndex;
        (_up.Enabled, _down.Enabled) = (at > 0, at >= 0 && at < _order.Count - 1);
        if (NameBox is not null)
        {
            _isShowing = true;
            (NameBox.Text, NameBox.Enabled) = (at < 0 ? "" : _order[at].Name, at >= 0);
            _isShowing = false;
        }
    }
}
