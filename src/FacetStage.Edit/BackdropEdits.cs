using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Edit;

/// <summary>
/// The film and the still picture behind the scene. Of each there is one or none. Their places are counted in pixels of an output that is 1280 wide, whatever size it has. What a drag of the mouse makes of
/// them is in <see cref="BackdropDrag"/>.
/// </summary>
public static class BackdropEdits
{
    private const int UsualWidth = 1280;

    /// <summary>
    /// In place of the one that is there, and shown. As wide as the output, as in the recording backdrop, and in the middle of its height. That is not MMD's: it takes the middle of the view in its window, which in the output
    /// is another place. The same file again gets new numbers too. ASSUMED: whether the other one is shown stays as it is.
    /// </summary>
    /// <param name="file">Full path. Who calls has seen that it can be opened.</param>
    /// <param name="width">Of the pictures in the file, in pixels.</param>
    /// <exception cref="EditException">A PMM cannot hold the name, or nothing can be done with such a size.</exception>
    public static PmmDocument Load(PmmDocument document, bool isFilm, string file, int width, int height)
    {
        ModelEdits.CheckFile(file);
        if (width is < 1 or > Project.LargestSize || height is < 1 or > Project.LargestSize)
        {
            throw new EditException(Speech.Say($"「{Path.GetFileName(file)}」の大きさは{width}×{height}です。背景に使えるのは、幅も高さも1から{Project.LargestSize}までです。読み込みませんでした。", $"\"{Path.GetFileName(file)}\" has the size {width}×{height}. For the background the width and the height must be from 1 to {Project.LargestSize}. It was not loaded."));
        }

        // Half of 1280 x output height / output width - height x size, in whole numbers up to the last step.
        var (outputWidth, outputHeight) = Project.SizeOf(document.View) ?? (UsualWidth, UsualWidth * 9 / 16);
        var y = UsualWidth / 2 * (((long)outputHeight * width) - ((long)height * outputWidth)) / ((long)outputWidth * width);
        return With(document, isFilm, new PmmBackground(file, 0, (int)y, (float)UsualWidth / width, true));
    }

    /// <summary>Where there is none nothing changes.</summary>
    public static PmmDocument Show(PmmDocument document, bool isFilm, bool isShown) => With(document, isFilm, Of(document, isFilm) with { IsShown = isShown });

    /// <inheritdoc cref="Show"/>
    /// <param name="size">So many pixels of the 1280 for one of the file. As in MMD it can be 0 and less.</param>
    /// <exception cref="EditException">The size is no number.</exception>
    public static PmmDocument Place(PmmDocument document, bool isFilm, int x, int y, float size) => float.IsFinite(size)
        ? With(document, isFilm, Of(document, isFilm) with { X = x, Y = y, Size = size })
        : throw new EditException(Speech.Say("背景の大きさに、数でない値は使えません。変えませんでした。", "The size of the background must be a number. Nothing was changed."));

    public static PmmBackground Of(PmmDocument document, bool isFilm) => isFilm ? document.Settings.Film : document.Settings.Picture;

    private static PmmDocument With(PmmDocument document, bool isFilm, PmmBackground background)
    {
        if (background.File.Text.Length == 0 || background == Of(document, isFilm))
        {
            return document;
        }

        var settings = document.Settings;
        return document with { Settings = isFilm ? settings with { Film = background } : settings with { Picture = background } };
    }
}
