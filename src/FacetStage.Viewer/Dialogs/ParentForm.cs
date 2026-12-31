using System.Globalization;

namespace FacetStage.Viewer;

/// <summary>
/// 外部親設定, see <see cref="ParentQuestion"/>. 外親登録 lets the bone go where its own numbers lead it on the new parent, and フレーム登録 lets it stay where it is. As in MMD the numbers for that are only shown.
/// </summary>
internal sealed class ParentForm : Form
{
    /// <summary>Of a screen without scaling.</summary>
    private const int Around = 16, Gap = 8, ListWidth = 220, BoxWidth = 84;

    private readonly ParentQuestion _question;
    private readonly Label[] _names;
    private readonly ComboBox[] _lists;
    private readonly Label _title = new() { Text = Texts.KeptNumbers, UseMnemonic = false };
    private readonly Label[] _marks = [.. new[] { Texts.PlaceLabel, Texts.AngleLabel }.SelectMany(what => Texts.Axes.Select(axis => new Label
    {
        Text = $"{what} {axis}", TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false,
    }))];
    private readonly TextBox[] _numbers;
    private readonly Button _hang = new() { Text = Texts.HangButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.OK };
    private readonly Button _keep = new() { Text = Texts.KeepPlaceButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Yes };
    private readonly Button _cancel = new() { Text = Texts.CancelButton, FlatStyle = FlatStyle.System, DialogResult = DialogResult.Cancel };
    private bool _isShowing;

    public ParentForm(ParentQuestion question)
    {
        _question = question;
        Text = Texts.OuterParentTitle;
        AutoScaleMode = AutoScaleMode.None;
        (FormBorderStyle, MaximizeBox, MinimizeBox, ShowInTaskbar, StartPosition) = (FormBorderStyle.FixedDialog, false, false, false, FormStartPosition.CenterParent);
        CancelButton = _cancel;
        string[] names = [Texts.TargetBone, Texts.OuterParentModel, Texts.OuterParentBone];
        _names = Array.ConvertAll(names, name => new Label { Text = name, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false });
        _lists = Array.ConvertAll(names, name => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name });
        _numbers = Array.ConvertAll(_marks, mark => new TextBox { ReadOnly = true, TabStop = false, TextAlign = HorizontalAlignment.Right, AccessibleName = mark.Text });
        Controls.AddRange([.. _names.Zip(_lists).SelectMany(row => new Control[] { row.First, row.Second }), _title, .. _marks.Zip(_numbers).SelectMany(f => new Control[] { f.First, f.Second }), _hang, _keep, _cancel]);
        Bones.Items.AddRange(question.Bones);
        Parents.Items.AddRange(Array.ConvertAll(question.Parents, parent => parent.Name));
        Bones.SelectedIndexChanged += (_, _) => ChooseBone();
        Parents.SelectedIndexChanged += (_, _) => ChooseParent(Parents.SelectedIndex < 0 ? -1 : _question.Parents[Parents.SelectedIndex].First);
        ParentBones.SelectedIndexChanged += (_, _) => ShowNumbers();
        Bones.SelectedIndex = question.First;
        Rescale(DeviceDpi);
    }

    /// <summary>Its <see cref="ParentAnswer.KeepsThePlace"/> is what the button says that has closed the window.</summary>
    public ParentAnswer Answer => new(Bones.SelectedIndex, Parents.SelectedIndex, ParentBones.SelectedIndex, DialogResult == DialogResult.Yes);

    internal ComboBox Bones => _lists[0];

    internal ComboBox Parents => _lists[1];

    internal ComboBox ParentBones => _lists[2];

    /// <summary>X, Y and Z of the place, then of the angles.</summary>
    internal TextBox[] Numbers => _numbers;

    internal Button HangButton => _hang;

    internal Button KeepButton => _keep;

    /// <param name="dpi">96 on a screen without scaling.</param>
    internal void Rescale(int dpi)
    {
        var scale = dpi / 96f;
        Font = WindowFonts.For(scale);
        var (around, gap, line, button) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font), DialogButtons.SizeOf(Font, scale, _hang, _keep, _cancel));
        var (name, mark, box) = (_names.Max(WidthOf) + gap, _marks.Max(WidthOf) + (gap / 2), Scaled(BoxWidth));
        var width = Math.Max(Math.Max(name + Scaled(ListWidth), 3 * (mark + box)), (3 * button.Width) + (2 * gap));
        var y = around;
        foreach (var (label, list) in _names.Zip(_lists))
        {
            label.Bounds = new Rectangle(around, y, name, list.PreferredHeight);
            list.Bounds = new Rectangle(around + name, y, width - name, list.PreferredHeight);
            y += list.PreferredHeight + gap;
        }

        _title.Bounds = new Rectangle(around, y + gap, width, line + (gap / 2));
        y = _title.Bottom + (gap / 2);
        for (var i = 0; i < _numbers.Length; i++)
        {
            var (x, high) = (around + (i % 3 * (mark + box)), _numbers[i].PreferredHeight);
            var top = y + (i / 3 * (high + gap));
            _marks[i].Bounds = new Rectangle(x, top, mark - (gap / 4), high);
            _numbers[i].Bounds = new Rectangle(x + mark, top, box - (gap / 2), high);
        }

        _cancel.Bounds = new Rectangle(new Point(around + width - button.Width, _numbers[^1].Bottom + (2 * gap)), button);
        _keep.Bounds = new Rectangle(new Point(_cancel.Left - gap - button.Width, _cancel.Top), button);
        _hang.Bounds = new Rectangle(new Point(_keep.Left - gap - button.Width, _cancel.Top), button);
        ClientSize = new Size(width + (2 * around), _cancel.Bottom + around);

        int Scaled(int length) => (int)Math.Round(length * scale);

        int WidthOf(Label label) => TextRenderer.MeasureText(label.Text, Font).Width;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        BeginInvoke(() => Rescale(DeviceDpi));
    }

    /// <summary>What it hangs on now is what the lists show then.</summary>
    private void ChooseBone()
    {
        var (parent, bone) = _question.Now(Bones.SelectedIndex);
        _isShowing = true;
        Parents.SelectedIndex = parent;
        _isShowing = false;
        ChooseParent(bone);
    }

    private void ChooseParent(int bone)
    {
        if (_isShowing)
        {
            return;
        }

        _isShowing = true;
        var bones = Parents.SelectedIndex < 0 ? [] : _question.Parents[Parents.SelectedIndex].Bones;
        ParentBones.Items.Clear();
        ParentBones.Items.AddRange(bones);
        ParentBones.SelectedIndex = bone < bones.Length ? bone : -1;
        ParentBones.Enabled = bones.Length > 0;
        _isShowing = false;
        ShowNumbers();
    }

    private void ShowNumbers()
    {
        if (_isShowing)
        {
            return;
        }

        var isWhole = Parents.SelectedIndex >= 0 && (ParentBones.SelectedIndex >= 0 || ParentBones.Items.Count == 0);
        var kept = isWhole ? _question.Kept(Answer) : null;
        for (var i = 0; i < _numbers.Length; i++)
        {
            // As MMD writes what is not there.
            _numbers[i].Text = kept is var (place, angles) ? (i < 3 ? place[i] : angles[i - 3]).ToString("0.000000", CultureInfo.InvariantCulture) : Texts.NoNumber;
        }

        (_hang.Enabled, _keep.Enabled) = (isWhole, kept is not null);
    }
}
