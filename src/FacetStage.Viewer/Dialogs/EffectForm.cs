using System.Collections.Immutable;
using System.ComponentModel;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What can be done in the <see cref="EffectForm"/>.</summary>
internal enum EffectAction { LoadAll, SaveAll, LoadObject, SaveObject, Close, ChooseFile, Remove, Toggle, Reset, Expand }

/// <summary>
/// エフェクト割当, as MME has it (assign_look), beside the main window: which effect each object has on the main screen and in each offscreen target. A change counts at once and is a step of undo of the
/// project, so there is no OK and no キャンセル. What is chosen is done by <see cref="EffectEditing"/>.
/// </summary>
internal sealed class EffectForm : BesideForm
{
    /// <summary>Of a screen without scaling, as all here.</summary>
    public static readonly Size Usual = new(640, 460);

    private const int Around = 12, Gap = 8, AboutLines = 3;

    /// <summary>How the names of effects end that can be let go on a line.</summary>
    private static readonly string[] Endings = [".fx", ".fxsub", ".fxm"];

    /// <summary>Its menus. Null is a line.</summary>
    internal static readonly EffectAction?[] FileItems = [EffectAction.LoadAll, EffectAction.SaveAll, null, EffectAction.LoadObject, EffectAction.SaveObject, null, EffectAction.Close];
    internal static readonly EffectAction?[] EditItems = [EffectAction.ChooseFile, EffectAction.Remove, EffectAction.Toggle, EffectAction.Reset, null, EffectAction.Expand];

    /// <summary>What each does with the lines that are chosen.</summary>
    private static readonly Dictionary<EffectAction, Func<EffectForm, EffectRow[], Task>> Works = new()
    {
        [EffectAction.LoadAll] = (form, _) => form._editing.LoadAll(),
        [EffectAction.SaveAll] = (form, _) => Done(form._editing.SaveAll),
        [EffectAction.LoadObject] = (form, rows) => form._editing.LoadObject(form._tab, rows[0]),
        [EffectAction.SaveObject] = (form, rows) => Done(() => form._editing.SaveObject(form._tab, rows[0])),
        [EffectAction.Close] = (form, _) => Done(form.Close),
        [EffectAction.ChooseFile] = (form, rows) => form.Choose(rows),
        [EffectAction.Remove] = (form, rows) => form._editing.Remove(form._tab, form.Assignable(rows)),
        [EffectAction.Toggle] = (form, rows) => form.Toggle([.. rows.Where(row => row.Object is not null)], rows.First(row => row.Object is not null)),
        [EffectAction.Reset] = (form, rows) => form._editing.Reset(form._tab, [.. rows.Where(row => row.IsWholeObject)]),
        [EffectAction.Expand] = (form, rows) => Done(() => form.Unfold(Unfoldable(rows))),
    };

    private readonly EffectEditing _editing;
    private readonly FirstClickMenu _menu = new() { Dock = DockStyle.None, AutoSize = false };
    private readonly ContextMenuStrip _context = new();
    private readonly List<ToolStripMenuItem> _items = [];
    private readonly TabControl _tabs = new();
    private readonly Label _description = new() { UseMnemonic = false, AutoEllipsis = true };
    private readonly GroupBox _group = new GroupBox { FlatStyle = FlatStyle.System }.Says(group => group.Text = Texts.SelectedGroup);
    private readonly Button _choose = NewButton(() => Texts.ChooseEffectButton), _remove = NewButton(() => Texts.RemoveEffectButton), _toggle = NewButton(() => Texts.ToggleEffectButton);
    private readonly Button _close = NewButton(() => Texts.CloseButton), _update = NewButton(() => Texts.UpdateButton);
    private readonly TextBox _about =
        new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, TabStop = false }.Says(about => about.AccessibleName = Texts.AboutRowName);

    /// <summary>Those that show their materials. One that has gone stays among them, as undo can bring it back.</summary>
    private readonly HashSet<ObjectKey> _unfolded = [];

    /// <summary>Those that were seen before, so that what the user has folded stays so.</summary>
    private readonly HashSet<ObjectKey> _known = [];

    private EffectsInUse? _effects;
    private string _tab = EmmTab.MainName;

    /// <summary>The window itself changes what is chosen.</summary>
    private bool _isShowing;

    /// <summary>What was said last, until another line is chosen.</summary>
    private string _said = "";

    /// <summary>The same for why another tab is shown. That and what an edit has to say can come in any order.</summary>
    private string _gone = "";

    public EffectForm(EffectEditing editing, CommandTable commands, Questions questions, Size size, bool takesFocus) : base(commands, questions, size, takesFocus)
    {
        _editing = editing;
        var (fileMenu, editMenu) = (MenuOf(FileItems), MenuOf(EditItems));
        _menu.Items.AddRange([fileMenu, editMenu]);
        Fill(_context.Items, EditItems);
        _context.Opening += (_, _) => ShowState();
        MainMenuStrip = _menu;
        _group.Controls.AddRange([_choose, _remove, _toggle]);

        // In the order of the Tab key. The list lies on the page of the tab, which has nothing of its own.
        Controls.AddRange([List, _description, _tabs, _group, _close, _update, _about, _menu]);
        foreach (var (i, part) in new Control[] { _tabs, List, _group, _close, _update }.Index())
        {
            part.TabIndex = i;
        }

        (List.LineOf, List.ContextMenuStrip) = (LineOf, _context);
        _choose.Click += (_, _) => Do(EffectAction.ChooseFile);
        _remove.Click += (_, _) => Do(EffectAction.Remove);
        _toggle.Click += (_, _) => Do(EffectAction.Toggle);
        _close.Click += (_, _) => Close();
        _update.Click += (_, _) => OnUse();
        commands.Bind(_update, Command.UpdateEffects);
        Disposed += (_, _) => commands.Unbind(_update);
        _tabs.SelectedIndexChanged += (_, _) =>
        {
            if (!_isShowing && _tabs.SelectedTab is { } page)
            {
                Tab = page.Name;
            }
        };
        List.SelectedIndexChanged += (_, _) => Choose();
        List.VirtualItemsSelectionRangeChanged += (_, _) => Choose();
        List.MarkClicked += ClickMark;
        List.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && List.HitTest(e.Location).Item is not null)
            {
                Do(EffectAction.ChooseFile);
            }
        };
        List.DragOver += (_, e) => e.Effect = Dropped(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        List.DragDrop += (_, e) =>
        {
            if (Dropped(e) is var (row, file))
            {
                // Whoever it comes from waits until this returns. Until then another tab can be shown.
                var tab = _tab;
                OnUse();
                BeginInvoke(() =>
                {
                    if (!_editing.IsAsking)
                    {
                        Start(() => _editing.Assign(tab, [row], file));
                    }
                });
            }
        };
        this.Says(_ =>
        {
            (Text, fileMenu.Text, editMenu.Text) = (Texts.EffectsTitle, Texts.EffectFileMenu, Texts.EffectEditMenu);
            _items.ForEach(item => item.Text = TextOf((EffectAction)item.Tag!));
            Refill();
        });
        commands.Refresh();
    }

    internal EffectListView List { get; } = new();

    internal ImmutableArray<EffectRow> Rows { get; private set; } = [];

    /// <summary>The names of the tabs from left to right.</summary>
    internal string[] Tabs => [.. _tabs.TabPages.Cast<TabPage>().Select(page => page.Name)];

    internal string Description => _description.Text;

    /// <summary>What stands below the list.</summary>
    internal string About => _about.Text;

    internal Button UpdateButton => _update;

    internal ContextMenuStrip Context => _context;

    internal MenuStrip Bar => _menu;

    internal EffectRow[] Chosen => [.. List.Chosen.Where(i => i < Rows.Length).Select(i => Rows[i])];

    /// <summary>The one that is shown, by its name in the .emm.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string Tab
    {
        get => _tab;
        set
        {
            if (_tab != value && Tabs.Contains(value))
            {
                (_tab, _said, _gone) = (value, "", "");
                Refill();
            }
        }
    }

    protected override Size Smallest => new(480, 340);

    /// <summary>Everything as the last picture has it. What is unfolded and chosen stays so, as far as it is there.</summary>
    internal void Refill()
    {
        var effects = _editing.Now;
        if (effects is not null && EffectEditing.IsAnother(_effects?.Document, effects.Document))
        {
            _unfolded.Clear();
            _known.Clear();
            (_tab, _said, _gone) = (EmmTab.MainName, "", "");
        }

        _effects = effects;
        foreach (var (key, hasMaterials) in effects is null ? [] : EffectRows.Objects(effects))
        {
            if (_known.Add(key) && hasMaterials)
            {
                _unfolded.Add(key);
            }
        }

        _isShowing = true;
        try
        {
            ShowTabs(effects);
            ShowRows(effects is null ? [] : EffectRows.Of(effects, _unfolded));
        }
        finally
        {
            _isShowing = false;
        }

        ShowState();
        ShowAbout();
    }

    /// <summary>What can be done now.</summary>
    internal void ShowState()
    {
        // Asked once, as Windows has to go through all lines for it.
        var chosen = Chosen;
        var objects = Unfoldable(chosen);
        foreach (var item in _items)
        {
            var action = (EffectAction)item.Tag!;
            (item.Enabled, item.Checked) = (CanDo(action, chosen), action == EffectAction.Expand && objects.Length > 0 && objects.All(_unfolded.Contains));
        }

        foreach (var (button, action) in new[] { (_choose, EffectAction.ChooseFile), (_remove, EffectAction.Remove), (_toggle, EffectAction.Toggle) })
        {
            button.Enabled = CanDo(action, chosen);
        }
    }

    /// <summary>Below the list, until another line is chosen.</summary>
    internal void Say(string text)
    {
        _said = text;
        ShowAbout();
    }

    /// <summary>What the window shows does not follow a question: a button that turns grey under a question of its own would lose the focus.</summary>
    internal bool CanDo(EffectAction action) => (!_editing.IsAsking || action is EffectAction.Close or EffectAction.Expand) && CanDo(action, Chosen);

    private bool CanDo(EffectAction action, EffectRow[] chosen) => action switch
    {
        EffectAction.Close => true,
        EffectAction.Expand => chosen.Any(row => row.Materials > 0),
        _ when !_editing.CanEdit => false,
        EffectAction.LoadAll or EffectAction.SaveAll => true,
        EffectAction.LoadObject or EffectAction.SaveObject => chosen is [{ IsWholeObject: true }],
        EffectAction.Reset => chosen.Any(row => row.IsWholeObject),
        EffectAction.Toggle => chosen.Any(row => row.Object is not null),
        _ => Assignable(chosen).Length > 0,
    };

    internal void Do(EffectAction action)
    {
        if (CanDo(action))
        {
            OnUse();
            Start(() => Run(action));
        }
    }

    protected override void OnRescaled()
    {
        _menu.Font = _context.Font = Font;
        _menu.Height = _menu.GetPreferredSize(Size.Empty).Height;
    }

    protected override void Arrange()
    {
        var (around, gap, line) = (Scaled(Around), Scaled(Gap), WindowFonts.LineOf(Font));
        var (width, bottom) = (ClientSize.Width - (2 * around), ClientSize.Height - around);
        _menu.Bounds = new Rectangle(0, 0, ClientSize.Width, _menu.Height);
        var button = DialogButtons.SizeOf(Font, Factor, _choose, _remove, _toggle, _close, _update);
        var group = new Size((button.Width * 3) + (gap * 4), button.Height + line + (gap * 2));

        // In a narrow window the two on the right go below the group.
        var isNarrow = group.Width + (button.Width * 2) + (gap * 2) > width;
        _update.Bounds = new Rectangle(new Point(around + width - button.Width, bottom - button.Height), button);
        _close.Bounds = new Rectangle(new Point(_update.Left - gap - button.Width, _update.Top), button);
        _group.Bounds = new Rectangle(new Point(around, (isNarrow ? _update.Top - gap : bottom) - group.Height), group);
        foreach (var (i, each) in new[] { _choose, _remove, _toggle }.Index())
        {
            each.Bounds = new Rectangle(new Point(gap + (i * (button.Width + gap)), line + gap), button);
        }

        var about = (line * AboutLines) + gap;
        _about.Bounds = new Rectangle(around, _group.Top - gap - about, width, about);
        _tabs.Bounds = new Rectangle(around, _menu.Bottom + gap, width, Math.Max(_about.Top - _menu.Bottom - (2 * gap), 0));
        var page = _tabs.DisplayRectangle;
        page.Offset(_tabs.Location);
        page.Inflate(-gap, -gap);
        _description.Bounds = new Rectangle(page.Left, page.Top, Math.Max(page.Width, 0), line + (gap / 2));
        List.Bounds = new Rectangle(page.Left, _description.Bottom, Math.Max(page.Width, 0), Math.Max(page.Bottom - _description.Bottom, 0));
        List.FitColumns(Factor);
    }

    /// <summary>Enter as a double click, the space key for the marks.</summary>
    protected override bool Take(Keys key)
    {
        if (ActiveControl != List)
        {
            return false;
        }

        switch (key)
        {
            case Keys.Enter:
                Do(EffectAction.ChooseFile);
                return true;
            case Keys.Space:
                Do(EffectAction.Toggle);
                return true;
            case Keys.Control | Keys.A:
                ChooseRows([.. Enumerable.Range(0, Rows.Length)]);
                return true;
            default:
                return false;
        }
    }

    /// <summary>What was said of something earlier has had its time.</summary>
    protected override void OnUse()
    {
        (_said, _gone) = ("", "");
        ShowAbout();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _editing.ConfirmTyped();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _context.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Chooses these lines and no others.</summary>
    internal void ChooseRows(int[] indices)
    {
        _isShowing = true;
        try
        {
            List.Choose(indices);
        }
        finally
        {
            _isShowing = false;
        }

        Choose();
    }

    private static Button NewButton(Func<string> text) => new Button { FlatStyle = FlatStyle.System }.Says(button => button.Text = text());

    /// <summary>What nobody expects ends the program, as in the main window.</summary>
    private static async void Start(Func<Task> action) => await action();

    internal static string TextOf(EffectAction action) => action switch
    {
        EffectAction.LoadAll => Texts.LoadAssignmentItem,
        EffectAction.SaveAll => Texts.SaveAssignmentItem,
        EffectAction.LoadObject => Texts.LoadObjectItem,
        EffectAction.SaveObject => Texts.SaveObjectItem,
        EffectAction.Close => Texts.CloseItem,
        EffectAction.ChooseFile => Texts.ChooseEffectItem,
        EffectAction.Remove => Texts.RemoveEffectItem,
        EffectAction.Toggle => Texts.ToggleEffectItem,
        EffectAction.Reset => Texts.ResetEffectItem,
        _ => Texts.ExpandItem,
    };

    /// <summary>The objects of the lines that are chosen, also of those of a material, when they have materials.</summary>
    private static ObjectKey[] Unfoldable(EffectRow[] chosen) => [.. chosen.Where(row => row.Materials > 0).Select(row => row.Object!.Value).Distinct()];

    /// <summary>What can get an effect. For an offscreen target the effect says what nobody else says something about.</summary>
    private EffectRow[] Assignable(EffectRow[] chosen) => [.. chosen.Where(row => row.Object is not null || _tab == EmmTab.MainName)];

    private ToolStripMenuItem MenuOf(EffectAction?[] actions)
    {
        var menu = new ToolStripMenuItem();
        Fill(menu.DropDownItems, actions);
        menu.DropDownOpening += (_, _) => ShowState();
        return menu;
    }

    private void Fill(ToolStripItemCollection place, EffectAction?[] actions)
    {
        foreach (var each in actions)
        {
            if (each is { } action)
            {
                var item = new ToolStripMenuItem("", null, (_, _) => Do(action)) { Tag = action };
                _items.Add(item);
                place.Add(item);
            }
            else
            {
                place.Add(new ToolStripSeparator());
            }
        }
    }

    private Task Run(EffectAction action) => Works[action](this, Chosen);

    /// <summary>Whether something happens when it is chosen, see tools\menu_check.</summary>
    internal static bool HasWork(EffectAction action) => Works.ContainsKey(action);

    private Task Choose(EffectRow[] rows)
    {
        // Another tab can be chosen while the question is open.
        var (tab, places) = (_tab, Assignable(rows));
        return _editing.AskEffect() is { } file ? _editing.Assign(tab, places, file) : Task.CompletedTask;
    }

    private static Task Done(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    /// <summary>ASSUMED: of several lines the first decides, and all others get the same.</summary>
    private Task Toggle(EffectRow[] rows, EffectRow first) => _editing.Show(_tab, rows, _effects!.Of(_tab, first.Id, first.Material)?.IsShown == false);

    /// <summary>The mark of one line, or of all that are chosen when it is one of these.</summary>
    private void ClickMark(int index)
    {
        if (index < Rows.Length && Rows[index] is { Object: not null } row && _editing is { CanEdit: true, IsAsking: false })
        {
            var chosen = Chosen;
            OnUse();
            Start(() => Toggle(chosen.Contains(row) ? [.. chosen.Where(other => other.Object is not null)] : [row], row));
        }
    }

    /// <summary>Folds them when all are unfolded, and else unfolds them. A chosen line of a material leaves its object chosen.</summary>
    private void Unfold(ObjectKey[] objects)
    {
        if (objects.All(_unfolded.Contains))
        {
            _unfolded.ExceptWith(objects);
        }
        else
        {
            _unfolded.UnionWith(objects);
        }

        Refill();
    }

    private void ShowTabs(EffectsInUse? effects)
    {
        string[] names = effects is null ? [] : [EmmTab.MainName, .. effects.Targets.Select(target => target.Name)];
        if (names.Length > 0 && !names.Contains(_tab))
        {
            (_gone, _tab) = (Texts.TabHasGone(_tab, _editing.UsesEffects), EmmTab.MainName);
        }

        if (!names.SequenceEqual(Tabs))
        {
            _tabs.SuspendLayout();
            _tabs.TabPages.Clear();
            _tabs.TabPages.AddRange([.. names.Select(name => new TabPage(name == EmmTab.MainName ? "Main" : name.Replace("&", "&&")) { Name = name })]);
            _tabs.ResumeLayout();
        }

        _tabs.SelectedIndex = Array.IndexOf(names, _tab);
        _description.Text = effects is null ? "" : _tab == EmmTab.MainName ? Texts.MainTarget : effects.Targets.First(target => target.Name == _tab).Description;
    }

    private void ShowRows(ImmutableArray<EffectRow> rows)
    {
        var before = Rows;
        if (rows.Length == before.Length && rows.Select(row => row.Key).SequenceEqual(before.Select(row => row.Key)))
        {
            Rows = rows;
            List.Invalidate();
            return;
        }

        var chosen = Chosen.Select(row => row.Key).ToHashSet();
        var hidden = chosen.Where(key => key.Item2 is not null && key.Item1 is { } its && !_unfolded.Contains(its)).ToArray();
        chosen.UnionWith(hidden.Select(key => (key.Item1, (int?)null)));
        Rows = rows;
        if (!List.IsHandleCreated)
        {
            List.VirtualListSize = rows.Length;
            return;
        }

        // It would tell of each line by itself, and ask for lines that are no more.
        List.Choose([]);
        List.VirtualListSize = rows.Length;
        List.Choose([.. rows.Index().Where(row => chosen.Contains(row.Item.Key)).Select(row => row.Index)]);
        List.Invalidate();
    }


    private void Choose()
    {
        if (!_isShowing)
        {
            (_said, _gone) = ("", "");
            ShowState();
            ShowAbout();
        }
    }

    private void ShowAbout()
    {
        var text = _said.Length + _gone.Length > 0 ? Texts.Lines(_said.Length > 0 ? _said : null, _gone.Length > 0 ? _gone : null)
            : _effects is null ? Texts.NoProjectForEffects
            : List.Chosen is [var index, ..] && index < Rows.Length && LineOf(index) is { Tip.Length: > 0 } line ? line.Tip
            : _editing.UsesEffects ? "" : Texts.EffectsAreOff;
        if (_about.Text != text)
        {
            _about.Text = text;
        }
    }

    internal EffectListView.Line LineOf(int index)
    {
        // Windows can still ask for what has gone just now.
        if (_effects is not { } effects || index >= Rows.Length)
        {
            return new EffectListView.Line("", "", null, "", "");
        }

        var row = Rows[index];
        if (row.Object is null && _tab != EmmTab.MainName)
        {
            var given = effects.Targets.FirstOrDefault(target => target.Name == _tab)?.DefaultEffect ?? "";
            return new EffectListView.Line(row.Text, given, null, given, "");
        }

        var use = effects.Of(_tab, row.Id, row.Material);
        var (mark, reason) = ProblemOf(use);
        if (reason is null && row is { IsWholeObject: true, Object: { } key } && !_unfolded.Contains(key))
        {
            // The first of its materials that has something, as nobody sees them.
            for (var i = 0; i < row.Materials && reason is null; i++)
            {
                if (effects.Of(_tab, row.Id, i) is var its && ProblemOf(its).Reason is { } why)
                {
                    (mark, reason) = (Texts.MaterialMark, Texts.OfMaterial(i, its!.File, why));
                }
            }
        }

        return new EffectListView.Line(row.Text, use?.File ?? Texts.NoEffect, row.Object is null ? null : use?.IsShown ?? true, Texts.Lines(use?.File, reason), mark) { IsBroken = use?.Error is not null };
    }

    private static (string Mark, string? Reason) ProblemOf(EffectInUse? use) =>
        use?.Error is { } error ? (Texts.CannotUseMark, Speech.Details(error)) : use?.Older is { } older ? (Texts.KeptMark, Texts.OlderIsShown(older)) : ("", null);

    /// <summary>The line below the mouse and the effect for it; null when there is none, or nothing can be changed now.</summary>
    private (EffectRow Row, string File)? Dropped(DragEventArgs e)
    {
        if (!_editing.CanEdit || _editing.IsAsking || e.Data?.GetData(DataFormats.FileDrop) is not string[] files
            || files.FirstOrDefault(file => Endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) is not { } effect)
        {
            return null;
        }

        var place = List.PointToClient(new Point(e.X, e.Y));
        return List.HitTest(place).Item is { Index: >= 0 and var index } && index < Rows.Length && (Rows[index].Object is not null || _tab == EmmTab.MainName) ? (Rows[index], effect) : null;
    }
}
