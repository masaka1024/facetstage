using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>
/// The marks of the keys in the timeline as small pictures. To draw a smooth diamond takes far longer than to copy one, and there can be a thousand of them. All cells are equally large
/// and lie on whole pixels, so a copy is the same as a drawn one.
/// </summary>
internal sealed class KeyPictures : IDisposable
{
    /// <summary>Of the same mark side by side. Where a row is full of keys so many are copied at once.</summary>
    private const int InARow = 16;

    private static readonly Color Key = Color.FromArgb(255, 255, 240), SelectedKey = Color.FromArgb(255, 60, 48);

    /// <summary>In a closed group MMD shows them darker. ASSUMED for the selected one.</summary>
    private static readonly Color GroupKey = Color.FromArgb(142, 142, 104), SelectedGroupKey = Color.FromArgb(206, 84, 72);

    /// <summary>By <see cref="PlaceOf"/>; made when the first one of a kind is to be seen.</summary>
    private readonly Bitmap?[] _pictures = new Bitmap?[8];
    private (Size Cell, float Scale) _for;

    /// <summary>The marks of a row, from its first cell on.</summary>
    /// <param name="first">The place of the first one.</param>
    public void Paint(Graphics graphics, Rectangle first, float scale, ReadOnlySpan<KeyMarks> marks, bool isGroup)
    {
        if (_for != (first.Size, scale))
        {
            Clear();
            _for = (first.Size, scale);
        }

        for (var i = 0; i < marks.Length;)
        {
            var same = 1;
            while (i + same < marks.Length && marks[i + same] == marks[i] && same < InARow)
            {
                same++;
            }

            if (marks[i] != KeyMarks.None)
            {
                var place = new Rectangle(first.Left + (i * first.Width), first.Top, same * first.Width, first.Height);
                graphics.DrawImage(_pictures[PlaceOf(marks[i], isGroup)] ??= Draw(marks[i], isGroup), place, 0, 0, place.Width, place.Height, GraphicsUnit.Pixel);
            }

            i += same;
        }
    }

    public void Dispose() => Clear();

    // Where a group has both, the diamond says that not all of them are ×. ASSUMED.
    private static int PlaceOf(KeyMarks marks, bool isGroup) => (marks.HasFlag(KeyMarks.Diamond) ? 1 : 0) + (marks.HasFlag(KeyMarks.Selected) ? 2 : 0) + (isGroup ? 4 : 0);

    private void Clear()
    {
        foreach (var picture in _pictures)
        {
            picture?.Dispose();
        }

        Array.Clear(_pictures);
    }

    private Bitmap Draw(KeyMarks marks, bool isGroup)
    {
        var ((width, height), scale) = ((_for.Cell.Width, _for.Cell.Height), _for.Scale);
        var isSelected = marks.HasFlag(KeyMarks.Selected);
        var (y, half) = ((height - 1) / 2f, 5 * scale);
        var picture = new Bitmap(width * InARow, height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(picture);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(isGroup ? isSelected ? SelectedGroupKey : GroupKey : isSelected ? SelectedKey : Key);
        using var pen = new Pen(brush, 2 * scale);
        for (var i = 0; i < InARow; i++)
        {
            var x = (i * width) + (width / 2f);
            if (marks.HasFlag(KeyMarks.Diamond))
            {
                graphics.FillPolygon(brush, [new PointF(x, y - half), new PointF(x + half, y), new PointF(x, y + half), new PointF(x - half, y)]);
            }
            else
            {
                graphics.DrawLine(pen, x - half + scale, y - half + scale, x + half - scale, y + half - scale);
                graphics.DrawLine(pen, x - half + scale, y + half - scale, x + half - scale, y - half + scale);
            }
        }

        return picture;
    }
}
