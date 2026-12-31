using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Formats;

namespace FacetStage.Tests;

public sealed partial class AviTests
{
    /// <summary>A picture that no other number gives.</summary>
    private static byte[] Picture(int size, int number)
    {
        var bytes = new byte[size];
        new Random(number).NextBytes(bytes);
        return bytes;
    }

    private static WavData Tone(double seconds, int rate = 8000, int channels = 2) =>
        new(channels, rate, 16, false, [.. Picture((int)(seconds * rate) * channels * 2, 12345)]);

    /// <summary>The film as a file. Pictures of 4 bytes per pixel, every third a key.</summary>
    private static byte[] Write(AviVideo video, WavData? sound, int planned, int pictures, long segment = AviFormat.SegmentSize)
    {
        var stream = new MemoryStream();
        using (var writer = new AviWriter(stream, video, sound, planned, segment))
        {
            for (var i = 0; i < pictures; i++)
            {
                writer.Add(Picture(AviFormat.PictureSize(video), i), i % 3 == 0);
            }

            writer.Finish();
        }

        return stream.ToArray();
    }

    private static AviReader Open(byte[] file) => AviReader.Open(new MemoryStream(file));

    private static void CheckPictures(AviReader film, int count)
    {
        Assert.Equal(count, film.Count);
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(Picture(AviFormat.PictureSize(film.Video), i), film.Read(i));
            Assert.Equal(i % 3 == 0, film.IsKey(i));
        }
    }

    private static (WavData Sound, int Pictures) ReadSound(byte[] file)
    {
        using var folder = new TempFolder();
        return AviSound.Read(folder.Write("a.avi", file));
    }

    private static int Find(byte[] file, string text, int from = 0) => file.AsSpan(from).IndexOf(Encoding.ASCII.GetBytes(text)) is >= 0 and var at ? at + from : -1;

    private static uint U32(byte[] file, int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));

    [Theory]
    [InlineData(30, 1)]
    [InlineData(10_000_000, 333_333)]
    [InlineData(1, 2)]
    public void Avi_WrittenAndRead_IsTheSame(int rate, int scale)
    {
        const int Count = 7;
        var video = AviVideo.Uncompressed(8, 6, 32, rate, scale);
        var sound = Tone(20);

        var file = Write(video, sound, Count, Count);

        using var film = Open(file);
        Assert.Equal((8, 6, 32, 0u, rate, scale), (film.Video.Width, film.Video.Height, film.Video.BitsPerPixel, film.Video.Compression, film.Video.Rate, film.Video.Scale));
        Assert.Equal(video.Format.AsSpan(), film.Video.Format.AsSpan());
        CheckPictures(film, Count);
        var (heard, pictures) = ReadSound(file);
        Assert.Equal(Count, pictures);
        Assert.Equal((2, 8000, 16), (heard.Channels, heard.SampleRate, heard.BitsPerSample));
        Assert.Equal((int)((long)Count * scale * 8000 / rate) * 4, heard.Samples.Length);
        Assert.Equal(sound.Samples.AsSpan(0, heard.Samples.Length), heard.Samples.AsSpan());
    }

    /// <summary>Every second of sound stands before the first picture of that second.</summary>
    [Fact]
    public void Avi_Sound_IsInSecondsBeforeThePictures()
    {
        var file = Write(AviVideo.Uncompressed(4, 4, 32, 3, 1), Tone(9), 7, 7);

        var order = new StringBuilder();
        for (var at = Find(file, "movi") + 4; Encoding.ASCII.GetString(file, at, 4) is "00db" or "01wb"; at += 8 + (int)U32(file, at + 4))
        {
            var isSound = file[at + 2] == 'w';
            order.Append(isSound ? 'S' : 'p');
            Assert.True(!isSound || U32(file, at + 4) == (order.ToString().Count(c => c == 'S') < 3 ? 32000 : 8000 / 3 * 4));
        }

        Assert.Equal("SpppSpppSp", order.ToString());
    }

    /// <summary>MMD does the same with the sound of 1.5 seconds in the recording "film".</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void Avi_ShortSound_IsNotMadeLonger(int bits)
    {
        var sound = new WavData(1, 1001, bits, false, [.. Enumerable.Repeat((byte)7, 1500 * bits / 8)]);

        var (heard, _) = ReadSound(Write(AviVideo.Uncompressed(4, 4, 32, 10, 1), sound, 30, 30));

        Assert.Equal(sound.Samples, heard.Samples);
    }

    /// <summary>Several parts, as beyond 1 GB, with every index checked against the chunks themselves.</summary>
    [Fact]
    public void Avi_InSeveralParts_IsTheSame()
    {
        const int Count = 40;
        var sound = Tone(9);
        var file = Write(AviVideo.Uncompressed(16, 16, 32, 5, 1), sound, Count, Count, 30_000);

        var parts = CheckStructure(new MemoryStream(file), 65_000);
        Assert.True(parts.Count > 3);
        Assert.Equal(Count, parts.Sum(p => p.Pictures));
        Assert.Equal((uint)parts[0].Pictures, U32(file, Find(file, "avih") + 8 + 16));
        Assert.Equal((uint)Count, U32(file, Find(file, "dmlh") + 8));
        Assert.Equal((uint)Count, U32(file, Find(file, "vids") + 32));
        using var film = Open(file);
        CheckPictures(film, Count);
        Assert.Equal(sound.Samples.AsSpan(0, 8 * 32000), ReadSound(file).Sound.Samples.AsSpan());
    }

    /// <summary>Reads the parts by the letter of the format, without the reader of the program.</summary>
    /// <returns>For every part how many pictures it has.</returns>
    private static List<(long Start, int Pictures)> CheckStructure(Stream stream, long largest)
    {
        var parts = new List<(long, int)>();
        var r = new BinaryReader(stream);
        string Name() => Encoding.ASCII.GetString(r.ReadBytes(4));
        var indexes = new Dictionary<long, (long Size, long Duration)>[2] { [], [] };
        stream.Position = 0;
        while (stream.Position < stream.Length)
        {
            var start = stream.Position;
            Assert.Equal("RIFF", Name());
            var end = r.ReadUInt32() + start + 8;
            Assert.InRange(end - start, 0, largest);
            Assert.True(end <= stream.Length);
            Assert.Equal(parts.Count == 0 ? "AVI " : "AVIX", Name());
            var chunks = new List<(string Name, long Data, uint Size)>();
            var (movi, pictures, old) = (0L, 0, 0);
            while (stream.Position < end)
            {
                var at = stream.Position;
                var (name, size) = (Name(), r.ReadUInt32());
                var next = at + 8 + size + (size & 1);
                Assert.True(next <= end);
                if (name == "LIST")
                {
                    switch (Name())
                    {
                        case "movi":
                            movi = at + 8;
                            continue;
                        case "hdrl" or "strl":
                            continue;
                    }
                }
                else if (name == "indx")
                {
                    stream.Position += 4;
                    var count = r.ReadInt32();
                    stream.Position += 16;
                    var which = indexes[0].Count == 0 ? 0 : 1;
                    for (var i = 0; i < count; i++)
                    {
                        indexes[which].Add(r.ReadInt64(), (r.ReadUInt32(), r.ReadUInt32()));
                    }
                }
                else if (name is "00db" or "01wb")
                {
                    chunks.Add((name, at + 8, size));
                    pictures += name == "00db" ? 1 : 0;
                }
                else if (name is "ix00" or "ix01")
                {
                    var which = name[3] - '0';
                    Assert.Equal(8L + size, indexes[which][at].Size);
                    Assert.Equal(0x01000002u, r.ReadUInt32());
                    var count = r.ReadInt32();
                    var kind = Name();
                    var start64 = r.ReadInt64();
                    r.ReadInt32();
                    var mine = chunks.Where(c => c.Name == kind).ToList();
                    Assert.Equal(mine.Count, count);
                    foreach (var chunk in mine)
                    {
                        Assert.Equal((chunk.Data, chunk.Size), (start64 + r.ReadUInt32(), r.ReadUInt32() & 0x7FFFFFFF));
                    }

                    Assert.Equal(which == 0 ? count : mine.Sum(c => c.Size) / 4, indexes[which][at].Duration);
                }
                else if (name == "idx1")
                {
                    Assert.Empty(parts);
                    old++;
                    Assert.Equal(chunks.Count * 16, (int)size);
                    foreach (var chunk in chunks)
                    {
                        Assert.Equal(chunk.Name, Name());
                        r.ReadUInt32();
                        Assert.Equal((chunk.Data - 8, chunk.Size), (movi + r.ReadUInt32(), r.ReadUInt32()));
                    }
                }

                stream.Position = next;
            }

            Assert.Equal(parts.Count == 0 ? 1 : 0, old);
            parts.Add((start, pictures));
        }

        Assert.Equal(parts.Count, indexes[0].Count);
        return parts;
    }

    [LibraryImport("avifil32.dll")]
    private static partial void AVIFileInit();

    [LibraryImport("avifil32.dll")]
    private static partial void AVIFileExit();

    [LibraryImport("avifil32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AVIStreamOpenFromFileW(out nint stream, string file, uint kind, int which, uint mode, nint handler);

    [LibraryImport("avifil32.dll")]
    private static partial int AVIStreamLength(nint stream);

    [LibraryImport("avifil32.dll")]
    private static partial int AVIStreamRead(nint stream, int start, int count, [Out] byte[] buffer, int size, out int bytes, out int samples);

    [LibraryImport("avifil32.dll")]
    private static partial uint AVIStreamRelease(nint stream);

    [Fact]
    public void Avi_Windows_ReadsIt()
    {
        const int Count = 61;
        var video = AviVideo.Uncompressed(10, 6, 24, 30, 1);
        var sound = Tone(5);
        using var folder = new TempFolder();
        var path = folder.Write("a.avi", Write(video, sound, Count, Count));

        AVIFileInit();
        try
        {
            Assert.Equal(0, AVIStreamOpenFromFileW(out var pictures, path, AviFormat.Code("vids"), 0, 0, 0));
            Assert.Equal(Count, AVIStreamLength(pictures));
            var last = new byte[AviFormat.PictureSize(video)];
            Assert.Equal(0, AVIStreamRead(pictures, Count - 1, 1, last, last.Length, out var bytes, out _));
            Assert.Equal(last.Length, bytes);
            Assert.Equal(Picture(last.Length, Count - 1), last);
            AVIStreamRelease(pictures);

            Assert.Equal(0, AVIStreamOpenFromFileW(out var heard, path, AviFormat.Code("auds"), 0, 0, 0));
            Assert.Equal(Count * 8000 / 30, AVIStreamLength(heard));
            var end = new byte[400];
            Assert.Equal(0, AVIStreamRead(heard, 16000, 100, end, end.Length, out bytes, out _));
            Assert.Equal(400, bytes);
            Assert.Equal(sound.Samples.AsSpan(64000, 400), end);
            AVIStreamRelease(heard);
        }
        finally
        {
            AVIFileExit();
        }
    }

    /// <summary>A file in memory that keeps of a large piece only the one value that all its bytes have.</summary>
    private sealed class HugeStream : Stream
    {
        private const int Page = 4096, Large = 1 << 20;

        private readonly Dictionary<long, byte[]> _pages = [];
        private readonly List<(long Start, long End, byte Value)> _pieces = [];
        private long _length;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length => _length;

        public override long Position { get; set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length >= Large)
            {
                Assert.False(buffer.ContainsAnyExcept(buffer[0]));
                _pieces.Add((Position, Position + buffer.Length, buffer[0]));
                Position += buffer.Length;
            }
            else
            {
                foreach (var value in buffer)
                {
                    if (!_pages.TryGetValue(Position / Page, out var page))
                    {
                        _pages[Position / Page] = page = new byte[Page];
                    }

                    page[Position++ % Page] = value;
                }
            }

            _length = Math.Max(_length, Position);
        }

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Clamp(_length - Position, 0, buffer.Length);
            var piece = _pieces.Find(p => Position >= p.Start && Position < p.End);
            if (piece.End > 0)
            {
                count = (int)Math.Min(count, piece.End - Position);
                buffer[..count].Fill(piece.Value);
                Position += count;
                return count;
            }

            for (var i = 0; i < count; i++, Position++)
            {
                buffer[i] = _pages.TryGetValue(Position / Page, out var page) ? page[Position % Page] : (byte)0;
            }

            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override long Seek(long offset, SeekOrigin origin) =>
            Position = offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? Position : _length);

        public override void SetLength(long value) => _length = value;

        public override void Flush()
        {
        }
    }

    [Fact]
    public void Avi_Over4GB_KeepsItsLastPicture()
    {
        const int Count = 350;
        var stream = new HugeStream();
        var video = AviVideo.Uncompressed(2048, 2048, 32, 30, 1);
        var picture = new byte[AviFormat.PictureSize(video)];
        var writer = new AviWriter(stream, video, Tone(1, 1000), Count);
        for (var i = 0; i < Count; i++)
        {
            picture.AsSpan().Fill((byte)i);
            writer.Add(picture, true);
        }

        writer.Finish();

        Assert.True(stream.Length > 5_000_000_000, $"{stream.Length}");
        var parts = CheckStructure(stream, 1 << 30);
        Assert.Equal(6, parts.Count);
        Assert.True(parts[^1].Start > uint.MaxValue);
        stream.Position = 0;
        using var film = AviReader.Open(stream);
        Assert.Equal(Count, film.Count);
        foreach (var i in new[] { 0, 1, 100, 200, Count - 2, Count - 1 })
        {
            var read = film.Read(i);
            Assert.Equal(picture.Length, read.Length);
            Assert.False(read.AsSpan().ContainsAnyExcept((byte)i));
        }
    }

    /// <param name="segment">Small: the end is in a later part than the last sound.</param>
    [Theory]
    [InlineData(1 << 30)]
    [InlineData(20_000)]
    public void Avi_FinishedEarly_IsReadable(long segment)
    {
        var sound = Tone(200, 1000);

        var file = Write(AviVideo.Uncompressed(16, 16, 32, 30, 1), sound, 6000, 100, segment);

        using var film = Open(file);
        CheckPictures(film, 100);
        CheckStructure(new MemoryStream(file), 30_000 + segment);

        // The sound ends with the pictures, too, though a whole second of it was there already.
        var (heard, pictures) = ReadSound(file);
        Assert.Equal(100, pictures);
        Assert.Equal(sound.Samples.AsSpan(0, 3333 * 4), heard.Samples.AsSpan());
    }

    private sealed class SmallDisk(long size) : MemoryStream
    {
        public override void SetLength(long value)
        {
            Check(value);
            base.SetLength(value);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Check(Position + buffer.Length);
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Check(Position + count);
            base.Write(buffer, offset, count);
        }

        private void Check(long end)
        {
            if (end > size)
            {
                throw new IOException("full");
            }
        }
    }

    /// <summary>The place for the indexes is taken before each picture, so what was written stays a whole film.</summary>
    [Theory]
    [InlineData(1 << 30)]
    [InlineData(20_000)]
    public void Avi_DiskIsFull_KeepsWhatWasWritten(long segment)
    {
        var video = AviVideo.Uncompressed(16, 16, 32, 5, 1);
        for (var size = 60_000; size < 64_000; size += 97)
        {
            var disk = new SmallDisk(size);
            var writer = new AviWriter(disk, video, Tone(100, 100), 500, segment);
            var count = 0;
            Assert.Throws<IOException>((Action)(() =>
            {
                for (; ; count++)
                {
                    writer.Add(Picture(1024, count), count % 3 == 0);
                }
            }));

            writer.Finish();

            var file = disk.ToArray();
            Assert.InRange(count, 30, 60);
            CheckStructure(new MemoryStream(file), 30_000 + segment);
            using var film = Open(file);
            CheckPictures(film, count);
        }
    }

    [Theory]
    [InlineData(1 << 30)]
    [InlineData(20_000)]
    public void Avi_CutOff_ReadsWhatIsThere(long segment)
    {
        const int Count = 50;
        var file = Write(AviVideo.Uncompressed(16, 16, 32, 10, 1), Tone(5, 500), Count, Count, segment);
        var ends = new List<int>();
        for (var at = Find(file, "movi"); (at = Find(file, "00db", at)) >= 0;)
        {
            if (U32(file, at + 4) == 1024)
            {
                ends.Add(at + 8 + 1024);
                at = ends[^1];
            }
            else
            {
                at += 4;    // in an index
            }
        }

        Assert.Equal(Count, ends.Count);
        for (var length = ends[0]; length <= file.Length; length += 331)
        {
            using var film = Open(file[..length]);
            var count = ends.Count(end => end <= length);
            Assert.Equal(count, film.Count);
            Assert.Equal(Picture(1024, count - 1), film.Read(count - 1));
        }
    }

    /// <summary>As when the program ended while it was writing: no index, no sizes, and room behind the last picture.</summary>
    [Theory]
    [InlineData(1 << 30)]
    [InlineData(20_000)]
    public void Avi_NeverFinished_ReadsWhatIsThere(long segment)
    {
        var stream = new MemoryStream();
        var writer = new AviWriter(stream, AviVideo.Uncompressed(16, 16, 32, 10, 1), Tone(5, 500), 50, segment);
        for (var i = 0; i < 45; i++)
        {
            writer.Add(Picture(1024, i), true);
        }

        using var film = Open(stream.ToArray());

        Assert.Equal(45, film.Count);
        Assert.Equal(Picture(1024, 44), film.Read(44));
    }

    /// <summary>With only one of the two kinds of index, and with none.</summary>
    [Theory]
    [InlineData("indx", true)]
    [InlineData("idx1", true)]
    [InlineData("indx idx1", false)]
    public void Avi_EveryIndex_IsEnough(string without, bool knowsKeys)
    {
        var file = Write(AviVideo.Uncompressed(16, 16, 32, 10, 1), Tone(5, 500), 20, 20);
        foreach (var name in without.Split(' '))
        {
            for (int at; (at = Find(file, name)) >= 0;)
            {
                "JUNK"u8.CopyTo(file.AsSpan(at));
            }
        }

        using var film = Open(file);

        Assert.Equal(20, film.Count);
        Assert.All(Enumerable.Range(0, 20), i => Assert.Equal(Picture(1024, i), film.Read(i)));
        Assert.Equal(knowsKeys ? 7 : 20, Enumerable.Range(0, 20).Count(film.IsKey));
    }

    /// <summary>Some programs count the places in the old index from the beginning of the file.</summary>
    [Fact]
    public void Avi_OldIndexFromTheBeginningOfTheFile()
    {
        var file = Write(AviVideo.Uncompressed(16, 16, 32, 10, 1), null, 20, 20);
        "JUNK"u8.CopyTo(file.AsSpan(Find(file, "indx")));
        var movi = (uint)Find(file, "movi");
        var index = Find(file, "idx1");
        for (var i = 0; i < 20; i++)
        {
            var at = file.AsSpan(index + 8 + (i * 16) + 8);
            BinaryPrimitives.WriteUInt32LittleEndian(at, BinaryPrimitives.ReadUInt32LittleEndian(at) + movi);
        }

        using var film = Open(file);

        CheckPictures(film, 20);
    }

    /// <summary>Only what a damaged file may do: be refused with a sentence for the user, or give pictures of a size that is in the file.</summary>
    private static void ReadAll(byte[] file)
    {
        AviReader film;
        try
        {
            film = Open(file);
        }
        catch (FormatException error)
        {
            Assert.StartsWith("AVI: ", error.Message);
            Assert.False(FileProblem.IsEnglish(error.Message), error.Message);
            return;
        }

        using (film)
        {
            Assert.InRange(film.Count, 1, file.Length / 8);
            for (var i = 0; i < Math.Min(film.Count, 200); i++)
            {
                try
                {
                    Assert.InRange(film.Read(i).Length, 0, file.Length);
                }
                catch (FormatException error)
                {
                    Assert.StartsWith("AVI: ", error.Message);
                }
            }
        }
    }

    [Fact]
    public void Avi_Damaged_NeverHangs()
    {
        var random = new Random(4);
        byte[][] films =
        [
            Write(AviVideo.Uncompressed(8, 8, 32, 10, 1), Tone(5, 100), 40, 40),
            Write(AviVideo.Uncompressed(8, 8, 32, 10, 1), Tone(5, 100), 40, 40, 8_000),
        ];
        uint[] numbers = [0, 1, 7, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0xFFFFFFF8, 0x10000];
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            var file = films[i % 2].ToArray();
            for (var n = random.Next(1, 9); n > 0; n--)
            {
                // Mostly where it hurts: in the header, or in one of the indexes.
                var names = new[] { "indx", "ix00", "ix01", "idx1", "movi", "RIFF" };
                var from = random.Next(3) == 0 ? 0 : Math.Max(0, Find(file, names[random.Next(names.Length)], random.Next(file.Length / 2)));
                var at = Math.Min(from + random.Next(600), file.Length - 4);
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), random.Next(2) == 0 ? numbers[random.Next(numbers.Length)] : (uint)random.NextInt64());
            }

            ReadAll(random.Next(4) == 0 ? file[..random.Next(file.Length)] : file);
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"{watch.Elapsed}");
    }

    /// <summary>A list of indexes that names the same one again and again would give more pictures than any memory takes.</summary>
    [Fact]
    public void Avi_SameIndexAgainAndAgain_IsReadOnce()
    {
        const int Count = 5000;
        var file = Write(AviVideo.Uncompressed(1, 1, 32, 30, 1), null, 1 << 22, Count);
        var at = Find(file, "indx");
        var entries = (int)(U32(file, at + 4) - 24) / 16;
        Assert.True(entries > 10);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at + 12), entries);
        for (var i = 1; i < entries; i++)
        {
            file.AsSpan(at + 32, 16).CopyTo(file.AsSpan(at + 32 + (i * 16)));
        }

        using var film = Open(file);

        Assert.Equal(Count, film.Count);
    }

    [Fact]
    public void Avi_OfMmd_Reads()
    {
        var path = Path.Combine(TestPaths.Require("motion:alicia_sound"), "run", "sound.avi");
        Assert.SkipUnless(File.Exists(path), "alicia_sound の sound.avi がありません。");

        using var film = AviReader.Open(File.OpenRead(path));

        Assert.Equal((480, 270, 32, 0u, 10_000_000, 333_333, 151),
            (film.Video.Width, film.Video.Height, film.Video.BitsPerPixel, film.Video.Compression, film.Video.Rate, film.Video.Scale, film.Count));
        for (var i = 0; i < film.Count; i++)
        {
            Assert.True(film.IsKey(i));
            Assert.Equal(480 * 270 * 4, film.Read(i).Length);
        }

        Assert.NotEqual(film.Read(0), film.Read(150));
        Assert.True(film.Read(150).AsSpan().ContainsAnyExcept((byte)0));
    }

    /// <summary>Rows end at a multiple of four bytes, and a picture of another size is refused.</summary>
    [Theory]
    [InlineData(24, 5, 16)]
    [InlineData(24, 1, 4)]
    [InlineData(32, 5, 20)]
    public void Avi_OddWidth_HasFullRows(int bits, int width, int row)
    {
        var video = AviVideo.Uncompressed(width, 3, bits, 30, 1);
        Assert.Equal(row * 3, AviFormat.PictureSize(video));
        Assert.Equal((uint)(row * 3), BinaryPrimitives.ReadUInt32LittleEndian(video.Format.AsSpan()[20..]));
        var stream = new MemoryStream();
        var writer = new AviWriter(stream, video, null, 2);

        Assert.Throws<ArgumentException>(() => writer.Add(new byte[(row * 3) - 1], true));
        writer.Add(Picture(row * 3, 1), true);
        writer.Add(Picture(row * 3, 2), true);
        writer.Finish();

        using var film = Open(stream.ToArray());
        Assert.Equal([Picture(row * 3, 1), Picture(row * 3, 2)], [film.Read(0), film.Read(1)]);

        // The rows are where the pixels of the film are looked for.
        using var decoder = Film.VideoCodec.Decompress(film.Video);
        var pixels = new byte[width * 3 * 4];
        decoder.Decode(film.Read(1), true, pixels);
        for (var i = 0; i < width * 3; i++)
        {
            Assert.Equal(Picture(row * 3, 2).AsSpan((i / width * row) + (i % width * bits / 8), 3), pixels.AsSpan(i * 4, 3));
        }
    }

    /// <summary>Of odd length, and one that says that nothing has changed.</summary>
    [Fact]
    public void Avi_CompressedPictures_KeepTheirLengths()
    {
        var format = AviVideo.Uncompressed(16, 16, 24, 30, 1).Format.ToArray();
        "ABCD"u8.CopyTo(format.AsSpan(16));
        var video = new AviVideo(16, 16, 24, AviFormat.Code("ABCD"), [.. format, 1, 2, 3], 30, 1);
        var stream = new MemoryStream();
        var writer = new AviWriter(stream, video, Tone(1, 101, 1), 4);
        int[] sizes = [7, 0, 1, 8];
        foreach (var size in sizes)
        {
            writer.Add(Picture(size, size), size == 7);
        }

        writer.Finish();
        var file = stream.ToArray();

        foreach (var name in new[] { "", "indx", "idx1" })
        {
            if (name != "")
            {
                "JUNK"u8.CopyTo(file.AsSpan(Find(file, name)));
            }

            using var film = Open(file);
            Assert.Equal(AviFormat.Code("ABCD"), film.Video.Compression);
            Assert.Equal(video.Format.AsSpan(), film.Video.Format.AsSpan());
            Assert.Equal(sizes, Enumerable.Range(0, film.Count).Select(i => film.Read(i).Length));
            Assert.Equal(Picture(7, 7), film.Read(0));
            Assert.Equal([true, false, false, false], Enumerable.Range(0, 4).Select(film.IsKey));
        }
    }

    private sealed class OneWay : MemoryStream
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public void Avi_WrongUse_IsRefused()
    {
        var video = AviVideo.Uncompressed(2, 2, 32, 30, 1);
        Assert.Throws<ArgumentException>(() => new AviWriter(new OneWay(), video, null, 1));
        Assert.Throws<ArgumentException>(() => AviReader.Open(new OneWay()));
        Assert.Throws<ArgumentException>(() => new AviWriter(new MemoryStream(), video with { Rate = 0 }, null, 1));
        Assert.Throws<ArgumentException>(() => new AviWriter(new MemoryStream(), video with { Format = [] }, null, 1));

        var writer = new AviWriter(new MemoryStream(), video, null, 1);
        writer.Add(new byte[16], true);
        Assert.Throws<InvalidOperationException>(() => writer.Add(new byte[16], true));
        writer.Finish();
        writer.Finish();

        writer = new AviWriter(new MemoryStream(), video, null, 2);
        writer.Finish();
        Assert.Throws<InvalidOperationException>(() => writer.Add(new byte[16], true));
    }

    [Fact]
    public void Avi_OtherFiles_AreRefused()
    {
        string Problem(byte[] file) => Assert.Throws<FormatException>(() => Open(file)).Message;
        Assert.Contains("AVIファイルではありません", Problem("RIFF\0\0\0\0WAVEfmt "u8.ToArray()));
        Assert.Contains("途中で終わっています", Problem([]));
        Assert.Contains("絵がありません", Problem("RIFF\0\0\0\0AVI "u8.ToArray()));
        var file = Write(AviVideo.Uncompressed(8, 8, 32, 10, 1), null, 3, 3);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(Find(file, "strf") + 12), 1 << 30);
        Assert.Contains($"{1 << 30}x8", Problem(file));
    }
}
