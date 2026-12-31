using System.Collections.Concurrent;

namespace FacetStage.Viewer;

/// <summary>One for each scaling, for all windows and never let go of: Windows Forms keeps what it has drawn with, so new ones would pile up.</summary>
internal static class WindowFonts
{
    private static readonly ConcurrentDictionary<float, Font> Fonts = new();

    /// <summary>In pixels and not in points, whose size on the screen would depend on where the program was started.</summary>
    /// <param name="scale">1 for a screen without scaling.</param>
    public static Font For(float scale) =>
        Fonts.GetOrAdd(scale, _ => new Font((SystemFonts.MessageBoxFont ?? Control.DefaultFont).FontFamily, 12 * scale, GraphicsUnit.Pixel));

    /// <summary>The height of a line. A letter of the user's language is taller than a digit.</summary>
    public static int LineOf(Font font) => TextRenderer.MeasureText(Texts.SoundName, font).Height;
}
