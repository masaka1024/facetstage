using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <summary>While it lives the PC does not go to sleep by itself; the screen may. Dispose it on the thread that has made it.</summary>
internal sealed partial class KeepAwake : IDisposable
{
    private const uint Continuous = 0x80000000, SystemRequired = 1;

    // When Windows says no there is nothing to do: the film is written all the same.
    public KeepAwake() => _ = SetThreadExecutionState(Continuous | SystemRequired);

    public void Dispose() => _ = SetThreadExecutionState(Continuous);

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SetThreadExecutionState(uint state);
}
