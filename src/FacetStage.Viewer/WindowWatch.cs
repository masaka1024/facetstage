using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>What Windows says about the window of a measurement and about this program. For any thread, and it leaves nothing for the garbage collector.</summary>
internal static partial class WindowWatch
{
    /// <summary>So many places of the picture are looked at in each direction.</summary>
    private const int Places = 5;

    /// <summary>How much of a picture another window hides, or the edge of the screen: 0 to 1. A minimised one is hidden as a whole.</summary>
    /// <param name="picture">The part of a window that shows it.</param>
    public static double Hidden(nint picture)
    {
        const uint root = 2;
        var window = GetAncestor(picture, root);
        if (window == 0 || IsIconic(window) || !GetWindowRect(picture, out var place))
        {
            return 1;
        }

        var seen = 0;
        for (var i = 0; i < Places * Places; i++)
        {
            var x = place.Left + (((place.Right - place.Left) * (2 * (i % Places) + 1)) / (2 * Places));
            var y = place.Top + (((place.Bottom - place.Top) * (2 * (i / Places) + 1)) / (2 * Places));

            // As one number: the point is given by value. Windows finds a window also where no screen is.
            var point = ((long)y << 32) | (uint)x;
            seen += MonitorFromPoint(point, 0) != 0 && GetAncestor(WindowFromPoint(point), root) == window ? 1 : 0;
        }

        return 1 - ((double)seen / (Places * Places));
    }

    /// <param name="picture">A window or a part of it.</param>
    public static bool IsMinimised(nint picture) => IsIconic(GetAncestor(picture, 2));

    /// <summary>How often the screen of a window shows a picture in a second, as its settings say; 0 when Windows does not tell.</summary>
    public static unsafe double RefreshRate(nint window)
    {
        // DEVMODEW, of which only two places count here.
        const int size = 220, sizeAt = 68, rateAt = 184, current = -1;
        var mode = stackalloc byte[size];
        new Span<byte>(mode, size).Clear();
        *(ushort*)(mode + sizeAt) = size;
        if (!EnumDisplaySettingsW(Screen.FromHandle(window).DeviceName, current, mode))
        {
            return 0;
        }

        // 0 and 1 stand for "as the device likes". 59 is 59.94, cut off.
        return *(uint*)(mode + rateAt) switch
        {
            <= 1 => 0,
            59 => 60000 / 1001.0,
            119 => 120000 / 1001.0,
            var rate => rate,
        };
    }

    /// <summary>Bytes that this program alone has. .NET can tell it too, but asks for all programs of the PC to do so.</summary>
    public static long PrivateBytes()
    {
        var counters = new Counters { Size = (uint)Marshal.SizeOf<Counters>() };
        const nint thisProcess = -1;
        return GetProcessMemoryInfo(thisProcess, ref counters, counters.Size) ? (long)counters.PrivateUsage : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Place
    {
        public int Left, Top, Right, Bottom;
    }

    /// <summary>PROCESS_MEMORY_COUNTERS_EX.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool, PageFile, PeakPageFile, PrivateUsage;
    }

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetAncestor(nint window, uint which);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint WindowFromPoint(long point);

    /// <returns>0 when there is no screen and <paramref name="otherwise"/> is 0.</returns>
    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint MonitorFromPoint(long point, uint otherwise);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out Place place);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplaySettingsW(string device, int mode, byte* result);

    [LibraryImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessMemoryInfo(nint process, ref Counters counters, uint size);
}
