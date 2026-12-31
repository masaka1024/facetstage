using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>Which pictures of a project a film has.</summary>
/// <param name="First">Frame of the project.</param>
/// <param name="Last">The film goes on up to where the next frame begins.</param>
/// <param name="PerSecond">Pictures.</param>
/// <param name="HasSound">The sound of the project comes with it, cut to the time of the pictures.</param>
/// <param name="HasAlpha">Off, everything is opaque; the colours are the same.</param>
internal sealed record FilmPlan(int First, int Last, int PerSecond, int Width, int Height, bool HasSound, bool HasAlpha)
{
    public const int MostPerSecond = 240, LargestSide = 16384, UsualPerSecond = 30;

    /// <summary>What the PMM asks for.</summary>
    public static FilmPlan Of(Project project)
    {
        var range = PlayRange.Of(project);
        return new FilmPlan((int)range.First, (int)range.Last, UsualPerSecond, project.Width, project.Height, project.Sound is not null, HasAlpha: true);
    }

    /// <summary>As many as MMD writes.</summary>
    public int Count => (int)((((Last - First + 1L) * PerSecond) + FrameTime.PerSecond - 1) / FrameTime.PerSecond);

    /// <summary>Seconds of the project before the first picture.</summary>
    public double StartsAt => First / (double)FrameTime.PerSecond;

    /// <summary>Bytes of a picture without compression.</summary>
    public long PictureSize => (long)Width * Height * 4;

    /// <summary>For the user: why there can be no such film; null when there can.</summary>
    public string? Problem =>
        First < 0 || Last > ProjectFile.LargestFrame ? Texts.FilmFramesOutside(ProjectFile.LargestFrame)
        : First > Last ? Texts.FilmEndsBeforeItBegins
        : PerSecond is < 1 or > MostPerSecond ? Texts.FilmHasBadRate(MostPerSecond)
        : Width is < 1 or > LargestSide || Height is < 1 or > LargestSide ? Texts.FilmHasBadSize(LargestSide) : null;

    /// <param name="picture">From 0 on.</param>
    public double FrameOf(int picture) => First + (picture * (double)FrameTime.PerSecond / PerSecond);

    /// <summary>For <see cref="FilmExporter.Run"/>: an AVI file.</summary>
    /// <param name="codec">Null for no compression.</param>
    public Func<string, IFilmWriter> OpenAvi(Project project, CodecChoice? codec) =>
        path => new AviFilm(new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read), Width, Height, PerSecond, Count, HasSound ? project.Sound : null, StartsAt, codec);

    /// <summary>The same for an MP4 file.</summary>
    public Func<string, IFilmWriter> OpenMp4(Project project, Mp4Quality quality) => path => new Mp4Film(path, Width, Height, PerSecond, HasSound ? project.Sound : null, First, quality);

    /// <summary>The same for numbered pictures, which have the name of the project.</summary>
    public Func<string, IFilmWriter> OpenPictures(Project project) => folder => new PngFilm(folder, NameOf(project), Width, Height);

    /// <summary>What stands before the numbers of pictures.</summary>
    public static string NameOf(Project project) => Path.GetFileNameWithoutExtension(project.File);
}
