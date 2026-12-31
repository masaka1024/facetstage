using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// What the left mouse button does in the timeline. While it is held nothing is done to the project: where keys go and what the rectangle holds is only shown, and becomes an edit or a
/// selection when it is let go. So a drag can be given up at any time and leaves nothing behind, and is one step for undo.
/// </summary>
internal sealed class TimelineMouse(TimelineView view)
{
    /// <summary>As Windows tells them with the mouse.</summary>
    public const int Shift = 4, Ctrl = 8;

    /// <summary>A key is in the rectangle when this comes into the middle of its cell, and not only to its edge. ASSUMED: nobody measured it in MMD.</summary>
    private const double Middle = 0.25;

    private enum Drag { None, Frame, Rectangle, Keys }

    private Drag _drag;
    private Point _from, _last;
    private TimelinePlace _start;
    private TimelineHit _hit;
    private int _held, _frames, _shownFrame;
    private bool _isMoved;
    private ((int Frames, int FirstRow, int Count, ImmutableArray<TimelineRow> Rows) Seen, PmmDocument Shown)? _preview;

    /// <summary>Why the keys cannot be where the mouse is now; null when they can.</summary>
    private EditException? _refusal;

    /// <summary>The button is held, and what it does is not decided yet.</summary>
    public bool IsDragging => _drag != Drag.None;

    /// <summary>The frame goes with the mouse, so the timeline must not scroll by itself to have it in the middle.</summary>
    public bool HoldsFrame => _drag == Drag.Frame;

    /// <summary>
    /// The project with the keys where they would come to, or null when none is moved. Only the rows that are to be seen now: the user waits for each step of the mouse, and a model can have
    /// ten thousand keys. For all of them it is done once, when the button is let go.
    /// </summary>
    public PmmDocument? Preview
    {
        get
        {
            if (_drag != Drag.Keys || _frames == 0 || view.Document is not { } document)
            {
                return null;
            }

            // One more, which is cut off at the lower edge.
            var seen = (Frames: _frames, view.FirstRow, Count: view.Places.Rows + 1, view.Rows);
            if (_preview is not { } last || last.Seen != seen)
            {
                var tracks = view.Rows.Skip(seen.FirstRow).Take(seen.Count).SelectMany(r => r.KeyTracks);
                _preview = last = (seen, KeyEdits.MoveOnly(document, _frames, tracks));
            }

            return last.Shown;
        }
    }

    /// <summary>From where the button was pressed to the mouse, but never further than to the edge of what is to be seen now: only what the user has seen is meant.</summary>
    public (TimelinePlace From, TimelinePlace To)? Rectangle
    {
        get
        {
            var (layout, cells) = (view.Places, view.Places.Cells);
            return _drag == Drag.Rectangle && _isMoved ? (_start, layout.PlaceOf(new Point(Math.Clamp(_last.X, cells.Left, cells.Right), Math.Clamp(_last.Y, cells.Top, cells.Bottom)))) : null;
        }
    }

    /// <param name="held">The keys, see <see cref="Shift"/>. ASSUMED: they count as they were when the button was pressed.</param>
    public void Down(Point point, int held)
    {
        GiveUp();
        if (view.Document is not { } document)
        {
            return;
        }

        var layout = view.Places;
        (_hit, _from, _last, _held, _start, _isMoved, _frames) = (layout.Hit(point, view.Rows.Length), point, point, held & (Shift | Ctrl), layout.PlaceOf(point), false, 0);
        _refusal = null;
        switch (_hit.Part)
        {
            case TimelinePart.Scale:
                (_drag, _shownFrame) = (Drag.Frame, -1);
                view.GrabFrame();
                ShowFrame();
                break;
            case TimelinePart.Name or TimelinePart.Mark when view.CanEdit:
                view.ClickRow(view.Rows[_hit.Row], _hit.Part == TimelinePart.Mark, _held != 0);
                break;
            case TimelinePart.Cell when view.CanEdit:
                // Recorded (move_onto): only a key that is selected already is dragged; from any other one the drag draws a rectangle.
                _drag = _held == 0 && KeyAtStart(document).HasFlag(KeyMarks.Selected) ? Drag.Keys : Drag.Rectangle;
                break;
        }
    }

    /// <summary>The mouse was moved, or the timeline was scrolled below it.</summary>
    public void Move(Point point)
    {
        _last = point;
        switch (_drag)
        {
            case Drag.Frame:
                ShowFrame();
                break;
            case Drag.Rectangle:
                // Less than half a cell is a click with an unsteady hand, as it is with keys.
                _isMoved |= Math.Abs(point.X - _from.X) > view.Places.FrameWidth / 2 || Math.Abs(point.Y - _from.Y) > view.Places.RowHeight / 2;
                view.Invalidate();
                break;
            case Drag.Keys:
                MoveKeys((int)Math.Round(view.Places.PlaceOf(point).Frame - _start.Frame));
                break;
        }
    }

    public void Up(Point point)
    {
        if (!IsDragging)
        {
            return;
        }

        Move(point);
        var (drag, rectangle, frames, refusal) = (_drag, Rectangle, _frames, _refusal);

        // What follows changes the project, and that ends every drag that is still going on.
        End();
        switch (drag)
        {
            case Drag.Frame:
                view.LetFrameGo(isKept: true);
                break;
            case Drag.Rectangle when rectangle is var (from, to):
                Select(from, to);
                break;
            case Drag.Keys when _isMoved:
                var before = view.Document;
                if (frames != 0)
                {
                    view.MoveKeys(frames);
                }

                if (refusal is not null)
                {
                    // They have come to where they could be last, if any could go there.
                    view.Refuse(view.Document != before ? Texts.Joined(refusal.Reason ?? "", Texts.MovedPartly) : refusal.Message);
                }

                break;
            default:
                Click();
                break;
        }
    }

    /// <returns>Whether there was something to give up.</returns>
    public bool GiveUp()
    {
        if (!IsDragging)
        {
            return false;
        }

        var isFrame = HoldsFrame;
        End();
        if (isFrame)
        {
            view.LetFrameGo(isKept: false);
        }

        return true;
    }

    /// <summary>How far to scroll now, as the mouse is held beside the keys: the further away, the faster.</summary>
    public (int Rows, int Frames) Pull()
    {
        var (cells, layout) = (view.Places.Cells, view.Places);
        if (!IsDragging || cells is { Width: 0 } or { Height: 0 })
        {
            return default;
        }

        return (_drag == Drag.Rectangle ? Beyond(_last.Y, cells.Top, cells.Bottom, layout.RowHeight) : 0, Beyond(_last.X, cells.Left, cells.Right, layout.FrameWidth));

        static int Beyond(int at, int from, int to, int one)
        {
            var beyond = at < from ? at - from : at >= to ? at - to + 1 : 0;
            return Math.Sign(beyond) * Math.Min((Math.Abs(beyond) + one - 1) / one, TimelineView.FastestScroll);
        }
    }

    /// <summary>After the timeline was scrolled.</summary>
    public void Follow() => Move(_last);

    private void End()
    {
        (_drag, _preview) = (Drag.None, null);
        view.Invalidate();
    }

    private KeyMarks KeyAtStart(PmmDocument document) => _hit.Row < 0 ? KeyMarks.None : RowMarks.At(document, view.Rows[_hit.Row], _hit.Frame);

    private void ShowFrame()
    {
        var (layout, cells) = (view.Places, view.Places.Cells);
        var frame = Math.Clamp((int)layout.PlaceOf(new Point(Math.Clamp(_last.X, cells.Left, Math.Max(cells.Right - 1, cells.Left)), 0)).Frame, 0, KeyEdits.LastFrame);
        if (frame != _shownFrame)
        {
            _shownFrame = frame;
            view.MoveFrame(frame);
        }
    }

    private void MoveKeys(int frames)
    {
        if (frames == _frames)
        {
            _refusal = null;
            return;
        }

        if (view.Document is not { } document)
        {
            return;
        }

        // Also when it is refused: the user did not mean a click.
        _isMoved = true;

        try
        {
            KeyEdits.CheckMove(document, frames);
            (_frames, _refusal) = (frames, null);
            view.Invalidate();
        }
        catch (EditException error)
        {
            _refusal = error;

            // Behind the last frame that there can be: they stay where they were last, and that is where they are let go.
        }
    }

    /// <summary>Recorded: just the keys that were clicked are selected, and where there is none nothing is. With Shift one is added or taken away.</summary>
    private void Click()
    {
        if (view.Document is not { } document)
        {
            return;
        }

        var (isKey, frame) = (KeyAtStart(document) != KeyMarks.None, _hit.Frame);
        var tracks = isKey ? view.Rows[_hit.Row].KeyTracks : [];
        if ((_held & Shift) == 0)
        {
            view.Select(d => isKey ? KeySelection.Keys(d, tracks, frame, frame, SelectMode.Only) : KeySelection.None(d));
        }
        else if (isKey)
        {
            view.Select(d => _held == Shift ? KeySelection.Toggle(d, tracks, frame) : KeySelection.Keys(d, tracks, frame, frame, SelectMode.Remove));
        }
    }

    private void Select(TimelinePlace from, TimelinePlace to)
    {
        var (firstRow, lastRow) = Whole(from.Row, to.Row, view.Rows.Length - 1);
        var (first, last) = Whole(from.Frame, to.Frame, KeyEdits.LastFrame);
        ImmutableArray<TrackRef> tracks = lastRow < firstRow ? [] : [.. view.Rows.AsSpan()[firstRow..(lastRow + 1)].ToArray().SelectMany(r => r.KeyTracks)];

        // ASSUMED: Ctrl alone does nothing special.
        var mode = (_held & Shift) == 0 ? SelectMode.Only : _held == Shift ? SelectMode.Add : SelectMode.Remove;
        view.Select(d => KeySelection.Keys(d, tracks, first, last, mode));

        static (int First, int Last) Whole(double a, double b, int most) =>
            ((int)Math.Clamp(Math.Ceiling(Math.Min(a, b) - 1 + Middle), 0, most + 1.0), (int)Math.Clamp(Math.Floor(Math.Max(a, b) - Middle), -1, most));
    }
}
