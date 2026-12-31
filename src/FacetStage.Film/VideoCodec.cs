using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>A codec that is installed.</summary>
/// <param name="Handler">Its four letters, see <see cref="AviFormat.Name"/>.</param>
/// <param name="Name">As the codec calls itself. Several can have the same.</param>
public sealed record CodecInfo(uint Handler, string Name);

/// <param name="State">The settings, in a form that only the codec knows. Empty for those it begins with.</param>
public sealed record CodecChoice(uint Handler, ImmutableArray<byte> State);

/// <summary>A codec cannot do what it was asked for.</summary>
/// <param name="message">For the user.</param>
public sealed class CodecException(string message) : Exception(message);

/// <summary>
/// Compresses or decompresses pictures with Video for Windows. Pictures go in and come out as blue, green, red and opacity, 4 bytes for each pixel, with the
/// bottom row first, just as in a film without compression.
/// <para>
/// A codec belongs to the thread that made it: use and dispose it there, and nowhere else. It remembers the last picture, so all have to come in their order;
/// to go to another place in a film, begin at the key picture before it.
/// </para>
/// </summary>
public sealed unsafe partial class VideoCodec : IDisposable
{
    private const uint Vidc = 0x63646976;    // "vidc", what a codec for pictures is called
    private const uint ForCompression = 1, ForDecompression = 2;

    // Messages, from vfw.h.
    private const uint User = 0x4000, Reserved = 0x5000;
    private const uint CompressGetFormat = User + 4, CompressGetSize = User + 5, CompressQuery = User + 6, CompressBegin = User + 7, CompressEnd = User + 9;
    private const uint DecompressBegin = User + 12, DecompressEnd = User + 14, GetDefaultKeyRate = User + 42, CompressFramesInfo = User + 70;
    private const uint GetState = Reserved, SetState = Reserved + 1, ShowSettings = Reserved + 10, GetDefaultQuality = Reserved + 30;

    /// <summary>What a codec can do: pictures that need others, and those without being given the previous one. Some say only the second, which includes the first.</summary>
    private const uint IsTemporal = 4, KeepsPrevious = 0x20;

    private const uint AsKey = 1, KeyInIndex = 0x10, NotKey = 0x08000000;

    /// <summary>The RLE of Windows for 8 bits: what the format of a bitmap calls it, and the name of its codec.</summary>
    private const uint Rle8 = 1;
    private const string RleName = "MRLE";

    /// <summary>The names of Microsoft Video 1.</summary>
    private static readonly string[] Video1Names = ["CRAM", "MSVC", "WHAM"];

    private readonly bool _isCompressor;

    /// <summary>For the user.</summary>
    private readonly string _name;

    /// <summary>The film has only 5 bits for each colour, and the codec leaves the lowest ones at 0.</summary>
    private readonly bool _hasFewColours;

    /// <summary>0 when none is needed.</summary>
    private nint _codec;

    private bool _isCompressing, _isDecompressing, _isDisposed;

    /// <summary>The formats of what goes into the codec and what comes out.</summary>
    private Block? _from, _to;

    /// <summary>The pictures that go in and come out.</summary>
    private Block? _input, _output;

    /// <summary>The last picture as a decoder shows it, when the codec wants to compare the next with it.</summary>
    private Block? _previous;

    /// <summary>Of the pictures on the side of the program: 32 or 24.</summary>
    private int _bits;

    private int _frame, _sinceKey, _keyRate;
    private uint _quality;

    private VideoCodec(bool isCompressor, AviVideo video, string name)
    {
        (_isCompressor, Video, _name) = (isCompressor, video, name);
        _hasFewColours = !isCompressor && video.BitsPerPixel == 16 && Video1Names.Contains(AviFormat.Name(video.Compression), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The film: what is to be decompressed, or what an <see cref="AviWriter"/> needs for the compressed pictures.</summary>
    public AviVideo Video { get; private set; }

    /// <summary>All that can be opened for compression. Whether one takes a size only <see cref="Compress"/> can say.</summary>
    public static ImmutableArray<CodecInfo> List()
    {
        const int Most = 1000;
        var codecs = ImmutableArray.CreateBuilder<CodecInfo>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0u; i < Most; i++)
        {
            var info = new Info { Size = (uint)sizeof(Info) };
            if (ICInfo(Vidc, i, &info) == 0)
            {
                break;
            }

            if (!known.Add(AviFormat.Name(info.Handler)))
            {
                continue;
            }

            var codec = ICOpen(Vidc, info.Handler, ForCompression);
            if (codec != 0)
            {
                codecs.Add(new CodecInfo(info.Handler, NameOf(codec, info.Handler)));
                _ = ICClose(codec);
            }
        }

        return codecs.ToImmutable();
    }

    /// <summary>Whether <see cref="Configure"/> has anything to ask. False as well when there is no such codec.</summary>
    public static bool HasSettings(CodecChoice choice)
    {
        var codec = ICOpen(Vidc, choice.Handler, ForCompression);
        if (codec == 0)
        {
            return false;
        }

        var has = HasSettings(codec);
        _ = ICClose(codec);
        return has;
    }

    private static bool HasSettings(nint codec)
    {
        const nint Ask = -1, OnlyAsk = 1;
        return ICSendMessage(codec, ShowSettings, Ask, OnlyAsk) == 0;
    }

    /// <summary>Opens the window of the codec for its settings.</summary>
    /// <param name="window">Whose window this is; the calling thread must be the one of it.</param>
    /// <returns>
    /// Null when the codec says that the user has cancelled. Not all say it: then these are the settings from before, as the codec has them. The same choice when it has none,
    /// see <see cref="HasSettings(CodecChoice)"/>, or does not tell them.
    /// </returns>
    /// <exception cref="CodecException">There is no such codec.</exception>
    public static CodecChoice? Configure(CodecChoice choice, nint window)
    {
        var codec = Open(choice);
        try
        {
            if (!HasSettings(codec))
            {
                return choice;
            }

            // Only errors are below 0. Microsoft Video 1 answers 1 to OK and 0 to a cancel, others 0 to OK.
            if ((int)ICSendMessage(codec, ShowSettings, window, 0) < 0)
            {
                return null;
            }

            var size = (int)ICSendMessage(codec, GetState, 0, 0);
            if (size <= 0)
            {
                return choice;
            }

            using var state = new Block(size);
            _ = ICSendMessage(codec, GetState, state.Address, size);
            return choice with { State = [.. state.Bytes] };
        }
        finally
        {
            _ = ICClose(codec);
        }
    }

    /// <param name="rate">Pictures in a second.</param>
    /// <exception cref="CodecException">There is no such codec, or it does not take pictures of this size.</exception>
    public static VideoCodec Compress(CodecChoice choice, int width, int height, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rate);
        var pictures = AviVideo.Uncompressed(width, height, 32, rate, 1);
        var handle = Open(choice);
        var codec = new VideoCodec(true, pictures, NameOf(handle, choice.Handler)) { _codec = handle };
        try
        {
            // Some take 32 bits, but give back only 24, which those need that want to see the previous picture.
            if (!codec.BeginCompression(32, onlyKeys: false) && !codec.BeginCompression(24, onlyKeys: false)
                && !codec.BeginCompression(32, onlyKeys: true) && !codec.BeginCompression(24, onlyKeys: true))
            {
                throw new CodecException(
                    $"圧縮「{codec._name}（{AviFormat.Name(choice.Handler)}）」は、この大きさ（{width}x{height}）か、色の形（32ビットと24ビット）を受け付けません。大きさを変えるか、別の圧縮を選んでください。");
            }

            return codec;
        }
        catch
        {
            codec.Dispose();
            throw;
        }
    }

    /// <summary>For the pictures of this film. Those without compression, with 8 (a palette), 24 or 32 bits, need no codec. The codec may give 8 bits as well, in the palette of the film.</summary>
    /// <exception cref="CodecException">No codec for it is installed, or the format is not known.</exception>
    public static VideoCodec Decompress(AviVideo video)
    {
        var codec = new VideoCodec(false, video, AviFormat.Name(video.Compression));
        try
        {
            codec._from = FormatFor(video);
            if (video.Compression == 0 && video.BitsPerPixel is 8 or 24 or 32)
            {
                return codec;
            }

            if (!codec.BeginDecompression(32) && !codec.BeginDecompression(24) && !(video.BitsPerPixel == 8 && codec.BeginDecompression(8)))
            {
                throw new CodecException(video.Compression == 0
                    ? $"動画の色の形（{video.BitsPerPixel}ビット）には対応していません。"
                    : $"動画の圧縮「{codec._name}」（{video.Width}x{video.Height}）を開けません。開くための部品がWindowsに入っていないか、この形に対応していません。別の形の動画にしてください。");
            }

            return codec;
        }
        catch
        {
            codec.Dispose();
            throw;
        }
    }

    /// <param name="isKey">Whether the picture can be shown without those before it.</param>
    /// <returns>The compressed picture. Empty when nothing has changed.</returns>
    /// <exception cref="CodecException">The codec has failed.</exception>
    public byte[] Encode(ReadOnlySpan<byte> bgra, out bool isKey)
    {
        Check(isCompressor: true, bgra.Length, nameof(bgra));
        PutIn(bgra);
        var wantsKey = _keyRate == 0 || _frame == 0 || _sinceKey >= _keyRate;
        var (name, flags) = (0u, wantsKey ? KeyInIndex : 0u);
        MemoryMarshal.Write(_to!.Bytes[20..], _output!.Bytes.Length);
        var usesPrevious = _previous is not null && !wantsKey;
        var result = ICCompress(_codec, wantsKey ? AsKey : 0, _to.Address, _output.Address, _from!.Address, _input!.Address, &name, &flags, _frame, 0, _quality,
            usesPrevious ? _from.Address : 0, usesPrevious ? _previous!.Address : 0);
        var size = MemoryMarshal.Read<int>(_to.Bytes[20..]);
        if (result < 0 || size < 0 || size > _output.Bytes.Length)
        {
            throw new CodecException($"圧縮「{_name}」が、絵を圧縮できませんでした（番号 {result}）。別の圧縮を選んでください。");
        }

        isKey = _keyRate == 0 || (flags & KeyInIndex) != 0;
        _frame++;
        _sinceKey = isKey ? 1 : _sinceKey + 1;

        // The difference has to be to what will be shown, not to what was given. Without that the next picture must not need this one.
        if (_previous is not null && size > 0 && ICDecompress(_codec, isKey ? 0 : NotKey, _to.Address, _output.Address, _from.Address, _previous.Address) < 0)
        {
            _sinceKey = _keyRate;
        }

        return _output.Bytes[..size].ToArray();
    }

    /// <param name="picture">Empty for the last one again.</param>
    /// <param name="bgra">Opacity is full unless the film has 32 bits; those have what is in the film, which some programs leave at 0.</param>
    /// <exception cref="CodecException">The picture is damaged, as far as the codec can tell.</exception>
    public void Decode(ReadOnlySpan<byte> picture, bool isKey, Span<byte> bgra)
    {
        Check(isCompressor: false, bgra.Length, nameof(bgra));
        if (_codec == 0)
        {
            if (picture.Length > 0)
            {
                Unpack(picture, bgra);
                Keep(bgra);
            }
            else
            {
                Last(bgra);
            }

            return;
        }

        if (picture.Length > 0)
        {
            if (_input is null || _input.Bytes.Length < picture.Length)
            {
                _input?.Dispose();
                _input = null;
                _input = new Block(picture.Length);
            }

            picture.CopyTo(_input.Bytes);
            _input.Bytes[picture.Length..].Clear();
            MemoryMarshal.Write(_from!.Bytes[20..], picture.Length);
            var result = ICDecompress(_codec, isKey ? 0 : NotKey, _from.Address, _input.Address, _to!.Address, _output!.Address);
            if (result < 0)
            {
                throw new CodecException($"動画の絵を開けません（圧縮「{_name}」、番号 {result}）。動画が壊れているおそれがあります。");
            }
        }

        TakeOut(bgra);
    }

    /// <summary>What was decoded last is not seen any more: an empty picture after this shows what one at the beginning of a film shows.</summary>
    public void Forget() => _output?.Bytes.Clear();

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        if (_codec != 0)
        {
            if (_isDecompressing)
            {
                _ = ICSendMessage(_codec, DecompressEnd, 0, 0);
            }

            if (_isCompressing)
            {
                _ = ICSendMessage(_codec, CompressEnd, 0, 0);
            }

            _ = ICClose(_codec);
            _codec = 0;
        }

        foreach (var block in new[] { _from, _to, _input, _output, _previous })
        {
            block?.Dispose();
        }
    }

    private static nint Open(CodecChoice choice)
    {
        using var state = choice.State.IsDefaultOrEmpty ? null : new Block(choice.State.AsSpan());
        var codec = ICOpen(Vidc, choice.Handler, ForCompression);
        if (codec == 0)
        {
            throw new CodecException($"圧縮「{AviFormat.Name(choice.Handler)}」を開けません。Windowsに入っているか確かめるか、別の圧縮を選んでください。");
        }

        if (state is not null)
        {
            // Codecs do not agree on what they answer. One that does not know these settings keeps its own.
            _ = ICSendMessage(codec, SetState, state.Address, state.Bytes.Length);
        }

        return codec;
    }

    private static string NameOf(nint codec, uint handler)
    {
        var info = new Info { Size = (uint)sizeof(Info) };
        var name = ICGetInfo(codec, &info, sizeof(Info)) == 0 ? "" : Text(info.Description, 128);
        return name != "" ? name : AviFormat.Name(handler);

        static string Text(char* text, int most) => new ReadOnlySpan<char>(text, most) is var all && all.IndexOf('\0') is >= 0 and var end ? all[..end].Trim().ToString() : all.Trim().ToString();
    }

    /// <summary>Asks the codec before anything is begun.</summary>
    /// <param name="onlyKeys">Every picture stands for itself: for a codec that cannot give back what it has compressed, but wants to see it.</param>
    /// <returns>False when it does not take this; then nothing has begun.</returns>
    private bool BeginCompression(int bits, bool onlyKeys)
    {
        const int LargestFormat = 1 << 20;
        var (width, height, rate) = (Video.Width, Video.Height, Video.Rate);
        _from?.Dispose();
        _to?.Dispose();
        _to = null;
        var pictures = AviVideo.Uncompressed(width, height, bits, rate, 1);
        _from = new Block(pictures.Format.AsSpan());
        if (ICSendMessage(_codec, CompressQuery, _from.Address, 0) != 0)
        {
            return false;
        }

        var size = (int)ICSendMessage(_codec, CompressGetFormat, _from.Address, 0);
        if (size is < AviFormat.HeaderSize or > LargestFormat)
        {
            return false;
        }

        _to = new Block(size);
        if ((int)ICSendMessage(_codec, CompressGetFormat, _from.Address, _to.Address) < 0 || ICSendMessage(_codec, CompressQuery, _from.Address, _to.Address) != 0)
        {
            return false;
        }

        // Some codecs quietly round the size.
        var format = _to.Bytes;
        if (MemoryMarshal.Read<int>(format[4..]) != width || MemoryMarshal.Read<int>(format[8..]) != height)
        {
            return false;
        }

        var capacity = (int)ICSendMessage(_codec, CompressGetSize, _from.Address, _to.Address);
        if (capacity <= 0)
        {
            return false;
        }

        // Only some codecs want to know this.
        var frames = new Frames { Output = _to.Address, Input = _from.Address, Count = 0x0FFFFFFF, Rate = (uint)rate, Scale = 1 };
        var info = new Info { Size = (uint)sizeof(Info) };
        var can = ICGetInfo(_codec, &info, sizeof(Info)) == 0 ? 0 : info.Flags;
        uint quality = 0, keyRate = 0;
        _quality = ICSendMessage(_codec, GetDefaultQuality, (nint)(&quality), 0) == 0 ? quality : uint.MaxValue;
        _keyRate = onlyKeys || (can & (IsTemporal | KeepsPrevious)) == 0 ? 0 : ICSendMessage(_codec, GetDefaultKeyRate, (nint)(&keyRate), 0) == 0 && keyRate is > 0 and < int.MaxValue ? (int)keyRate : rate;
        (frames.Quality, frames.KeyRate) = ((int)_quality, _keyRate);
        _ = ICSendMessage(_codec, CompressFramesInfo, (nint)(&frames), sizeof(Frames));
        if (ICSendMessage(_codec, CompressBegin, _from.Address, _to.Address) != 0)
        {
            return false;
        }

        _isCompressing = true;
        if (_keyRate > 0 && (can & KeepsPrevious) == 0)
        {
            if (ICSendMessage(_codec, DecompressBegin, _to.Address, _from.Address) != 0)
            {
                _ = ICSendMessage(_codec, CompressEnd, 0, 0);
                _isCompressing = false;
                return false;
            }

            _isDecompressing = true;
            _previous = new Block(AviFormat.PictureSize(pictures));
        }

        _bits = bits;
        _input = new Block(AviFormat.PictureSize(pictures));
        _output = new Block(capacity);

        Video = new AviVideo(width, height, MemoryMarshal.Read<ushort>(_to.Bytes[14..]), MemoryMarshal.Read<uint>(_to.Bytes[16..]), [.. _to.Bytes], rate, 1);
        return true;
    }

    /// <returns>False when no codec makes pictures with so many bits of this film.</returns>
    private bool BeginDecompression(int bits)
    {
        var pictures = AviVideo.Uncompressed(Video.Width, Video.Height, bits, 1, 1);
        _to?.Dispose();
        _to = null;
        if (bits == 8)
        {
            _to = new Block([.. pictures.Format, .. Palette]);
            MemoryMarshal.Write(_to.Bytes[32..], 1 << bits);
        }
        else
        {
            _to = new Block(pictures.Format.AsSpan());
        }

        // As a bitmap has it, RLE is only a number, by which no codec can be found.
        var handler = Video.Compression == Rle8 ? AviFormat.Code(RleName) : Video.Compression;
        var codec = ICLocate(Vidc, handler, _from!.Address, _to.Address, (ushort)ForDecompression);
        if (codec == 0)
        {
            return false;
        }

        if (ICSendMessage(codec, DecompressBegin, _from.Address, _to.Address) != 0)
        {
            _ = ICClose(codec);
            return false;
        }

        (_codec, _isDecompressing, _bits) = (codec, true, bits);
        _output = new Block(AviFormat.PictureSize(pictures));
        return true;
    }

    /// <summary>The format of a film for a codec, which reads as much as it says there is.</summary>
    /// <exception cref="CodecException">It says more than there is, or something else than <paramref name="video"/>.</exception>
    private static Block FormatFor(AviVideo video)
    {
        const int Masks = 3;
        var format = video.Format.IsDefault ? [] : video.Format.AsSpan();
        var size = format.Length < AviFormat.HeaderSize ? 0 : BinaryPrimitives.ReadInt32LittleEndian(format);
        if (size < AviFormat.HeaderSize || size > format.Length || BinaryPrimitives.ReadInt32LittleEndian(format[4..]) != video.Width
            || Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(format[8..])) != video.Height || BinaryPrimitives.ReadUInt16LittleEndian(format[14..]) != video.BitsPerPixel)
        {
            throw new CodecException("動画の絵の形が正しくありません。動画が壊れているおそれがあります。");
        }

        // With up to 8 bits there is a palette, whole or not; a codec may read all of it. With more there may be masks.
        var isIndexed = video.BitsPerPixel is > 0 and <= 8;
        var most = isIndexed ? 1 << video.BitsPerPixel : (format.Length - size) / 4;
        var colours = BinaryPrimitives.ReadUInt32LittleEndian(format[32..]);
        var block = new Block(Math.Max(format.Length, size + (isIndexed ? most * 4 : video.Compression == Masks ? Masks * 4 : 0)));
        format.CopyTo(block.Bytes);
        MemoryMarshal.Write(block.Bytes[32..], colours > most ? isIndexed ? (uint)most : 0 : colours);

        // The codec knows its own format only by that number, whatever the film says.
        if (video.Compression == AviFormat.Code(RleName))
        {
            MemoryMarshal.Write(block.Bytes[16..], Rle8);
        }

        return block;
    }

    private void Check(bool isCompressor, int length, string what)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        if (_isCompressor != isCompressor)
        {
            throw new InvalidOperationException(isCompressor ? "This codec decompresses." : "This codec compresses.");
        }

        var size = 4L * Video.Width * Video.Height;
        if (length != size)
        {
            throw new ArgumentException($"{length} bytes instead of {size}.", what);
        }
    }

    private void PutIn(ReadOnlySpan<byte> bgra)
    {
        if (_bits == 32)
        {
            bgra.CopyTo(_input!.Bytes);
            return;
        }

        var row = (int)AviFormat.RowSize(Video.Width, 24);
        for (var y = 0; y < Video.Height; y++)
        {
            var from = bgra.Slice(y * Video.Width * 4, Video.Width * 4);
            var to = _input!.Bytes.Slice(y * row, row);
            for (int x = 0, at = 0; x < from.Length; x += 4, at += 3)
            {
                (to[at], to[at + 1], to[at + 2]) = (from[x], from[x + 1], from[x + 2]);
            }
        }
    }

    /// <summary>The colours of a film with 8 bits, as they stand in its format.</summary>
    private ReadOnlySpan<byte> Palette => _from!.Bytes[MemoryMarshal.Read<int>(_from.Bytes)..];

    private void TakeOut(Span<byte> bgra)
    {
        Spread(_output!.Bytes, _bits, isTopDown: false, bgra);
        if (_hasFewColours)
        {
            // White is to be white. MMD shows the same colours, as recorded.
            const uint High = 0x070707;
            foreach (ref var pixel in MemoryMarshal.Cast<byte, uint>(bgra[..(Video.Width * Video.Height * 4)]))
            {
                pixel |= (pixel >> 5) & High;
            }
        }
    }

    /// <summary>A picture without compression, as the film has it.</summary>
    private void Unpack(ReadOnlySpan<byte> picture, Span<byte> bgra)
    {
        if (picture.Length < AviFormat.PictureSize(Video))
        {
            throw new CodecException("動画の絵のデータが足りません。動画が壊れているおそれがあります。");
        }

        Spread(picture, Video.BitsPerPixel, isTopDown: MemoryMarshal.Read<int>(_from!.Bytes[8..]) < 0, bgra);
    }

    private void Spread(ReadOnlySpan<byte> picture, int bits, bool isTopDown, Span<byte> bgra)
    {
        var (width, height, row) = (Video.Width, Video.Height, (int)AviFormat.RowSize(Video.Width, bits));
        var hasOpacity = bits == 32 && Video.BitsPerPixel == 32;
        var palette = bits == 8 ? Palette : default;
        for (var y = 0; y < height; y++)
        {
            var from = picture.Slice((isTopDown ? height - 1 - y : y) * row, row);
            var to = bgra.Slice(y * width * 4, width * 4);
            if (hasOpacity)
            {
                from.CopyTo(to);
                continue;
            }

            for (var x = 0; x < width; x++)
            {
                var pixel = bits == 8 ? palette.Slice(from[x] * 4, 3) : from.Slice(x * bits / 8, 3);
                pixel.CopyTo(to[(x * 4)..]);
                to[(x * 4) + 3] = 255;
            }
        }
    }

    /// <summary>For an empty picture of a film without compression.</summary>
    private void Keep(ReadOnlySpan<byte> bgra)
    {
        _output ??= new Block(bgra.Length);
        bgra.CopyTo(_output.Bytes);
    }

    private void Last(Span<byte> bgra)
    {
        if (_output is null)
        {
            bgra.Clear();
        }
        else
        {
            _output.Bytes.CopyTo(bgra);
        }
    }

    /// <summary>
    /// Memory for a codec: it stays where it is, begins at a multiple of 64 bytes, as fast code wants it, and has some zeros behind its end for code that reads
    /// in large steps.
    /// </summary>
    private sealed class Block : IDisposable
    {
        private const int Alignment = 64;

        private readonly int _size;
        private void* _start;

        public Block(int size)
        {
            _size = size;
            _start = NativeMemory.AlignedAlloc((nuint)size + Alignment, Alignment);
            NativeMemory.Clear(_start, (nuint)size + Alignment);
        }

        public Block(ReadOnlySpan<byte> bytes)
            : this(bytes.Length) => bytes.CopyTo(Bytes);

        public nint Address => (nint)_start;

        public Span<byte> Bytes => new(_start, _size);

        public void Dispose()
        {
            NativeMemory.AlignedFree(_start);
            _start = null;
        }
    }

    /// <summary>ICINFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        public uint Size, Kind, Handler, Flags, Version, ManagerVersion;
        public fixed char Name[16];
        public fixed char Description[128];
        public fixed char Driver[128];
    }

    /// <summary>ICCOMPRESSFRAMES.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Frames
    {
        public uint Flags;
        public nint Output, OutputParameter, Input, InputParameter;
        public int Start, Count, Quality, DataRate, KeyRate;
        public uint Rate, Scale, Overhead, Unused;
        public nint GetData, PutData;
    }

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ICInfo(uint kind, uint which, Info* info);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ICGetInfo(nint codec, Info* info, int size);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ICOpen(uint kind, uint handler, uint mode);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ICLocate(uint kind, uint handler, nint from, nint to, ushort mode);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ICClose(nint codec);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ICSendMessage(nint codec, uint message, nint first, nint second);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ICCompress(
        nint codec, uint flags, nint toFormat, nint to, nint fromFormat, nint from, uint* name, uint* indexFlags, int frame, uint largest, uint quality, nint previousFormat, nint previous);

    [LibraryImport("msvfw32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ICDecompress(nint codec, uint flags, nint fromFormat, nint from, nint toFormat, nint to);
}
