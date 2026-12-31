using System.Buffers.Binary;
using System.Runtime.InteropServices;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>The sound of a project, as <see cref="Playback"/> uses it.</summary>
internal interface ISoundOutput
{
    /// <summary>False when the last attempt to play did not find a device that takes this sound.</summary>
    bool Available { get; }

    /// <summary>Plays from a time of the sound on, whatever was played before. Nothing beyond its end.</summary>
    /// <param name="length">Only so much, and then it is silent by itself; null for all the rest.</param>
    void Play(TimeSpan from, TimeSpan? length = null);

    void Stop();

    /// <summary>The device stands still: it is let go of, and the next <see cref="Play"/> opens one anew.</summary>
    void GiveUp();

    /// <summary>The time of the sound that can be heard now. Null while nothing is played, so also after its end and when the device is gone.</summary>
    TimeSpan? Position { get; }
}

/// <summary>
/// Plays a sound from memory. The device gets all that is to be heard at once: so there is nothing that has to be there in time while a picture takes long.
/// Safe for several threads.
/// </summary>
/// <param name="device">Null for the one of the PC.</param>
internal sealed class SoundOutput(WavData sound, IWaveDevice? device = null) : ISoundOutput, IDisposable
{
    private readonly Lock _gate = new();
    private readonly IWaveDevice _device = device ?? new WaveDevice();

    /// <summary>What the device gets: the sound as it is, or converted when that was refused.</summary>
    private WavData _sound = sound;
    private bool _isOpen;
    private bool _isDisposed;

    /// <summary>Holds the samples where they are while the device plays them.</summary>
    private GCHandle _held;

    /// <summary>Where playing began, in samples of one channel. Then as the device counts: how much was played since, and what it said last, which has only 32 bits.</summary>
    private long _start, _played;
    private uint _said;

    public bool Available { get; private set; } = true;

    public void Play(TimeSpan from, TimeSpan? length = null)
    {
        lock (_gate)
        {
            End();
            var end = _sound.Samples.Length / _sound.BlockSize;
            _start = (long)Math.Clamp(from.TotalSeconds * _sound.SampleRate, 0, end);    // not rounded: never ahead of what was asked for
            if (_isDisposed || _start == end || !Open())
            {
                return;
            }

            var at = (int)_start * _sound.BlockSize;
            _held = GCHandle.Alloc(ImmutableCollectionsMarshal.AsArray(_sound.Samples)!, GCHandleType.Pinned);
            (_played, _said) = (0, 0);
            var count = length is { } piece ? (int)Math.Clamp(piece.TotalSeconds * _sound.SampleRate, 1, end - _start) : end - (int)_start;
            if (!_device.Write(_held.AddrOfPinnedObject() + at, count * _sound.BlockSize))
            {
                _held.Free();
                Close();
                Available = false;
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            End();
        }
    }

    public void GiveUp()
    {
        lock (_gate)
        {
            End();
            Close();
        }
    }

    public TimeSpan? Position
    {
        get
        {
            lock (_gate)
            {
                if (!_held.IsAllocated)
                {
                    return null;
                }

                if (_device.IsDone)
                {
                    End();
                    return null;
                }

                if (_device.Played is not { Count: var said } count)
                {
                    // It was taken away. The next Play looks for another one.
                    End();
                    Close();
                    return null;
                }

                // The difference is right also when the number has gone round; a small step back looks like a very large one on.
                if (unchecked(said - _said) is < uint.MaxValue / 2 and var more)
                {
                    (_played, _said) = (_played + more, said);
                }

                return TimeSpan.FromSeconds((_start + ((double)_played / (count.IsInBytes ? _sound.BlockSize : 1))) / _sound.SampleRate);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            End();
            Close();
            _isDisposed = true;
        }
    }

    private bool Open()
    {
        if (_isOpen)
        {
            return true;
        }

        var opening = _device.Open(FormatOf(_sound));
        if (opening == WaveOpening.FormatRefused && _sound is not { BitsPerSample: 16, Channels: <= 2 })
        {
            // All of them know this one.
            var simple = Simplify(_sound);
            opening = _device.Open(FormatOf(simple));
            _sound = opening == WaveOpening.Opened ? simple : _sound;
        }

        return _isOpen = Available = opening == WaveOpening.Opened;

        static WaveFormat FormatOf(WavData sound) => new(sound.Channels, sound.SampleRate, sound.BitsPerSample, sound.IsFloat);
    }

    private void Close()
    {
        if (_isOpen)
        {
            _device.Close();
            _isOpen = false;
        }
    }

    /// <summary>Silent, and the device has let go of the samples.</summary>
    private void End()
    {
        if (!_held.IsAllocated)
        {
            return;
        }

        if (_device.Reset())
        {
            _held.Free();
            return;
        }

        // It may still read them, so they stay for as long as the program lasts, and this device is not used again.
        _held = default;
        Close();
    }

    /// <summary>16 bits, and of more than two channels the first two, which are the left and the right one.</summary>
    private static WavData Simplify(WavData sound)
    {
        var (channels, size) = (Math.Min(sound.Channels, 2), sound.BitsPerSample / 8);
        var blocks = sound.Samples.Length / sound.BlockSize;
        var from = sound.Samples.AsSpan();
        var to = new byte[blocks * channels * 2];
        for (var i = 0; i < blocks * channels; i++)
        {
            var sample = from[(((i / channels) * sound.BlockSize) + (i % channels * size))..][..size];
            var value = sound.IsFloat ? (short)Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(sample) * 32768, short.MinValue, short.MaxValue)
                : size == 1 ? (short)((sample[0] - 128) << 8)
                : BinaryPrimitives.ReadInt16LittleEndian(sample[^2..]);
            BinaryPrimitives.WriteInt16LittleEndian(to.AsSpan(i * 2), value);
        }

        return new WavData(channels, sound.SampleRate, 16, false, ImmutableCollectionsMarshal.AsImmutableArray(to));
    }
}
