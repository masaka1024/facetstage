using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FacetStage.Viewer;

/// <summary>
/// What Windows calls a file or a folder by itself, whatever way there is written: by another drive letter, a link, a second name or the short one. The file is opened neither for reading nor for writing,
/// so nobody else is kept from it, nor does it matter what others do with it.
/// </summary>
/// <param name="IsLong">The number of 128 bits, which not every disk has. One of each kind says nothing.</param>
internal readonly partial record struct FileIdentity(ulong Volume, ulong Low, ulong High, bool IsLong)
{
    private const int LongestPath = 32_768;

    /// <returns>Null when there is no such file, or Windows does not say.</returns>
    public static FileIdentity? Of(string path)
    {
        using var file = Open(path);
        if (file is null)
        {
            return null;
        }

        const int idInfo = 18;
        if (GetFileInformationByHandleEx(file, idInfo, out var id, Marshal.SizeOf<IdInfo>()) && (id.Low | id.High) != 0)
        {
            return new FileIdentity(id.Volume, id.Low, id.High, true);
        }

        // Some disks in the network give all their files the number 0.
        return GetFileInformationByHandle(file, out var info) && (info.IndexHigh | info.IndexLow) != 0 ? new FileIdentity(info.Volume, ((ulong)info.IndexHigh << 32) | info.IndexLow, 0, false) : null;
    }

    /// <summary>The name that the file has in its folder, also when it is given by its short one; null as above.</summary>
    public static string? NameOf(string path)
    {
        using var file = Open(path);
        var name = new char[LongestPath];
        return file is not null && GetFinalPathNameByHandleW(file, name, name.Length, 0) is > 0 and < LongestPath and var length ? Path.GetFileName(new string(name, 0, length)) : null;
    }

    private static SafeFileHandle? Open(string path)
    {
        const int shareAll = 7, openExisting = 3, alsoFolders = 0x02000000;

        // An effect can name anything, such as a device, which is no file.
        if (!Path.Exists(path))
        {
            return null;
        }

        var file = CreateFileW(path, 0, shareAll, 0, openExisting, alsoFolders, 0);
        if (!file.IsInvalid)
        {
            return file;
        }

        file.Dispose();
        return null;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFileW(string file, uint access, int share, nint security, int how, int flags, nint template);

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out IdInfo info, int size);

    [LibraryImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out Info info);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] name, int length, int flags);

    /// <summary>FILE_ID_INFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IdInfo
    {
        public ulong Volume, Low, High;
    }

    /// <summary>BY_HANDLE_FILE_INFORMATION, in parts of 32 bits as Windows has it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint Attributes, CreatedLow, CreatedHigh, ReadLow, ReadHigh, WrittenLow, WrittenHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
}
