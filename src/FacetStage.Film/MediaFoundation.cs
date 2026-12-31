using System.Runtime.InteropServices;

namespace FacetStage.Film;

/// <summary>
/// The part of Windows that writes and reads MP4, as far as it is used here. Its objects are addresses with a table of functions; the number of a function is its place in the header of the
/// Windows SDK, counted with the three that every object has.
/// <para>See learn.microsoft.com/windows/win32/medfound: "Tutorial: Using the Sink Writer to Encode Video", "H.264 Video Encoder", "AAC Encoder" and "MPEG-4 File Sink".</para>
/// </summary>
internal static unsafe partial class MediaFoundation
{
    /// <summary>Of the kinds of encoders.</summary>
    public static readonly Guid PictureEncoders = new(0xf79eac7d, 0xe545, 0x4387, 0xbd, 0xee, 0xd6, 0x47, 0xd7, 0xbd, 0xe4, 0x2a), SoundEncoders = new(0x91c64bd0, 0xf91e, 0x4d8c, 0x92, 0x76, 0xdb, 0x24, 0x82, 0x79, 0xd9, 0x75);

    // What a stream is.
    public static readonly Guid MediaVideo = new(0x73646976, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71), MediaAudio = new(0x73647561, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);
    public static readonly Guid H264 = SubtypeOf(0x34363248), Nv12 = SubtypeOf(0x3231564E), Pcm = SubtypeOf(1), Aac = SubtypeOf(0x1610);

    // What is said about it.
    public static readonly Guid MajorType = new(0x48eba18e, 0xf8c9, 0x4687, 0xbf, 0x11, 0x0a, 0x74, 0xc9, 0xf9, 0x6a, 0x8f), Subtype = new(0xf7e34c9a, 0x42e8, 0x4714, 0xb7, 0x4b, 0xcb, 0x29, 0xd7, 0x2c, 0x35, 0xe5);
    public static readonly Guid FrameSize = new(0x1652c33d, 0xd6b2, 0x4012, 0xb8, 0x34, 0x72, 0x03, 0x08, 0x49, 0xa3, 0x7d), FrameRate = new(0xc459a2e8, 0x3d2c, 0x4e44, 0xb1, 0x32, 0xfe, 0xe5, 0x15, 0x6c, 0x7b, 0xb0);
    public static readonly Guid PixelShape = new(0xc6376a1e, 0x8d0a, 0x4027, 0xbe, 0x45, 0x6d, 0x9a, 0x0a, 0xd3, 0x9b, 0xb6), Interlacing = new(0xe2724bb8, 0xe676, 0x4806, 0xb4, 0xb2, 0xa8, 0xd6, 0xef, 0xb4, 0x4c, 0xcd);
    public static readonly Guid BitRate = new(0x20332624, 0xfb0d, 0x4d9e, 0xbd, 0x0d, 0xcb, 0xf6, 0x78, 0x6c, 0x10, 0x2e), Profile = new(0xad76a80b, 0x2d5c, 0x4e0b, 0xb3, 0x75, 0x64, 0xe5, 0x20, 0x13, 0x70, 0x36);
    public static readonly Guid DefaultStride = new(0x644b4e48, 0x1e02, 0x4516, 0xb0, 0xeb, 0xc0, 0x1c, 0xa9, 0xd4, 0x9a, 0xc6);
    public static readonly Guid YuvMatrix = new(0x3e23d450, 0x2c75, 0x4d25, 0xa0, 0x0e, 0xb9, 0x16, 0x70, 0xd1, 0x23, 0x27), NominalRange = new(0xc21b8ee5, 0xb956, 0x4071, 0x8d, 0xaf, 0x32, 0x5e, 0xdf, 0x5c, 0xab, 0x11);
    public static readonly Guid VideoPrimaries = new(0xdbfbe4d7, 0x0740, 0x4ee0, 0x81, 0x92, 0x85, 0x0a, 0xb0, 0xe2, 0x19, 0x35), TransferFunction = new(0x5fb0fce9, 0xbe5c, 0x4935, 0xa8, 0x11, 0xec, 0x83, 0x8f, 0x8e, 0xed, 0x93);
    public static readonly Guid ChromaSiting = new(0x65df2370, 0xc773, 0x4c33, 0xaa, 0x64, 0x84, 0x3e, 0x06, 0x8e, 0xfb, 0x0c);
    public static readonly Guid SoundChannels = new(0x37e48bf5, 0x645e, 0x4c5b, 0x89, 0xde, 0xad, 0xa9, 0xe2, 0x9b, 0x69, 0x6a), SoundRate = new(0x5faeeae7, 0x0290, 0x4c31, 0x9e, 0x8a, 0xc5, 0x34, 0xf6, 0x8d, 0x9d, 0xba);
    public static readonly Guid SoundBytes = new(0x1aab75c8, 0xcfef, 0x451c, 0xab, 0x95, 0xac, 0x03, 0x4b, 0x8e, 0x17, 0x31), SoundBlock = new(0x322de230, 0x9eeb, 0x43bd, 0xab, 0x7a, 0xff, 0x41, 0x22, 0x51, 0x54, 0x1d);
    public static readonly Guid SoundBits = new(0xf2deb57f, 0x40fa, 0x4764, 0xaa, 0x33, 0xed, 0x4f, 0x2d, 0x1f, 0xf6, 0x69);

    /// <summary>What kind of file a writer makes, and that kind.</summary>
    public static readonly Guid Container = new(0x150ff23f, 0x4abc, 0x478b, 0xac, 0x4f, 0xe1, 0x91, 0x6f, 0xba, 0x1c, 0xca), Mpeg4 = new(0xdc6cd05d, 0xb9d0, 0x40ef, 0xbd, 0x35, 0xfa, 0x62, 0x2c, 0x1a, 0xb2, 0x8a);

    /// <summary>A setting of the H.264 encoder (CODECAPI_AVEncMPVDefaultBPictureCount): how many pictures can lean on a later one.</summary>
    public static readonly Guid PicturesBetween = new(0x8d390aac, 0xdc5c, 0x4200, 0xb5, 0x7f, 0x81, 0x4d, 0x04, 0xba, 0xba, 0xb2);

    /// <summary>Of the same encoder: how it finds the room for each picture (CODECAPI_AVEncCommonRateControlMode), <see cref="ByQuality"/> for one of them, and the quality for that, up to 100 (CODECAPI_AVEncCommonQuality).</summary>
    public static readonly Guid RateControl = new(0x1c0608e9, 0x370c, 0x4710, 0x8a, 0x58, 0xcb, 0x61, 0x81, 0xc4, 0x24, 0x23), Quality = new(0xfcbf57a3, 0x7ea5, 0x4b0c, 0x96, 0x44, 0x69, 0xb4, 0x0c, 0x39, 0xc3, 0x91);
    public const uint ByQuality = 3;

    /// <summary>For <see cref="MFStartup"/>.</summary>
    public const uint Version = 0x00020070, WithoutNet = 1;

    /// <summary>For <see cref="MFCreateFile"/>.</summary>
    public const uint ReadAndWrite = 3, FailIfThere = 1;

    /// <summary>For <see cref="MFTEnumEx"/>: those that calculate with the CPU, which are the ones that a writer takes when nothing else is said.</summary>
    private const uint OfCpu = 1 | 2;

    /// <summary>The name that Windows has for a kind of samples: four letters or a number.</summary>
    public static Guid SubtypeOf(uint kind) => new(kind, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);

    /// <param name="number">Its place, from 0 on.</param>
    public static void* Method(nint thing, int number) => (*(void***)thing)[number];

    public static void Release(nint thing)
    {
        if (thing != 0)
        {
            _ = ((delegate* unmanaged<nint, uint>)Method(thing, 2))(thing);
        }
    }

    public static int SetNumber(nint attributes, Guid key, uint value) => ((delegate* unmanaged<nint, Guid*, uint, int>)Method(attributes, 21))(attributes, &key, value);

    /// <summary>Two numbers in one, such as width and height.</summary>
    public static int SetTwo(nint attributes, Guid key, int first, int second) =>
        ((delegate* unmanaged<nint, Guid*, ulong, int>)Method(attributes, 22))(attributes, &key, ((ulong)(uint)first << 32) | (uint)second);

    public static int SetId(nint attributes, Guid key, Guid value) => ((delegate* unmanaged<nint, Guid*, Guid*, int>)Method(attributes, 24))(attributes, &key, &value);

    public static bool HasEncoder(Guid kind, Guid makes)
    {
        var to = stackalloc Guid[2] { kind == SoundEncoders ? MediaAudio : MediaVideo, makes };
        nint* found;
        uint count;
        if (MFTEnumEx(kind, OfCpu, null, to, &found, &count) < 0)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            Release(found[i]);
        }

        Marshal.FreeCoTaskMem((nint)found);
        return count > 0;
    }

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFShutdown();

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateAttributes(nint* attributes, uint count);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateMediaType(nint* type);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateSample(nint* sample);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateMemoryBuffer(uint size, nint* buffer);

    [LibraryImport("mfplat.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateFile(uint access, uint mode, uint flags, string file, nint* stream);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateMFByteStreamOnStream(nint stream, nint* made);

    [LibraryImport("mfplat.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int MFTEnumEx(Guid kind, uint flags, Guid* from, Guid* to, nint** found, uint* count);

    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateSinkWriterFromURL(string? file, nint stream, nint attributes, nint* writer);

    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int MFCreateSourceReaderFromURL(string file, nint attributes, nint* reader);

    [LibraryImport("ole32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int CreateStreamOnHGlobal(nint memory, [MarshalAs(UnmanagedType.Bool)] bool frees, nint* stream);
}

/// <summary>What a Windows has for MP4. Windows "N" comes without it, which the tests play here.</summary>
/// <param name="Start">Gives an error of Windows, or throws when the files are not there.</param>
/// <param name="HasEncoder">For the kind of encoders and what one has to make.</param>
internal sealed record MediaParts(Func<int> Start, Func<Guid, Guid, bool> HasEncoder)
{
    public static MediaParts OfWindows { get; } = new(static () => MediaFoundation.MFStartup(MediaFoundation.Version, MediaFoundation.WithoutNet), MediaFoundation.HasEncoder);

    internal const int NoMemory = unchecked((int)0x8007000E);

    /// <summary>To be disposed when nothing of it is in use any more.</summary>
    /// <exception cref="CodecException">It is not there.</exception>
    public Use Begin()
    {
        int error;
        try
        {
            error = Start();
        }
        catch (Exception missing) when (missing is DllNotFoundException or EntryPointNotFoundException)
        {
            throw Missing();
        }

        if (error == NoMemory)
        {
            throw new OutOfMemoryException();
        }

        if (error < 0)
        {
            throw Missing();
        }

        var use = new Use();
        try
        {
            return HasEncoder(MediaFoundation.PictureEncoders, MediaFoundation.H264) && HasEncoder(MediaFoundation.SoundEncoders, MediaFoundation.Aac) ? use : throw Missing();
        }
        catch
        {
            use.Dispose();
            throw;
        }

        static CodecException Missing() => new("MP4を書き出すための部品（H.264とAAC）が、このWindowsに見つかりません。Windowsの「N」版などには、初めは入っていません。Windowsの設定の「オプション機能」から「メディア機能パック」を追加すると、使えるようになります。");
    }

    internal sealed class Use : IDisposable
    {
        private bool _isDisposed;

        public void Dispose()
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                _ = MediaFoundation.MFShutdown();
            }
        }
    }
}
