using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>
/// A codec that is a function of this process: Windows keeps it in the memory of the process only, up to <see cref="Dispose"/>. It opens for the thread that
/// made it and no other, so tests that run at the same time do not get it.
/// <para>A compressed picture is one byte, and the picture itself (1) or its difference to the one before (0). So a wrong previous picture or a wrong start is seen.</para>
/// </summary>
internal sealed unsafe class InProcessCodec : IDisposable
{
    public const string Letters = "FsT1";
    public const string Name = "Codec of the tests";
    public const uint Temporal = 4, KeepsPrevious = 0x20;

    private const uint Vidc = 0x63646976, IsFunction = 1;
    private const int BadFormat = -2, Failure = -100;

    private readonly int _thread = Environment.CurrentManagedThreadId;

    /// <summary>Kept here, as Windows does not keep it from being collected.</summary>
    private readonly DriverProc _function;

    /// <summary>For every handle the picture before, once for compressing and once for decompressing.</summary>
    private readonly Dictionary<nint, (byte[]? Given, byte[]? Shown)> _open = [];

    private nint _last;

    public InProcessCodec()
    {
        _function = Answer;
        Assert.NotEqual(0, ICInstall(Vidc, Code, Marshal.GetFunctionPointerForDelegate(_function), 0, IsFunction));
    }

    private delegate nint DriverProc(nint id, nint driver, uint message, nint first, nint second);

    public static uint Code => AviFormat.Code(Letters);

    /// <summary>What it says it can do.</summary>
    public uint Flags { get; init; }

    public int KeyRate { get; init; } = 5;

    /// <summary>When set, only every so many pictures are keys, whatever is asked for.</summary>
    public int? OwnKeyRate { get; init; }

    /// <summary>With how many bits it takes pictures, and with how many it gives them back.</summary>
    public int[] Takes { get; init; } = [24, 32];

    public int[] GivesBack { get; init; } = [24, 32];

    /// <summary>The number of a picture that it fails to compress.</summary>
    public int? FailsAt { get; init; }

    /// <summary>Its window for the settings, and what that answers; null when it has none.</summary>
    public Func<nint>? Settings { get; init; }

    /// <summary>For every picture whether a key was asked for, and whether one was made.</summary>
    public List<bool> Asked { get; } = [];

    public List<bool> Made { get; } = [];

    /// <summary>For every picture whether the one before came with it.</summary>
    public List<bool> CameWithPrevious { get; } = [];

    /// <summary>The settings that were handed over, or made in its window, and whether they were handed over before the first picture was announced.</summary>
    public byte[]? State { get; set; }

    public bool StateCameFirst { get; private set; }

    /// <summary>Handles that are open, and beginnings without an end.</summary>
    public int Open => _open.Count;

    public int Compressing { get; private set; }

    public int Decompressing { get; private set; }

    public void Dispose()
    {
        Assert.NotEqual(0, ICRemove(Vidc, Code, 0));
        GC.KeepAlive(_function);
    }

    private static uint Bits(nint format) => ((ushort*)format)[7];

    private static int Size(nint format) => (int)(AviFormat.RowSize(((int*)format)[1], (int)Bits(format)) * ((int*)format)[2]);

    private nint Answer(nint id, nint driver, uint message, nint first, nint second)
    {
        const uint User = 0x4000, Reserved = 0x5000;
        switch (message)
        {
            case 3:    // open
                if (Environment.CurrentManagedThreadId != _thread)
                {
                    return 0;
                }

                _open.Add(++_last, default);
                return _last;
            case 4:    // close
                _open.Remove(id);
                return 1;
            case < User:
                return 1;
            case Reserved:
                if (first != 0)
                {
                    State.CopyTo(new Span<byte>((void*)first, (int)second));
                }

                return State?.Length ?? 0;
            case Reserved + 1:
                (State, StateCameFirst) = (new ReadOnlySpan<byte>((void*)first, (int)second).ToArray(), Compressing == 0);
                return second;
            case Reserved + 2:
                return Describe((uint*)first, (int)second);
            case Reserved + 10 when Settings is { } settings:
                return first == -1 && second == 1 ? 0 : settings();
            case Reserved + 30:
                *(uint*)first = 5000;
                return 0;
            case User + 42:
                *(int*)first = KeyRate;
                return 0;
            case User + 4 when second == 0:
                return AviFormat.HeaderSize;
            case User + 4:
                Buffer.MemoryCopy((void*)first, (void*)second, AviFormat.HeaderSize, AviFormat.HeaderSize);
                ((uint*)second)[4] = Code;
                return 0;
            case User + 5:
                return Size(first) + 1;
            case User + 6:
                return Takes.Contains((int)Bits(first)) ? 0 : BadFormat;
            case User + 7:
                Compressing++;
                return 0;
            case User + 8:
                return Compress(id, (ToCompress*)first);
            case User + 9:
                Compressing--;
                return 0;
            case User + 11 or User + 12:
                if (((uint*)first)[4] != Code || (second != 0 && (Bits(first) != Bits(second) || !GivesBack.Contains((int)Bits(second)))))
                {
                    return BadFormat;
                }

                Decompressing += message == User + 12 ? 1 : 0;
                return 0;
            case User + 13:
                return Decompress(id, (ToDecompress*)first);
            case User + 14:
                Decompressing--;
                return 0;
            default:
                return -1;    // not supported
        }
    }

    private nint Describe(uint* info, int size)
    {
        if (size < 568)
        {
            return 0;
        }

        (info[0], info[1], info[2], info[3], info[4], info[5]) = (568, Vidc, Code, Flags, 1, 0x104);
        var description = new Span<char>((char*)(info + 6) + 16, 128);
        description.Clear();
        Name.CopyTo(description);
        return 568;
    }

    private nint Compress(nint id, ToCompress* p)
    {
        if (p->Number == FailsAt)
        {
            return Failure;
        }

        var picture = new ReadOnlySpan<byte>((void*)p->Input, Size(p->InputFormat));
        var to = new Span<byte>((void*)p->Output, picture.Length + 1);
        var asked = (p->Flags & 1) != 0;
        var isKey = OwnKeyRate is { } rate ? p->Number % rate == 0 : asked || Flags == 0;
        var before = (Flags & KeepsPrevious) != 0 ? _open[id].Given : p->Previous == 0 ? null : new ReadOnlySpan<byte>((void*)p->Previous, picture.Length);
        Asked.Add(asked);
        Made.Add(isKey);
        CameWithPrevious.Add(p->Previous != 0);
        if (!isKey && before.IsEmpty)
        {
            return Failure;
        }

        to[0] = (byte)(isKey ? 1 : 0);
        for (var i = 0; i < picture.Length; i++)
        {
            to[i + 1] = (byte)(picture[i] - (isKey ? 0 : before[i]));
        }

        ((int*)p->OutputFormat)[5] = to.Length;
        *(uint*)p->IndexFlags = isKey ? 0x10u : 0;
        _open[id] = _open[id] with { Given = picture.ToArray() };
        return 0;
    }

    private nint Decompress(nint id, ToDecompress* p)
    {
        var size = Size(p->OutputFormat);
        var from = new ReadOnlySpan<byte>((void*)p->Input, ((int*)p->InputFormat)[5]);
        var before = _open[id].Shown;
        if (from.Length != size + 1 || (from[0] == 0 && before is null) || from[0] == 1 != ((p->Flags & 0x08000000) == 0))
        {
            return Failure;
        }

        var shown = new byte[size];
        for (var i = 0; i < size; i++)
        {
            shown[i] = (byte)(from[i + 1] + (from[0] == 1 ? 0 : before![i]));
        }

        shown.CopyTo(new Span<byte>((void*)p->Output, size));
        _open[id] = _open[id] with { Shown = shown };
        return 0;
    }

    /// <summary>ICCOMPRESS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ToCompress
    {
        public uint Flags;
        public nint OutputFormat, Output, InputFormat, Input, Name, IndexFlags;
        public int Number;
        public uint Largest, Quality;
        public nint PreviousFormat, Previous;
    }

    /// <summary>ICDECOMPRESS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ToDecompress
    {
        public uint Flags;
        public nint InputFormat, Input, OutputFormat, Output;
        public uint Name;
    }

    [DllImport("msvfw32.dll")]
    private static extern int ICInstall(uint kind, uint handler, nint function, nint description, uint flags);

    [DllImport("msvfw32.dll")]
    private static extern int ICRemove(uint kind, uint handler, uint flags);
}
