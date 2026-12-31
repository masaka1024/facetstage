namespace FacetStage.Viewer;

/// <summary>What lies under the mouse in the timeline.</summary>
internal enum TimelinePart
{
    Nothing,

    /// <summary>The numbers of the frames.</summary>
    Scale,

    /// <summary>The "+" or "-" of a group, and the room for it in the other rows.</summary>
    Mark,
    Name,

    /// <summary>Where keys can be, also below the last row.</summary>
    Cell,
}

/// <param name="Row">-1 when there is none.</param>
/// <param name="Frame">In <see cref="TimelinePart.Scale"/> and <see cref="TimelinePart.Cell"/>, else 0.</param>
internal readonly record struct TimelineHit(TimelinePart Part, int Row, int Frame);

/// <summary>A place among the keys, whatever is scrolled: 2.5 is the middle of the third row or frame.</summary>
internal readonly record struct TimelinePlace(double Row, double Frame);

/// <summary>
/// Where the rows and frames are: the names on the left, the numbers of the frames above, the keys in between. All lengths are whole pixels at every scaling, so that no line gets
/// blurred and all frames are equally wide.
/// </summary>
/// <param name="Scale">1 for a screen without scaling.</param>
/// <param name="LineHeight">What the letters need.</param>
/// <param name="FirstRow">At the top.</param>
/// <param name="FirstFrame">At the left.</param>
internal readonly record struct TimelineLayout(float Scale, int LineHeight, Size Size, int FirstRow, int FirstFrame)
{
    // In MMD a row is 14 high, a frame 13 wide, and the names have 89.
    private const int LeastRow = 15, OneFrame = 13, Names = 100, Mark = 12, Indent = 5;

    public int RowHeight => Math.Max(Scaled(LeastRow), LineHeight);

    public int FrameWidth => Scaled(OneFrame);

    public int NameWidth => Scaled(Names);

    public int MarkWidth => Scaled(Mark);

    public int HeaderHeight => RowHeight;

    public int LineWidth => Math.Max(Scaled(1), 1);

    /// <summary>Those that are to be seen whole; at least one, so that scrolling goes on in the smallest window.</summary>
    public int Rows => Math.Max((Size.Height - HeaderHeight) / RowHeight, 1);

    /// <inheritdoc cref="Rows"/>
    public int Frames => Math.Max((Size.Width - NameWidth) / FrameWidth, 1);

    /// <summary>The place of all keys.</summary>
    public Rectangle Cells => new(NameWidth, HeaderHeight, Math.Max(Size.Width - NameWidth, 0), Math.Max(Size.Height - HeaderHeight, 0));

    /// <param name="rows">How many the timeline has.</param>
    public TimelineHit Hit(Point point, int rows)
    {
        if (!new Rectangle(default, Size).Contains(point))
        {
            return new TimelineHit(TimelinePart.Nothing, -1, 0);
        }

        var (place, isName) = (PlaceOf(point), point.X < NameWidth);
        if (point.Y < HeaderHeight)
        {
            return isName ? new TimelineHit(TimelinePart.Nothing, -1, 0) : new TimelineHit(TimelinePart.Scale, -1, (int)place.Frame);
        }

        var row = place.Row < rows ? (int)place.Row : -1;
        return !isName ? new TimelineHit(TimelinePart.Cell, row, (int)place.Frame)
            : new TimelineHit(row < 0 ? TimelinePart.Nothing : point.X < MarkWidth ? TimelinePart.Mark : TimelinePart.Name, row, 0);
    }

    /// <summary>Also beside the control, where the mouse can be while the user drags; there can be negative numbers.</summary>
    public TimelinePlace PlaceOf(Point point) => new(FirstRow + ((point.Y - HeaderHeight) / (double)RowHeight), FirstFrame + ((point.X - NameWidth) / (double)FrameWidth));

    /// <summary>The place of a key.</summary>
    public Rectangle CellOf(int row, int frame) => new(NameWidth + ((frame - FirstFrame) * FrameWidth), HeaderHeight + ((row - FirstRow) * RowHeight), FrameWidth, RowHeight);

    /// <summary>The room for the name of a row.</summary>
    /// <param name="isMember">Of an open group: those stand a little further in.</param>
    public Rectangle NameOf(int row, bool isMember)
    {
        var (left, top) = (MarkWidth + (isMember ? Scaled(Indent) : 0), CellOf(row, FirstFrame).Top);
        return Rectangle.FromLTRB(left, top, NameWidth, top + RowHeight - LineWidth);
    }

    /// <summary>What lies between two places.</summary>
    public Rectangle Between(TimelinePlace a, TimelinePlace b)
    {
        // Far away numbers would not fit into pixels.
        var (x1, x2) = (X(Math.Min(a.Frame, b.Frame)), X(Math.Max(a.Frame, b.Frame)));
        var (y1, y2) = (Y(Math.Min(a.Row, b.Row)), Y(Math.Max(a.Row, b.Row)));
        return Rectangle.FromLTRB(x1, y1, x2, y2);
    }

    public int Scaled(double length) => (int)Math.Round(length * Scale, MidpointRounding.AwayFromZero);

    private int X(double frame) => NameWidth + (int)Math.Clamp((frame - FirstFrame) * FrameWidth, -FrameWidth, Size.Width);

    private int Y(double row) => HeaderHeight + (int)Math.Clamp((row - FirstRow) * RowHeight, -RowHeight, Size.Height);
}
