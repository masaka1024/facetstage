using System.Globalization;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>A film as PNG files with numbers. Every one of them is whole as soon as it is there.</summary>
/// <param name="folder">Must be there. Files with the same names are written over, each when the new one is complete.</param>
/// <param name="name">What stands before the numbers.</param>
public sealed class PngFilm(string folder, string name, int width, int height) : IFilmWriter
{
    private int _count;

    /// <param name="number">From 1 on.</param>
    public static string FileName(string name, int number) => string.Create(CultureInfo.InvariantCulture, $"{name}_{number:D6}.png");

    public void Add(ReadOnlySpan<byte> bgra)
    {
        var pixels = new byte[checked(width * height * 4)];
        if (bgra.Length != pixels.Length)
        {
            throw new ArgumentException($"{bgra.Length} bytes instead of {pixels.Length}.", nameof(bgra));
        }

        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (bgra[i + 2], bgra[i + 1], bgra[i], bgra[i + 3]);
        }

        var path = Path.Combine(folder, FileName(name, _count + 1));
        var place = File.Exists(path) ? Path.Combine(folder, $"facetstage-{Path.GetRandomFileName()}.tmp") : path;
        try
        {
            PngWriter.Save(place, new Image(width, height, pixels));
            if (place != path)
            {
                Exchange(place, path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The disk is full. A part of a picture is of no use to anybody, but the one that was there is.
            File.Delete(place);
            throw;
        }

        _count++;
    }

    /// <summary>A virus scanner or a small window of Explorer can hold the picture that was there for a moment.</summary>
    private static void Exchange(string place, string path)
    {
        const int tries = 5, pause = 100;
        for (var left = tries - 1; ; left--)
        {
            try
            {
                File.Move(place, path, overwrite: true);
                return;
            }
            catch (Exception error) when (left > 0 && error is IOException or UnauthorizedAccessException && File.Exists(place) && File.Exists(path))
            {
                Thread.Sleep(pause);
            }
        }
    }

    public void Finish()
    {
    }

    public void Dispose()
    {
    }
}
