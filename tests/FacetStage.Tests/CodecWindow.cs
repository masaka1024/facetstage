using System.Runtime.InteropServices;
using System.Text;

namespace FacetStage.Tests;

/// <summary>The window of a codec for its settings, on a desktop of its own that is never shown, and somebody who uses it there.</summary>
internal static class CodecWindow
{
    public const int Ok = 1, Cancel = 2;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private delegate bool Visit(nint window, nint parameter);

    /// <param name="ask">Opens the window, and returns when it is closed.</param>
    /// <param name="steps">How many steps its one slider goes to the left.</param>
    /// <param name="button">Then this is pressed.</param>
    public static T Use<T>(Func<T> ask, int steps, int button)
    {
        const uint all = 0x01FF;
        var desktop = CreateDesktopW($"FacetStage-{Guid.NewGuid():N}", 0, 0, 0, all, 0);
        Assert.NotEqual(0, desktop);
        try
        {
            // A thread that has a window cannot change its desktop, and one with COM of its own (STA) has one. A window of a thread that could not must not open.
            var asking = new Task<T>(() => SetThreadDesktop(desktop) ? ask() : throw new InvalidOperationException("No desktop."), TaskCreationOptions.LongRunning);
            asking.Start();
            var isUsed = false;
            Assert.True(SpinWait.SpinUntil(() => asking.IsCompleted || (!isUsed && (isUsed = Press(desktop, steps, button))), Patience), "The codec has not opened its window.");
            Assert.True(asking.Wait(Patience), "The window of the codec did not close.");
            Assert.True(isUsed);
            return asking.Result;
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    /// <returns>False when the window is not there yet.</returns>
    private static bool Press(nint desktop, int steps, int button)
    {
        const int command = 0x111, scroll = 0x114, lineLeft = 0;
        var window = Find(visit => EnumDesktopWindows(desktop, visit, 0), "#32770");
        var slider = window == 0 ? 0 : Find(visit => EnumChildWindows(window, visit, 0), "ScrollBar");
        if (slider == 0 || !IsWindowVisible(window))
        {
            return false;
        }

        for (var i = 0; i < steps; i++)
        {
            SendMessage(window, scroll, lineLeft, slider);
        }

        return PostMessageW(window, command, button, 0);
    }

    private static nint Find(Action<Visit> all, string kind)
    {
        nint found = 0;
        all((window, _) =>
        {
            var name = new StringBuilder(20);
            _ = GetClassNameW(window, name, name.Capacity);
            found = name.ToString() == kind ? window : found;
            return found == 0;
        });
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, int flags, uint access, nint security);

    [DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(nint desktop);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    [DllImport("user32.dll")]
    private static extern bool EnumDesktopWindows(nint desktop, Visit visit, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint window, Visit visit, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int size);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);
}
