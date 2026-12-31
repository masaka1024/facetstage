using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>Windows gives the wheel to what lies below the mouse. A list or slider would change by it although the user only wants to scroll by, so it has to be chosen first.</summary>
internal static partial class WheelTurn
{
    public const int Turned = 0x20A, TurnedSideways = 0x20E;

    /// <summary>For a control that changes by the wheel, before it gets the message. What it does not take goes on to what it stands on, which may scroll.</summary>
    /// <returns>Whether the control shall do nothing.</returns>
    public static bool PassesBy(Control control, in Message m)
    {
        if (m.Msg != Turned || control.FindForm() is not { } form || KeyInput.FocusedIn(form) == control)
        {
            return false;
        }

        if (control.Parent is { } parent)
        {
            SendMessageW(parent.Handle, m.Msg, m.WParam, m.LParam);
        }

        return true;
    }

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SendMessageW(nint window, int message, nint w, nint l);
}
