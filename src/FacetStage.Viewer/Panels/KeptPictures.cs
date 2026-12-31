using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FacetStage.Viewer;

/// <summary>Parts of the timeline that take long to draw and are the same nearly every time: each is drawn once and copied from then on.</summary>
/// <typeparam name="TFor">What all of them depend on, besides their size. With another one all are made anew.</typeparam>
/// <typeparam name="TKind">What tells one from the other: everything that can be seen of it.</typeparam>
internal sealed class KeptPictures<TFor, TKind> : IDisposable where TFor : notnull where TKind : notnull
{
    /// <summary>More than are ever to be seen at once. A model can have many more rows, and those that are not to be seen need not all stay in memory.</summary>
    private const int Most = 256;

    private readonly Dictionary<TKind, Bitmap> _pictures = [];
    private (Size Size, TFor? For) _for;

    /// <param name="draw">Draws it at the upper left corner, and all of it.</param>
    public void Paint(Graphics graphics, Rectangle place, TFor all, TKind kind, Action<Graphics> draw)
    {
        if (_for.Size != place.Size || !EqualityComparer<TFor>.Default.Equals(_for.For, all))
        {
            Clear();
            _for = (place.Size, all);
        }

        if (!_pictures.TryGetValue(kind, out var picture))
        {
            if (_pictures.Count == Most)
            {
                Clear();
            }

            _pictures.Add(kind, picture = Draw(graphics, place.Size, draw));
        }

        // Over what is there, and in this format, it is by far the fastest.
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.DrawImage(picture, place, 0, 0, place.Width, place.Height, GraphicsUnit.Pixel);
        graphics.CompositingMode = CompositingMode.SourceOver;
    }

    public void Dispose() => Clear();

    /// <summary>First on a surface of Windows: straight on a bitmap its letters are smoothed against black, whatever is behind them.</summary>
    private static Bitmap Draw(Graphics like, Size size, Action<Graphics> draw)
    {
        using var surface = BufferedGraphicsManager.Current.Allocate(like, new Rectangle(default, size));
        draw(surface.Graphics);
        var picture = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(picture);
        surface.Render(graphics);
        return picture;
    }

    private void Clear()
    {
        foreach (var picture in _pictures.Values)
        {
            picture.Dispose();
        }

        _pictures.Clear();
    }
}
