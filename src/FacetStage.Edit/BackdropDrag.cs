using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>
/// A drag that moves what is behind the scene or changes its size: gets each movement of the mouse, in whole pixels of a screen without scaling, as MMD counts them. The amounts are those of the recording backdrop_mouse. They are
/// added, whatever size there is, and have no limits: the size goes on below 0.
/// <para>
/// MMD cuts off what is less than a whole one with each movement, and so does this, as else the numbers would not be those of the recording. But of a movement of one or two pixels it is kept for the next one: with a slow hand
/// more would be lost than is left, and as the width loses another part than the height, what grows would drift to one side. All movements that were recorded of MMD are of three pixels or more, so this contradicts none. The same
/// goes for a longer movement of which nothing at all would be left, in a small window.
/// </para>
/// </summary>
/// <param name="start">When the button was pressed.</param>
/// <param name="picture">The size of the pictures in the file.</param>
/// <param name="viewWidth">Of the picture in the window, in the same pixels as the mouse. For a film it does not matter.</param>
public sealed class BackdropDrag(PmmBackground start, bool isFilm, (int Width, int Height) picture, int viewWidth)
{
    /// <summary>What a pixel makes the size larger, and moves a film.</summary>
    private const double SizePerPixel = 0.01, FilmPerPixel = 5;

    /// <summary>Up to so many pixels nothing of a movement is lost.</summary>
    private const int Slow = 2;

    private readonly double _sizePerPixel = isFilm ? SizePerPixel : SizePerPixel * (viewWidth * 3 / 1024.0) * (320.0 / picture.Width);
    private readonly double _placePerPixel = isFilm ? FilmPerPixel : viewWidth * 3 / 640.0;

    private int _x = start.X, _y = start.Y;
    private float _size = start.Size;
    private double _restX, _restY;
    private long _resized, _right, _down;

    /// <summary>Upwards it becomes larger, around its middle.</summary>
    public void Resize(int down)
    {
        var more = -down * _sizePerPixel;
        _resized += down;
        _size += (float)more;
        var isSlow = Math.Abs((long)down) <= Slow;
        Add(ref _x, ref _restX, -picture.Width * more / 2, isSlow);
        Add(ref _y, ref _restY, -picture.Height * more / 2, isSlow);
        StartAnew();
    }

    public void Move(int right, int down)
    {
        (_right, _down) = (_right + right, _down + down);
        var isSlow = Math.Max(Math.Abs((long)right), Math.Abs((long)down)) <= Slow;
        Add(ref _x, ref _restX, right * _placePerPixel, isSlow);
        Add(ref _y, ref _restY, down * _placePerPixel, isSlow);
        StartAnew();
    }

    /// <summary>The project of the beginning with all movements until now. Where the mouse is back at its beginning that is just this project.</summary>
    public PmmDocument Change(PmmDocument document) => IsAtTheBeginning ? document : BackdropEdits.Place(document, isFilm, _x, _y, _size);

    private bool IsAtTheBeginning => (_resized, _right, _down) == (0, 0, 0);

    /// <summary>Back at the beginning all is as it was there, whatever was cut off on the way. Else the next pixel would bring that back.</summary>
    private void StartAnew()
    {
        if (IsAtTheBeginning)
        {
            (_x, _y, _size, _restX, _restY) = (start.X, start.Y, start.Size, 0, 0);
        }
    }

    private static void Add(ref int place, ref double rest, double amount, bool isSlow)
    {
        var whole = Math.Truncate(amount);
        if (isSlow || whole == 0)
        {
            whole = Math.Truncate(rest += amount);
            rest -= whole;
        }

        place = (int)Math.Clamp(place + whole, int.MinValue, int.MaxValue);
    }
}
