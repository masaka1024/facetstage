namespace FacetStage.Film;

/// <summary>Takes the pictures of a film in their order. Use it on the thread that has made it.</summary>
public interface IFilmWriter : IDisposable
{
    /// <summary>The next picture: the top row first, 4 bytes for each pixel, which are blue, green, red and opacity.</summary>
    void Add(ReadOnlySpan<byte> bgra);

    /// <summary>Makes whole files of what is there, also when fewer pictures have come than were planned. Without it, disposing leaves something that perhaps nobody can read.</summary>
    void Finish();
}
