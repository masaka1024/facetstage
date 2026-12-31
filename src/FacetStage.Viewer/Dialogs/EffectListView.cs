using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>The lines of the <see cref="EffectForm"/>. It holds none of them but asks for those that are to be seen, so that it does not matter how many there are.</summary>
internal sealed class EffectListView : FittedListView
{
    private const int LeftDown = 0x201, LeftDoubleClick = 0x203;

    /// <summary>The states of a line for Windows.</summary>
    private const uint HasFocus = 1, Selected = 2;

    /// <summary>Of a screen without scaling: beside the text of a column.</summary>
    private const int BesideText = 14;

    public EffectListView()
    {
        (View, VirtualMode, FullRowSelect, MultiSelect, HideSelection, CheckBoxes) = (View.Details, true, true, true, false, true);
        (HeaderStyle, ShowItemToolTips, AllowDrop, DoubleBuffered, GridLines) = (ColumnHeaderStyle.Nonclickable, true, true, true, true);
        this.Says(list => list.AccessibleName = Texts.EffectsTitle);
        Columns.Add(Texts.ObjectColumn);
        Columns.Add(Texts.EffectColumn);

        // Also asked for once more while the list is taken apart, see Fit: nobody sees that.
        RetrieveVirtualItem += (_, e) => e.Item = Columns.Count > 0 ? ItemOf(e.ItemIndex) : new ListViewItem();

        // The name has what it needs up to a half; the file gets the rest.
        (WidthsFor, LeastOfLast) = (static (room, scale) => [Math.Min(room / 2, (int)(170 * scale))], 80);
    }

    /// <summary>The mark of a line was clicked. Which lines are chosen has not changed by that.</summary>
    public event Action<int>? MarkClicked;

    /// <summary>What stands in a line.</summary>
    /// <param name="IsShown">The mark; null for none.</param>
    /// <param name="Tip">In full.</param>
    /// <param name="Mark">Before the effect, when something is wrong with it; else empty.</param>
    public sealed record Line(string Name, string Effect, bool? IsShown, string Tip, string Mark)
    {
        /// <summary>Its effect cannot be used at all.</summary>
        public bool IsBroken { get; init; }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, Line>? LineOf { get; set; }

    public int[] Chosen => IsHandleCreated ? [.. SelectedIndices.Cast<int>()] : [];

    /// <summary>Chooses these and no others. Windows needs its time for each line but not for all at once, so with most of them it begins with all.</summary>
    public void Choose(int[] indices)
    {
        const int setState = 0x1000 + 43;
        var mostly = indices.Length > VirtualListSize / 2;
        Set(-1, Selected, mostly);
        foreach (var index in mostly ? Enumerable.Range(0, VirtualListSize).Except(indices) : indices)
        {
            Set(index, Selected, !mostly);
        }

        if (indices.Length > 0)
        {
            Set(indices[0], HasFocus, true);
        }

        void Set(int index, uint what, bool isOn)
        {
            var state = new ItemState { Mask = what, State = isOn ? what : 0 };
            SendMessageW(Handle, setState, index, ref state);
        }
    }

    internal ListViewItem ItemOf(int index)
    {
        var line = LineOf!(index);
        var room = Columns[1].Width - (int)(BesideText * DeviceDpi / 96f);
        var mark = line.Mark;
        var item = new ListViewItem([line.Name, mark + PathText.Short(line.Effect, text => TextRenderer.MeasureText(mark + text, Font).Width <= room)]) { ToolTipText = line.Tip };
        if (line.IsShown is { } isShown)
        {
            // Of an item that never was on Windows Forms does not show that it is off.
            item.Checked = true;
            item.Checked = isShown;
        }

        if (mark.Length > 0)
        {
            item.ForeColor = SystemInformation.HighContrast ? ForeColor : Color.Firebrick;
        }

        return item;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is LeftDown or LeftDoubleClick && HitTest((short)(m.LParam & 0xFFFF), (short)((m.LParam >> 16) & 0xFFFF)) is { Location: ListViewHitTestLocations.StateImage, Item.Index: >= 0 and var index })
        {
            // Else Windows would choose the line and let go of all others.
            Focus();
            MarkClicked?.Invoke(index);
            return;
        }

        base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SendMessageW(nint window, int message, nint item, ref ItemState state);

    /// <summary>LVITEMW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ItemState
    {
        public uint Parts;
        public int Item, Column;
        public uint State, Mask;
        public nint Text;
        public int Length, Image;
        public nint Data;
        public int Indent, Group;
        public uint Columns;
        public nint ColumnOrder, ColumnFormat;
        public int GroupPlace;
    }
}
