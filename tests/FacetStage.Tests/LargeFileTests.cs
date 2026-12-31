using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Not at the same time as other tests, because these measure the memory of the whole program.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryCollection
{
    public const string Name = "memory";
}

[Collection(MemoryCollection.Name)]
public sealed class LargeFileTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <param name="packed">The whole contents of IDAT, cut into chunks of the given size.</param>
    /// <param name="extra">Type of one more chunk, which stands before the pixels.</param>
    private static byte[] Png(int width, int height, byte depth, byte color, bool isInterlaced, byte[] packed, int chunk = int.MaxValue, string? extra = null)
    {
        var stream = new MemoryStream();
        void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            stream.Write(length);
            stream.Write(type);
            stream.Write(data);
            stream.Write(new byte[4]); // the decoder does not look at the CRC
        }

        stream.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9], head[12]) = (depth, color, (byte)(isInterlaced ? 1 : 0));
        Chunk("IHDR"u8, head);
        if (color == 3)
        {
            Chunk("PLTE"u8, [.. Enumerable.Range(0, 48).Select(i => (byte)(i * 5))]);
        }

        if (extra is not null)
        {
            Chunk(System.Text.Encoding.ASCII.GetBytes(extra), [1, 2, 3, 4]);
        }

        for (var at = 0L; at < packed.Length; at += chunk)
        {
            Chunk("IDAT"u8, packed.AsSpan((int)at, (int)Math.Min(chunk, packed.Length - at)));
        }

        Chunk("IEND"u8, []);
        return stream.ToArray();
    }

    private static byte[] Pack(byte[] raw, long zerosBehind = 0)
    {
        var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, true))
        {
            zlib.Write(raw);
            var zeros = new byte[1 << 20];
            for (; zerosBehind > 0; zerosBehind -= zeros.Length)
            {
                zlib.Write(zeros);
            }
        }

        return stream.ToArray();
    }

    /// <summary>The most memory the program had more than before, asked again and again while it works.</summary>
    private static long Peak(Action action)
    {
        using var process = Process.GetCurrentProcess();
        GC.Collect();
        process.Refresh();
        var before = process.PrivateMemorySize64;
        var most = before;
        using var isDone = new ManualResetEventSlim();
        var watcher = new Thread(() =>
        {
            do
            {
                process.Refresh();
                most = Math.Max(most, process.PrivateMemorySize64);
            }
            while (!isDone.Wait(2));
        });
        watcher.Start();
        try
        {
            action();
        }
        finally
        {
            isDone.Set();
            watcher.Join();
        }

        return most - before;
    }

    /// <summary>A gigabyte of zeros behind the 2x2 pixels that the header promises. They are the same picture as without it.</summary>
    [Fact]
    public void Png_Bomb_StaysUnder200MB()
    {
        byte[] raw = [0, 1, 2, 3, 4, 5, 6, 7, 8, 0, 9, 10, 11, 12, 13, 14, 15, 16];
        var file = Png(2, 2, 8, 6, false, Pack(raw, 1L << 30), 50_000);
        Assert.InRange(file.Length, 500_000, 3_000_000);
        var path = _folder.Write("a.png", file);
        Image? image = null;

        var peak = Peak(() => image = ImageLoader.Load(path));

        Assert.True(peak < 200_000_000, $"{peak} bytes");
        Assert.Equal<byte>([.. raw[1..9], .. raw[10..]], image!.Rgba);
    }

    /// <summary>
    /// With Apple's chunk CgBI the decoder takes the first two bytes for pixels, too. These here are a small picture without
    /// the two bytes and a gigabyte with them, so whoever checks one and decodes the other is caught.
    /// </summary>
    [Fact]
    public void Png_TwoMeaningsOfTheSameBytes_StayUnder200MB()
    {
        const int width = 16256;
        const int size = 1 + (width * 4); // 0xFE01, whose opposite 0x01FE makes a last block of the second reading
        byte[] packed = [0, 0xFE, 0x01, 0x01, 0xFE, .. new byte[0x1FE], .. Pack([], 1L << 30)[2..]];
        (packed[5], packed[6]) = (0xFE, 0x01);
        Assert.True(packed.Length > size + 7);
        var path = _folder.Write("a.png", Png(width, 1, 8, 6, false, packed, extra: "CgBI"));
        Exception? error = null;

        var peak = Peak(() => error = Record.Exception(() => ImageLoader.Load(path)));

        Assert.True(peak < 200_000_000, $"{peak} bytes");
        Assert.IsType<FormatException>(error);
    }

    /// <summary>What a chunk must say about the picture is in its first letter: capitals are for those nobody may leave out.</summary>
    [Fact]
    public void Png_UnknownChunks()
    {
        byte[] raw = [0, 1, 2, 3, 4];
        Image Load(string extra) => ImageLoader.Load(_folder.Write("a.png", Png(1, 1, 8, 6, false, Pack(raw), extra: extra)));

        Assert.Equal<byte>(raw[1..], Load("teXt").Rgba);
        foreach (var extra in new[] { "CgBI", "ABCD" })
        {
            Assert.Contains(extra, Assert.Throws<FormatException>(() => Load(extra)).Message);
        }
    }

    /// <summary>The size of the picture data, for every kind of PNG: one byte less is too little, one more is cut off.</summary>
    [Fact]
    public void Png_SizeOfEveryKind_IsKnown()
    {
        (byte Color, int Parts, byte[] Depths)[] kinds = [(0, 1, [1, 2, 4, 8, 16]), (2, 3, [8, 16]), (3, 1, [1, 2, 4, 8]), (4, 2, [8, 16]), (6, 4, [8, 16])];
        (int X, int Y, int StepX, int StepY)[] passes = [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];
        foreach (var (color, parts, depths) in kinds)
        {
            foreach (var depth in depths)
            {
                foreach (var isInterlaced in new[] { false, true })
                {
                    foreach (var (width, height) in new[] { (1, 1), (3, 2), (5, 9), (17, 8) })
                    {
                        int Rows(int w, int h) => w == 0 ? 0 : h * (1 + (((w * parts * depth) + 7) / 8));
                        var size = isInterlaced
                            ? passes.Sum(pass => Rows((width - pass.X + pass.StepX - 1) / pass.StepX, (height - pass.Y + pass.StepY - 1) / pass.StepY))
                            : Rows(width, height);
                        var what = $"{color} {depth} {isInterlaced} {width}x{height}";
                        var raw = new byte[size];
                        var exact = Load(raw);
                        Assert.Equal((width, height), (exact.Width, exact.Height));
                        Assert.Equal(exact.Rgba, Load([.. raw, 7, 8, 9]).Rgba);
                        Assert.True(Record.Exception(() => Load(raw[..^1])) is FormatException, what);

                        Image Load(byte[] bytes) => ImageLoader.Load(_folder.Write("a.png", Png(width, height, depth, color, isInterlaced, Pack(bytes))));
                    }
                }
            }
        }
    }

    /// <summary>Each of these would need gigabytes if every piece became an object of its own.</summary>
    [Theory]
    [InlineData("a{}")]
    [InlineData("0;")]
    [InlineData("a ")]
    [InlineData("Frame{}")]
    [InlineData("Odd{0;}")]
    [InlineData("Mesh{{a}}")]
    public void X_MillionsOfPieces_StayInBounds(string piece)
    {
        var file = System.Text.Encoding.ASCII.GetBytes("xof 0303txt 0032\n" + string.Concat(Enumerable.Repeat(piece, 60_000_000 / piece.Length)));
        var watch = Stopwatch.StartNew();

        var peak = Peak(() =>
        {
            try
            {
                XReader.Read(new MemoryStream(file));
            }
            catch (FormatException)
            {
            }
        });

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed}");
        Assert.True(peak < 1_500_000_000, $"{peak} bytes");
        TestContext.Current.TestOutputHelper?.WriteLine($"{peak / 1_000_000} MB, {watch.Elapsed.TotalSeconds:F1} s");
    }

    [Theory]
    [InlineData("a.dds")]
    [InlineData("a.png")]
    public void FileOfTwoGigabytes_IsRefusedInJapanese(string name)
    {
        var path = Path.Combine(_folder.Path, name);
        Assert.SkipWhen(new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace < 8L << 30, "ディスクの空きが足りないため、確認できません。");
        using (var file = File.Create(path))
        {
            file.SetLength((1L << 31) + 1); // nothing is written, so this takes no time
        }

        var error = Assert.Throws<FormatException>(() => name.EndsWith("dds", StringComparison.Ordinal) ? (object)DdsLoader.Load(path) : ImageLoader.Load(path));

        Assert.Contains(path, error.Message);
        Assert.Contains("2GB", error.Message);
        Assert.Contains("大きすぎ", error.Message);
    }
}
