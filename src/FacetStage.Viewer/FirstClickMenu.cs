namespace FacetStage.Viewer;

/// <summary>
/// The menus of all windows. The first click counts also when another window is in front, as with the menus of Windows itself and so in MMD: Windows Forms would only bring the window to the front and
/// throw the click away.
/// </summary>
internal class FirstClickMenu : MenuStrip
{
    protected override void WndProc(ref Message m)
    {
        const int mouseActivate = 0x21, activate = 1, activateAndEat = 2;
        base.WndProc(ref m);
        if (m.Msg == mouseActivate && m.Result == activateAndEat)
        {
            m.Result = activate;
        }
    }
}
