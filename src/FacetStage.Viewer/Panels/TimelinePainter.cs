using System.Collections.Immutable;
using System.Drawing.Drawing2D;
using System.Globalization;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the timeline shows at a moment.</summary>
/// <param name="Frame">The current one.</param>
/// <param name="Marked">The rectangle that the user draws, or null.</param>
internal readonly record struct TimelineScene(TimelineLayout Layout, PmmDocument? Document, ImmutableArray<TimelineRow> Rows, int Frame, Rectangle? Marked);

/// <summary>Draws the timeline in the colours of MMD: only the rows and frames that are to be seen, however many keys there are.</summary>
internal sealed class TimelinePainter : IDisposable
{
    /// <summary>MMD writes a number at each fifth frame and draws a blue line there.</summary>
    private const int Step = 5;

    private const TextFormatFlags NameText = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
        | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping;
    private const TextFormatFlags NumberText = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding
        | TextFormatFlags.NoClipping | TextFormatFlags.PreserveGraphicsClipping;

    private static readonly Color SelectedName = Color.FromArgb(255, 104, 92);

    private readonly SolidBrush _around = new(Color.FromArgb(64, 64, 64)), _scale = new(Color.FromArgb(165, 123, 83)), _border = new(Color.FromArgb(130, 58, 28));

    // Every second row is lighter, the first one too.
    private readonly SolidBrush[] _names = [new(Color.FromArgb(150, 110, 66)), new(Color.FromArgb(166, 126, 82))];
    private readonly SolidBrush[] _rows = [new(Color.FromArgb(48, 54, 58)), new(Color.FromArgb(17, 17, 17))];
    private readonly SolidBrush[] _selectedRows = [new(Color.FromArgb(104, 56, 62)), new(Color.FromArgb(84, 18, 20))];
    private readonly SolidBrush _line = new(Color.FromArgb(56, 128, 128, 128)), _fifth = new(Color.FromArgb(104, 96, 200));

    /// <summary>ASSUMED: MMD's picture does not have the current frame in it. This colour is nowhere else.</summary>
    private readonly SolidBrush _current = new(Color.FromArgb(70, 200, 120)), _currentColumn = new(Color.FromArgb(56, 70, 200, 120));

    private readonly SolidBrush _marked = new(Color.FromArgb(48, 255, 255, 255));

    /// <summary>The left part of the rows, and the right one without the keys. First there: how far the first frame is from a fifth one.</summary>
    private readonly KeptPictures<(float Scale, Font Font), (string Name, bool IsGroup, bool IsOpen, bool IsMember, bool IsSelected, int Colour)> _nameCells = new();
    private readonly KeptPictures<float, (bool IsSelected, int Colour, int First)> _emptyRows = new();
    private readonly KeyPictures _keys = new();

    public void Paint(Graphics graphics, in TimelineScene scene, Font font)
    {
        var layout = scene.Layout;
        graphics.FillRectangle(_around, new Rectangle(default, layout.Size));
        if (scene.Document is not { } document || layout.Cells is { Width: 0 } or { Height: 0 })
        {
            return;
        }

        // Those that are cut off at the edge, too.
        var frames = ((layout.Size.Width - layout.NameWidth) / layout.FrameWidth) + 1;
        var rows = Math.Clamp(scene.Rows.Length - layout.FirstRow, 0, ((layout.Size.Height - layout.HeaderHeight) / layout.RowHeight) + 1);
        graphics.FillRectangle(_scale, layout.NameWidth, 0, layout.Cells.Width, layout.HeaderHeight);
        for (var i = 0; i < rows; i++)
        {
            PaintRow(graphics, layout, scene.Rows[layout.FirstRow + i], layout.FirstRow + i, font);
        }

        PaintFrames(graphics, scene, frames, rows, font);
        Span<KeyMarks> marks = stackalloc KeyMarks[Math.Min(frames, 1024)];
        for (var i = layout.FirstRow; i < layout.FirstRow + rows; i++)
        {
            RowMarks.Read(document, scene.Rows[i], layout.FirstFrame, marks);
            _keys.Paint(graphics, layout.CellOf(i, layout.FirstFrame), layout.Scale, marks, scene.Rows[i].IsGroup);
        }

        if (scene.Marked is { } marked)
        {
            graphics.SetClip(layout.Cells);
            graphics.FillRectangle(_marked, marked);
            using var pen = new Pen(Color.White, layout.LineWidth) { DashStyle = DashStyle.Dash };
            graphics.DrawRectangle(pen, marked);
            graphics.ResetClip();
        }
    }

    /// <summary>Whether the user cannot read the whole name of a row.</summary>
    public static bool IsCut(in TimelineLayout layout, TimelineRow row, Font font) =>
        TextRenderer.MeasureText(row.Name, font, new Size(int.MaxValue, int.MaxValue), NameText).Width > layout.NameOf(0, row.IsMember).Width;

    public void Dispose()
    {
        foreach (var brush in (SolidBrush[])
            [_around, _scale, _border, .. _names, .. _rows, .. _selectedRows, _line, _fifth, _current, _currentColumn, _marked])
        {
            brush.Dispose();
        }

        _nameCells.Dispose();
        _emptyRows.Dispose();
        _keys.Dispose();
    }

    private void PaintRow(Graphics graphics, TimelineLayout layout, TimelineRow row, int number, Font font)
    {
        var (top, height, colour) = (layout.CellOf(number, layout.FirstFrame).Top, layout.RowHeight, number % 2);
        _nameCells.Paint(
            graphics, new Rectangle(0, top, layout.NameWidth, height), (layout.Scale, font), (row.Name, row.IsGroup, row.IsOpen, row.IsMember, row.IsSelected, colour),
            own => DrawName(own, layout, row, number, font));
        _emptyRows.Paint(
            graphics, new Rectangle(layout.NameWidth, top, layout.Cells.Width, height), layout.Scale, (row.IsSelected, colour, layout.FirstFrame % Step),
            own => DrawEmptyRow(own, layout, (row.IsSelected ? _selectedRows : _rows)[colour]));
    }

    /// <summary>What is left of the keys, at the top of its own picture.</summary>
    private void DrawName(Graphics graphics, in TimelineLayout layout, TimelineRow row, int number, Font font)
    {
        var (height, line) = (layout.RowHeight, layout.LineWidth);
        graphics.FillRectangle(_names[number % 2], 0, 0, layout.NameWidth, height);
        graphics.FillRectangle(_border, 0, height - line, layout.NameWidth, line);

        // A sign of its own instead of a letter: so it is as wide in every font, and in the middle.
        if (row.IsGroup)
        {
            var (half, middle) = (layout.Scaled(3), new Point(layout.MarkWidth / 2, (height - line) / 2));
            graphics.FillRectangle(Brushes.Black, middle.X - half, middle.Y - (line / 2), (2 * half) + line, line);
            if (!row.IsOpen)
            {
                graphics.FillRectangle(Brushes.Black, middle.X - (line / 2), middle.Y - half, line, (2 * half) + line);
            }
        }

        var place = layout.NameOf(number, row.IsMember) with { Y = 0 };
        TextRenderer.DrawText(graphics, row.Name, font, place, row.IsSelected ? SelectedName : Color.Black, NameText);
    }

    /// <summary>With thin lines through the middle of each frame, and blue ones through that of each fifth.</summary>
    private void DrawEmptyRow(Graphics graphics, in TimelineLayout layout, Brush colour)
    {
        var (width, height, line) = (layout.Cells.Width, layout.RowHeight, layout.LineWidth);
        graphics.FillRectangle(colour, 0, 0, width, height);
        graphics.FillRectangle(_border, 0, height - line, width, line);
        for (var frame = layout.FirstFrame; MiddleOf(layout, frame) - layout.NameWidth is var middle && middle < width; frame++)
        {
            graphics.FillRectangle(_line, middle, 0, line, height);
            if (frame % Step == 0)
            {
                graphics.FillRectangle(_fifth, middle, 0, line, height);
            }
        }
    }

    /// <summary>Where the line of a frame begins.</summary>
    private static int MiddleOf(in TimelineLayout layout, int frame) => layout.CellOf(layout.FirstRow, frame).Left + ((layout.FrameWidth - layout.LineWidth) / 2);

    /// <summary>The numbers of the frames, and the current one.</summary>
    private void PaintFrames(Graphics graphics, in TimelineScene scene, int frames, int rows, Font font)
    {
        var (layout, height) = (scene.Layout, rows * scene.Layout.RowHeight);
        if (scene.Frame >= layout.FirstFrame && scene.Frame < layout.FirstFrame + frames)
        {
            var cell = layout.CellOf(layout.FirstRow, scene.Frame);
            graphics.FillRectangle(_current, cell.Left, 0, cell.Width, layout.HeaderHeight);
            graphics.FillRectangle(_currentColumn, cell.Left, cell.Top, cell.Width, height);
            graphics.FillRectangle(_current, MiddleOf(layout, scene.Frame), cell.Top, layout.LineWidth, height);
        }

        // The numbers last, as they are wider than a frame. One begins to the left of what is to be seen.
        graphics.SetClip(new Rectangle(layout.NameWidth, 0, layout.Cells.Width, layout.HeaderHeight));
        for (var frame = Math.Max(layout.FirstFrame - 2, 0) / Step * Step; frame < layout.FirstFrame + frames + 2; frame += Step)
        {
            var cell = layout.CellOf(layout.FirstRow, frame);
            TextRenderer.DrawText(graphics, frame.ToString(CultureInfo.InvariantCulture), font, new Rectangle(cell.Left, 0, cell.Width, layout.HeaderHeight), Color.Black, NumberText);
        }

        graphics.ResetClip();
    }
}
