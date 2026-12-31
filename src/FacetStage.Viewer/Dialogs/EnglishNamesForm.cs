using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// 英語名編集, see <see cref="EnglishNamesQuestion"/>: the name and the comment of the model, and one bone, expression and group at a time beside its Japanese name. What the file has no room for is said at once, and
/// the window does not close with it.
/// </summary>
internal sealed class EnglishNamesForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, ListWidth = 200, NameWidth = 220, CommentHeight = 110, StepWidth = 28;

    private readonly EnglishNamesQuestion _question;
    private readonly Label[] _labels =
    [
        .. new[] { Texts.ModelNameLabel, Texts.ModelInformation, Texts.BoneNameLabel, Texts.MorphNameLabel, Texts.FrameNameLabel }
            .Select(text => new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false }),
    ];
    private readonly TextBox _model = new() { AccessibleName = Texts.ModelNameLabel };
    private readonly TextBox _comment = new() { AccessibleName = Texts.ModelInformation, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical };
    private readonly Row[] _rows;
    private readonly Label _hint = new() { Text = Texts.EnglishNamesHint, UseMnemonic = false }, _refusal = new() { ForeColor = Color.Firebrick, UseMnemonic = false };
    private readonly Button _accept = new() { Text = Texts.OkButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    /// <summary>What is wrong now, and with which name. The latest is the last.</summary>
    private readonly List<((EnglishNameKind Kind, int Index) Name, string Why)> _wrong = [];

    /// <summary>As a box of Windows has them.</summary>
    private readonly string _modelShown, _commentShown;

    public EnglishNamesForm(EnglishNamesQuestion question)
    {
        _question = question;
        Text = Texts.EnglishNamesTitle;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);

        // Enter goes on to the next name, so it cannot close the window.
        CancelButton = _cancel;
        var (model, names) = (question.Model, question.Names);
        _rows =
        [
            new(EnglishNameKind.Bone, Texts.BoneNameLabel, [.. model.Bones.Select((bone, i) => (i, bone.Name))], names.Bones),
            new(EnglishNameKind.Morph, Texts.MorphNameLabel, [.. model.Morphs.Index().Where(m => !EnglishNames.IsBase(model, m.Item)).Select(m => (m.Index, m.Item.Name))], names.Morphs),
            new(EnglishNameKind.Frame, Texts.FrameNameLabel, [.. EnglishNames.FramesOf(model).Select((frame, i) => (i, frame.Name))], names.Frames),
        ];
        (_model.Text, _comment.Text) = (names.Model, names.Comment.ReplaceLineEndings());

        // Only a box that is there cuts a text off at a letter that it cannot have.
        (_, _) = (_model.Handle, _comment.Handle);
        (_modelShown, _commentShown) = (_model.Text, _comment.Text);
        _model.TextChanged += (_, _) => Look(EnglishNameKind.Model, 0, ModelTyped);
        _comment.TextChanged += (_, _) => Look(EnglishNameKind.Comment, 0, CommentTyped);
        foreach (var row in _rows)
        {
            row.Typed += (index, text) => Look(row.Kind, index, text);
        }

        Controls.AddRange([_labels[0], _model, _labels[1], _comment, .. _rows.SelectMany((row, i) => new Control[] { _labels[i + 2], row.List, row.Back, row.Forth, row.Name }), _hint, _refusal, _accept, _cancel]);
        Rescale(DeviceDpi);
    }

    public EnglishNames Answer => new(ModelTyped, CommentTyped, [.. _rows[0].Names], [.. _rows[1].Names], [.. _rows[2].Names]);

    internal TextBox ModelBox => _model;

    internal TextBox CommentBox => _comment;

    /// <summary>For the bones, the expressions and the groups.</summary>
    internal Row[] Rows => _rows;

    internal Button AcceptingButton => _accept;

    /// <summary>What is said to be wrong.</summary>
    internal string RefusalShown => _refusal.Text;

    /// <summary>One that nobody has touched is as it was, also with letters that a box does not have.</summary>
    private string ModelTyped => _model.Text == _modelShown ? _question.Names.Model : _model.Text;

    /// <summary>With the line ends of the file. One that nobody has touched is as it was, also when it has several kinds.</summary>
    private string CommentTyped
    {
        get
        {
            var (old, japanese) = (_question.Names.Comment, _question.Model.Comment);
            var like = old.Contains('\n') ? old : japanese;
            return _comment.Text == _commentShown ? old : _comment.Text.ReplaceLineEndings(like.Contains('\n') && !like.Contains("\r\n", StringComparison.Ordinal) ? "\n" : "\r\n");
        }
    }

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, line, button) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font), DialogButtons.SizeOf(Font, scale, _accept, _cancel));
        var (left, high) = (around + _labels.Max(label => TextRenderer.MeasureText(label.Text, Font).Width) + gap, _rows[0].List.PreferredHeight);
        var right = left + Scaled(ListWidth) + (2 * Scaled(StepWidth)) + (3 * gap) + Scaled(NameWidth);
        _labels[0].Bounds = new Rectangle(around, around, left - around, high);
        _model.Bounds = new Rectangle(left, around, right - left, high);
        _labels[1].Bounds = new Rectangle(around, _model.Bottom + gap, left - around, high);
        _comment.Bounds = new Rectangle(left, _model.Bottom + gap, right - left, Scaled(CommentHeight));
        var y = _comment.Bottom + gap;
        foreach (var (i, row) in _rows.Index())
        {
            _labels[i + 2].Bounds = new Rectangle(around, y, left - around, high);
            row.List.Bounds = new Rectangle(left, y, Scaled(ListWidth), high);
            row.Back.Bounds = new Rectangle(row.List.Right + gap, y, Scaled(StepWidth), high);
            row.Forth.Bounds = new Rectangle(row.Back.Right, y, Scaled(StepWidth), high);
            row.Name.Bounds = new Rectangle(row.Forth.Right + gap, y, right - row.Forth.Right - gap, high);
            y += high + gap;
        }

        _hint.Bounds = new Rectangle(left, y, right - left, line + (gap / 2));

        // The longest one has three lines.
        _refusal.Bounds = new Rectangle(around, _hint.Bottom, right - around, (3 * line) + gap);
        _cancel.Bounds = new Rectangle(new Point(right - button.Width, _refusal.Bottom + gap), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(right + around, _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    private void Look(EnglishNameKind kind, int index, string text)
    {
        _wrong.RemoveAll(w => w.Name == (kind, index));
        if (_question.Refusal(kind, index, text) is { } why)
        {
            _wrong.Add(((kind, index), why));
        }

        (_refusal.Text, _accept.Enabled) = (_wrong.Count > 0 ? _wrong[^1].Why : "", _wrong.Count == 0);
    }

    /// <summary>The names of one kind: a list with the Japanese ones, and a box for the English one of that which is chosen.</summary>
    internal sealed class Row
    {
        private readonly (int Index, string Name)[] _items;
        private bool _isShowing;

        /// <param name="items">Those that are shown: which one of its kind each is, and its Japanese name.</param>
        /// <param name="names">The English ones of all.</param>
        public Row(EnglishNameKind kind, string label, (int Index, string Name)[] items, ImmutableArray<string> names)
        {
            (Kind, _items, Names) = (kind, items, [.. names]);
            List = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = label };
            Back = new Button { Text = Texts.PreviousName, FlatStyle = FlatStyle.System };
            Forth = new Button { Text = Texts.NextName, FlatStyle = FlatStyle.System };
            Name = new TextBox { AccessibleName = Texts.EnglishOf(label), Enabled = items.Length > 0 };
            List.Items.AddRange([.. items.Select(item => item.Name)]);
            List.SelectedIndexChanged += (_, _) => ShowChosen();
            Back.Click += (_, _) => Step(-1);
            Forth.Click += (_, _) => Step(1);
            Name.TextChanged += (_, _) =>
            {
                if (!_isShowing && List.SelectedIndex >= 0)
                {
                    var index = _items[List.SelectedIndex].Index;
                    Names[index] = Name.Text;
                    Typed?.Invoke(index, Name.Text);
                }
            };
            Name.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    Step(1);
                    Name.SelectAll();
                }
            };
            List.SelectedIndex = items.Length > 0 ? 0 : -1;
            ShowChosen();
        }

        public event Action<int, string>? Typed;

        public EnglishNameKind Kind { get; }

        public string[] Names { get; }

        public ComboBox List { get; }

        public Button Back { get; }

        public Button Forth { get; }

        public TextBox Name { get; }

        private void Step(int by) => List.SelectedIndex = Math.Clamp(List.SelectedIndex + by, Math.Min(0, _items.Length - 1), _items.Length - 1);

        private void ShowChosen()
        {
            var at = List.SelectedIndex;
            (Back.Enabled, Forth.Enabled) = (at > 0, at < _items.Length - 1);
            _isShowing = true;
            Name.Text = at < 0 ? "" : Names[_items[at].Index];
            _isShowing = false;
        }
    }
}
