using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Film;

/// <summary>The sound of a film as an AAC encoder takes it: 16 bits, one or two channels, 44100 or 48000 in a second. Another one becomes two channels with 48000. It is made piece by piece.</summary>
internal sealed class FilmSound
{
    private const int UsualRate = 48000;

    /// <summary>How far the filter reaches to each side, in waves of the highest tone that stays; and how much of what the lower rate can have stays.</summary>
    private const int Reach = 32;
    private const double Stays = 0.95;

    /// <summary>Most rates have few places between two samples; of others the nearest of so many is taken.</summary>
    private const int MostPlaces = 4096;

    private readonly WavData _sound;
    private readonly int _start, _frames;
    private readonly bool _fits;

    /// <summary>For each place between two samples what those around it count; null when the rate is right.</summary>
    private readonly float[][]? _filter;
    private readonly (float Left, float Right)[] _mix;
    private long _done;

    private FilmSound(WavData sound, int start, int frames)
    {
        (_sound, _start, _frames, _mix) = (sound, start, frames, MixOf(sound.Channels));
        _fits = sound is { BitsPerSample: 16, Channels: 1 or 2, SampleRate: 44100 or UsualRate };
        (Channels, Rate) = _fits ? (sound.Channels, sound.SampleRate) : (2, UsualRate);
        Count = _fits ? frames - start : (long)(frames - start) * UsualRate / sound.SampleRate;
        _filter = _fits || sound.SampleRate == UsualRate ? null : FilterOf(sound.SampleRate);
    }

    public int Channels { get; }

    public int Rate { get; }

    /// <summary>Of samples for each channel.</summary>
    private long Count { get; }

    /// <param name="first">Frame of the project with which the film begins; the sound begins at frame 0.</param>
    /// <returns>Null when nothing is heard from there on.</returns>
    public static FilmSound? From(WavData? sound, int first)
    {
        const int framesInSecond = 30;
        if (sound is null)
        {
            return null;
        }

        var frames = sound.Samples.Length / sound.BlockSize;
        var start = Math.Round(first / (double)framesInSecond * sound.SampleRate);
        var made = start < frames ? new FilmSound(sound, (int)start, frames) : null;
        return made is { Count: > 0 } ? made : null;
    }

    /// <summary>What comes next, for all channels in turn.</summary>
    /// <param name="count">For each channel. At the end there are fewer, and then none.</param>
    public short[] Take(int count)
    {
        count = (int)Math.Min(count, Count - _done);
        var made = new short[count * Channels];
        if (_fits)
        {
            _sound.Samples.AsSpan((int)(_start + _done) * _sound.BlockSize, made.Length * 2).CopyTo(MemoryMarshal.AsBytes(made.AsSpan()));
        }
        else if (count > 0)
        {
            Convert(made, count);
        }

        _done += count;
        return made;
    }

    private void Convert(short[] made, int count)
    {
        var taps = _filter?[0].Length ?? 1;
        var before = (taps - 1) / 2;
        var from = At(_done).Frame - before;
        var length = (int)(At(_done + count - 1).Frame - from) + taps;
        var (left, right) = (new float[length], new float[length]);
        for (var i = 0; i < length; i++)
        {
            if (from + i >= 0 && from + i < _frames)
            {
                (left[i], right[i]) = Read((int)(from + i));
            }
        }

        for (var i = 0; i < count; i++)
        {
            var (frame, place) = At(_done + i);
            var at = (int)(frame - before - from);
            (made[i * 2], made[(i * 2) + 1]) = _filter is null ? (Whole(left[at]), Whole(right[at])) : (Whole(Filtered(left.AsSpan(at, taps), _filter[place])), Whole(Filtered(right.AsSpan(at, taps), _filter[place])));
        }

        static short Whole(float value) => (short)Math.Clamp(MathF.Round(value * 32768), short.MinValue, short.MaxValue);
    }

    /// <summary>The sample at or before a new one, and which place it has up to the next.</summary>
    private (long Frame, int Place) At(long made)
    {
        var place = made * _sound.SampleRate;
        var (frame, rest) = (place / UsualRate, place % UsualRate);
        var between = _filter is null ? 0 : (int)Math.Round(rest * (double)_filter.Length / UsualRate);
        return between == _filter?.Length ? (_start + frame + 1, 0) : (_start + frame, between);
    }

    private static float Filtered(ReadOnlySpan<float> samples, ReadOnlySpan<float> filter)
    {
        var sum = Vector<float>.Zero;
        var i = 0;
        for (; i <= filter.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            sum += new Vector<float>(samples[i..]) * new Vector<float>(filter[i..]);
        }

        var all = Vector.Sum(sum);
        for (; i < filter.Length; i++)
        {
            all += samples[i] * filter[i];
        }

        return all;
    }

    private (float Left, float Right) Read(int frame)
    {
        var (size, all) = (_sound.BitsPerSample / 8, (Left: 0f, Right: 0f));
        var samples = _sound.Samples.AsSpan(frame * _sound.BlockSize, _sound.BlockSize);
        for (var channel = 0; channel < _mix.Length; channel++)
        {
            var sample = samples.Slice(channel * size, size);
            var value = (size, _sound.IsFloat) switch
            {
                (1, _) => (sample[0] - 128) / 128f,
                (2, _) => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
                (3, _) => (sample[0] | (sample[1] << 8) | ((sbyte)sample[2] << 16)) / 8388608f,
                (_, false) => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f,
                _ => BinaryPrimitives.ReadSingleLittleEndian(sample) is var number && float.IsFinite(number) ? number : 0,
            };
            all = (all.Left + (value * _mix[channel].Left), all.Right + (value * _mix[channel].Right));
        }

        return all;
    }

    /// <summary>How each channel is heard on the two sides, in the order that WAV has. The deep one is left out, as every player does. Never louder than the loudest can be.</summary>
    private static (float Left, float Right)[] MixOf(int channels)
    {
        const float less = 0.70710678f;
        (float, float) left = (1, 0), right = (0, 1), middle = (less, less), deep = (0, 0), behindLeft = (less, 0), behindRight = (0, less);
        (float Left, float Right)[] mix = channels switch
        {
            1 => [(1, 1)],
            2 => [left, right],
            3 => [left, right, middle],
            4 => [left, right, behindLeft, behindRight],
            5 => [left, right, middle, behindLeft, behindRight],
            6 => [left, right, middle, deep, behindLeft, behindRight],
            7 => [left, right, middle, deep, middle, behindLeft, behindRight],
            8 => [left, right, middle, deep, behindLeft, behindRight, behindLeft, behindRight],
            _ => [.. Enumerable.Range(0, channels).Select(i => i % 2 == 0 ? left : right)],
        };
        var most = Math.Max(mix.Sum(channel => channel.Left), mix.Sum(channel => channel.Right));
        return [.. mix.Select(channel => (channel.Left / most, channel.Right / most))];
    }

    private static float[][] FilterOf(int rate)
    {
        var places = (int)Math.Min(UsualRate / (long)BigInteger.GreatestCommonDivisor(rate, UsualRate), MostPlaces);
        var highest = Stays * Math.Min(1, UsualRate / (double)rate);
        var reach = (int)Math.Ceiling(Reach / highest);
        var filter = new float[places][];
        for (var place = 0; place < places; place++)
        {
            // The new sample lies behind the one in the middle by this much.
            var behind = place / (double)places;
            var weights = Enumerable.Range(-reach, (2 * reach) + 2).Select(i => Weight(i - behind)).ToArray();
            var all = weights.Sum();
            filter[place] = [.. weights.Select(weight => (float)(weight / all))];
        }

        return filter;

        double Weight(double distance)
        {
            var (angle, edge) = (Math.PI * distance * highest, distance / (reach + 1));
            return Math.Abs(edge) >= 1 ? 0 : (Math.Abs(angle) < 1e-9 ? 1 : Math.Sin(angle) / angle) * (0.42 + (0.5 * Math.Cos(Math.PI * edge)) + (0.08 * Math.Cos(2 * Math.PI * edge)));
        }
    }
}
