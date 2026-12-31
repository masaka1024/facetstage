using System.Collections.Immutable;
using System.Globalization;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>What of the project is to be baked, and into what. It only gathers that, see <see cref="Baking"/>. What there is to say about a choice comes from another thread, as it can take a while.</summary>
internal sealed class BakeForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, BoxWidth = 78, Wide = 540, ListHigh = 132, NotesHigh = 104, MarkWidth = 20;

    /// <summary>The user is told that he waits after so many milliseconds. Sooner it would only flicker.</summary>
    private const int Soon = 300;

    private static readonly NumberField LastField = new("", 0, 0, KeyEdits.LastFrame, IsWhole: true);

    private readonly BakeQuestion _question;

    /// <summary>For which the controls are placed; 0 before the first time.</summary>
    private int _dpi;

    /// <summary>Whether something is being looked at, and whether that is what is chosen now.</summary>
    private bool _isLooking, _isUpToDate;

    private readonly Label _about = Named(Texts.BakeAbout), _modelsName = Named(Texts.BakeModels), _lastName = Named(Texts.BakeLast), _lastKey, _outputsName = Named(Texts.BakeOutputs), _notesName = Named(Texts.BakeNotes);
    private readonly Panel _list = new() { AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, BackColor = SystemColors.Window, AccessibleName = Texts.BakeModels };
    private readonly Label _problem = new() { UseMnemonic = false };
    private readonly Button _accept = new() { Text = Texts.BakeStart, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK, Enabled = false };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };

    public BakeForm(BakeQuestion question)
    {
        _question = question;
        Text = Texts.BakeTitle;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        (AcceptButton, CancelButton) = (_accept, _cancel);
        _lastKey = Named(Texts.BakeLastKey(question.LastKey));
        var before = question.Before;
        Models = [.. question.Choices.Select(choice => new CheckBox
        {
            Text = choice.Name, AccessibleName = choice.Name, UseMnemonic = false, CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft, Enabled = choice.WhyNot is null,
            Checked = choice.WhyNot is null && before?.Models.Contains(choice.Model) != false,
        })];
        Reasons = [.. question.Choices.Select(choice => new Label { Text = choice.WhyNot ?? Texts.BakeSwings(choice.Bones), UseMnemonic = false })];
        Last.Text = question.Last.ToString(CultureInfo.InvariantCulture);
        (WritesProject.Checked, WritesMotions.Checked) = (before?.WritesProject ?? true, before?.WritesMotions ?? false);
        (before?.Part == BakedPart.Everything ? Everything : SwingOnly).Checked = true;

        // In the order of the Tab key.
        _list.Controls.AddRange([.. Models.Zip<Control, Control>(Reasons).SelectMany(row => new[] { row.First, row.Second })]);
        Controls.AddRange([_about, _modelsName, _list, _lastName, Last, _lastKey, _outputsName, WritesProject, WritesMotions, SwingOnly, Everything, _notesName, NoteList, _problem, _accept, _cancel]);
        foreach (var box in Models.Concat([WritesProject, WritesMotions]))
        {
            box.CheckedChanged += (_, _) => Look();
        }

        // Of the two only one, as both change at once.
        Everything.CheckedChanged += (_, _) => Look();
        Last.TextChanged += (_, _) => Look();
        Last.Enter += (_, _) => Last.SelectAll();
        Rescale(DeviceDpi);
        Look();
    }

    /// <summary>What the user has chosen, when it is possible.</summary>
    public BakeAnswer Answer => new([.. Models.Zip(_question.Choices).Where(row => row.First.Checked).Select(row => row.Second.Model)], Frame ?? _question.Last, WritesProject.Checked, WritesMotions.Checked,
        Everything.Checked ? BakedPart.Everything : BakedPart.SwingOnly);

    /// <summary>One for each model, as the choices.</summary>
    internal ImmutableArray<CheckBox> Models { get; }

    /// <summary>Beside each model: why it cannot be chosen, or how much there is to bake.</summary>
    internal ImmutableArray<Label> Reasons { get; }

    internal TextBox Last { get; } = new() { AccessibleName = Texts.BakeLast, TextAlign = HorizontalAlignment.Right, MaxLength = 20, ImeMode = ImeMode.Disable };

    internal CheckBox WritesProject { get; } = new() { Text = Texts.BakeProject, UseMnemonic = false };

    internal CheckBox WritesMotions { get; } = new() { Text = Texts.BakeMotions, UseMnemonic = false };

    internal RadioButton SwingOnly { get; } = new() { Text = Texts.BakeSwingOnly, UseMnemonic = false };

    internal RadioButton Everything { get; } = new() { Text = Texts.BakeEverything, UseMnemonic = false };

    /// <summary>How large it gets, and what else is good to know. It can be scrolled.</summary>
    internal ReadingBox NoteList { get; } = new() { AccessibleName = Texts.BakeNotes };

    internal bool CanAccept => _accept.Enabled;

    internal string Problem => _problem.Text;

    /// <summary>Whether what it says is still about something that was chosen before.</summary>
    internal bool IsLooking => _isLooking;

    /// <summary>Null when it is none.</summary>
    private int? Frame => (int?)NumbersForm.NumberOf(Last.Text, LastField);

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var seen = _dpi == 0 ? 0 : -_list.AutoScrollPosition.Y * dpi / _dpi;
        _dpi = dpi;
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, line, width, mark) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font), Scaled(Wide), Scaled(MarkWidth));
        _about.Bounds = new Rectangle(around, around, width, HeightOf(_about, width) + gap);
        _modelsName.Bounds = new Rectangle(around, _about.Bottom, width, line + (gap / 2));
        _list.Bounds = new Rectangle(around, _modelsName.Bottom, width, Scaled(ListHigh));
        PlaceRows(gap, mark, seen);

        var name = new[] { _lastName, _outputsName }.Max(label => WidthOf(label.Text)) + gap;
        var (left, row) = (around + name, line + (gap / 2));
        Last.Bounds = new Rectangle(left, _list.Bottom + gap, Scaled(BoxWidth), Last.PreferredHeight);
        _lastName.Bounds = new Rectangle(around, Last.Top, name, Last.Height);
        _lastKey.Bounds = new Rectangle(Last.Right + gap, Last.Top, around + width - Last.Right - gap, Last.Height);
        WritesProject.Bounds = new Rectangle(left, Last.Bottom + gap, width - name, row);
        _outputsName.Bounds = new Rectangle(around, WritesProject.Top, name, row);
        WritesMotions.Bounds = new Rectangle(left, WritesProject.Bottom, width - name, row);
        SwingOnly.Bounds = new Rectangle(left + mark, WritesMotions.Bottom, WidthOf(SwingOnly.Text) + mark + gap, row);
        Everything.Bounds = new Rectangle(SwingOnly.Right + gap, SwingOnly.Top, around + width - SwingOnly.Right - gap, row);

        _notesName.Bounds = new Rectangle(around, SwingOnly.Bottom + gap, width, line + (gap / 2));
        NoteList.Bounds = new Rectangle(around, _notesName.Bottom, width, Scaled(NotesHigh));
        _problem.Bounds = new Rectangle(around, NoteList.Bottom + gap, width, Math.Max(line * 2, HeightOf(_problem, width)) + gap);
        var button = DialogButtons.SizeOf(Font, scale, _accept, _cancel);
        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _problem.Bottom), button);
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

    private static Label Named(string text) => new() { Text = text, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };

    private static int HeightOf(Label label, int width) => Math.Max(label.GetPreferredSize(new Size(width, 0)).Height, TextRenderer.MeasureText(label.Text, label.Font, new Size(width, 0), TextFormatFlags.WordBreak).Height);

    /// <summary>Each name and each reason with as many lines as it needs: nothing is cut off, whatever a model is called.</summary>
    /// <param name="mark">The width of the box to check.</param>
    /// <param name="seen">What of the list lies above the part that is seen, and is to stay there.</param>
    private void PlaceRows(int gap, int mark, int seen)
    {
        // The places are counted from what is seen.
        _list.AutoScrollPosition = Point.Empty;
        _list.AutoScrollMargin = new Size(0, gap / 2);
        var room = _list.Width - (2 * SystemInformation.BorderSize.Width) - (SystemInformation.VerticalScrollBarWidth * _dpi / 96) - (3 * gap);
        var ofName = room * 2 / 5;
        var y = gap / 2;
        foreach (var ((box, reason), choice) in Models.Zip(Reasons).Zip(_question.Choices))
        {
            // Beside its mark a check box keeps a little more for itself than the mark is wide.
            var ofText = ofName - mark - gap;
            box.Text = SizeOf(choice.Name, ofText).Width <= ofText ? choice.Name : PathText.InLines(choice.Name, text => SizeOf(text, 0).Width <= ofText);
            box.Bounds = new Rectangle(gap, y, ofName, Math.Max(SizeOf(box.Text, ofText).Height, box.GetPreferredSize(new Size(ofName, 0)).Height) + (gap / 2));
            // A check box begins its text a little lower than a label.
            reason.Bounds = new Rectangle(box.Right + gap, y + (gap / 4), room - ofName, HeightOf(reason, room - ofName) + (gap / 2));
            y = Math.Max(box.Bottom, reason.Bottom) + (gap / 2);
        }

        _list.AutoScrollPosition = new Point(0, seen);

        Size SizeOf(string text, int width) => TextRenderer.MeasureText(text, Font, new Size(width, 0), TextFormatFlags.NoPrefix | (width > 0 ? TextFormatFlags.WordBreak : 0));
    }

    /// <summary>Something else is chosen now. What nobody expects ends the program, as in all that the window begins.</summary>
    private async void Look()
    {
        (SwingOnly.Enabled, Everything.Enabled, _isUpToDate) = (WritesMotions.Checked, WritesMotions.Checked, false);

        // What needs no look at the project is said at once. Until the rest is known nothing can begin: what was said last was about something else.
        if (Wrong is { } wrong)
        {
            Say(new BakeCheck(wrong, [], []));
        }
        else
        {
            _accept.Enabled = false;
        }

        if (_isLooking)
        {
            return;
        }

        _isLooking = true;
        while (!_isUpToDate)
        {
            _isUpToDate = true;
            if (Wrong is not null)
            {
                break;
            }

            var (answer, language) = (Answer, Speech.Current);
            var work = Task.Run(() => Speech.In(language, () => _question.Check(answer)));
            if (await Task.WhenAny(work, Task.Delay(Soon)) != work && !IsDisposed && Wrong is null)
            {
                NoteList.Show(Texts.BakeLooks);
            }

            await Task.WhenAny(work);
            if (IsDisposed)
            {
                // Nobody wants to know it any more.
                _ = work.Exception;
                return;
            }

            var check = await work;
            if (_isUpToDate)
            {
                Say(check);
            }
        }

        _isLooking = false;
    }

    /// <summary>What can be seen without the project; null when nothing is wrong.</summary>
    private string? Wrong => _question.Choices.All(choice => choice.WhyNot is not null) ? Texts.BakeWithoutModels
        : Models.All(box => !box.Checked) ? Texts.BakeChoosesNoModel
        : Frame is null ? Texts.BakeFramesOutside(KeyEdits.LastFrame)
        : !WritesProject.Checked && !WritesMotions.Checked ? Texts.BakeWritesNothing : null;

    private void Say(BakeCheck check)
    {
        (_problem.Text, _accept.Enabled) = (check.Refusal ?? "", check.Refusal is null);
        var notes = Texts.ListOf(check.Notes);
        if (NoteList.Text != notes)
        {
            NoteList.Show(notes);
        }

        if (HeightOf(_problem, _problem.Width) > _problem.Height)
        {
            Rescale(_dpi);
        }
    }
}
