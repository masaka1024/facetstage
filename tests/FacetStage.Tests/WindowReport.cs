using System.Runtime.InteropServices;
using System.Text;

namespace FacetStage.Tests;

/// <summary>Says in what state the windows of a program are when a test waits for them in vain. Asks Windows only, so it also works when the program does not answer.</summary>
internal static class WindowReport
{
    private delegate bool Visit(nint window, nint parameter);

    /// <param name="process">All its windows at the top level, except those that nobody sees.</param>
    public static string Of(int process)
    {
        var windows = Find(process);
        return windows.Count == 0 ? "It shows no window." : string.Join(Environment.NewLine, windows.Select(Describe));
    }

    /// <summary>Whether pictures are still being drawn.</summary>
    /// <param name="shown">How many there were so far.</param>
    public static string Pictures(Func<long> shown)
    {
        var before = shown();
        Thread.Sleep(1000);
        return $"{before} pictures, a second later {shown()}";
    }

    /// <summary>Minimises the windows of a program without giving the focus to another one.</summary>
    /// <returns>Whether it has one.</returns>
    public static bool Minimise(int process)
    {
        const int withoutActivating = 7;
        var windows = Find(process);
        windows.ForEach(window => ShowWindow(window, withoutActivating));
        return windows.Count > 0;
    }

    /// <summary>Closes the message boxes of a program. True when there was one.</summary>
    public static bool CloseBoxes(int process)
    {
        const int close = 0x10;
        var boxes = Find(process).Where(IsBox).ToArray();
        return boxes.Any(box => PostMessageW(box, close, 0, 0));

        static bool IsBox(nint window)
        {
            var name = new StringBuilder(10);
            _ = GetClassNameW(window, name, name.Capacity);
            return name.ToString() == "#32770";
        }
    }

    /// <summary>What stands in the windows of a program and in their parts.</summary>
    public static string[] Texts(int process)
    {
        var result = new List<string>();
        foreach (var window in Find(process))
        {
            Add(window, 0);
            EnumChildWindows(window, Add, 0);
        }

        return [.. result];

        bool Add(nint window, nint parameter)
        {
            const int getText = 0xD, unlessHung = 2, patience = 1000;
            var text = new StringBuilder(2000);
            if (SendMessageTimeoutW(window, getText, text.Capacity, text, unlessHung, patience, out _) != 0)
            {
                result.Add(text.ToString());
            }

            return true;
        }
    }

    private static List<nint> Find(int process)
    {
        var result = new List<nint>();
        EnumWindows((window, parameter) =>
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner == process && IsWindowVisible(window))
            {
                result.Add(window);
            }

            return true;
        }, 0);
        return result;
    }

    private static string Describe(nint window)
    {
        var title = new StringBuilder(200);
        _ = GetWindowTextW(window, title, title.Capacity);
        _ = GetWindowRect(window, out var place);
        return $"Window \"{title}\": {(IsIconic(window) ? "minimised" : "not minimised")}, {(GetForegroundWindow() == window ? "has the focus" : "without the focus")}, "
            + $"{(IsHungAppWindow(window) ? "does not answer" : "answers")}, at {place.Left}, {place.Top} to {place.Right}, {place.Bottom}.";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(Visit visit, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint window, int message, nint w, nint l);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint window, Visit visit, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(nint window, int message, nint size, StringBuilder text, int flags, int milliseconds, out nint result);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Place place);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, StringBuilder text, int size);
}
