using System.Runtime.InteropServices;

namespace FacetStage.Tests;

/// <summary>
/// While it lives no window of this thread gets the focus, whoever wants to give it: a slider takes it when it is clicked, and Windows hands it on when another program closes.
/// Whoever sits at the PC would lose it.
/// </summary>
internal sealed class NoFocus : IDisposable
{
    private const int BeforeChanges = 5, Creating = 3, Activating = 5, Focusing = 9;

    /// <summary>Kept, as Windows only knows its address.</summary>
    private readonly Hook _hook;
    private readonly nint _handle;

    /// <param name="refusesBoxes">Also no message box of Windows comes up, which would stand in front of everything and make a sound. Whoever wants one goes on as if it was closed.</param>
    public NoFocus(bool refusesBoxes = false)
    {
        _hook = (code, w, l) => code is Activating or Focusing || (refusesBoxes && code == Creating && IsBox(w)) ? 1 : CallNextHookEx(0, code, w, l);
        _handle = SetWindowsHookExW(BeforeChanges, _hook, 0, GetCurrentThreadId());
        if (_handle == 0)
        {
            throw new InvalidOperationException("Windows does not let the focus be refused.");
        }
    }

    private delegate nint Hook(int code, nint w, nint l);

    private static bool IsBox(nint window)
    {
        var name = new char[10];
        return new string(name, 0, GetClassNameW(window, name, name.Length)) == "#32770";
    }

    public void Dispose()
    {
        UnhookWindowsHookEx(_handle);

        // A field alone does not keep it: when nothing reads that any more, an optimized build lets it go, and Windows then calls what is no longer there.
        GC.KeepAlive(_hook);
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookExW(int kind, Hook hook, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint w, nint l);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, [Out] char[] name, int size);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
