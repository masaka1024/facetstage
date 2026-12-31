using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>
/// Writes a film as AVI. The file has parts of 1 GB (OpenDML), so it can be of any size; the first part has the old index, too, for old programs.
/// The sound is written as it is, in pieces of one second before the pictures of that second. It begins with the first picture and ends with the last at
/// the latest. A shorter one ends where it ends, as with MMD: no silence is added.
/// </summary>
public sealed class AviWriter : IDisposable
{
    private const int PartHead = 24, IndexHead = 32, ListEntry = 16, MaxParts = 1 << 20;

    /// <param name="Position">Of its name; the data is 8 bytes behind.</param>
    private readonly record struct Chunk(bool IsSound, bool IsKey, long Position, int Size);

    /// <summary>The index of one part for one stream.</summary>
    /// <param name="Duration">Pictures, or samples of all channels.</param>
    private readonly record struct Index(long Position, int Size, long Duration);

    private readonly Stream _stream;
    private readonly AviVideo _video;
    private readonly WavData? _sound;
    private readonly int _planned;
    private readonly long _segment;
    private readonly int _capacity;

    /// <summary>Of the part that is being written. Without any the part is not there yet, except for the first.</summary>
    private readonly List<Chunk> _chunks = [];

    private readonly List<Index> _pictureIndexes = [], _soundIndexes = [];

    private long _partStart;

    /// <summary>Behind the last whole chunk. The file itself is longer, with room for the indexes.</summary>
    private long _end;

    private int _count, _largest, _firstPictures;
    private long _soundFrames;
    private uint _firstSize, _firstMovi;

    /// <summary>The last sound in a closed part, and where its size is written.</summary>
    private (Chunk Chunk, long[] Sizes)? _lastSound;

    private bool _isFinished;

    /// <param name="stream">Must be seekable, as sizes and indexes are filled in later. It is written from its beginning, and closed by <see cref="Dispose"/>.</param>
    /// <param name="pictures">How many will come at most: room for the list of indexes is left at the beginning.</param>
    public AviWriter(Stream stream, AviVideo video, WavData? sound, int pictures)
        : this(stream, video, sound, pictures, AviFormat.SegmentSize)
    {
    }

    /// <param name="segment">The largest size of a part, unless a single picture is larger.</param>
    internal AviWriter(Stream stream, AviVideo video, WavData? sound, int pictures, long segment)
    {
        if (!stream.CanSeek || !stream.CanWrite)
        {
            throw new ArgumentException("The stream must be seekable and writable.", nameof(stream));
        }

        if (video.Width <= 0 || video.Height <= 0 || video.Rate <= 0 || video.Scale <= 0 || video.Format.IsDefault || video.Format.Length < AviFormat.HeaderSize)
        {
            throw new ArgumentException("The size, the rate or the format is missing.", nameof(video));
        }

        if (sound is not null && (sound.BlockSize <= 0 || sound.SampleRate <= 0 || sound.Samples.IsDefault))
        {
            throw new ArgumentException("The sound has no format.", nameof(sound));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(pictures);
        (_stream, _video, _sound, _planned, _segment) = (stream, video, sound, pictures, segment);

        // Two parts in a row are larger than one may be, as the second begins where the first is full. Compression hardly ever makes a picture larger.
        var all = pictures * (((long)video.Width * video.Height * 4) + 1024) + (SoundUntil(pictures) * (sound?.BlockSize ?? 0));
        _capacity = (int)Math.Min((all / (segment / 2)) + 16, MaxParts);
        var header = Header();
        WriteAt(0, header);
        _end = header.Length;
    }

    /// <summary>
    /// Adds the next picture. Room for the indexes is taken first: when the disk is full this throws and changes nothing, and <see cref="Finish"/> still makes a
    /// whole film of the pictures before.
    /// </summary>
    /// <param name="picture">As the format says; without compression with the bottom row first. An empty one of a codec means that nothing has changed.</param>
    /// <param name="isKey">Whether it can be shown without the pictures before it.</param>
    public void Add(ReadOnlySpan<byte> picture, bool isKey)
    {
        if (_isFinished || _count >= _planned)
        {
            throw new InvalidOperationException(_isFinished ? "The film is finished." : "More pictures than planned.");
        }

        if (_video.Compression == 0 && picture.Length != AviFormat.PictureSize(_video))
        {
            throw new ArgumentException($"{picture.Length} bytes instead of {AviFormat.PictureSize(_video)}.", nameof(picture));
        }

        // Every second that begins before this picture ends.
        var seconds = (((_count + 1L) * _video.Scale) + _video.Rate - 1) / _video.Rate;
        var soundEnd = _sound is null ? 0 : Math.Min(seconds * _sound.SampleRate, SoundUntil(_planned));
        var pieces = _sound is null ? 0 : (int)((soundEnd - _soundFrames + _sound.SampleRate - 1) / _sound.SampleRate);
        var need = 8 + Even(picture.Length) + ((soundEnd - _soundFrames) * (_sound?.BlockSize ?? 0)) + (pieces * 9L);
        if (_chunks.Count > 0 && _end + need + IndexSize(1 + pieces) - _partStart > _segment)
        {
            ClosePart();
        }

        var at = _end;
        var isNewPart = _chunks.Count == 0 && _pictureIndexes.Count > 0;
        if (isNewPart)
        {
            if (_pictureIndexes.Count == _capacity)
            {
                throw new InvalidOperationException("The pictures are much larger than planned.");
            }

            at += PartHead;
        }

        var size = at + need + IndexSize(1 + pieces);
        if (_stream.Length < size)
        {
            _stream.SetLength(size);
        }

        if (isNewPart)
        {
            WriteAt(_end, [.. "RIFF\0\0\0\0AVIXLIST\0\0\0\0movi"u8]);
        }

        var chunks = new List<Chunk>(1 + pieces);
        for (var from = _soundFrames; from < soundEnd;)
        {
            var to = Math.Min(from + _sound!.SampleRate, soundEnd);
            WriteChunk(_sound.Samples.AsSpan((int)(from * _sound.BlockSize), (int)(to - from) * _sound.BlockSize), true, true);
            from = to;
        }

        WriteChunk(picture, false, isKey);
        (_partStart, _end, _soundFrames) = (isNewPart ? _end : _partStart, at, soundEnd);
        _chunks.AddRange(chunks);
        _count++;

        void WriteChunk(ReadOnlySpan<byte> data, bool isSound, bool isKeyChunk)
        {
            chunks.Add(new Chunk(isSound, isKeyChunk, at, data.Length));
            Span<byte> head = stackalloc byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(head, NameOf(isSound));
            BinaryPrimitives.WriteInt32LittleEndian(head[4..], data.Length);
            WriteAt(at, head);
            _stream.Write(data);
            if ((data.Length & 1) != 0)
            {
                _stream.WriteByte(0);
            }

            at += 8 + Even(data.Length);
            _largest = Math.Max(_largest, data.Length);
        }
    }

    /// <summary>Makes a whole file of what is there; also before all planned pictures have come. Without it a reader has to search for the pictures.</summary>
    public void Finish()
    {
        if (_isFinished)
        {
            return;
        }

        if (_chunks.Count > 0 || _pictureIndexes.Count == 0)
        {
            ClosePart();
        }

        CutSound();
        WriteAt(0, Header());
        _stream.SetLength(_end);
        _stream.Flush();
        _isFinished = true;
    }

    /// <summary>Closes the stream. Does not finish the film.</summary>
    public void Dispose() => _stream.Dispose();

    private static long Even(long size) => size + (size & 1);

    /// <summary>Samples of all channels that belong to so many pictures, as far as there are any.</summary>
    private long SoundUntil(int pictures) => _sound is null ? 0 : (long)Int128.Min((Int128)pictures * _video.Scale * _sound.SampleRate / _video.Rate, _sound.Samples.Length / _sound.BlockSize);

    /// <summary>Bytes of sound in a second.</summary>
    private int SoundRate => _sound is null ? 0 : _sound.SampleRate * _sound.BlockSize;

    private uint NameOf(bool isSound) => AviFormat.Code(isSound ? "01wb" : _video.Compression == 0 ? "00db" : "00dc");

    /// <summary>What <see cref="ClosePart"/> will write when so many more chunks have come, at most.</summary>
    private long IndexSize(int more) => (2 * IndexHead) + ((_chunks.Count + more) * 8L) + (_pictureIndexes.Count == 0 ? 8 + ((_chunks.Count + more) * 16L) : 0);

    private void WriteAt(long position, ReadOnlySpan<byte> bytes)
    {
        _stream.Position = position;
        _stream.Write(bytes);
    }

    private void WriteAt(long position, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        WriteAt(position, bytes);
    }

    /// <summary>Writes the indexes behind the chunks and fills in the sizes. The room for it was taken before.</summary>
    private void ClosePart()
    {
        var isFirst = _pictureIndexes.Count == 0;
        using var memory = new MemoryStream();
        using var w = new BinaryWriter(memory);
        var pictures = WriteIndex(false);
        var hasSound = _chunks.Exists(c => c.IsSound);
        var sound = hasSound ? WriteIndex(true) : default;
        var soundSize = _end + memory.Length - 4;

        // The data of the first part begins behind the header, that of others behind their head.
        var movi = isFirst ? HeaderLength() - 4 : _partStart + PartHead - 4;
        var moviEnd = _end + memory.Length;
        var oldSoundSize = 0L;
        if (isFirst)
        {
            w.Write("idx1"u8);
            w.Write(_chunks.Count * ListEntry);
            foreach (var chunk in _chunks)
            {
                w.Write(NameOf(chunk.IsSound));
                w.Write(chunk.IsKey ? AviFormat.OldKey : 0);
                w.Write((uint)(chunk.Position - movi));
                oldSoundSize = chunk.IsSound ? _end + memory.Length : oldSoundSize;
                w.Write(chunk.Size);
            }
        }

        var end = _end + memory.Length;
        WriteAt(_end, memory.GetBuffer().AsSpan(0, (int)memory.Length));
        var (size, moviSize) = ((uint)(end - _partStart - 8), (uint)(moviEnd - movi));
        if (isFirst)
        {
            (_firstSize, _firstMovi, _firstPictures) = (size, moviSize, (int)pictures.Duration);
        }
        else
        {
            WriteAt(_partStart + 4, size);
            WriteAt(movi - 4, moviSize);
        }

        if (hasSound)
        {
            var last = _chunks.FindLast(c => c.IsSound);
            _lastSound = (last, isFirst ? [last.Position + 4, soundSize, oldSoundSize] : [last.Position + 4, soundSize]);
            _soundIndexes.Add(sound);
        }

        _pictureIndexes.Add(pictures);
        _chunks.Clear();
        _end = end;
        WriteAt(0, Header());

        Index WriteIndex(bool isSound)
        {
            var chunks = _chunks.FindAll(c => c.IsSound == isSound);
            var position = _end + memory.Length;
            w.Write(isSound ? "ix01"u8 : "ix00"u8);
            w.Write(IndexHead - 8 + (chunks.Count * 8));
            w.Write((ushort)2);    // numbers for each chunk
            w.Write((ushort)0x100);    // an index of chunks
            w.Write(chunks.Count);
            w.Write(NameOf(isSound));
            w.Write(_partStart);
            w.Write(0);
            foreach (var chunk in chunks)
            {
                w.Write((uint)(chunk.Position + 8 - _partStart));
                w.Write((uint)chunk.Size | (chunk.IsKey ? 0 : AviFormat.NoKey));
            }

            return new Index(position, IndexHead + (chunks.Count * 8), isSound ? chunks.Sum(c => (long)c.Size) / _sound!.BlockSize : chunks.Count);
        }
    }

    /// <summary>When the film ends earlier than planned, the last second of sound can be longer than the pictures. The rest of it becomes a chunk that says nothing.</summary>
    private void CutSound()
    {
        var surplus = _soundFrames - SoundUntil(_count);
        if (_lastSound is not { } last || surplus <= 0)
        {
            return;
        }

        var size = Math.Max(last.Chunk.Size - (surplus * _sound!.BlockSize), 0);
        var rest = Even(last.Chunk.Size) - Even(size);
        if (rest < 8)
        {
            return;    // no room for a chunk; that little is not heard
        }

        surplus = (last.Chunk.Size - size) / _sound.BlockSize;
        WriteAt(last.Chunk.Position + 8 + Even(size), [.. "JUNK"u8]);
        WriteAt(last.Chunk.Position + 12 + Even(size), (uint)(rest - 8));
        foreach (var position in last.Sizes)
        {
            WriteAt(position, (uint)size);
        }

        _soundFrames -= surplus;
        _soundIndexes[^1] = _soundIndexes[^1] with { Duration = _soundIndexes[^1].Duration - surplus };
        _lastSound = null;
    }

    private long HeaderLength()
    {
        var (list, format) = ((long)IndexHead + (_capacity * ListEntry), Even(_video.Format.Length));
        return 12 + 12 + 64 + (12 + 64 + 8 + format + list) + (_sound is null ? 0 : 12 + 64 + 26 + list) + (12 + 256) + 12;
    }

    /// <summary>Everything before the first chunk, with what is known now. Always as long.</summary>
    private byte[] Header()
    {
        var length = HeaderLength();
        var memory = new MemoryStream(new byte[length]);
        var w = new BinaryWriter(memory);
        w.Write("RIFF"u8);
        w.Write(_firstSize);
        w.Write("AVI LIST"u8);
        w.Write((uint)(length - 32));
        w.Write("hdrlavih"u8);
        w.Write(56);
        w.Write((uint)Math.Min(1_000_000L * _video.Scale / _video.Rate, uint.MaxValue));
        w.Write((uint)Math.Min(((double)_largest * _video.Rate / _video.Scale) + ((double)SoundRate), uint.MaxValue));
        w.Write(0);
        w.Write(0x910);    // has an index, sound among the pictures, key pictures are marked
        w.Write(_firstPictures);
        w.Write(0);
        w.Write(_sound is null ? 1 : 2);
        w.Write(_largest);
        w.Write(_video.Width);
        w.Write(_video.Height);
        w.Write(new byte[16]);

        StreamHeader("vids", _video.Compression, _video.Scale, (uint)_video.Rate, _count, 0, _video.Format.AsSpan(), _pictureIndexes);
        if (_sound is not null)
        {
            var format = new byte[18];
            BinaryPrimitives.WriteUInt16LittleEndian(format, (ushort)(_sound.IsFloat ? 3 : 1));
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(2), (ushort)_sound.Channels);
            BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(4), _sound.SampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(format.AsSpan(8), SoundRate);
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(12), (ushort)_sound.BlockSize);
            BinaryPrimitives.WriteUInt16LittleEndian(format.AsSpan(14), (ushort)_sound.BitsPerSample);
            StreamHeader("auds", 0, _sound.BlockSize, (uint)SoundRate, _soundFrames, _sound.BlockSize, format, _soundIndexes);
        }

        w.Write("LIST"u8);
        w.Write(260);
        w.Write("odmldmlh"u8);
        w.Write(248);
        w.Write(_count);
        w.Write(new byte[244]);
        w.Write("LIST"u8);
        w.Write(_firstMovi);
        w.Write("movi"u8);
        return memory.ToArray();

        void StreamHeader(string kind, uint handler, int scale, uint rate, long duration, int sampleSize, ReadOnlySpan<byte> format, List<Index> indexes)
        {
            var isSound = kind == "auds";
            w.Write("LIST"u8);
            w.Write((uint)(4 + 64 + 8 + Even(format.Length) + IndexHead + (_capacity * ListEntry)));
            w.Write("strlstrh"u8);
            w.Write(56);
            w.Write(AviFormat.Code(kind));
            w.Write(handler);
            w.Write(new byte[12]);
            w.Write(scale);
            w.Write(rate);
            w.Write(0);
            w.Write((uint)duration);
            w.Write(isSound ? SoundRate : _largest);
            w.Write(-1);    // the quality: not known
            w.Write(sampleSize);
            w.Write(0);
            w.Write((ushort)(isSound ? 0 : _video.Width));
            w.Write((ushort)(isSound ? 0 : _video.Height));
            w.Write("strf"u8);
            w.Write(format.Length);
            w.Write(format);
            w.Write(new byte[format.Length & 1]);
            w.Write("indx"u8);
            w.Write(IndexHead - 8 + (_capacity * ListEntry));
            w.Write((ushort)4);    // numbers for each index
            w.Write((ushort)0);    // an index of indexes
            w.Write(indexes.Count);
            w.Write(NameOf(isSound));
            w.Write(new byte[12]);
            foreach (var index in indexes)
            {
                w.Write(index.Position);
                w.Write(index.Size);
                w.Write((uint)index.Duration);
            }

            w.Write(new byte[(_capacity - indexes.Count) * ListEntry]);
        }
    }
}
