using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>ログウインドウ: what is wrong with effects, with the time, the file, the line and the reason. The newest is at the bottom.</summary>
internal sealed class EffectLogForm : BesideForm
{
    /// <summary>Of a screen without scaling, as all here.</summary>
    public static readonly Size Usual = new(720, 400);

    private const int Around = 12, Gap = 8, AboutLines = 4;

    private readonly EffectLog _log;
    private readonly FittedListView _list = new FittedListView
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        WidthsFor = static (room, scale) => [(int)(70 * scale), Math.Min((int)(180 * scale), room / 3), (int)(50 * scale)], LeastOfLast = 80,
    }.Says(list => list.AccessibleName = Texts.EffectLogTitle);
    private readonly TextBox _about =
        new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TabStop = false }.Says(about => about.AccessibleName = Texts.AboutEntryName);
    private readonly Button _copy = NewButton(() => Texts.CopyLogButton), _clear = NewButton(() => Texts.ClearLogButton);
    private readonly Button _close = NewButton(() => Texts.CloseButton);

    public EffectLogForm(EffectLog log, CommandTable commands, Questions questions, Size size, bool takesFocus) : base(commands, questions, size, takesFocus)
    {
        _log = log;
        _list.Columns.AddRange([.. Enumerable.Range(0, 4).Select(_ => new ColumnHeader())]);
        Controls.AddRange([_list, _about, _copy, _clear, _close]);
        _list.RetrieveVirtualItem += (_, e) => e.Item = ItemOf(e.ItemIndex);
        _list.SelectedIndexChanged += (_, _) => ShowAbout();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => ShowAbout();
        _copy.Click += (_, _) => Copy();
        _clear.Click += (_, _) => _log.Clear();
        _close.Click += (_, _) => Close();
        this.Says(_ =>
        {
            Text = Texts.EffectLogTitle;
            foreach (var (i, name) in new[] { Texts.TimeColumn, Texts.FileColumn, Texts.LineColumn, Texts.ReasonColumn }.Index())
            {
                _list.Columns[i].Text = name;
            }

            Refill();
        });
    }

    internal EffectLogEntry[] Entries { get; private set; } = [];

    internal EffectLog Log => _log;

    internal ListView List => _list;

    internal string About => _about.Text;

    /// <summary>For tests, which leave the clipboard of the user alone.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<string> SetClipboard { get; set; } = static text => Clipboard.SetDataObject(text, copy: true, retryTimes: 5, retryDelay: 50);

    protected override Size Smallest => new(400, 260);

    internal void Refill()
    {
        // Whoever looks at an older one is left there.
        var isAtEnd = !_list.IsHandleCreated || Entries.Length == 0 || _list.GetItemRect(Entries.Length - 1).Top < _list.ClientSize.Height;
        var chosen = Chosen;
        Entries = _log.Entries;
        if (_list.IsHandleCreated)
        {
            _list.SelectedIndices.Clear();
        }

        _list.VirtualListSize = Entries.Length;
        if (_list.IsHandleCreated)
        {
            foreach (var entry in chosen)
            {
                if (Array.FindLastIndex(Entries, other => other.Note == entry.Note && (other == entry || other.Count > entry.Count)) is >= 0 and var place)
                {
                    _list.SelectedIndices.Add(place);
                }
            }

            if (isAtEnd && Entries.Length > 0)
            {
                _list.EnsureVisible(Entries.Length - 1);
            }
        }

        _list.Invalidate();
        _copy.Enabled = _clear.Enabled = Entries.Length > 0;
        ShowAbout();
    }

    /// <summary>Those that are chosen, or all.</summary>
    internal void Copy()
    {
        if (Entries.Length == 0)
        {
            return;
        }

        try
        {
            SetClipboard(string.Join(Environment.NewLine, (Chosen is { Length: > 0 } chosen ? chosen : Entries).Select(Texts.LogLine)));
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _about.Text = Texts.ClipboardInUse;
        }
    }

    protected override void Arrange()
    {
        var (around, gap, line) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font));
        var width = ClientSize.Width - (2 * around);
        var button = DialogButtons.SizeOf(Font, Factor, _copy, _clear, _close);
        var top = ClientSize.Height - around - button.Height;
        _copy.Bounds = new Rectangle(new Point(around, top), button);
        _clear.Bounds = new Rectangle(new Point(_copy.Right + gap, top), button);
        _close.Bounds = new Rectangle(new Point(around + width - button.Width, top), button);
        var about = (line * AboutLines) + gap;
        _about.Bounds = new Rectangle(around, top - gap - about, width, about);
        _list.Bounds = new Rectangle(around, around, width, Math.Max(_about.Top - gap - around, 0));
        _list.FitColumns(Factor);
    }

    protected override bool Take(Keys key)
    {
        if (key != (Keys.Control | Keys.C) || ActiveControl != _list)
        {
            return false;
        }

        Copy();
        return true;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (Entries.Length > 0)
        {
            _list.EnsureVisible(Entries.Length - 1);
        }
    }

    private static Button NewButton(Func<string> text) => new Button { FlatStyle = FlatStyle.System }.Says(button => button.Text = text());

    private EffectLogEntry[] Chosen => _list.IsHandleCreated ? [.. _list.SelectedIndices.Cast<int>().Where(i => i < Entries.Length).Select(i => Entries[i])] : [];

    private ListViewItem ItemOf(int index)
    {
        if (index >= Entries.Length)
        {
            return new ListViewItem(["", "", "", ""]);
        }

        var (time, note, count) = Entries[index];
        return new ListViewItem([$"{time:HH:mm:ss}", Path.GetFileName(note.File), Texts.LineOf(note), Texts.InOneLine(Texts.TimesInLog(note.Reason, count))]);
    }

    private void ShowAbout()
    {
        var text = Entries.Length == 0 ? Texts.NothingInLog : Chosen is [var entry, ..] ? Texts.Lines(entry.Note.File, Speech.Details(entry.Note.Reason).ReplaceLineEndings()) : "";
        if (_about.Text != text)
        {
            _about.Text = text;
        }
    }
}
