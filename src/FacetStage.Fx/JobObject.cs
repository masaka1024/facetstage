using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FacetStage.Fx;

/// <summary>
/// A Windows job object: a limit for the memory of a process, and its end together with this program, however this
/// program ends, because then Windows closes the last handle of the job. That is when its last thread has ended, on a busy
/// PC some seconds after it was killed.
/// </summary>
internal sealed partial class JobObject : IDisposable
{
    private const int ExtendedLimits = 9;
    private const uint LimitProcessMemory = 0x100;
    private const uint DieOnUnhandledException = 0x400;
    private const uint KillOnJobClose = 0x2000;

    private readonly SafeFileHandle _handle;

    /// <param name="memory">The most bytes a process of the job may use.</param>
    /// <exception cref="Win32Exception">Windows makes no job.</exception>
    public JobObject(long memory)
    {
        _handle = CreateJobObject(0, 0);
        var limits = new Limits { Flags = LimitProcessMemory | DieOnUnhandledException | KillOnJobClose, ProcessMemory = checked((nuint)memory) };
        if (_handle.IsInvalid || !SetInformationJobObject(_handle, ExtendedLimits, limits, Marshal.SizeOf<Limits>()))
        {
            throw Failed(_handle);
        }
    }

    /// <summary>The most memory a process of the job has used so far.</summary>
    public long PeakMemory =>
        QueryInformationJobObject(_handle, ExtendedLimits, out var limits, Marshal.SizeOf<Limits>(), 0) ? (long)limits.PeakProcessMemory : 0;

    /// <summary>Does nothing when the process has ended already.</summary>
    /// <exception cref="Win32Exception">The process cannot be put into the job.</exception>
    public void Add(Process process)
    {
        if (!AssignProcessToJobObject(_handle, process.SafeHandle))
        {
            var error = new Win32Exception();
            if (!process.HasExited)
            {
                throw error;
            }
        }
    }

    /// <summary>Ends the processes of the job. May come from any thread at any time.</summary>
    public void Kill()
    {
        try
        {
            TerminateJobObject(_handle, 1);
        }
        catch (ObjectDisposedException)
        {
            // They have ended with the job.
        }
    }

    public void Dispose() => _handle.Dispose();

    private static Win32Exception Failed(SafeFileHandle handle)
    {
        var error = new Win32Exception();
        handle.Dispose();
        return error;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static partial SafeFileHandle CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeFileHandle job, int kind, in Limits limits, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryInformationJobObject(SafeFileHandle job, int kind, out Limits limits, int size, nint returned);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint code);

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinWorkingSet;
        public nuint MaxWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong Reads;
        public ulong Writes;
        public ulong Others;
        public ulong ReadBytes;
        public ulong WrittenBytes;
        public ulong OtherBytes;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }
}
