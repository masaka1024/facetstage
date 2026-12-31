using System.Collections.Immutable;
using System.ComponentModel;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// MMD's timeline: a row for each bone, expression and so on, and a mark for each key. It draws itself: <see cref="TimelinePainter"/>. Which rows there are says
/// <see cref="TimelineRows"/>, where they lie <see cref="TimelineLayout"/>, what the mouse does <see cref="TimelineMouse"/>. It changes nothing itself but says what the user wants. It never
/// has the focus, so all keys go on meaning the project.
/// </summary>
internal sealed class TimelineView : Control
{
    /// <summary>How many rows or frames at once, 25 times a second, while a drag is held far outside.</summary>
    public const int FastestScroll = 20;

    private const int ScrollPause = 40;

    private const int MouseMoved = 0x200, LeftDown = 0x201, LeftUp = 0x202, LeftDoubleClick = 0x203, Wheel = 0x20A, CaptureLost = 0x215;

    private readonly TimelinePainter _painter = new();
    private readonly TimelineMouse _mouse;
    private readonly ToolTip _tips = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = ScrollPause };

    /// <summary>Where the user had scrolled to in the rows of each model; the default is for the camera.</summary>
    private readonly Dictionary<ModelKey, int> _firstRows = [];
    private float _scale = 1;
    private int _line, _firstRow, _firstFrame, _lastKey, _turned;

    /// <summary>Another frame came while the button was held for something else, and could not be scrolled to.</summary>
    private bool _isBehind;

    public TimelineView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        this.Says(view => view.AccessibleName = Texts.TimelineName);
        _mouse = new TimelineMouse(this);
        _timer.Tick += (_, _) => ScrollOn();
    }

    /// <summary>The user is about to do something here.</summary>
    public event Action? Pressed;

    /// <summary>For <see cref="Editor.Select"/>.</summary>
    public event Action<Func<PmmDocument, PmmDocument>>? Selecting;

    /// <summary>By a click on its name, also when it was the chosen one already.</summary>
    public event Action<TimelineRow>? RowChosen;

    /// <summary>The selected keys shall go so many frames further.</summary>
    public event Action<int>? MovingKeys;

    /// <summary>The keys cannot go where they were let go; why, for the user.</summary>
    public event Action<string>? Refused;

    /// <summary>What can be registered may be something else now.</summary>
    public event Action? MarksChanged;

    /// <summary>Also when there is more or less to scroll through.</summary>
    public event Action? Scrolled;

    /// <summary>The user takes hold of the scale, drags the frame, and lets it go. Each move lies between the two others.</summary>
    public event Action? FrameGrabbed;

    public event Action<int>? FrameMoved;

    /// <summary>With false the frame from before is wanted back.</summary>
    public event Action<bool>? FrameLetGo;

    public PmmDocument? Document { get; private set; }

    /// <summary>What is to be seen: <see cref="Document"/>, or while keys are dragged how it would be.</summary>
    public PmmDocument? Shown => _mouse.Preview ?? Document;

    public bool CanEdit { get; private set; }

    public ImmutableArray<TimelineRow> Rows { get; private set; } = [];

    public TimelineMarks Marks { get; private set; } = TimelineMarks.None;

    public TimelineLayout Places => new(_scale, _line, ClientSize, _firstRow, _firstFrame);

    /// <summary>The one that the picture shows.</summary>
    public int Frame { get; private set; }

    /// <summary>At the top. Never so far that there is nothing any more.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int FirstRow
    {
        get => _firstRow;
        set => ScrollTo(value, _firstFrame);
    }

    /// <summary>At the left. To scroll does not change the current frame.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int FirstFrame
    {
        get => _firstFrame;
        set => ScrollTo(_firstRow, value);
    }

    public int LastFirstRow => Math.Max(Rows.Length - Places.Rows, 0);

    /// <summary>
    /// How far the scroll bar goes: to the last key or the current frame, and to where the user is. Whoever drags gets further, to the last frame that there can be.
    /// </summary>
    public int LastFirstFrame => Math.Max(Math.Max(_lastKey, Frame), _firstFrame);

    public bool IsDragging => _mouse.IsDragging;

    /// <summary>The whole name of the row below the mouse when there is no room for it; else empty.</summary>
    public string Tip { get; private set; } = "";

    /// <param name="document">Null when there is none.</param>
    /// <param name="canEdit">Not while a film plays. Then only the frame can be changed here.</param>
    public void Show(PmmDocument? document, bool canEdit)
    {
        if (document != Document || (!canEdit && !_mouse.HoldsFrame))
        {
            // What is dragged was meant for the project as it was.
            GiveUp();
        }

        var isOther = document is null || Document is null || !document.IsOfSameProject(Document);
        if (!isOther)
        {
            _firstRows[Place(Document!)] = _firstRow;
            Marks = Marks.For(Document!, document!);
        }

        (Document, CanEdit) = (document, canEdit);
        if (isOther)
        {
            // MMD, too, begins where the file says, even when the current frame is not to be seen there (its picture shows 0 to 9 at frame 40).
            _firstRows.Clear();
            (Marks, Frame) = (TimelineMarks.None, document?.Settings.CurrentFrame ?? 0);
            _firstFrame = document?.Settings.TimelineState is [var first, ..] ? Math.Clamp(first, 0, KeyEdits.LastFrame) : 0;
        }

        _firstRow = document is not null && _firstRows.TryGetValue(Place(document), out var row) ? row : 0;
        Fill();

        static ModelKey Place(PmmDocument document) =>
            document.View is { IsEditingCamera: false, SelectedModel: var model } && (uint)model < (uint)document.Models.Length ? new(document.Models[model]) : default;
    }

    /// <summary>The picture shows another frame. When that is not to be seen here it is brought into the middle, as MMD does it (its files camera_vmd, vmd_names and columns).</summary>
    public void ShowFrame(int frame)
    {
        if (frame == Frame)
        {
            return;
        }

        Frame = frame;
        if (IsDragging)
        {
            _isBehind |= !_mouse.HoldsFrame;
        }
        else
        {
            FollowFrame();
        }

        Scrolled?.Invoke();
        Invalidate();
    }

    private void FollowFrame()
    {
        if (Frame < _firstFrame || Frame >= _firstFrame + Places.Frames)
        {
            ShowCurrentFrame();
        }
    }

    public void ShowCurrentFrame() => FirstFrame = Frame - (Places.Frames / 2) - 1;

    /// <param name="scale">1 for a screen without scaling.</param>
    public void Rescale(float scale)
    {
        GiveUp();
        _scale = scale;
        _line = WindowFonts.LineOf(Font);
        ScrollTo(_firstRow, _firstFrame);
        Invalidate();
    }

    /// <summary>Ends a drag without any change.</summary>
    /// <returns>Whether there was one.</returns>
    public bool GiveUp()
    {
        if (!_mouse.GiveUp())
        {
            return false;
        }

        LetMouseGo();
        return true;
    }

    /// <summary>With every tick of the timer: goes on scrolling while the mouse is held outside.</summary>
    internal void ScrollOn()
    {
        var (rows, frames) = _mouse.Pull();
        if ((rows, frames) != default)
        {
            ScrollTo(_firstRow + rows, _firstFrame + frames, isDrag: true);
            _mouse.Follow();
        }
    }

    internal void Select(Func<PmmDocument, PmmDocument> change) => Selecting?.Invoke(change);

    internal void MoveKeys(int frames) => MovingKeys?.Invoke(frames);

    internal void Refuse(string why) => Refused?.Invoke(why);

    internal void GrabFrame() => FrameGrabbed?.Invoke();

    internal void MoveFrame(int frame) => FrameMoved?.Invoke(frame);

    internal void LetFrameGo(bool isKept) => FrameLetGo?.Invoke(isKept);

    /// <summary>The name of a row was clicked, or the sign before it.</summary>
    /// <param name="adds">Whether Shift or Ctrl is held.</param>
    internal void ClickRow(TimelineRow row, bool isMark, bool adds = false)
    {
        // The name of a group without bones, such as that of the expressions, could select nothing. ASSUMED: there it opens the group too.
        if (row.IsGroup && (isMark || !row.Tracks.Any(t => t.Kind == TrackKind.Bone)))
        {
            var marks = TimelineRows.SetOpen(Document!, Marks, row.Group, !row.IsOpen).Marks;
            Select(document => TimelineRows.SetOpen(document, marks, row.Group, !row.IsOpen).Document);
            Mark(marks);
            return;
        }

        Select(document => KeySelection.Row(document, row));
        RowChosen?.Invoke(row);
        if (row.Tracks is [{ Kind: TrackKind.Camera or TrackKind.Light or TrackKind.SelfShadow or TrackKind.Gravity or TrackKind.Accessory } track])
        {
            Mark(Marks.Choose(track, adds));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var layout = Places;
        _painter.Paint(e.Graphics, new TimelineScene(layout, Shown, Rows, Frame, _mouse.Rectangle is var (from, to) ? layout.Between(from, to) : null), Font);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _line = WindowFonts.LineOf(Font);
        ScrollTo(_firstRow, _firstFrame);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ScrollTo(_firstRow, _firstFrame);
        Scrolled?.Invoke();
    }

    protected override void WndProc(ref Message m)
    {
        // Read from the messages themselves: they say which keys were down with just this movement.
        switch (m.Msg)
        {
            case LeftDown or LeftDoubleClick:
                var place = (_firstRow, _firstFrame);
                Pressed?.Invoke();
                if (place != (_firstRow, _firstFrame))
                {
                    // A frame that was half typed has scrolled it, and under the mouse is something else than the user meant.
                    break;
                }

                Capture = true;
                _mouse.Down(PointOf(m.LParam), (int)m.WParam);
                _timer.Enabled = IsDragging;
                break;
            case MouseMoved:
                _mouse.Move(PointOf(m.LParam));
                ShowTip(PointOf(m.LParam));
                break;
            case LeftUp:
                _timer.Stop();
                _mouse.Up(PointOf(m.LParam));
                LetMouseGo();
                break;
            case CaptureLost when m.LParam != Handle:
                // Another window has come to the front.
                GiveUp();
                break;
            case Wheel:
                Turn((short)((long)m.WParam >> 16), ((int)(long)m.WParam & TimelineMouse.Shift) != 0);
                m.Result = 0;

                // Not given on: the column around it would scroll as well.
                return;
        }

        base.WndProc(ref m);

        static Point PointOf(nint place) => new((short)(place & 0xFFFF), (short)((place >> 16) & 0xFFFF));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tips.Dispose();
            _painter.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>For the wheel above something else that belongs to the timeline.</summary>
    internal void Turn(int way, bool isSideways)
    {
        // A fine wheel sends many small steps.
        const int notch = 120;
        var lines = SystemInformation.MouseWheelScrollLines;
        var one = lines > 0 ? lines : lines < 0 ? Places.Rows : 0;
        _turned += way * one;
        var steps = _turned / notch;
        _turned -= steps * notch;
        ScrollTo(isSideways ? _firstRow : _firstRow - steps, isSideways ? _firstFrame - steps : _firstFrame);
        _mouse.Follow();
    }

    private void LetMouseGo()
    {
        _timer.Stop();
        Capture = false;
        if (_isBehind)
        {
            _isBehind = false;
            FollowFrame();
        }
    }

    private void ShowTip(Point point)
    {
        var layout = Places;
        var tip = !IsDragging && layout.Hit(point, Rows.Length) is { Part: TimelinePart.Name, Row: var row } && TimelinePainter.IsCut(layout, Rows[row], Font) ? Rows[row].Name : "";
        if (tip != Tip)
        {
            Tip = tip;
            _tips.SetToolTip(this, tip);
        }
    }

    private void Mark(TimelineMarks marks)
    {
        if (marks != Marks)
        {
            Marks = marks;
            Fill();
            MarksChanged?.Invoke();
        }
    }

    /// <summary>Everything that depends on the project.</summary>
    private void Fill()
    {
        Rows = Document is null ? [] : TimelineRows.Of(Document, Marks);
        _lastKey = Document is null ? 0 : FrameSteps.LastKey(Document);
        ScrollTo(_firstRow, _firstFrame);
        Scrolled?.Invoke();
        Invalidate();
    }

    private void ScrollTo(int row, int frame, bool isDrag = false)
    {
        (row, frame) = (Math.Clamp(row, 0, LastFirstRow), Math.Clamp(frame, 0, isDrag ? KeyEdits.LastFrame : Math.Max(LastFirstFrame, 0)));
        if ((row, frame) != (_firstRow, _firstFrame))
        {
            (_firstRow, _firstFrame) = (row, frame);
            Scrolled?.Invoke();
            Invalidate();
        }
    }
}
