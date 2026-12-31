namespace FacetStage.Viewer;

/// <summary>
/// The one place that sees to it that what is half typed counts before the mouse does anything: every press of a button and turn of the wheel in the window comes by here before the control
/// gets it, whichever of the windows of the project that is. So the number is for the bone and the frame at which it was typed, whatever that control does with them. When the box loses the focus it is too late for that, and some controls
/// never take it.
/// </summary>
/// <param name="windows">The main one, and those that the picture can be in.</param>
internal sealed class TypedFirst(Func<IEnumerable<Form>> windows) : IMessageFilter
{
    private const int LeftDown = 0x201, RightDown = 0x204, MiddleDown = 0x207, OtherDown = 0x20B;

    /// <summary>On scroll bars and the edges of the window.</summary>
    private const int EdgeLeftDown = 0xA1, EdgeRightDown = 0xA4, EdgeMiddleDown = 0xA7;

    /// <returns>Never that nobody else shall get it.</returns>
    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg is LeftDown or RightDown or MiddleDown or OtherDown or EdgeLeftDown or EdgeRightDown or EdgeMiddleDown or WheelTurn.Turned or WheelTurn.TurnedSideways
            && Control.FromChildHandle(m.HWnd) is { } control && control.FindForm() is { } own && windows().Contains(own))
        {
            // What the mouse does in the box itself is part of the typing.
            foreach (var window in windows())
            {
                if (KeyInput.FocusedIn(window) is { } box && control != box && !box.Contains(control))
                {
                    KeyInput.Confirm(box);
                }
            }
        }

        return false;
    }
}
