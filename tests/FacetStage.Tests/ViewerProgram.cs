using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace FacetStage.Tests;

/// <summary>FacetStage.Viewer.exe, run as the user does.</summary>
internal static class ViewerProgram
{
    public static string File { get; } = Path.Combine(AppContext.BaseDirectory, "FacetStage.Viewer.exe");

    /// <summary>Anything longer is a fault, for example a window that nobody closes.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    public static (int Code, string Text) Run(params string[] args) => Run(null, args);

    /// <summary>As if somebody minimised its window as soon as it is there.</summary>
    public static (int Code, string Text) RunMinimised(params string[] args) => Run(null, args, isMinimised: true);

    /// <summary>Starts it with a minimised window, which .NET can only do in a way that takes the focus for a moment. See <see cref="StartupHook"/> for the rest.</summary>
    public static Process StartMinimised(params string[] args) => StartMinimised(File, args);

    /// <summary>
    /// Runs it to its end on a desktop of its own, which is never shown: its windows are open and not minimised, but nobody sees them, and there is no focus to take. What it prints
    /// is lost.
    /// </summary>
    public static int RunUnseen(params string[] args) => RunUnseen(File, args);

    /// <summary>The same for another program.</summary>
    public static int RunUnseen(string file, string[] args, Dictionary<string, string>? variables = null) => Unseen(file, args, variables, process =>
    {
        if (!process.WaitForExit(Patience))
        {
            process.Kill();
            Assert.Fail($"The program did not end: {string.Join(' ', args)}");
        }

        return process.ExitCode;
    });

    /// <summary>Starts a program on a desktop that is never shown, and stops it when enough of it was seen.</summary>
    public static T WatchUnseen<T>(string file, string[] args, Dictionary<string, string> variables, Func<Process, T> watch) => Unseen(file, args, variables, process =>
    {
        try
        {
            return watch(process);
        }
        finally
        {
            process.Kill();
            process.WaitForExit(Patience);
        }
    });

    private static T Unseen<T>(string file, string[] args, Dictionary<string, string>? variables, Func<Process, T> use)
    {
        const uint all = 0x01FF;
        var name = $"FacetStage-{Guid.NewGuid():N}";
        var desktop = CreateDesktopW(name, 0, 0, 0, all, 0);
        Assert.NotEqual(0, desktop);
        try
        {
            using var process = Start(file, args, variables, name);
            return use(process);
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    /// <summary>The same as <see cref="StartMinimised(string[])"/> for another program.</summary>
    public static Process StartMinimised(string file, string[] args, Dictionary<string, string>? variables = null) => Start(file, args, variables, null);

    /// <param name="desktop">Null for that of the user; there it starts minimised.</param>
    private static Process Start(string file, string[] args, Dictionary<string, string>? variables, string? desktop)
    {
        const int useShowWindow = 1, minimisedWithoutActivating = 7, noConsole = 0x08000000, unicodeEnvironment = 0x400;
        var start = new StartupInfo
        {
            Size = Marshal.SizeOf<StartupInfo>(), Flags = desktop is null ? useShowWindow : 0, ShowWindow = minimisedWithoutActivating, Desktop = Marshal.StringToHGlobalUni(desktop),
        };
        var line = new StringBuilder(string.Join(' ', args.Prepend(file).Select(arg => $"\"{arg}\"")));
        var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(item => (string)item.Key, item => (string?)item.Value, StringComparer.OrdinalIgnoreCase);
        environment[StartupHook.Variable] = typeof(StartupHook).Assembly.Location;
        foreach (var (name, value) in variables ?? [])
        {
            environment[name] = value;
        }

        var block = string.Concat(environment.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Select(item => $"{item.Key}={item.Value}\0")) + "\0";
        Assert.True(CreateProcessW(null, line, 0, 0, false, noConsole | unicodeEnvironment, block, null, ref start, out var started));
        try
        {
            // Asked for now, so that the exit code can be read later.
            var process = Process.GetProcessById(started.ProcessId);
            _ = process.SafeHandle;
            return process;
        }
        finally
        {
            CloseHandle(started.Thread);
            CloseHandle(started.Process);
            Marshal.FreeHGlobal(start.Desktop);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharactersX, CharactersY, Fill, Flags;
        public short ShowWindow, ReservedSize;
        public nint Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Started
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? file, StringBuilder line, nint processSecurity, nint threadSecurity, bool inherits, int flags, string environment, string? folder, ref StartupInfo start, out Started started);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, int flags, uint access, nint security);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    /// <param name="memory">The most bytes .NET may use, or null for no limit.</param>
    public static (int Code, string Text) Run(long? memory, string[] args, bool isMinimised = false)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage) ?? Encoding.UTF8;
        var start = new ProcessStartInfo(File, args)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = encoding, StandardErrorEncoding = encoding, CreateNoWindow = true,
        };
        if (args is ["show" or "play", ..])
        {
            start.Environment[StartupHook.Variable] = typeof(StartupHook).Assembly.Location;
        }

        if (memory is not null)
        {
            start.Environment["DOTNET_GCHeapHardLimit"] = memory.Value.ToString("X");
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEndAsync();
        if (isMinimised)
        {
            Assert.True(SpinWait.SpinUntil(() => process.HasExited || WindowReport.Minimise(process.Id), Patience), "The program did not open a window.");
        }

        if (!process.WaitForExit(Patience))
        {
            var state = WindowReport.Of(process.Id);
            process.Kill();
            Assert.Fail($"The program did not end: {string.Join(' ', args)}{Environment.NewLine}{state}");
        }

        Assert.Equal("", error.Result);
        return (process.ExitCode, text.Result);
    }
}
