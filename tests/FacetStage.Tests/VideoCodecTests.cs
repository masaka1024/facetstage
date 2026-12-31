using System.Collections.Immutable;
using System.Runtime.InteropServices;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>With the codecs that every Windows has.</summary>
[Collection(nameof(VideoCodecTests))]
public sealed class VideoCodecTests
{
    private const int Width = 64, Height = 48;

    private static readonly uint Video1 = AviFormat.Code("msvc");

    /// <summary>Four areas of one colour each, the upper left one moving with the number. Bottom row first, half transparent.</summary>
    private static byte[] Picture(int number, int width = Width, int height = Height)
    {
        var picture = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = (y * width + x) * 4;
                var (right, lower) = (x >= width / 4 + number * 4, y < height / 2);
                (picture[at], picture[at + 1], picture[at + 2], picture[at + 3]) = (right, lower) switch
                {
                    (false, false) => ((byte)255, (byte)0, (byte)0, (byte)128),
                    (true, false) => ((byte)0, (byte)255, (byte)0, (byte)128),
                    (false, true) => ((byte)0, (byte)0, (byte)255, (byte)128),
                    _ => ((byte)255, (byte)255, (byte)255, (byte)128),
                };
            }
        }

        return picture;
    }

    /// <summary>The greatest difference of one colour. The transparency has to be full.</summary>
    private static int Difference(byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var most = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            most = i % 4 == 3 ? most : Math.Max(most, Math.Abs(expected[i] - actual[i]));
            Assert.True(i % 4 != 3 || actual[i] == 255);
        }

        return most;
    }

    [Fact]
    public void Codec_List_IsNotEmpty()
    {
        var codecs = VideoCodec.List();

        foreach (var codec in codecs)
        {
            TestContext.Current.TestOutputHelper!.WriteLine($"{AviFormat.Name(codec.Handler)}: {codec.Name}; {Trial(codec.Handler, 640, 480)}; {Trial(codec.Handler, 642, 482)}; {Trial(codec.Handler, 641, 481)}");
        }

        Assert.Contains(codecs, c => AviFormat.Name(c.Handler).Equals("msvc", StringComparison.OrdinalIgnoreCase));
        Assert.All(codecs, c => Assert.NotEqual("", c.Name));
        Assert.Equal(codecs.Length, codecs.Select(c => AviFormat.Name(c.Handler).ToUpperInvariant()).Distinct().Count());

        static string Trial(uint handler, int width, int height)
        {
            try
            {
                using var codec = VideoCodec.Compress(new CodecChoice(handler, []), width, height, 30);
                return $"{AviFormat.Name(codec.Video.Compression)} {codec.Video.BitsPerPixel} {codec.Encode(new byte[width * height * 4], out _).Length}";
            }
            catch (CodecException error)
            {
                return error.Message;
            }
        }
    }

    /// <summary>Through a file, with pictures that only say what has changed.</summary>
    [Fact]
    public void Codec_Video1_ReadsBack()
    {
        const int Count = 40;
        var stream = new MemoryStream();
        using (var codec = VideoCodec.Compress(new CodecChoice(Video1, []), Width, Height, 30))
        {
            Assert.Equal((Width, Height, 30, 1), (codec.Video.Width, codec.Video.Height, codec.Video.Rate, codec.Video.Scale));
            var writer = new AviWriter(stream, codec.Video, null, Count);
            for (var i = 0; i < Count; i++)
            {
                var packed = codec.Encode(Picture(i % 8), out var isKey);
                Assert.InRange(packed.Length, 1, Width * Height * 4 / 8);
                Assert.True(isKey || i > 0);
                writer.Add(packed, isKey);
            }

            writer.Finish();
        }

        using var film = AviReader.Open(new MemoryStream(stream.ToArray()));
        using var decoder = VideoCodec.Decompress(film.Video);
        var picture = new byte[Width * Height * 4];
        var keys = 0;
        for (var i = 0; i < Count; i++)
        {
            decoder.Decode(film.Read(i), film.IsKey(i), picture);
            Assert.InRange(Difference(Picture(i % 8), picture), 0, 12);
            keys += film.IsKey(i) ? 1 : 0;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{keys} keys of {Count}");
        Assert.InRange(keys, 2, Count - 1);

        // An empty picture is the last one again.
        decoder.Decode([], false, picture);
        Assert.InRange(Difference(Picture((Count - 1) % 8), picture), 0, 12);
    }

    [Fact]
    public void Codec_RefusesSize_Tells()
    {
        var error = Assert.Throws<CodecException>(() => VideoCodec.Compress(new CodecChoice(Video1, []), 641, 481, 30));

        Assert.Contains("Microsoft Video 1（msvc）", error.Message);
        Assert.Contains("641x481", error.Message);
        Assert.False(FileProblem.IsEnglish(error.Message));
    }

    [Fact]
    public void Codec_Unknown_Tells()
    {
        var error = Assert.Throws<CodecException>(() => VideoCodec.Compress(new CodecChoice(AviFormat.Code("QZ7x"), []), Width, Height, 30));
        Assert.Contains("QZ7x", error.Message);

        var format = AviVideo.Uncompressed(Width, Height, 24, 30, 1).Format.ToArray();
        "QZ7x"u8.CopyTo(format.AsSpan(16));
        error = Assert.Throws<CodecException>(() => VideoCodec.Decompress(new AviVideo(Width, Height, 24, AviFormat.Code("QZ7x"), [.. format], 30, 1)));
        Assert.Contains("QZ7x", error.Message);
    }

    /// <summary>A codec that is given nonsense for its settings, or for a picture, must not take the program with it.</summary>
    [Fact]
    public void Codec_Nonsense_IsSurvived()
    {
        using var codec = VideoCodec.Compress(new CodecChoice(Video1, [1, 2, 3]), Width, Height, 30);
        var packed = codec.Encode(Picture(0), out _);
        using var decoder = VideoCodec.Decompress(codec.Video);
        var picture = new byte[Width * Height * 4];
        var random = new Random(3);
        for (var i = 0; i < 200; i++)
        {
            var broken = packed[..random.Next(1, packed.Length + 1)];
            broken[random.Next(broken.Length)] = (byte)random.Next(256);
            _ = Record.Exception(() => decoder.Decode(broken, true, picture)) is null or CodecException ? true : throw new InvalidOperationException();
        }

        decoder.Decode(packed, true, picture);
        Assert.InRange(Difference(Picture(0), picture), 0, 12);
    }

    [Fact]
    public void Codec_WrongUse_IsRefused()
    {
        var codec = VideoCodec.Compress(new CodecChoice(Video1, default), Width, Height, 30);
        Assert.Throws<ArgumentException>(() => codec.Encode(new byte[5], out _));
        Assert.Throws<InvalidOperationException>(() => codec.Decode([1], true, new byte[Width * Height * 4]));
        codec.Dispose();
        codec.Dispose();
        Assert.Throws<ObjectDisposedException>(() => codec.Encode(Picture(0), out _));

        using var decoder = VideoCodec.Decompress(AviVideo.Uncompressed(Width, Height, 32, 30, 1));
        Assert.Throws<ArgumentException>(() => decoder.Decode(Picture(0), true, new byte[5]));
        Assert.Throws<InvalidOperationException>(() => decoder.Encode(Picture(0), out _));
        Assert.Throws<CodecException>(() => decoder.Decode(new byte[5], true, new byte[Width * Height * 4]));
    }

    /// <summary>Without a codec: 3x2 pixels, rows from the bottom or from the top.</summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(8, true)]
    [InlineData(24, false)]
    [InlineData(24, true)]
    [InlineData(32, false)]
    [InlineData(32, true)]
    public void Codec_Uncompressed_NeedsNone(int bits, bool isTopDown)
    {
        byte[][] colours = [[1, 2, 3], [4, 5, 6], [7, 8, 9], [10, 11, 12], [13, 14, 15], [16, 17, 18]];
        byte[] Pixel(int i) => bits == 8 ? [(byte)i] : bits == 24 ? colours[i] : [.. colours[i], (byte)(100 + i)];
        byte[] Row(int y) => [.. Pixel(y * 3), .. Pixel((y * 3) + 1), .. Pixel((y * 3) + 2), .. new byte[bits == 8 ? 1 : bits == 24 ? 3 : 0]];
        var format = AviVideo.Uncompressed(3, 2, bits, 30, 1).Format[..40].ToArray();
        MemoryMarshal.Write(format.AsSpan(8), isTopDown ? -2 : 2);
        if (bits == 8)
        {
            MemoryMarshal.Write(format.AsSpan(32), 5);    // the colour of the last pixel is missing
            format = [.. format, .. colours[..5].SelectMany(c => (byte[])[.. c, 0])];
        }

        using var decoder = VideoCodec.Decompress(new AviVideo(3, 2, bits, 0, [.. format], 30, 1));
        var picture = new byte[24];

        decoder.Decode([.. Row(0), .. Row(1)], true, picture);

        byte[] Expected(int i) => [.. bits == 8 && i == 5 ? [0, 0, 0] : colours[i], (byte)(bits == 32 ? 100 + i : 255)];
        int[] order = isTopDown ? [3, 4, 5, 0, 1, 2] : [0, 1, 2, 3, 4, 5];
        Assert.Equal([.. order.SelectMany(Expected)], picture);
    }

    /// <summary>Codecs that take only some widths must be asked before; those that take them must give back what they were given.</summary>
    [Fact]
    public void Codec_All_ReadBackOrRefuse()
    {
        foreach (var codec in VideoCodec.List())
        {
            foreach (var (width, height) in new[] { (64, 48), (66, 50), (65, 49), (1, 1) })
            {
                var name = $"{AviFormat.Name(codec.Handler)} {width}x{height}";
                VideoCodec compressor;
                try
                {
                    compressor = VideoCodec.Compress(new CodecChoice(codec.Handler, []), width, height, 30);
                }
                catch (CodecException)
                {
                    TestContext.Current.TestOutputHelper!.WriteLine(name + " refused");
                    continue;
                }

                using (compressor)
                {
                    using var decoder = VideoCodec.Decompress(compressor.Video);
                    var grey = new byte[width * height * 4];
                    grey.AsSpan().Fill(128);
                    var picture = new byte[grey.Length];
                    for (var i = 0; i < 3; i++)
                    {
                        decoder.Decode(compressor.Encode(grey, out var isKey), isKey, picture);
                        Assert.True(Difference(grey, picture) <= 12, name);
                    }
                }

                TestContext.Current.TestOutputHelper!.WriteLine(name + " taken");
            }
        }
    }

    private static readonly CodecChoice OfTests = new(InProcessCodec.Code, []);

    /// <summary>Every byte differs from picture to picture, the opacity too.</summary>
    private static byte[] Noise(int number)
    {
        var picture = new byte[Width * Height * 4];
        new Random(number).NextBytes(picture);
        return picture;
    }

    private static string Marks(IEnumerable<bool> marks) => string.Concat(marks.Select(m => m ? '1' : '0'));

    /// <summary>Compresses into a file. Then every picture is decompressed twice: in the order of the film, and from the key before it with a new decoder.</summary>
    /// <returns>Which pictures the film says are keys.</returns>
    private static string ThroughAFilm(int count, int bits)
    {
        var stream = new MemoryStream();
        using (var codec = VideoCodec.Compress(OfTests, Width, Height, 30))
        {
            Assert.Equal(bits, codec.Video.BitsPerPixel);
            var writer = new AviWriter(stream, codec.Video, null, count);
            for (var i = 0; i < count; i++)
            {
                writer.Add(codec.Encode(Noise(i), out var isKey), isKey);
            }

            writer.Finish();
        }

        using var film = AviReader.Open(new MemoryStream(stream.ToArray()));
        Assert.Equal(count, film.Count);
        using var inOrder = VideoCodec.Decompress(film.Video);
        for (var i = 0; i < count; i++)
        {
            Check(inOrder, i, i);
            var key = i;
            while (!film.IsKey(key))
            {
                key--;
            }

            using var fromKey = VideoCodec.Decompress(film.Video);
            Check(fromKey, key, i);
        }

        return Marks(Enumerable.Range(0, count).Select(film.IsKey));

        void Check(VideoCodec decoder, int first, int last)
        {
            var picture = new byte[Width * Height * 4];
            for (var i = first; i <= last; i++)
            {
                decoder.Decode(film.Read(i), film.IsKey(i), picture);
            }

            var expected = Noise(last);
            for (var i = 3; bits != 32 && i < expected.Length; i += 4)
            {
                expected[i] = 255;
            }

            Assert.Equal(expected, picture);
        }
    }

    /// <summary>Either of the two flags says that there are differences between pictures. Only one of them asks for the picture before.</summary>
    [Theory]
    [InlineData(0x00, "111111111111")]
    [InlineData(0x04, "100001000010")]
    [InlineData(0x24, "100001000010")]
    [InlineData(0x20, "100001000010")]
    [InlineData(0xA0, "100001000010")]
    public void Codec_KeysAreAskedFor_AtTheRateOfTheCodec(int flags, string keys)
    {
        using var codec = new InProcessCodec { Flags = (uint)flags };

        Assert.Equal(keys, ThroughAFilm(12, 32));

        Assert.Equal(keys, Marks(codec.Asked));
        Assert.Equal(flags == 0x04 ? "011110111101" : "000000000000", Marks(codec.CameWithPrevious));
        Assert.Equal((0, 0, 0), (codec.Open, codec.Compressing, codec.Decompressing));
    }

    /// <summary>The film has to say what was made, not what was asked for.</summary>
    [Theory]
    [InlineData(0x04)]
    [InlineData(0x24)]
    [InlineData(0x20)]
    [InlineData(0xA0)]
    public void Codec_WithItsOwnKeys_IsBelieved(int flags)
    {
        using var codec = new InProcessCodec { Flags = (uint)flags, KeyRate = 100, OwnKeyRate = 6 };

        Assert.Equal("100000100000", ThroughAFilm(12, 32));

        Assert.Equal("100000000000", Marks(codec.Asked));
    }

    /// <param name="flags">With differences, the codec has to give back what it takes.</param>
    [Theory]
    [InlineData(0x00, new[] { 24 }, new[] { 24, 32 }, "11111111")]
    [InlineData(0x04, new[] { 24, 32 }, new[] { 24 }, "10000100")]
    [InlineData(0x20, new[] { 24 }, new[] { 24, 32 }, "10000100")]
    public void Codec_Without32Bits_Gets24(int flags, int[] takes, int[] givesBack, string keys)
    {
        using var codec = new InProcessCodec { Flags = (uint)flags, Takes = takes, GivesBack = givesBack };

        Assert.Equal(keys, ThroughAFilm(8, 24));

        Assert.Equal((0, 0, 0), (codec.Open, codec.Compressing, codec.Decompressing));
    }

    /// <summary>It wants to see the picture before, but nobody can give it that.</summary>
    [Fact]
    public void Codec_ThatGivesNothingBack_MakesOnlyKeys()
    {
        using var codec = new InProcessCodec { Flags = InProcessCodec.Temporal, GivesBack = [] };
        using (var compressor = VideoCodec.Compress(OfTests, Width, Height, 30))
        {
            Assert.Equal(32, compressor.Video.BitsPerPixel);
            for (var i = 0; i < 8; i++)
            {
                compressor.Encode(Noise(i), out var isKey);
                Assert.True(isKey);
            }
        }

        Assert.Equal("11111111", Marks(codec.Asked));
        Assert.Equal((0, 0, 0), (codec.Open, codec.Compressing, codec.Decompressing));
    }

    [Fact]
    public void Codec_Failure_IsToldAndClosed()
    {
        using var codec = new InProcessCodec { Flags = InProcessCodec.Temporal, FailsAt = 2 };
        using (var compressor = VideoCodec.Compress(OfTests, Width, Height, 30))
        {
            compressor.Encode(Noise(0), out _);
            compressor.Encode(Noise(1), out _);
            var error = Assert.Throws<CodecException>(() => compressor.Encode(Noise(2), out _));
            Assert.Contains(InProcessCodec.Name, error.Message);
            Assert.Contains("-100", error.Message);
            Assert.Equal((1, 1, 1), (codec.Open, codec.Compressing, codec.Decompressing));
        }

        Assert.Equal((0, 0, 0), (codec.Open, codec.Compressing, codec.Decompressing));
    }

    [Fact]
    public void Codec_ThatRefuses_IsClosed()
    {
        using var codec = new InProcessCodec { Takes = [] };

        Assert.Throws<CodecException>(() => VideoCodec.Compress(OfTests, Width, Height, 30));

        Assert.Equal((0, 0, 0), (codec.Open, codec.Compressing, codec.Decompressing));
    }

    [Fact]
    public void Codec_GetsItsSettings_BeforeItBegins()
    {
        using var codec = new InProcessCodec();

        VideoCodec.Compress(new CodecChoice(InProcessCodec.Code, [3, 1, 4, 1, 5]), Width, Height, 30).Dispose();

        Assert.Equal([3, 1, 4, 1, 5], codec.State);
        Assert.True(codec.StateCameFirst);
    }

    /// <summary>The codec of these tests is not there for another thread, nor for anyone afterwards.</summary>
    [Fact]
    public void Codec_OfTheTests_DisturbsNoOther()
    {
        using (new InProcessCodec())
        {
            var others = Array.Empty<CodecInfo>();
            var thread = new Thread(() => others = [.. VideoCodec.List()]);
            thread.Start();
            thread.Join();
            Assert.NotEmpty(others);
            Assert.DoesNotContain(others, c => c.Handler == InProcessCodec.Code);
            VideoCodec.Compress(OfTests, Width, Height, 30).Dispose();
        }

        Assert.Contains(InProcessCodec.Letters, Assert.Throws<CodecException>(() => VideoCodec.Compress(OfTests, Width, Height, 30)).Message);
    }

    /// <summary>Null means only that the user has changed his mind; whether there is anything to set can be asked before.</summary>
    [Fact]
    public void Codec_Settings_CancelledIsNotNone()
    {
        var choice = OfTests with { State = [5] };
        using (new InProcessCodec())
        {
            Assert.False(VideoCodec.HasSettings(choice));
            Assert.Same(choice, VideoCodec.Configure(choice, 0));
        }

        const int aborted = -10;
        var answers = new Queue<nint>([0, aborted]);
        using (new InProcessCodec { Settings = answers.Dequeue })
        {
            Assert.True(VideoCodec.HasSettings(choice));
            Assert.Equal(2, answers.Count);
            Assert.Equal([5], VideoCodec.Configure(choice, 0)!.State);
            Assert.Null(VideoCodec.Configure(choice, 0));
        }

        Assert.False(VideoCodec.HasSettings(OfTests));
    }

    /// <summary>Codecs do not agree on what is a yes: whatever is no error counts as one, and the codec itself knows what is set now.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Codec_Settings_AreThoseOfTheCodec_WhateverItAnswers(int answer)
    {
        InProcessCodec codec = null!;
        codec = new InProcessCodec { Settings = Change };
        using (codec)
        {
            Assert.Equal([7, 8], VideoCodec.Configure(OfTests with { State = [5] }, 0)!.State);
        }

        nint Change()
        {
            codec.State = [7, 8];
            return answer;
        }
    }

    /// <summary>One that has a window but does not tell what is set there: then what was set before is still the best that is known.</summary>
    [Fact]
    public void Codec_Settings_StayWhenTheCodecTellsNone()
    {
        var choice = OfTests with { State = [5] };
        InProcessCodec codec = null!;
        codec = new InProcessCodec { Settings = Forget };
        using (codec)
        {
            Assert.Same(choice, VideoCodec.Configure(choice, 0));
        }

        nint Forget()
        {
            codec.State = null;
            return 0;
        }
    }

    /// <summary>The real window of a real codec, which answers 1 to OK and 0 to a cancel. Its settings are the quality in percent.</summary>
    [Fact]
    public void Codec_Video1_SettingsAreKept()
    {
        var choice = new CodecChoice(Video1, []);

        choice = CodecWindow.Use(() => VideoCodec.Configure(choice, 0), 10, CodecWindow.Ok)!;
        Assert.Equal([65, 0, 0, 0], choice.State);

        // It begins there the next time, and what is cancelled changes nothing.
        choice = CodecWindow.Use(() => VideoCodec.Configure(choice, 0), 5, CodecWindow.Cancel) ?? choice;
        Assert.Equal([65, 0, 0, 0], choice.State);
        choice = CodecWindow.Use(() => VideoCodec.Configure(choice, 0), 5, CodecWindow.Ok)!;
        Assert.Equal([60, 0, 0, 0], choice.State);
    }

    /// <summary>What the window for films knows of the codecs of the PC: before anything is written it says which one does not take the size, instead of failing then.</summary>
    [Fact]
    public void Codec_Access_SaysWhatIsRefused()
    {
        var access = CodecAccess.OfWindows;
        var msvc = access.List().Single(c => AviFormat.Name(c.Handler).Equals("msvc", StringComparison.OrdinalIgnoreCase));
        Assert.Null(access.ProblemOf(new CodecChoice(msvc.Handler, []), 64, 64, 30));
        Assert.Contains(InProcessCodec.Letters, access.ProblemOf(OfTests, 64, 64, 30));
        using (new InProcessCodec { Takes = [] })
        {
            Assert.Contains($"{Width}x{Height}", access.ProblemOf(OfTests, Width, Height, 30));
        }
    }
}
