using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace FacetStage.WholeFilm;

/// <summary>
/// Tells whether bytes are the same, fast enough to do it to each picture while a film is written: a slow one would change what is looked for. One changed byte always gives another number, and more of them
/// in all likelihood. Nothing to protect something with.
/// </summary>
internal sealed class Fingerprint
{
    private const int Lanes = 8, Block = Lanes * sizeof(ulong);
    private const ulong Odd = 0x9E3779B97F4A7C15;

    private readonly ulong[] _lanes = [1, 2, 3, 4, 5, 6, 7, 8];

    /// <param name="bytes">What does not fill the last 64 of them is filled with zeros, so the same bytes in other pieces give another number.</param>
    public Fingerprint Add(ReadOnlySpan<byte> bytes)
    {
        var whole = bytes.Length / Block * Block;
        Mix(MemoryMarshal.Cast<byte, ulong>(bytes[..whole]));
        if (whole < bytes.Length)
        {
            Span<byte> rest = stackalloc byte[Block];
            rest.Clear();
            bytes[whole..].CopyTo(rest);
            Mix(MemoryMarshal.Cast<byte, ulong>(rest));
        }

        return this;
    }

    private void Mix(ReadOnlySpan<ulong> words)
    {
        var (a, b, c, d, e, f, g, h) = (_lanes[0], _lanes[1], _lanes[2], _lanes[3], _lanes[4], _lanes[5], _lanes[6], _lanes[7]);
        for (var i = 0; i + Lanes <= words.Length; i += Lanes)
        {
            var eight = words.Slice(i, Lanes);
            a = Next(a, eight[0]);
            b = Next(b, eight[1]);
            c = Next(c, eight[2]);
            d = Next(d, eight[3]);
            e = Next(e, eight[4]);
            f = Next(f, eight[5]);
            g = Next(g, eight[6]);
            h = Next(h, eight[7]);
        }

        (_lanes[0], _lanes[1], _lanes[2], _lanes[3], _lanes[4], _lanes[5], _lanes[6], _lanes[7]) = (a, b, c, d, e, f, g, h);

        // Each step can be undone, so two that differ once stay different.
        static ulong Next(ulong lane, ulong word) => BitOperations.RotateLeft(lane ^ word, 29) * Odd;
    }

    /// <summary>A picture, row by row from the top, whichever way it lies in memory.</summary>
    public static string OfPicture(ReadOnlySpan<byte> bgra, int width, bool isUpsideDown)
    {
        var (all, row) = (new Fingerprint(), width * 4);
        for (var at = 0; at < bgra.Length; at += row)
        {
            all.Add(bgra.Slice(isUpsideDown ? bgra.Length - row - at : at, row));
        }

        return all.ToString();
    }

    public override string ToString()
    {
        var bytes = new byte[Block];
        for (var i = 0; i < Lanes; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(i * sizeof(ulong)), _lanes[i]);
        }

        return Convert.ToHexString(SHA256.HashData(bytes), 0, 12);
    }
}
