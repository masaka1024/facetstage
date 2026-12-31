using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>A timeline with a project but without a window: it is never on the screen. The mouse is messages to its own handle.</summary>
internal sealed class TimelineHand : IDisposable
{
    public const int MouseMove = 0x200, LeftDown = 0x201, LeftUp = 0x202, LeftDoubleClick = 0x203, Wheel = 0x20A, CaptureChanged = 0x215, Shift = 4, Ctrl = 8;

    private readonly NoFocus _noFocus = new();
    private readonly Font _font;
    private Point _last;
    private int _held;
    private bool _canEdit = true;

    public TimelineHand(PmmDocument? document, float scale = 1, int width = 400, int height = 400)
    {
        _font = new Font(WindowFonts.For(scale), FontStyle.Regular);
        View = new TimelineView { Size = new Size((int)(width * scale), (int)(height * scale)), Font = _font };
        View.Rescale(scale);
        Assert.NotEqual(0, View.Handle);
        Edit = new EditSession(document ?? ModelEdits.NewProject());
        View.Show(document, document is not null);
        Edit.Changed += (_, _) => View.Show(Edit.Document, _canEdit);
        View.Selecting += change => Edit.Select(change);
        View.MovingKeys += frames => Edit.Do(Texts.MovingKeys, d => KeyEdits.Move(d, frames));
        View.Refused += Refused.Add;
        View.FrameGrabbed += () => Frames.Add("grab");
        View.FrameMoved += frame =>
        {
            Frames.Add($"{frame}");
            View.ShowFrame(frame);
        };
        View.FrameLetGo += isKept => Frames.Add(isKept ? "kept" : "given up");
    }

    public TimelineView View { get; }

    public EditSession Edit { get; }

    public PmmDocument Document => Edit.Document;

    /// <summary>What was said about the frame.</summary>
    public List<string> Frames { get; } = [];

    /// <summary>Why something could not be done.</summary>
    public List<string> Refused { get; } = [];

    public bool CanEdit
    {
        get => _canEdit;
        set
        {
            _canEdit = value;
            View.Show(Document, value);
        }
    }

    public int Row(string name) => View.Rows.Index().Single(r => r.Item.Name == name).Index;

    public int[] Selected(TrackRef track) => Document.SelectedFrames(track);

    public void Down(string row, int frame, int keys = 0)
    {
        _held = keys;
        Send(LeftDown, At(row, frame), keys | 1);
    }

    public void MoveTo(string row, int frame) => Send(MouseMove, At(row, frame), _held | 1);

    /// <summary>Where the mouse is.</summary>
    public void Up() => Send(LeftUp, _last, _held);

    public void Click(string row, int frame, int keys = 0)
    {
        Down(row, frame, keys);
        Up();
    }

    public void Drag((string Row, int Frame) from, (string Row, int Frame) to, int keys = 0)
    {
        Down(from.Row, from.Frame, keys);
        MoveTo(to.Row, to.Frame);
        Up();
    }

    public void ClickName(string row, int keys = 0, bool isMark = false)
    {
        var place = View.Places.CellOf(Row(row), View.FirstFrame);
        ClickAt(new Point(isMark ? 2 : View.Places.NameWidth / 2, place.Top + (place.Height / 2)), keys);
    }

    public void ClickAt(Point point, int keys = 0)
    {
        Send(LeftDown, point, keys | 1);
        Send(LeftUp, point, keys);
    }

    public void Send(int message, Point point, int keys = 0)
    {
        _last = point;
        SendMessage(View.Handle, message, keys, (point.Y << 16) | (point.X & 0xFFFF));
    }

    public Bitmap Picture()
    {
        var picture = new Bitmap(View.Width, View.Height);
        View.DrawToBitmap(picture, new Rectangle(default, View.Size));
        return picture;
    }

    public void Dispose()
    {
        View.Dispose();
        _noFocus.Dispose();
        _font.Dispose();
    }

    private Point At(string row, int frame)
    {
        var place = View.Places.CellOf(Row(row), frame);
        return new Point(place.Left + (place.Width / 2), place.Top + (place.Height / 2));
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, nint l);
}
