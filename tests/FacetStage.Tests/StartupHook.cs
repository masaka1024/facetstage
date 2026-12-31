using System.Diagnostics;
using System.Runtime.InteropServices;
using FacetStage.Tests;

/// <summary>
/// Runs in the program that a test starts, before its Main and on the same thread, as .NET does with every assembly named in DOTNET_STARTUP_HOOKS. So its windows never get the
/// focus either, and the program itself knows nothing of tests. .NET wants this name, without a namespace. Nothing of xunit can be used here: the program does not find it.
/// </summary>
internal static class StartupHook
{
    public const string Variable = "DOTNET_STARTUP_HOOKS";

    /// <summary>When it is set a thread of the program throws as soon as the window is there.</summary>
    public const string ThrowVariable = "FACETSTAGE_TEST_THROWS";

    public const string Thrown = "Thrown by a test";

    private static NoFocus? _noFocus;

    public static void Initialize()
    {
        _noFocus = new NoFocus(refusesBoxes: true);

        // Without settings the program speaks as Windows does, and the tests know only the Japanese window.
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ja-JP");

        // Not for the programs that it starts itself.
        Environment.SetEnvironmentVariable(Variable, null);
        if (Environment.GetEnvironmentVariable(ThrowVariable) is not null)
        {
            // Nothing of Windows about the crash shall come up or be reported.
            const uint withoutReport = 3;
            SetErrorMode(withoutReport);
            new Thread(Throw) { IsBackground = true }.Start();
        }
    }

    private static void Throw()
    {
        using var process = Process.GetCurrentProcess();
        while (process.MainWindowHandle == 0)
        {
            Thread.Sleep(50);
            process.Refresh();
        }

        throw new InvalidOperationException(Thrown);
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
