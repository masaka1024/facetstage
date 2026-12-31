using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>
/// A film that stands behind a scene: an AVI of which any picture can be asked for. It has a <see cref="VideoCodec"/>, so it belongs to the thread that opened it. <see cref="FilmReader"/> is for those
/// who cannot wait.
/// </summary>
public sealed class BackdropFilm : IDisposable
{
    /// <summary>MMD treats films with as many pictures as its own time has in another way.</summary>
    private const int FramesPerSecond = 30;

    private const long TicksPerSecond = 10_000_000;

    /// <summary>For numbers that are whole but for the errors of calculating.</summary>
    private const double Rounding = 0.001;

    private readonly string _file;
    private readonly AviReader _reader;
    private readonly VideoCodec _codec;

    /// <summary>Those that could not be read. What needs one of them cannot be read either, up to the next key picture.</summary>
    private readonly SortedSet<int> _bad = [];

    /// <summary>What the codec has decoded last, and its number; -1 when that is not known.</summary>
    private readonly byte[] _bgra;
    private int _last = -1;
    private byte[] _data = [];

    private BackdropFilm(string file, AviReader reader, VideoCodec codec)
    {
        (_file, _reader, _codec) = (file, reader, codec);
        _bgra = new byte[checked(Width * Height * 4)];
    }

    /// <exception cref="FormatException">It is no AVI, or a damaged one.</exception>
    /// <exception cref="CodecException">Windows has no codec for it.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    public static BackdropFilm Open(string file)
    {
        // Whoever wants to rename or delete the film meanwhile may do so.
        var reader = AviReader.Open(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete));
        VideoCodec? codec = null;
        try
        {
            RefuseShortPictures(reader);
            codec = VideoCodec.Decompress(reader.Video);
            return new BackdropFilm(file, reader, codec);
        }
        catch
        {
            codec?.Dispose();
            reader.Dispose();
            throw;
        }
    }

    /// <summary>A damaged file can say any size. Before memory is taken for that, there has to be such a picture; that others are too short does not matter.</summary>
    private static void RefuseShortPictures(AviReader reader)
    {
        // With other numbers of bits, which can be damaged as well, there is no size to calculate. The codec refuses them.
        if (reader.Video is { Compression: 0, BitsPerPixel: 8 or 24 or 32 } && Enumerable.Range(0, reader.Count).Max(reader.SizeOf) < AviFormat.PictureSize(reader.Video))
        {
            throw new FormatException($"絵の大きさ（{reader.Video.Width}x{reader.Video.Height}）に、データが足りません。動画が壊れているおそれがあります。");
        }
    }

    internal AviVideo Video => _reader.Video;

    public int Width => _reader.Video.Width;

    public int Height => _reader.Video.Height;

    public int Count => _reader.Count;

    /// <summary>For the user, when a picture could not be read: what was wrong with the first such one.</summary>
    public string? Problem { get; private set; }

    /// <summary>For tests: how many pictures were given to the codec.</summary>
    internal int Decoded { get; private set; }

    /// <summary>The picture that was decoded last, for <see cref="Copy"/>; -1 when there is none.</summary>
    internal int Last => _last;

    /// <summary>Which picture is seen at a time of the project. Behind the end the last one stays.</summary>
    public int PictureAt(double seconds) => PictureAt(seconds, _reader.Video, Count);

    /// <inheritdoc cref="PictureAt(double)"/>
    internal static int PictureAt(double seconds, AviVideo video, int count) => PictureAt(seconds, video.Rate, video.Scale, count);

    /// <remarks>
    /// As recorded with 24 and 60 pictures a second MMD cuts the time off first, here to ten millionths of a second, so a picture that begins with a frame often is seen one frame later.
    /// ASSUMED: that it does so with all rates but 30. With 30 it does so only sometimes, which no rule about the time explains; here the picture always is that of the frame.
    /// </remarks>
    internal static int PictureAt(double seconds, int rate, int scale, int count)
    {
        const double Longest = 1e9;
        seconds = seconds > 0 ? Math.Min(seconds, Longest) : 0;

        // Many programs write the time of a picture, cut off, instead of the rate: 333333 ten millionths of a second for 30. 29.97 is another rate. ASSUMED: that MMD counts these as the whole number.
        const double Near = 0.01;
        var whole = Math.Round((double)rate / scale);
        if (whole >= 1 && Math.Abs(((double)rate / scale) - whole) < Near)
        {
            (rate, scale) = ((int)whole, 1);
        }

        var picture = (rate, scale) == (FramesPerSecond, 1)
            ? (long)((seconds * FramesPerSecond) + Rounding)
            : (Int128)(long)((seconds * TicksPerSecond) + Rounding) * rate / ((Int128)scale * TicksPerSecond);
        return (int)Int128.Min(picture, count - 1);
    }

    /// <summary>One picture, or the last one before it that can be read, see <see cref="Problem"/>.</summary>
    /// <exception cref="CodecException">There is none.</exception>
    public Image Read(int picture)
    {
        var rgba = new byte[_bgra.Length];
        return TryRead(picture, rgba) ? new Image(Width, Height, rgba) : throw new CodecException(Problem!);
    }

    /// <summary>The same into memory that is there already, the top row first.</summary>
    /// <param name="rgba">All of it is opaque: MMD does not use the opacity of films.</param>
    /// <param name="decoding">Called with the number of each picture before it is decoded, also of those that are only needed for others. What it throws ends the reading, and the film can still be used.</param>
    /// <returns>False when no picture up to this one can be read.</returns>
    public bool TryRead(int picture, Span<byte> rgba, Action<int>? decoding = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(picture);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(picture, Count);
        for (var wanted = picture; wanted >= 0;)
        {
            var next = wanted;
            while (next > 0 && !_reader.IsKey(next))
            {
                next--;
            }

            if (_bad.Count > 0 && _bad.GetViewBetween(next, wanted) is { Count: > 0 } bad)
            {
                wanted = bad.Min - 1;
                continue;
            }

            if (_last >= next && _last <= wanted)
            {
                next = _last + 1;
            }
            else if (!_reader.IsKey(next))
            {
                // It begins without a key, perhaps with an empty picture. That shows the same wherever one comes from.
                _codec.Forget();
            }

            try
            {
                for (; next <= wanted; next++)
                {
                    decoding?.Invoke(next);
                    _last = -1;
                    Decoded++;
                    _codec.Decode(_reader.Read(next, ref _data), _reader.IsKey(next), _bgra);
                    _last = next;
                }
            }
            catch (Exception error) when (error is FormatException or CodecException or IOException)
            {
                Problem ??= $"背景の動画「{_file}」の{next + 1}枚目を読めません。{FileProblem.Reason(error)}そこでは、最後に読めた絵を表示します。";
                if (error is IOException)
                {
                    // The disk has gone, and perhaps comes back. Then all others would fail as well.
                    return false;
                }

                _bad.Add(next);
                continue;
            }

            Copy(rgba);
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        _codec.Dispose();
        _reader.Dispose();
    }

    /// <summary><see cref="Last"/>, as <see cref="TryRead"/> gives it.</summary>
    internal void Copy(Span<byte> rgba)
    {
        var from = MemoryMarshal.Cast<byte, uint>(_bgra);
        var to = MemoryMarshal.Cast<byte, uint>(rgba);
        for (var y = 0; y < Height; y++)
        {
            var source = from.Slice((Height - 1 - y) * Width, Width);
            var target = to.Slice(y * Width, Width);
            for (var x = 0; x < source.Length; x++)
            {
                var pixel = source[x];
                target[x] = 0xFF000000 | (pixel & 0xFF00) | ((pixel & 0xFF) << 16) | ((pixel >> 16) & 0xFF);
            }
        }
    }
}
