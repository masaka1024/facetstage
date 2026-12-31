using System.Runtime.InteropServices;

namespace FacetStage.Tests;

/// <summary>The programs that this one has started itself; those of other test runs and of the user do not count.</summary>
internal static class ChildProcesses
{
    /// <param name="file">The name of the program, with .exe.</param>
    /// <param name="parent">Another program than this one.</param>
    public static int[] Of(string file, int? parent = null)
    {
        const uint processes = 2;
        var snapshot = CreateToolhelp32Snapshot(processes, 0);
        Assert.NotEqual(-1, snapshot);
        try
        {
            var result = new List<int>();
            var entry = new Entry { Size = Marshal.SizeOf<Entry>() };
            for (var isThere = Process32FirstW(snapshot, ref entry); isThere; isThere = Process32NextW(snapshot, ref entry))
            {
                if (entry.Parent == (parent ?? Environment.ProcessId) && entry.File.Equals(file, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(entry.Process);
                }
            }

            return [.. result];
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public int Size, Usage, Process;
        public nint Heap;
        public int Module, Threads, Parent, Priority, Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string File;
    }

    [DllImport("kernel32.dll")]
    private static extern nint CreateToolhelp32Snapshot(uint what, int process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(nint snapshot, ref Entry entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(nint snapshot, ref Entry entry);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
