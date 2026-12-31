using FacetStage.Formats;
using static FacetStage.Film.MediaFoundation;

namespace FacetStage.Film;

/// <summary>The first two give the pictures a certain room. That does not make easy pictures better from some point on, so the best one asks for the quality itself, and takes the room for it.</summary>
public enum Mp4Quality { Usual, High, Best }

/// <summary>
/// A film as MP4 with H.264 and AAC, with the encoders that are in Windows. They calculate with the CPU, as those of a graphics card give other pictures on each PC. There is no opacity.
/// </summary>
public sealed class Mp4Film : IFilmWriter
{
    /// <summary>What is tried when nobody knows the sound yet.</summary>
    private const int UsualRate = 48000, UsualChannels = 2;

    private readonly int _width, _height, _perSecond;
    private readonly FilmSound? _sound;
    private readonly MediaParts.Use _use;
    private readonly nint _stream;
    private readonly Mp4Writer? _writer;

    /// <summary>Of pictures, and of samples for each channel.</summary>
    private long _count, _heard;
    private bool _isSoundOver, _isFinished, _isDisposed;

    /// <param name="file">Not there yet.</param>
    /// <param name="sound">That of the project from its frame 0 on; null for none. It is cut to the time of the pictures, and nothing is added when it is shorter.</param>
    /// <param name="first">Frame of the project with which the film begins.</param>
    /// <exception cref="CodecException">Windows has no encoder, or takes no such pictures. The message is that of <see cref="ProblemOf(int, int, int, Mp4Quality)"/>.</exception>
    /// <exception cref="IOException">There can be no such file.</exception>
    public Mp4Film(string file, int width, int height, int perSecond, WavData? sound, int first, Mp4Quality quality)
        : this(file, width, height, perSecond, sound, first, quality, MediaParts.OfWindows)
    {
    }

    internal unsafe Mp4Film(string file, int width, int height, int perSecond, WavData? sound, int first, Mp4Quality quality, MediaParts parts)
    {
        if (OddSize(width, height) is { } odd)
        {
            throw new CodecException(odd);
        }

        (_width, _height, _perSecond) = (width, height, perSecond);
        _use = parts.Begin();
        try
        {
            _sound = FilmSound.From(sound, first);
            nint stream;
            Mp4Writer.Check(MFCreateFile(ReadAndWrite, FailIfThere, 0, Whole(file), &stream), file);
            _stream = stream;
            _writer = new Mp4Writer(_stream, file, width, height, perSecond, quality, _sound?.Rate ?? 0, _sound?.Channels ?? 0);
            _writer.Begin();
        }
        catch
        {
            Dispose();
            if (_stream != 0)
            {
                File.Delete(file);
            }

            throw;
        }
    }

    /// <summary>For the user: why there can be no such film, or why that cannot be tried; null when there can. It takes a moment, as only beginning with it tells.</summary>
    public static string? ProblemOf(int width, int height, int perSecond, Mp4Quality quality) => ProblemOf(width, height, perSecond, quality, MediaParts.OfWindows);

    /// <summary>About so many bytes it has when much moves; else it can be far less. Null when nobody can say.</summary>
    public static long? SizeOf(int width, int height, int perSecond, long pictures, Mp4Quality quality, bool hasSound) =>
        quality == Mp4Quality.Best ? null : (long)((pictures * width * height * Mp4Writer.BitsOf(quality) / 8) + (hasSound ? pictures * Mp4Writer.SoundBytesPerSecond / (double)perSecond : 0));

    internal static unsafe string? ProblemOf(int width, int height, int perSecond, Mp4Quality quality, MediaParts parts)
    {
        if (OddSize(width, height) is { } odd)
        {
            return odd;
        }

        nint memory = 0, stream = 0;
        try
        {
            using var use = parts.Begin();
            try
            {
                Mp4Writer.Check(CreateStreamOnHGlobal(0, true, &memory), "");
                Mp4Writer.Check(MFCreateMFByteStreamOnStream(memory, &stream), "");
                new Mp4Writer(stream, "", width, height, perSecond, quality, UsualRate, UsualChannels).Dispose();
                return null;
            }
            finally
            {
                Release(stream);
                Release(memory);
            }
        }
        catch (CodecException error)
        {
            return error.Message;
        }
        catch (OutOfMemoryException)
        {
            return "メモリーが足りないため、MP4を書き出せるか確かめられません。ほかのソフトを閉じてから、もう一度試してください。";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"Windowsの部品を動かせないため、MP4を書き出せるか確かめられません（{error.HResult:X8}）。";
        }
    }

    public void Add(ReadOnlySpan<byte> bgra)
    {
        if (bgra.Length != _width * _height * 4)
        {
            throw new ArgumentException($"{bgra.Length} bytes instead of {_width * _height * 4}.", nameof(bgra));
        }

        AddSound((_count + 1) * (_sound?.Rate ?? 0) / _perSecond);
        _writer!.Add(bgra, _count);
        _count++;
    }

    public void Finish()
    {
        // Without a picture Windows makes no file, and says that it is an error.
        if (_count > 0 && !_isFinished)
        {
            _isFinished = true;
            _writer!.Finish();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _writer?.Dispose();
        Mp4Writer.Close(_stream);
        _use.Dispose();
    }

    /// <summary>It goes along with the pictures, a little ahead.</summary>
    /// <param name="until">Samples from the beginning of the film.</param>
    private void AddSound(long until)
    {
        if (_sound is null || _isSoundOver)
        {
            return;
        }

        var wanted = (int)(until - _heard);
        var samples = _sound.Take(wanted);
        if (samples.Length > 0)
        {
            _writer!.Add(samples, _heard);
            _heard += samples.Length / _sound.Channels;
        }

        if (samples.Length < wanted * _sound.Channels)
        {
            _isSoundOver = true;
            _writer!.EndSound();
        }
    }

    /// <summary>The colours of H.264 belong to two pixels in both directions.</summary>
    private static string? OddSize(int width, int height) => width % 2 == 0 && height % 2 == 0 ? null
        : $"MP4では、絵の幅と高さが、どちらも偶数でないと書き出せません。今の{width}×{height}を、たとえば{Even(width)}×{Even(height)}にしてください。大きさは、メニュー「表示」の「出力サイズ」で変えられます。";

    /// <summary>With this in front Windows takes paths of any length, and changes nothing in them.</summary>
    private static string Whole(string file)
    {
        const string mark = @"\\?\", unc = @"\\";
        var path = Path.GetFullPath(file);
        return path.StartsWith(mark, StringComparison.Ordinal) ? path : path.StartsWith(unc, StringComparison.Ordinal) ? $@"{mark}UNC\{path[unc.Length..]}" : mark + path;
    }

    private static int Even(int side) => Math.Max(side - (side % 2), 2);
}
