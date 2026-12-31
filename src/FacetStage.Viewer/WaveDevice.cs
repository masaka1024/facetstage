using System.Runtime.InteropServices;

namespace FacetStage.Viewer;

/// <param name="Bits">Of one sample of one channel.</param>
internal readonly record struct WaveFormat(int Channels, int Rate, int Bits, bool IsFloat);

internal enum WaveOpening { Opened, FormatRefused, NoDevice }

/// <param name="Count">Begins again at 0 after 2^32.</param>
/// <param name="IsInBytes">Else in samples of one channel.</param>
internal readonly record struct WaveCount(uint Count, bool IsInBytes = false);

/// <summary>What plays sound; tests have one of their own. For one thread at a time.</summary>
internal interface IWaveDevice
{
    WaveOpening Open(WaveFormat format);

    /// <summary>Plays these bytes from now on. They must stay where they are until <see cref="Reset"/> has given true.</summary>
    /// <returns>False when the device does not take them; then it does not have them either.</returns>
    bool Write(nint samples, int bytes);

    /// <summary>Whether all has been played.</summary>
    bool IsDone { get; }

    /// <summary>What was played since <see cref="Write"/>. Null when the device is gone.</summary>
    WaveCount? Played { get; }

    /// <summary>Silent at once.</summary>
    /// <returns>False when the device does not let go of what it plays.</returns>
    bool Reset();

    /// <summary>After <see cref="Reset"/>.</summary>
    void Close();
}

/// <summary>
/// The sound device that the user has chosen in Windows, by waveOut. It is asked for its state and never calls back: from such a call hardly any function of
/// waveOut may be used without a deadlock.
/// </summary>
internal sealed partial class WaveDevice : IWaveDevice
{
    private const uint Mapper = 0xFFFFFFFF, IsDoneFlag = 1;
    private const int NoError = 0, NotSupported = 8, BadParameter = 11, BadFormat = 32;
    private const uint InSamples = 2, InBytes = 4;

    private static readonly int HeaderSize = Marshal.SizeOf<Header>();

    private nint _device;

    /// <summary>Of what is being played. Not managed memory, as the device writes into it.</summary>
    private nint _header;

    public WaveOpening Open(WaveFormat format)
    {
        var block = format.Channels * format.Bits / 8;
        var description = new Format
        {
            Kind = (ushort)(format.IsFloat ? 3 : 1), Channels = (ushort)format.Channels, Rate = (uint)format.Rate, BytesPerSecond = (uint)((long)format.Rate * block),
            Block = (ushort)block, Bits = (ushort)format.Bits,
        };
        var result = waveOutOpen(out _device, Mapper, in description, 0, 0, 0);
        if (result == NoError)
        {
            return WaveOpening.Opened;
        }

        _device = 0;
        return result is BadFormat or NotSupported or BadParameter ? WaveOpening.FormatRefused : WaveOpening.NoDevice;
    }

    public bool Write(nint samples, int bytes)
    {
        _header = Marshal.AllocHGlobal(HeaderSize);
        Marshal.StructureToPtr(new Header { Data = samples, Length = (uint)bytes }, _header, false);
        if (waveOutPrepareHeader(_device, _header, HeaderSize) != NoError)
        {
            FreeHeader();
            return false;
        }

        if (waveOutWrite(_device, _header, HeaderSize) == NoError)
        {
            return true;
        }

        if (waveOutUnprepareHeader(_device, _header, HeaderSize) == NoError)
        {
            FreeHeader();
        }

        _header = 0;
        return false;
    }

    public bool IsDone => _header == 0 || (Marshal.PtrToStructure<Header>(_header).Flags & IsDoneFlag) != 0;

    public WaveCount? Played
    {
        get
        {
            // The device may answer in another unit than it was asked for.
            var time = new Time { Kind = InSamples };
            return waveOutGetPosition(_device, ref time, Marshal.SizeOf<Time>()) != NoError ? null : time.Kind switch
            {
                InSamples => new WaveCount(time.Value),
                InBytes => new WaveCount(time.Value, IsInBytes: true),
                _ => null,
            };
        }
    }

    public bool Reset()
    {
        if (_header == 0)
        {
            return true;
        }

        // When the device was taken away this can fail; whether it has let go is what the next call says.
        _ = waveOutReset(_device);
        if (waveOutUnprepareHeader(_device, _header, HeaderSize) != NoError)
        {
            // The device may still write there, so it is never released.
            _header = 0;
            return false;
        }

        FreeHeader();
        return true;
    }

    public void Close()
    {
        if (_device != 0)
        {
            _ = waveOutClose(_device);
            _device = 0;
        }
    }

    private void FreeHeader()
    {
        Marshal.FreeHGlobal(_header);
        _header = 0;
    }

    /// <summary>WAVEFORMATEX.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Format
    {
        public ushort Kind, Channels;
        public uint Rate, BytesPerSecond;
        public ushort Block, Bits, Extra;
    }

    /// <summary>WAVEHDR.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public nint Data;
        public uint Length, Recorded;
        public nint User;
        public uint Flags, Loops;
        public nint Next, Reserved;
    }

    /// <summary>MMTIME: which unit, and a value that can take 8 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Time
    {
        public uint Kind, Value, Rest;
    }

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutOpen(out nint device, uint which, in Format format, nint callback, nint instance, uint flags);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutPrepareHeader(nint device, nint header, int size);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutUnprepareHeader(nint device, nint header, int size);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutWrite(nint device, nint header, int size);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutReset(nint device);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutGetPosition(nint device, ref Time time, int size);

    [LibraryImport("winmm.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int waveOutClose(nint device);
}
