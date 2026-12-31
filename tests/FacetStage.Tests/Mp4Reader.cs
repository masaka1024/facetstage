using FacetStage.Film;
using static FacetStage.Film.MediaFoundation;

namespace FacetStage.Tests;

/// <summary>What Windows itself reads out of an MP4: with its own decoders and its own conversion of the colours, which follows what the file says about them.</summary>
internal sealed unsafe class Mp4Reader : IDisposable
{
    private const uint AnyPicture = 0xFFFFFFFC, AnySound = 0xFFFFFFFD, EndOfStream = 2;

    private static readonly Guid Pcm = SubtypeOf(1), Rgb32 = SubtypeOf(22), Advanced = new(0xf81da2c, 0xb537, 0x4672, 0xa8, 0xb2, 0xa6, 0x81, 0xb1, 0x73, 0x7, 0xa3);

    private readonly MediaParts.Use _use;
    private readonly nint _reader;

    public Mp4Reader(string file)
    {
        _use = MediaParts.OfWindows.Begin();
        nint attributes, reader;
        Assert.True(MFCreateAttributes(&attributes, 1) >= 0);
        SetNumber(attributes, Advanced, 1);
        var error = MFCreateSourceReaderFromURL(file, attributes, &reader);
        Release(attributes);
        Assert.True(error >= 0, $"{file}: {error:X8}");
        _reader = reader;

        nint type;
        Assert.True(((delegate* unmanaged<nint, uint, uint, nint*, int>)Method(_reader, 5))(_reader, AnyPicture, 0, &type) >= 0);
        (Width, Height) = Two(type, FrameSize);
        (Rate, RateBase) = Two(type, FrameRate);
        (Matrix, Range, Primaries, Transfer) = (Number(type, YuvMatrix), Number(type, NominalRange), Number(type, VideoPrimaries), Number(type, TransferFunction));
        Release(type);
        HasSound = ((delegate* unmanaged<nint, uint, uint, nint*, int>)Method(_reader, 5))(_reader, AnySound, 0, &type) >= 0;
        if (HasSound)
        {
            SoundBytesPerSecond = Number(type, SoundBytes);
            Release(type);
        }
    }

    public int Width { get; }

    public int Height { get; }

    public int Rate { get; }

    public int RateBase { get; }

    /// <summary>As the file says it, in the numbers of Windows; -1 when it does not.</summary>
    public int Matrix { get; }

    public int Range { get; }

    public int Primaries { get; }

    public int Transfer { get; }

    public bool HasSound { get; }

    /// <summary>Compressed.</summary>
    public int SoundBytesPerSecond { get; }

    /// <summary>Every picture as BGRA with the top row first, and its time in seconds. The array is another one each time.</summary>
    public IEnumerable<(double Time, byte[] Picture)> Pictures()
    {
        Take(AnyPicture, MediaVideo, Rgb32);
        var stride = StrideNow();
        while (Next(AnyPicture) is { } sample)
        {
            var row = Width * 4;
            var picture = new byte[row * Height];
            for (var y = 0; y < Height; y++)
            {
                sample.Data.AsSpan((stride < 0 ? Height - 1 - y : y) * Math.Abs(stride), row).CopyTo(picture.AsSpan(y * row));
            }

            yield return (sample.Time, picture);
        }
    }

    /// <summary>All of the sound with 16 bits, from the time 0 of the film on.</summary>
    public (int Channels, int Rate, short[] Samples) Sound()
    {
        Take(AnySound, MediaAudio, Pcm);
        nint type;
        Assert.True(((delegate* unmanaged<nint, uint, nint*, int>)Method(_reader, 6))(_reader, AnySound, &type) >= 0);
        var (channels, rate, bits) = (Number(type, SoundChannels), Number(type, SoundRate), Number(type, SoundBits));
        Release(type);
        Assert.Equal(16, bits);
        var all = new List<short>();
        while (Next(AnySound) is { } sample)
        {
            var at = (int)Math.Round(sample.Time * rate) * channels;
            Assert.InRange(at - all.Count, -4 * channels, rate * channels);
            while (all.Count < at)
            {
                all.Add(0);
            }

            all.AddRange(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(sample.Data));
        }

        return (channels, rate, [.. all]);
    }

    public void Dispose()
    {
        Release(_reader);
        _use.Dispose();
    }

    private void Take(uint stream, Guid major, Guid subtype)
    {
        nint type;
        Assert.True(MFCreateMediaType(&type) >= 0);
        SetId(type, MajorType, major);
        SetId(type, Subtype, subtype);
        var error = ((delegate* unmanaged<nint, uint, uint*, nint, int>)Method(_reader, 7))(_reader, stream, null, type);
        Release(type);
        Assert.True(error >= 0, $"{error:X8}");
        Start();
    }

    private void Start()
    {
        // From the beginning, whatever has been read: a PROPVARIANT with a long.
        var none = Guid.Empty;
        var position = stackalloc long[3];
        *(ushort*)position = 20;
        Assert.True(((delegate* unmanaged<nint, Guid*, long*, int>)Method(_reader, 8))(_reader, &none, position) >= 0);
    }

    private int StrideNow()
    {
        nint type;
        Assert.True(((delegate* unmanaged<nint, uint, nint*, int>)Method(_reader, 6))(_reader, AnyPicture, &type) >= 0);
        var stride = Number(type, DefaultStride);
        Release(type);
        return stride == -1 ? Width * 4 : stride;
    }

    private (double Time, byte[] Data)? Next(uint stream)
    {
        while (true)
        {
            uint index, flags;
            long time;
            nint sample;
            var error = ((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)Method(_reader, 9))(_reader, stream, 0, &index, &flags, &time, &sample);
            Assert.True(error >= 0, $"{error:X8}");
            if (sample == 0)
            {
                if ((flags & EndOfStream) != 0)
                {
                    return null;
                }

                continue;
            }

            nint buffer;
            Assert.True(((delegate* unmanaged<nint, nint*, int>)Method(sample, 41))(sample, &buffer) >= 0);
            byte* bytes;
            uint most, length;
            Assert.True(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)Method(buffer, 3))(buffer, &bytes, &most, &length) >= 0);
            var data = new Span<byte>(bytes, (int)length).ToArray();
            _ = ((delegate* unmanaged<nint, int>)Method(buffer, 4))(buffer);
            Release(buffer);
            Release(sample);
            return (time / 1e7, data);
        }
    }

    private static int Number(nint attributes, Guid key)
    {
        uint value;
        return ((delegate* unmanaged<nint, Guid*, uint*, int>)Method(attributes, 7))(attributes, &key, &value) >= 0 ? (int)value : -1;
    }

    private static (int, int) Two(nint attributes, Guid key)
    {
        ulong value;
        Assert.True(((delegate* unmanaged<nint, Guid*, ulong*, int>)Method(attributes, 8))(attributes, &key, &value) >= 0);
        return ((int)(value >> 32), (int)value);
    }
}
