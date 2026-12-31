using System.Runtime.InteropServices;
using static FacetStage.Film.MediaFoundation;

namespace FacetStage.Film;

/// <summary>The writer of Windows for one MP4: its two streams, and what goes into them. <see cref="MediaParts.Begin"/> must have been called.</summary>
internal sealed unsafe class Mp4Writer : IDisposable
{
    /// <summary>Of a second. All times of Windows are in this unit.</summary>
    private const long Units = 10_000_000;

    /// <summary>192 kbit in a second, the most that the encoder can.</summary>
    public const int SoundBytesPerSecond = 24000;

    private const int Bits = 16;
    private const uint MostQuality = 100;

    /// <summary>In a second: what the highest level of H.264 that Windows writes, 5.2, allows. The writer itself would take more, but not every player can be expected to.</summary>
    private const double MostBits = 300_000_000;

    private readonly string _file;
    private readonly int _width, _height, _perSecond, _soundRate, _channels;
    private readonly uint _pictures, _sound;
    private nint _writer;

    /// <param name="stream">What it writes into. The caller closes it afterwards.</param>
    /// <param name="file">Only for messages.</param>
    /// <param name="soundRate">0 for no sound.</param>
    /// <exception cref="CodecException">Windows does not take that.</exception>
    public Mp4Writer(nint stream, string file, int width, int height, int perSecond, Mp4Quality quality, int soundRate, int channels)
    {
        (_file, _width, _height, _perSecond, _soundRate, _channels) = (file, width, height, perSecond, soundRate, channels);
        nint attributes = 0, settings = 0;
        try
        {
            Check(MFCreateAttributes(&attributes, 1), file);
            Check(SetId(attributes, Container, Mpeg4), file);
            nint writer;
            Check(MFCreateSinkWriterFromURL(null, stream, attributes, &writer), file);
            _writer = writer;

            Check(MFCreateAttributes(&settings, 3), file);

            // The file cannot say that its first picture is not at 0, so none may lean on a later one. The rest stays as Windows has it: with
            // CODECAPI_AVEncH264CABACEnable and the most of CODECAPI_AVEncCommonQualityVsSpeed together, Windows 11 wrote films that ffmpeg could not read.
            Check(SetNumber(settings, PicturesBetween, 0), file);
            if (quality == Mp4Quality.Best)
            {
                Check(SetNumber(settings, RateControl, ByQuality), file);
                Check(SetNumber(settings, Quality, MostQuality), file);
            }

            _pictures = AddStream(() => PicturesOut(quality), () => Pictures(Nv12), settings);
            _sound = soundRate > 0 ? AddStream(SoundOut, () => Sound(Pcm, channels * Bits / 8, soundRate * channels * Bits / 8), 0) : 0;
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Release(attributes);
            Release(settings);
        }
    }

    /// <summary>After this it takes pictures and sound. That it takes the size and the rate is known before.</summary>
    public void Begin() => Check(((delegate* unmanaged<nint, int>)Method(_writer, 5))(_writer), _file);

    /// <summary>Bits for each pixel of each picture. With the best quality they only decide which level the file says that a player needs.</summary>
    internal static double BitsOf(Mp4Quality quality) => quality switch { Mp4Quality.Usual => 0.2, Mp4Quality.High => 0.4, _ => 0.8 };

    /// <param name="number">From 0 on.</param>
    public void Add(ReadOnlySpan<byte> bgra, long number)
    {
        var (begin, end) = (TimeOf(number, _perSecond), TimeOf(number + 1, _perSecond));
        var buffer = Lock(checked(_width * _height * 3 / 2), out var bytes);
        FilmColours.ToNv12(bgra, _width, _height, bytes);
        Write(_pictures, buffer, bytes.Length, begin, end - begin);
    }

    /// <param name="samples">For all channels in turn.</param>
    /// <param name="number">Of the first one, for each channel.</param>
    public void Add(ReadOnlySpan<short> samples, long number)
    {
        var (begin, end) = (TimeOf(number, _soundRate), TimeOf(number + (samples.Length / _channels), _soundRate));
        var from = MemoryMarshal.AsBytes(samples);
        var buffer = Lock(from.Length, out var bytes);
        from.CopyTo(bytes);
        Write(_sound, buffer, bytes.Length, begin, end - begin);
    }

    /// <summary>Without this the writer would wait for more of it.</summary>
    public void EndSound() => Check(((delegate* unmanaged<nint, uint, int>)Method(_writer, 9))(_writer, _sound), _file);

    /// <summary>Waits for the encoders and makes a whole file.</summary>
    public void Finish() => Check(((delegate* unmanaged<nint, int>)Method(_writer, 11))(_writer), _file);

    public void Dispose()
    {
        Release(_writer);
        _writer = 0;
    }

    /// <summary>Lets go of a file.</summary>
    public static void Close(nint stream)
    {
        if (stream != 0)
        {
            _ = ((delegate* unmanaged<nint, int>)Method(stream, 17))(stream);
            Release(stream);
        }
    }

    /// <param name="file">What it was about, for the message.</param>
    public static void Check(int error, string file)
    {
        const int accessDenied = unchecked((int)0x80070005), noMemory = unchecked((int)0x8007000E), wrongCall = unchecked((int)0x80070057);
        if (error >= 0)
        {
            return;
        }

        // The path between these marks is what the program shows, with its own words for the number.
        throw error switch
        {
            noMemory => new OutOfMemoryException(),
            accessDenied => new UnauthorizedAccessException($"Access to the path '{file}' is denied."),
            not wrongCall when IsOfFiles(error) => new IOException($"Windows cannot write '{file}'.", error),
            _ => new CodecException($"Windowsの部品が、MP4を書けませんでした（{error:X8}）。"),
        };
    }

    /// <summary>For what depends on the size and the rate.</summary>
    private void CheckTaken(int error)
    {
        if (error < 0 && !IsOfFiles(error))
        {
            throw new CodecException($"Windowsの部品が、{_width}×{_height}で毎秒{_perSecond}枚のMP4を受け付けません（{error:X8}）。出力サイズか毎秒の枚数を変えるか、別の種類を選んでください。");
        }

        Check(error, _file);
    }

    /// <summary>An error of the system below, such as a disk that is full, and not of the films.</summary>
    private static bool IsOfFiles(int error) => (uint)error >> 16 == 0x8007;

    private static long TimeOf(long number, int perSecond) => (number * Units) / perSecond;

    /// <param name="makeTo">Gives the type that is written.</param>
    /// <param name="makeFrom">Gives the type that will come.</param>
    private uint AddStream(Func<nint> makeTo, Func<nint> makeFrom, nint settings)
    {
        nint to = 0, from = 0;
        try
        {
            to = makeTo();
            from = makeFrom();
            uint stream;
            CheckTaken(((delegate* unmanaged<nint, nint, uint*, int>)Method(_writer, 3))(_writer, to, &stream));
            CheckTaken(((delegate* unmanaged<nint, uint, nint, nint, int>)Method(_writer, 4))(_writer, stream, from, settings));
            return stream;
        }
        finally
        {
            Release(to);
            Release(from);
        }
    }

    private nint PicturesOut(Mp4Quality quality)
    {
        const uint high = 100;
        var type = Pictures(H264);
        return Filled(type, () =>
        {
            Check(SetNumber(type, BitRate, (uint)Math.Clamp(BitsOf(quality) * _width * _height * _perSecond, 1, MostBits)), _file);
            Check(SetNumber(type, Profile, high), _file);
        });
    }

    private nint Pictures(Guid kind)
    {
        const uint progressive = 2, bt709 = 1, bt709Primaries = 2, bt709Transfer = 5, narrow = 2, leftPixels = 5;
        var type = TypeOf(MediaVideo, kind);
        return Filled(type, () =>
        {
            Check(SetTwo(type, FrameSize, _width, _height), _file);
            Check(SetTwo(type, FrameRate, _perSecond, 1), _file);
            Check(SetTwo(type, PixelShape, 1, 1), _file);
            foreach (var (key, value) in new[] { (Interlacing, progressive), (YuvMatrix, bt709), (VideoPrimaries, bt709Primaries), (TransferFunction, bt709Transfer), (NominalRange, narrow), (ChromaSiting, leftPixels) })
            {
                Check(SetNumber(type, key, value), _file);
            }
        });
    }

    private nint SoundOut() => Sound(Aac, 1, SoundBytesPerSecond);

    private nint Sound(Guid kind, int block, int bytesPerSecond)
    {
        var type = TypeOf(MediaAudio, kind);
        return Filled(type, () =>
        {
            foreach (var (key, value) in new[] { (SoundChannels, _channels), (SoundRate, _soundRate), (SoundBits, Bits), (SoundBlock, block), (SoundBytes, bytesPerSecond) })
            {
                Check(SetNumber(type, key, (uint)value), _file);
            }
        });
    }

    private nint TypeOf(Guid major, Guid kind)
    {
        nint type;
        Check(MFCreateMediaType(&type), _file);
        var made = type;
        return Filled(made, () =>
        {
            Check(SetId(made, MajorType, major), _file);
            Check(SetId(made, Subtype, kind), _file);
        });
    }

    /// <summary>Lets go of it when something goes wrong.</summary>
    private static nint Filled(nint type, Action fill)
    {
        try
        {
            fill();
            return type;
        }
        catch
        {
            Release(type);
            throw;
        }
    }

    /// <returns>To be given to <see cref="Write"/>.</returns>
    private nint Lock(int size, out Span<byte> bytes)
    {
        nint buffer;
        Check(MFCreateMemoryBuffer((uint)size, &buffer), _file);
        byte* start;
        var error = ((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Method(buffer, 3))(buffer, &start, null, null);
        if (error < 0)
        {
            Release(buffer);
        }

        Check(error, _file);
        bytes = new Span<byte>(start, size);
        return buffer;
    }

    /// <summary>Waits when the encoders are behind.</summary>
    private void Write(uint stream, nint buffer, int size, long begin, long length)
    {
        nint sample = 0;
        try
        {
            Check(((delegate* unmanaged<nint, int>)Method(buffer, 4))(buffer), _file);
            Check(((delegate* unmanaged<nint, uint, int>)Method(buffer, 6))(buffer, (uint)size), _file);
            Check(MFCreateSample(&sample), _file);
            Check(((delegate* unmanaged<nint, nint, int>)Method(sample, 42))(sample, buffer), _file);
            Check(((delegate* unmanaged<nint, long, int>)Method(sample, 36))(sample, begin), _file);
            Check(((delegate* unmanaged<nint, long, int>)Method(sample, 38))(sample, length), _file);
            Check(((delegate* unmanaged<nint, uint, nint, int>)Method(_writer, 6))(_writer, stream, sample), _file);
        }
        finally
        {
            Release(sample);
            Release(buffer);
        }
    }
}
