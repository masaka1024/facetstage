namespace FacetStage.Viewer;

/// <summary>Buttons of one size in rows, as MMD's panels have them.</summary>
internal static class PanelGrid
{
    public static void Place(IReadOnlyList<Control> buttons, int columns, int width, int gap, int high)
    {
        for (var i = 0; i < buttons.Count; i++)
        {
            var (left, right) = (Edge(i % columns), Edge((i % columns) + 1));
            buttons[i].Bounds = new Rectangle(left, gap + (i / columns * (high + gap)), Math.Max(right - left - gap, 0), high);
        }

        // Counted from the left each time, so that nothing is left over at the right.
        int Edge(int column) => gap + ((width - gap) * column / columns);
    }

    /// <summary>Buttons side by side over the whole width. What is left over beside the texts is shared, as some need much more room than others.</summary>
    /// <returns>Where the next row can begin.</returns>
    public static int Row(IReadOnlyList<Control> buttons, int width, int gap, int top, int high)
    {
        var needed = buttons.Select(button => TextRenderer.MeasureText(button.Text, button.Font).Width).ToArray();
        var (left, spare) = (gap, width - gap - (buttons.Count * gap) - needed.Sum());
        for (var i = 0; i < buttons.Count; i++)
        {
            var wide = Math.Max(needed[i] + (spare / buttons.Count) + (i < spare % buttons.Count ? 1 : 0), 0);
            buttons[i].Bounds = new Rectangle(left, top, wide, high);
            left += wide + gap;
        }

        return top + high + gap;
    }

    public static int Bottom(IEnumerable<Control> buttons) => buttons.Max(button => button.Bottom);
}
