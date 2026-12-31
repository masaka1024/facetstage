using System.Globalization;
using System.Text;

namespace FacetStage.Viewer;

/// <summary>Asks for some numbers at once. It can only be closed with numbers that are possible, or without any.</summary>
internal sealed class NumbersForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, BoxWidth = 78, LeastWidth = 260;

    private readonly NumbersQuestion _question;
    private readonly Label[] _names;
    private readonly (Label Mark, TextBox Box, NumberField Field)[][] _fields;
    private readonly CheckBox[] _marks;
    private readonly Label? _choiceName;
    private readonly Label _problem = new() { UseMnemonic = false };
    private readonly Label _note = new() { UseMnemonic = false };
    private readonly Button _accept = new() { FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    public NumbersForm(NumbersQuestion question)
    {
        _question = question;
        (Text, _note.Text, _accept.Text) = (question.Title, question.Note, question.Accept);
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        _names = Array.ConvertAll(question.Rows, row => new Label { Text = row.Name, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false });
        _fields = Array.ConvertAll(question.Rows, row => Array.ConvertAll(row.Fields, field => (new Label { Text = field.Mark, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false },
            new TextBox
            {
                Text = field.IsBlank ? "" : field.Start.ToString(CultureInfo.InvariantCulture), AccessibleName = Texts.FieldName(row.Name, field.Mark), TextAlign = HorizontalAlignment.Right, MaxLength = 20,

                // Digits as they are, also while the user writes Japanese elsewhere.
                ImeMode = ImeMode.Disable,
            }, field)));
        _marks = [.. question.Marks.Select((mark, i) => new CheckBox { Text = mark, Checked = question.AreOn?[i] ?? true, UseMnemonic = false })];

        if (question.Choice is { } choice)
        {
            _choiceName = new Label { Text = choice.Name, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
            Choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = choice.Name };
            Choice.Items.AddRange(choice.Items);
            Choice.SelectedIndex = 0;
        }

        // In the order of the Tab key.
        Control[] chosen = Choice is null ? [] : [_choiceName!, Choice];
        Controls.AddRange([
            .. _names.Zip(_fields).SelectMany(row => row.Second.SelectMany(f => new Control[] { f.Mark, f.Box }).Prepend(row.First)), .. chosen, .. _marks, _note, _problem, _accept, _cancel,
        ]);
        foreach (var (_, box, _) in Fields)
        {
            box.TextChanged += (_, _) => Check();
            box.Enter += (_, _) => box.SelectAll();
        }

        foreach (var mark in _marks)
        {
            mark.CheckedChanged += (_, _) => Check();
        }

        Check();
        Rescale(DeviceDpi);
    }

    /// <summary>What the user has typed, when it is possible.</summary>
    public NumbersAnswer Answer => new([.. Fields.Select(f => NumberOf(f.Box.Text, f.Field) ?? f.Field.Start)], Array.ConvertAll(_marks, mark => mark.Checked))
    {
        Choice = Choice?.SelectedIndex ?? 0,
    };

    internal string Problem => _problem.Text;

    internal bool CanAccept => _accept.Enabled;

    internal TextBox[] Boxes => [.. Fields.Select(f => f.Box)];

    internal CheckBox[] Marks => _marks;

    /// <summary>Null when there is nothing to be chosen.</summary>
    internal ComboBox? Choice { get; }

    private IEnumerable<(Label Mark, TextBox Box, NumberField Field)> Fields => _fields.SelectMany(row => row);

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, box, line) = (Scaled(Around), Scaled(Gap), Scaled(BoxWidth), WindowFonts.LineOf(Font));
        var name = _question.Rows.Select(row => row.Name).Append(_choiceName?.Text ?? "").Max(WidthOf) + gap;
        var sign = _question.Rows.SelectMany(row => row.Fields).Select(field => WidthOf(field.Mark)).Append(0).Max() + (gap / 2);
        var (width, y) = (name + (_question.Rows.Select(row => row.Fields.Length).Append(0).Max() * (sign + box)), around);
        foreach (var (label, fields) in _names.Zip(_fields))
        {
            var (x, height) = (around + name, fields[0].Box.PreferredHeight);
            label.Bounds = new Rectangle(around, y, name, height);
            foreach (var (mark, number, _) in fields)
            {
                mark.Bounds = new Rectangle(x, y, sign - (gap / 4), height);
                number.Bounds = new Rectangle(x + sign, y, box, height);
                x += sign + box;
            }

            y += height + gap;
        }

        if (Choice is { } choice)
        {
            _choiceName!.Bounds = new Rectangle(around, y, name, choice.PreferredHeight);
            choice.Bounds = new Rectangle(around + name, y, _question.Choice!.Items.Max(WidthOf) + Scaled(40), choice.PreferredHeight);
            width = Math.Max(width, choice.Right - around);
            y = choice.Bottom + gap;
        }

        foreach (var mark in _marks)
        {
            mark.Bounds = new Rectangle(around + name, y, WidthOf(mark.Text) + Scaled(30), line + (gap / 2));
            width = Math.Max(width, mark.Right - around);
            y = mark.Bottom + (gap / 2);
        }

        width = Math.Max(width, Scaled(LeastWidth));
        _note.Bounds = new Rectangle(around, y, width, _note.Text.Length == 0 ? 0 : TextRenderer.MeasureText(_note.Text, Font, new Size(width, 0), TextFormatFlags.WordBreak).Height + gap);
        y = _note.Bottom;
        _problem.Bounds = new Rectangle(around, y, width, line * 2);
        var button = new Size(Math.Max(WidthOf(_accept.Text), WidthOf(Texts.CancelButton)) + Scaled(40), line + Scaled(12));
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _problem.Bottom + gap), button);
        _accept.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);

        int WidthOf(string text) => TextRenderer.MeasureText(text, Font).Width;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    /// <summary>What somebody has typed; null when it is no number that is possible there.</summary>
    internal static decimal? NumberOf(string text, NumberField field) =>
        // As in the boxes of the panels: a comma is not taken for a point.
        decimal.TryParse(text.Normalize(NormalizationForm.FormKC), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture, out var number)
        && number >= field.Least && number <= field.Most && (!field.IsWhole || number == decimal.Truncate(number)) ? number : null;

    private void Check()
    {
        var wrong = Fields.FirstOrDefault(f => NumberOf(f.Box.Text, f.Field) is null);
        _problem.Text = wrong.Field is { } field ? Texts.WrongField(wrong.Box.AccessibleName!, field.Least, field.Most, field.IsWhole)
            : _question.NeedsMark && _marks.Length > 0 && !_marks.Any(mark => mark.Checked) ? Texts.NothingMarked : "";
        _accept.Enabled = _problem.Text.Length == 0;
    }
}
