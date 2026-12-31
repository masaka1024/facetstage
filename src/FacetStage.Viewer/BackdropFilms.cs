using FacetStage.Film;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>
/// The films behind a project, for its renderer. There is one at a time; it is closed when another one is wanted and with this object, and then its file is free. Used by the thread that draws.
/// </summary>
/// <param name="cancel">Nobody wants these pictures any more: see <see cref="FilmReader"/>.</param>
internal sealed class BackdropFilms(CancellationToken cancel = default) : IBackdropFilms, IDisposable
{
    private volatile FilmReader? _reader;

    /// <summary>Whether every picture is the right one, however long that takes: for all that is written into files, and while a project stands still. Else the last one stays until the next is there.</summary>
    public bool Waits { get; set; } = true;

    /// <summary>See <see cref="FilmReader.IsHurried"/>.</summary>
    public Func<bool>? IsHurried { get; init; }

    /// <summary>Set when a picture is perhaps not the right one because of <see cref="IsHurried"/>.</summary>
    public bool HasHurried { get; set; }

    /// <summary>For tests: called before a picture is decoded, by the thread that reads.</summary>
    internal Action<int>? Reading { get; init; }

    public FilmPicture At(string file, double seconds)
    {
        if (_reader is null || !_reader.File.Equals(file, StringComparison.OrdinalIgnoreCase))
        {
            LetGo();
            _reader = new FilmReader(file, cancel) { Reading = Reading, IsHurried = IsHurried };
        }

        var image = _reader.At(seconds, Waits, out var number);
        HasHurried |= _reader.HasHurried;
        return new FilmPicture(image, number, _reader.Problem);
    }

    public void LetGo()
    {
        _reader?.Dispose();
        _reader = null;
    }

    /// <summary>For any thread: <see cref="IsHurried"/> has changed.</summary>
    public void Wake() => _reader?.Wake();

    public void Dispose() => LetGo();
}
