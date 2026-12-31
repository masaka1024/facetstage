using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>Text that can only be read, of any length. When there is more than has room, that can be seen: it has a scroll bar then, and only then.</summary>
internal sealed class ReadingBox : TextBox
{
    public ReadingBox()
    {
        (Multiline, ReadOnly, BackColor) = (true, true, SystemColors.Window);
    }

    /// <summary>Begins with the first line.</summary>
    public void Show(string text)
    {
        Text = text.ReplaceLineEndings();
        Select(0, 0);
        ShowBar();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ShowBar();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ShowBar();
    }

    /// <summary>With the usual look Windows 11 leaves the bar of such a box empty until something was scrolled, so nobody would see that there is more.</summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = SetWindowTheme(Handle, "Explorer", null);
    }

    private void ShowBar()
    {
        // As with a bar, which makes it narrower. Its own size would change with the bar.
        var room = new Size(Width - (2 * SystemInformation.Border3DSize.Width) - SystemInformation.VerticalScrollBarWidth, 0);
        var needs = TextRenderer.MeasureText(Text, Font, room, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
        ScrollBars = needs > Height - (2 * SystemInformation.Border3DSize.Height) ? ScrollBars.Vertical : ScrollBars.None;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetWindowTheme(nint window, string application, string? parts);
}
