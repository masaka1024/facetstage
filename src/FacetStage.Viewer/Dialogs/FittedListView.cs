using System.ComponentModel;

namespace FacetStage.Viewer;

/// <summary>
/// A list whose columns fill it and no more, so that there is nothing to scroll sideways: also when the bar at the right comes or goes, which takes its room from them. A column that the user has made
/// wider or narrower keeps that width.
/// </summary>
internal class FittedListView : ListView
{
    private const int HasAnotherSize = 5;

    /// <summary>What the columns got last here, and what the user has made of them, as long as there is something of that; for the <see cref="_scale"/>.</summary>
    private int[] _given = [];
    private int?[] _chosen = [];

    private float _scale = 1;

    /// <summary>How many messages it is within: one leads to others.</summary>
    private int _depth;

    private bool _isFitting, _hasChanged;

    /// <summary>The widths of all columns but the last, which gets the rest, for the room and the scale.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, float, int[]>? WidthsFor { get; set; }

    /// <summary>The least of the last column, on a screen without scaling: when even that has no room, there is something to scroll.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int LeastOfLast { get; set; }

    public void FitColumns(float scale)
    {
        if (scale != _scale)
        {
            _chosen = [.. _chosen.Select(width => width is { } its ? (int?)(int)Math.Round(its * scale / _scale) : null)];
            _scale = scale;
        }

        Fit();
    }

    protected override void WndProc(ref Message m)
    {
        _depth++;
        try
        {
            base.WndProc(ref m);
        }
        finally
        {
            _depth--;
        }

        // The bar at the right has come or gone, or the list has another size.
        _hasChanged |= m.Msg == HasAnotherSize;

        // Windows is still busy with the bars when it tells of the first, and would put one below for the widths of before.
        if (_hasChanged && _depth == 0)
        {
            Fit();
        }
    }

    protected override void OnColumnWidthChanged(ColumnWidthChangedEventArgs e)
    {
        base.OnColumnWidthChanged(e);
        if (!_isFitting && e.ColumnIndex < _given.Length && Columns[e.ColumnIndex].Width is var width && width != _given[e.ColumnIndex])
        {
            _chosen[e.ColumnIndex] = _given[e.ColumnIndex] = width;
            Fit();
        }

        Invalidate();
    }

    private void Fit()
    {
        _hasChanged = true;

        // Windows Forms takes the columns away before it hides the tip of a line, and for that it makes the window once more.
        if (_isFitting || _depth > 0 || WidthsFor is null || !IsHandleCreated || Columns.Count == 0)
        {
            return;
        }

        _isFitting = true;
        try
        {
            // Other widths can take away the bar below, and that the one at the right. More than that does not come of it.
            for (var tries = 0; _hasChanged && tries < 4; tries++)
            {
                _hasChanged = false;
                if (ClientSize.Width is > 0 and var room)
                {
                    Give(room);
                }
            }
        }
        finally
        {
            _isFitting = false;
        }
    }

    private void Give(int room)
    {
        if (_chosen.Length != Columns.Count)
        {
            _chosen = new int?[Columns.Count];
        }

        int[] widths = [.. WidthsFor!(room, _scale).Select((width, i) => _chosen[i] ?? width)];
        _given = [.. widths, _chosen[^1] ?? Math.Max(room - widths.Sum(), (int)(LeastOfLast * _scale))];

        // First what gets narrower: else they are too wide together for a moment, and the bar below comes and goes.
        foreach (var (i, width) in _given.Index().Where(column => Columns[column.Index].Width != column.Item).OrderBy(column => column.Item - Columns[column.Index].Width).ToArray())
        {
            Columns[i].Width = width;
        }
    }
}
