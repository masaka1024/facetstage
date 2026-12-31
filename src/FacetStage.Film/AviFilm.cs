using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>A film as AVI, with or without compression. The sound is not compressed.</summary>
public sealed class AviFilm : IFilmWriter
{
    private readonly int _width, _height;
    private readonly VideoCodec? _codec;
    private readonly AviWriter _writer;

    /// <summary>The picture with its rows as the file has them.</summary>
    private readonly byte[] _turned;

    /// <param name="stream">Seekable and empty. It is closed with this object, and when this constructor throws.</param>
    /// <param name="pictures">How many will come at most.</param>
    /// <param name="sound">That of the project from its frame 0 on; null for none.</param>
    /// <param name="soundFrom">Seconds of <paramref name="sound"/> that lie before the first picture. MMD writes no sound at all when a film does not begin at frame 0; here it fits the pictures.</param>
    /// <param name="codec">Null for no compression.</param>
    /// <exception cref="CodecException">The codec is not there or does not take this size.</exception>
    public AviFilm(Stream stream, int width, int height, int perSecond, int pictures, WavData? sound, double soundFrom, CodecChoice? codec)
    {
        try
        {
            (_width, _height, _turned) = (width, height, new byte[checked(width * height * 4)]);
            _codec = codec is null ? null : VideoCodec.Compress(codec, width, height, perSecond);
            _writer = new AviWriter(stream, _codec?.Video ?? AviVideo.Uncompressed(width, height, 32, perSecond, 1), From(sound, soundFrom), pictures);
        }
        catch
        {
            _codec?.Dispose();
            stream.Dispose();
            throw;
        }
    }

    public void Add(ReadOnlySpan<byte> bgra)
    {
        if (bgra.Length != _turned.Length)
        {
            throw new ArgumentException($"{bgra.Length} bytes instead of {_turned.Length}.", nameof(bgra));
        }

        var row = _width * 4;
        for (var y = 0; y < _height; y++)
        {
            bgra.Slice(y * row, row).CopyTo(_turned.AsSpan((_height - 1 - y) * row));
        }

        if (_codec is null)
        {
            _writer.Add(_turned, isKey: true);
        }
        else
        {
            var packed = _codec.Encode(_turned, out var isKey);
            _writer.Add(packed, isKey);
        }
    }

    public void Finish() => _writer.Finish();

    public void Dispose()
    {
        _codec?.Dispose();
        _writer.Dispose();
    }

    /// <summary>What is heard from there on; null when nothing is left.</summary>
    private static WavData? From(WavData? sound, double seconds)
    {
        if (sound is null)
        {
            return null;
        }

        var frames = sound.Samples.Length / sound.BlockSize;
        var from = (int)Math.Clamp(Math.Round(seconds * sound.SampleRate), 0, frames);
        return from == frames ? null : from == 0 ? sound : sound with { Samples = sound.Samples[(from * sound.BlockSize)..] };
    }
}
