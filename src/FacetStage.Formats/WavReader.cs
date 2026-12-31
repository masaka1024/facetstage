using System.Buffers.Binary;
using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>Uncompressed sound.</summary>
/// <param name="BitsPerSample">8 (unsigned), 16, 24 or 32; always 32 when <paramref name="IsFloat"/>.</param>
/// <param name="Samples">Whole frames of one sample for each channel, little-endian.</param>
public sealed record WavData(int Channels, int SampleRate, int BitsPerSample, bool IsFloat, ImmutableArray<byte> Samples)
{
    public int BlockSize => Channels * BitsPerSample / 8;

    public double Seconds => (double)(Samples.Length / BlockSize) / SampleRate;
}

/// <summary>Reads RIFF WAVE files with PCM of 8, 16, 24 or 32 bits or 32-bit floating point.</summary>
public static class WavReader
{
    private const int Pcm = 1, Float = 3, Extensible = 0xFFFE, MaxChannels = 32, MaxRate = 1_000_000;

    /// <exception cref="FormatException">This is not a WAV file, or its sound is compressed.</exception>
    public static WavData Read(Stream stream)
    {
        var r = new ByteReader(stream, "WAV");
        var isRiff = r.Bytes(4).SequenceEqual("RIFF"u8);
        r.Bytes(4);    // the size, often wrong
        if (!r.Bytes(4).SequenceEqual("WAVE"u8) || !isRiff)
        {
            throw r.Error("WAVファイルではありません");
        }

        WavData? format = null;
        while (r.Remaining >= 8)
        {
            var kind = r.Bytes(4);
            // Programs that write while recording leave a wrong size for the data; then all that is there belongs to it.
            var size = (int)Math.Min((uint)r.I32(), r.Remaining);
            if (kind.SequenceEqual("data"u8))
            {
                if (format is null)
                {
                    throw r.Error("音の種類が書かれていません");
                }

                var samples = r.Bytes(size);
                if (size == 0)
                {
                    // A recorder that was interrupted leaves 0. But a sound can be empty, with other chunks behind it.
                    var rest = r.Bytes(r.Remaining);
                    samples = AreChunks(rest) ? [] : rest;
                }

                return format with { Samples = samples[..(samples.Length - (samples.Length % format.BlockSize))].ToImmutableArray() };
            }

            if (kind.SequenceEqual("fmt "u8))
            {
                r.Section("音の種類");
                format = ReadFormat(r, size);
            }
            else
            {
                r.Bytes(size);
            }

            r.Bytes(Math.Min(size & 1, r.Remaining));
        }

        throw r.Error("音のデータがありません");
    }

    /// <summary>Whether this consists of whole chunks: four letters, a size, and as much data. Sound practically never does.</summary>
    private static bool AreChunks(ReadOnlySpan<byte> bytes)
    {
        while (bytes.Length >= 8 && !bytes[..4].ContainsAnyExceptInRange((byte)' ', (byte)'~'))
        {
            long size = 8L + BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
            size += size < bytes.Length ? size & 1 : 0;    // some programs leave out the last zero
            if (size > bytes.Length)
            {
                return false;
            }

            bytes = bytes[(int)size..];
        }

        return bytes.IsEmpty;
    }

    private static WavData ReadFormat(ByteReader r, int size)
    {
        if (size < 16)
        {
            throw r.Error("データが途中で終わっています");
        }

        int kind = r.U16(), channels = r.U16(), rate = r.I32();
        r.Bytes(6);    // follow from the others
        int bits = r.U16();
        var rest = size - 16;
        if (kind == Extensible && rest >= 10)
        {
            r.Bytes(8);
            kind = r.U16();
            rest -= 10;
        }

        r.Bytes(rest);
        if (!(kind == Pcm && bits is 8 or 16 or 24 or 32) && !(kind == Float && bits == 32))
        {
            throw r.Error($"圧縮した音など、対応していない種類（{kind}、{bits}ビット）です");
        }

        if (channels is < 1 or > MaxChannels || rate is < 1 or > MaxRate)
        {
            throw r.Error($"チャンネル数 {channels}、1秒のサンプル数 {rate} が正しくありません");
        }

        return new WavData(channels, rate, bits, kind == Float, []);
    }
}
