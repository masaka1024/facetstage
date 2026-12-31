using System.Buffers.Binary;
using FacetStage.Film;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Films as MP4, read back by Windows. What the exporter and the windows do with them is in <see cref="FilmExportTests"/>, <see cref="ExportFormTests"/> and <see cref="ExportWindowTests"/>.</summary>
public sealed class Mp4Tests : IDisposable
{
    private const int Side = 64;

    /// <summary>What a sound may be off from the pictures, in seconds.</summary>
    private const double MostOff = 0.05;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private string In(string name) => Path.Combine(_folder.Path, name);

    private string Write(int width, int height, int perSecond, int pictures, Func<int, byte[]> picture, WavData? sound = null, int first = 0, Mp4Quality quality = Mp4Quality.Usual, string name = "a.mp4")
    {
        using var film = new Mp4Film(In(name), width, height, perSecond, sound, first, quality);
        for (var i = 0; i < pictures; i++)
        {
            film.Add(picture(i));
        }

        film.Finish();
        return In(name);
    }

    /// <summary>A soft ground with a square that wanders over it.</summary>
    private static byte[] Wandering(int width, int height, int number)
    {
        var picture = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var isSquare = x >= (number * 2 % (width - 16)) && x < (number * 2 % (width - 16)) + 16 && y >= 8 && y < 24;
                var at = ((y * width) + x) * 4;
                (picture[at], picture[at + 1], picture[at + 2], picture[at + 3]) = isSquare ? ((byte)200, (byte)200, (byte)200, (byte)255)
                    : ((byte)(40 + (x * 100 / width)), (byte)(60 + (y * 100 / height)), (byte)(180 - (x * 100 / width)), (byte)0);
            }
        }

        return picture;
    }

    private static byte[] Flat(int side, byte value)
    {
        var picture = new byte[side * side * 4];
        picture.AsSpan().Fill(value);
        return picture;
    }

    private static double Difference(byte[] one, byte[] other) => one.Zip(other).Where((_, i) => i % 4 != 3).Average(p => (double)Math.Abs(p.First - p.Second));

    /// <summary>A tone of 0.1 s at each full second, for so many seconds.</summary>
    private static WavData Beeps(int rate, int channels, double seconds)
    {
        var samples = new byte[(int)(rate * seconds) * channels * 2];
        for (var i = 0; i < samples.Length / 2; i++)
        {
            var frame = i / channels;
            var value = frame % rate < rate / 10 ? 20000 * Math.Sin(2 * Math.PI * 1000 * frame / rate) : 0;
            BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(i * 2), (short)value);
        }

        return new WavData(channels, rate, 16, false, [.. samples]);
    }

    /// <summary>The seconds at which a tone begins, on the first channel.</summary>
    private static List<double> Begins((int Channels, int Rate, short[] Samples) sound)
    {
        var (begins, silent) = (new List<double>(), int.MaxValue / 2);
        for (var i = 0; i < sound.Samples.Length / sound.Channels; i++)
        {
            if (Math.Abs((int)sound.Samples[i * sound.Channels]) > 8000)
            {
                if (silent > sound.Rate / 4)
                {
                    begins.Add(i / (double)sound.Rate);
                }

                silent = 0;
            }
            else
            {
                silent++;
            }
        }

        return begins;
    }

    /// <summary>The worst average is in the output, as it says how good the pictures are.</summary>
    [Theory]
    [InlineData(64, 64, 30, 45, Mp4Quality.Usual)]
    [InlineData(64, 64, 24, 30, Mp4Quality.High)]
    [InlineData(64, 64, 60, 90, Mp4Quality.Best)]
    [InlineData(98, 58, 30, 1, Mp4Quality.Usual)]
    [InlineData(320, 180, 120, 60, Mp4Quality.Usual)]
    public void Mp4_ReadBack_HasItsPictures(int width, int height, int perSecond, int count, Mp4Quality quality)
    {
        using var film = new Mp4Reader(Write(width, height, perSecond, count, i => Wandering(width, height, i), quality: quality));
        Assert.Equal((width, height), (film.Width, film.Height));
        Assert.Equal(perSecond, film.Rate / (double)film.RateBase, 0.01);
        Assert.False(film.HasSound);

        var (number, worst) = (0, 0.0);
        foreach (var (time, picture) in film.Pictures())
        {
            Assert.Equal(number / (double)perSecond, time, 0.001);
            var difference = Difference(Wandering(width, height, number), picture);
            Assert.True(difference <= 4, $"{difference} in picture {number}");
            (number, worst) = (number + 1, Math.Max(worst, difference));
        }

        Assert.Equal(count, number);
        TestContext.Current.TestOutputHelper!.WriteLine($"{width}x{height} {perSecond}/s {quality}: worst average {worst:F2}");
    }

    /// <summary>All of a picture moves, and a part of it is new each time, which is hard for the encoder.</summary>
    private static byte[] Rushing(int width, int height, int number)
    {
        var picture = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (ground, news) = (Mixed(x + (number * 3), y, 0), Mixed(x, y, number + 1));
                var value = 128 + (60 * Math.Sin((x + (number * 5)) / 9.0) * Math.Cos((y - (number * 2)) / 7.0)) + ((ground % 48) - 24) + ((news % 24) - 12);
                var at = ((y * width) + x) * 4;
                picture[at] = picture[at + 1] = picture[at + 2] = (byte)Math.Clamp(value, 0, 255);
            }
        }

        return picture;

        // The same on every PC.
        static int Mixed(int x, int y, int z)
        {
            var mixed = unchecked(((uint)x * 73856093) ^ ((uint)y * 19349663) ^ ((uint)z * 83492791));
            mixed = unchecked((mixed ^ (mixed >> 13)) * 1274126177);
            return (int)((mixed ^ (mixed >> 16)) & 0xFFFF);
        }
    }

    /// <summary>Each quality makes a difference: with much to pack each one gives better pictures in a larger file, and with little the best one still does better than the one before.</summary>
    [Fact]
    public void Mp4_Quality_ReachesTheEncoder()
    {
        const int width = 320, height = 180;
        var hard = Enum.GetValues<Mp4Quality>().Select(quality => Measured(Rushing, quality)).ToList();
        Assert.All(hard.Zip(hard.Skip(1)), pair =>
        {
            Assert.True(pair.Second.Size > pair.First.Size * 1.05, $"{pair}");
            Assert.True(pair.Second.Difference < pair.First.Difference * 0.9, $"{pair}");
        });

        var (high, best) = (Measured(Wandering, Mp4Quality.High), Measured(Wandering, Mp4Quality.Best));
        Assert.True(best.Difference < high.Difference * 0.95, $"{high} {best}");

        (long Size, double Difference) Measured(Func<int, int, int, byte[]> picture, Mp4Quality quality)
        {
            var file = Write(width, height, 30, 60, i => picture(width, height, i), quality: quality, name: $"{Guid.NewGuid()}.mp4");
            using var film = new Mp4Reader(file);
            var made = (new FileInfo(file).Length, film.Pictures().Select((read, i) => Difference(picture(width, height, i), read.Picture)).Average());
            TestContext.Current.TestOutputHelper!.WriteLine($"{picture.Method.Name} {quality}: {made}");
            return made;
        }
    }

    /// <summary>
    /// Four faces. The conversion of Windows follows what the file says, so a wrong mark or a wrong calculation is seen; and other programs need the mark as well.
    /// <para>Two pixels share a colour, so those at the edge of a face are mixed, whoever calculates. In the rest of a block of 16 pixels at an edge the compression leaves something, except with the best quality.</para>
    /// </summary>
    [Theory]
    [InlineData(Mp4Quality.Usual, 10)]
    [InlineData(Mp4Quality.High, 10)]
    [InlineData(Mp4Quality.Best, 6)]
    public void Mp4_Colours(Mp4Quality quality, int mostInBlock)
    {
        (byte R, byte G, byte B)[] faces = [(255, 0, 0), (0, 255, 0), (0, 0, 255), (128, 128, 128)];
        const int side = 128, half = side / 2;
        var picture = new byte[side * side * 4];
        for (var i = 0; i < side * side; i++)
        {
            var face = faces[FaceOf(i)];
            (picture[i * 4], picture[(i * 4) + 1], picture[(i * 4) + 2], picture[(i * 4) + 3]) = (face.B, face.G, face.R, 0);
        }

        using var film = new Mp4Reader(Write(side, side, 30, 10, _ => picture, quality: quality));
        const int bt709 = 1, bt709Primaries = 2, bt709Transfer = 5, narrow = 2;
        Assert.Equal((bt709, narrow, bt709Primaries, bt709Transfer), (film.Matrix, film.Range, film.Primaries, film.Transfer));
        var (worst, worstInBlock) = (new int[faces.Length], new int[faces.Length]);
        foreach (var (_, read) in film.Pictures())
        {
            for (var i = 0; i < side * side; i++)
            {
                const int mixed = 2, block = 16;
                var (x, y) = (i % side % half, i / side % half);
                var fromEdge = Math.Min(Math.Min(x, half - 1 - x), Math.Min(y, half - 1 - y));
                if (fromEdge < mixed)
                {
                    continue;
                }

                ref var most = ref (fromEdge < block ? worstInBlock : worst)[FaceOf(i)];
                var face = faces[FaceOf(i)];
                most = Math.Max(most, Math.Max(Math.Abs(read[i * 4] - face.B), Math.Max(Math.Abs(read[(i * 4) + 1] - face.G), Math.Abs(read[(i * 4) + 2] - face.R))));
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{quality}: worst differences of red, green, blue and grey: {string.Join(", ", worst)}; near an edge: {string.Join(", ", worstInBlock)}");
        Assert.All(worst, most => Assert.InRange(most, 0, 6));
        Assert.All(worstInBlock, most => Assert.InRange(most, 0, mostInBlock));

        static int FaceOf(int i) => (i % side / half) + (i / side / half * 2);
    }

    /// <summary>The numbers of BT.709 with the narrow range, as they stand in every table: black 16, white 235, and the three colours.</summary>
    [Theory]
    [InlineData(0, 0, 0, 16, 128, 128)]
    [InlineData(255, 255, 255, 235, 128, 128)]
    [InlineData(128, 128, 128, 126, 128, 128)]
    [InlineData(255, 0, 0, 63, 102, 240)]
    [InlineData(0, 255, 0, 173, 42, 26)]
    [InlineData(0, 0, 255, 32, 240, 118)]
    public void Colours_AreThoseOfBt709(byte red, byte green, byte blue, int y, int cb, int cr)
    {
        // Wide enough for the fast way and the rest of a row.
        const int width = 70, height = 4;
        var picture = new byte[width * height * 4];
        for (var i = 0; i < picture.Length; i += 4)
        {
            (picture[i], picture[i + 1], picture[i + 2], picture[i + 3]) = (blue, green, red, (byte)i);
        }

        var made = new byte[width * height * 3 / 2];
        FilmColours.ToNv12(picture, width, height, made);
        Assert.All(made.Take(width * height), value => Assert.Equal(y, value));
        Assert.All(made.Skip(width * height).Chunk(2), pair => Assert.Equal((cb, cr), (pair[0], pair[1])));
    }

    /// <summary>A colour belongs to the left one of its two pixels, which is what H.264 says when a file says nothing.</summary>
    [Fact]
    public void Colours_LieAtTheLeftPixel()
    {
        const int width = 8, height = 2;
        var picture = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            picture[(i * 4) + 2] = (byte)(i % width >= 4 ? 255 : 0);
        }

        var made = new byte[width * height * 3 / 2];
        FilmColours.ToNv12(picture, width, height, made);

        // The third one lies at pixel 4, and those at 3, 4 and 5 count 1, 2 and 1 for it: a quarter is black.
        Assert.Equal([128, 128, 128 + (112 * 3 / 4), 240], [.. Enumerable.Range(0, 4).Select(i => (int)made[(width * height) + (i * 2) + 1])]);
    }

    [Theory]
    [InlineData(44100, 2, 30)]
    [InlineData(48000, 1, 60)]
    [InlineData(48000, 2, 24)]
    public void Mp4_SoundFits(int rate, int channels, int perSecond)
    {
        // The pictures are white while there is a tone.
        var file = Write(Side, Side, perSecond, perSecond * 4, i => Flat(Side, (byte)(i % perSecond < perSecond / 10 ? 255 : 0)), Beeps(rate, channels, 10));
        using var film = new Mp4Reader(file);
        Assert.Equal(24000, film.SoundBytesPerSecond);
        var white = new List<double>();
        var before = false;
        foreach (var (time, picture) in film.Pictures())
        {
            var isWhite = picture[0] > 128;
            if (isWhite && !before)
            {
                white.Add(time);
            }

            before = isWhite;
        }

        var sound = film.Sound();
        Assert.Equal((channels, rate), (sound.Channels, sound.Rate));
        var begins = Begins(sound);
        Assert.Equal(4, white.Count);
        Assert.Equal(4, begins.Count);
        Say(white.Zip(begins, (picture, tone) => tone - picture));
        Assert.All(white.Zip(begins), pair => Assert.Equal(pair.First, pair.Second, MostOff));

        // The film ends first, and the sound with it.
        Assert.Equal(4, sound.Samples.Length / channels / (double)rate, MostOff);
    }

    private static void Say(IEnumerable<double> off) => TestContext.Current.TestOutputHelper!.WriteLine($"the sound is late by {string.Join(", ", off.Select(o => $"{o * 1000:F1}"))} ms");

    /// <summary>From frame 45, which is at 1.5 s; and a sound that is over before the film is.</summary>
    [Theory]
    [InlineData(44100)]
    [InlineData(96000)]
    public void Mp4_FromTheMiddle_SoundFits(int rate)
    {
        using var film = new Mp4Reader(Write(Side, Side, 30, 300, i => Wandering(Side, Side, i), Beeps(rate, 2, 4.2), first: 45));
        Assert.Equal(300, film.Pictures().Count());
        var sound = film.Sound();
        var begins = Begins(sound);
        Assert.Equal(3, begins.Count);
        Say(begins.Select((tone, i) => tone - i - 0.5));
        Assert.All(begins, (tone, i) => Assert.Equal(i + 0.5, tone, MostOff));
        Assert.Equal(2.7, sound.Samples.Length / 2 / (double)sound.Rate, MostOff);
    }

    [Fact]
    public void Mp4_BehindTheSound_HasNone()
    {
        using var film = new Mp4Reader(Write(Side, Side, 30, 3, i => Wandering(Side, Side, i), Beeps(44100, 2, 1), first: 31));
        Assert.False(film.HasSound);
    }

    /// <summary>Whoever stops after some pictures gets a film with them; whoever stops before the first gets no error for it.</summary>
    [Fact]
    public void Mp4_Cancelled_IsReadable()
    {
        using var film = new Mp4Reader(Write(Side, Side, 30, 7, i => Wandering(Side, Side, i), Beeps(44100, 2, 100)));
        Assert.Equal(7, film.Pictures().Count());
        Assert.Equal(7 / 30.0, film.Sound() is var sound ? sound.Samples.Length / 2 / 44100.0 : 0, MostOff);

        File.Delete(Write(Side, Side, 30, 0, _ => [], name: "none.mp4"));
        using (new Mp4Film(In("left.mp4"), Side, Side, 30, Beeps(44100, 2, 1), 0, Mp4Quality.Usual))
        {
        }

        File.Delete(In("left.mp4"));
    }

    [Theory]
    [InlineData(1281, 721, "1280×720")]
    [InlineData(64, 1, "64×2")]
    public void Mp4_OddSize_Tells(int width, int height, string near)
    {
        var problem = Mp4Film.ProblemOf(width, height, 30, Mp4Quality.Usual);
        Assert.Contains(near, problem);
        Assert.Contains($"{width}×{height}", problem);
        Assert.Equal(problem, Assert.Throws<CodecException>(() => new Mp4Film(In("a.mp4"), width, height, 30, null, 0, Mp4Quality.Usual)).Message);
        Assert.False(File.Exists(In("a.mp4")));
    }

    /// <summary>What is known before a film begins. Where Windows takes a size, a film really begins.</summary>
    [Fact]
    public void Mp4_Size_IsKnownBefore()
    {
        foreach (var quality in Enum.GetValues<Mp4Quality>())
        {
            foreach (var (width, height, perSecond) in new[] { (1280, 720, 30), (1920, 1080, 60), (3840, 2160, 60), (4096, 2304, 30), (48, 48, 1) })
            {
                Assert.Null(Mp4Film.ProblemOf(width, height, perSecond, quality));
                new Mp4Film(In("a.mp4"), width, height, perSecond, null, 0, quality).Dispose();
                File.Delete(In("a.mp4"));
            }

            foreach (var (width, height, perSecond) in new[] { (16384, 16384, 30), (4096, 2304, 60) })
            {
                var problem = Mp4Film.ProblemOf(width, height, perSecond, quality);
                Assert.Contains($"{width}×{height}", problem);
                Assert.Equal(problem, Assert.Throws<CodecException>(() => new Mp4Film(In("a.mp4"), width, height, perSecond, null, 0, quality)).Message);
                Assert.False(File.Exists(In("a.mp4")));
            }
        }
    }

    /// <summary>Windows "N" comes without these parts: either the files are missing, or they are there and do nothing, or there is no encoder.</summary>
    [Fact]
    public void Mp4_NoEncoder_Tells()
    {
        const int notImplemented = unchecked((int)0x80004001);
        foreach (var parts in new[]
        {
            MediaParts.OfWindows with { Start = () => throw new DllNotFoundException("mfplat.dll") },
            MediaParts.OfWindows with { Start = () => throw new EntryPointNotFoundException("MFStartup") },
            MediaParts.OfWindows with { Start = () => notImplemented },
            MediaParts.OfWindows with { HasEncoder = (_, _) => false },
            MediaParts.OfWindows with { HasEncoder = (kind, _) => kind != MediaFoundation.SoundEncoders },
        })
        {
            var problem = Mp4Film.ProblemOf(Side, Side, 30, Mp4Quality.Usual, parts);
            Assert.Contains("メディア機能パック", problem);
            Assert.Equal(problem, Assert.Throws<CodecException>(() => new Mp4Film(In("a.mp4"), Side, Side, 30, Beeps(44100, 2, 1), 0, Mp4Quality.Usual, parts)).Message);
            Assert.False(File.Exists(In("a.mp4")));
        }
    }

    /// <summary>What goes wrong with Windows itself while it is tried is told as well, and is no missing part.</summary>
    [Fact]
    public void Mp4_WindowsFails_Tells()
    {
        const int noMemory = unchecked((int)0x8007000E), noResources = unchecked((int)0x800705AA);
        var memory = Mp4Film.ProblemOf(Side, Side, 30, Mp4Quality.Usual, MediaParts.OfWindows with { Start = () => noMemory });
        Assert.Contains("メモリー", memory);
        foreach (var error in new Exception[] { new IOException("Windows cannot write ''.", noResources), new UnauthorizedAccessException() })
        {
            var problem = Mp4Film.ProblemOf(Side, Side, 30, Mp4Quality.Usual, MediaParts.OfWindows with { HasEncoder = (_, _) => throw error });
            Assert.Contains($"{error.HResult:X8}", problem);
            Assert.DoesNotContain("cannot", problem);
            Assert.DoesNotContain("メディア機能パック", problem + memory);
        }
    }

    /// <summary>96000 Hz with 24 bits: the same tone comes back with 48000, as loud as before and on its side.</summary>
    [Fact]
    public void Mp4_Sound96000_IsConverted()
    {
        const int rate = 96000;
        var samples = new byte[rate * 2 * 2 * 3];
        for (var i = 0; i < rate * 2; i++)
        {
            // What is higher than a sound of 48000 can have must be gone, not come back as another tone.
            Put(i * 2, (0.5 * Math.Sin(2 * Math.PI * 440 * i / rate)) + (0.3 * Math.Sin(2 * Math.PI * 30000 * i / rate)));
            Put((i * 2) + 1, 0.25 * Math.Sin(2 * Math.PI * 1000 * i / rate));
        }

        using var film = new Mp4Reader(Write(Side, Side, 30, 60, i => Wandering(Side, Side, i), new WavData(2, rate, 24, false, [.. samples])));
        var sound = film.Sound();
        Assert.Equal((2, 48000), (sound.Channels, sound.Rate));
        Assert.Equal(0.5, Loud(0, 440), 0.02);
        Assert.Equal(0.25, Loud(1, 1000), 0.02);
        Assert.Equal(0, Loud(0, 18000), 0.005);
        Assert.Equal(0, Loud(1, 440), 0.005);

        void Put(int at, double value)
        {
            var whole = (int)Math.Round(value * 8388607);
            (samples[at * 3], samples[(at * 3) + 1], samples[(at * 3) + 2]) = ((byte)whole, (byte)(whole >> 8), (byte)(whole >> 16));
        }

        // Of the second in the middle.
        double Loud(int channel, double hertz)
        {
            var (sine, cosine) = (0.0, 0.0);
            for (var i = 24000; i < 72000; i++)
            {
                var value = sound.Samples[(i * 2) + channel] / 32768.0;
                sine += value * Math.Sin(2 * Math.PI * hertz * i / 48000);
                cosine += value * Math.Cos(2 * Math.PI * hertz * i / 48000);
            }

            return 2 * Math.Sqrt((sine * sine) + (cosine * cosine)) / 48000;
        }
    }

    /// <summary>Each kind of sample gives the same values, and more than two channels are heard on both sides.</summary>
    [Fact]
    public void Sound_OfAnyKind_IsTheSame()
    {
        const int rate = 48000;
        foreach (var (bits, isFloat) in new[] { (8, false), (24, false), (32, false), (32, true) })
        {
            var film = FilmSound.From(Of(1, bits, isFloat, (_, i) => i % 2000 < 1000 ? 0.5 : -0.25), 0)!;
            Assert.Equal((2, rate), (film.Channels, film.Rate));
            var made = film.Take(1500);
            Assert.InRange(made[0], 16384 - 260, 16384 + 260);
            Assert.InRange(made[2 * 1400], -8192 - 260, -8192 + 260);
            Assert.Equal(made[2 * 1400], made[(2 * 1400) + 1]);
        }

        // 5.1: left, right, middle, deep, left behind, right behind.
        var one = FilmSound.From(Of(6, 16, false, (channel, _) => channel == 0 ? 0.9 : 0), 0)!.Take(10);
        Assert.True(one[0] > 5000 && one[1] == 0);
        var middle = FilmSound.From(Of(6, 16, false, (channel, _) => channel == 2 ? 0.9 : 0), 0)!.Take(10);
        Assert.True(middle[0] > 3000 && middle[0] == middle[1]);
        var all = FilmSound.From(Of(6, 16, false, (_, _) => 1), 0)!.Take(10);
        Assert.InRange(all[0], 32000, 32767);

        // What fits goes in as it is, from the frame on.
        var usual = FilmSound.From(Of(1, 16, false, (_, i) => i / 32767.0), 3)!;
        Assert.Equal((1, rate), (usual.Channels, usual.Rate));
        Assert.Equal([4800, 4801, 4802], usual.Take(3));
        Assert.Equal([4803], usual.Take(1));
        Assert.Equal(rate - 4804, usual.Take(int.MaxValue).Length);
        Assert.Empty(usual.Take(5));
        Assert.Null(FilmSound.From(Of(1, 16, false, (_, _) => 0), 30));
        Assert.Null(FilmSound.From(null, 0));

        // One second of it.
        static WavData Of(int channels, int bits, bool isFloat, Func<int, int, double> value)
        {
            var samples = new byte[rate * channels * bits / 8];
            for (var i = 0; i < rate * channels; i++)
            {
                var now = value(i % channels, i / channels);
                var place = samples.AsSpan(i * bits / 8);
                if (isFloat)
                {
                    BinaryPrimitives.WriteSingleLittleEndian(place, (float)now);
                }
                else if (bits == 8)
                {
                    place[0] = (byte)Math.Round(128 + (now * 127));
                }
                else
                {
                    var whole = (long)Math.Round(now * ((1L << (bits - 1)) - 1));
                    for (var k = 0; k < bits / 8; k++)
                    {
                        place[k] = (byte)(whole >> (8 * k));
                    }
                }
            }

            return new WavData(channels, rate, bits, isFloat, [.. samples]);
        }
    }

    /// <summary>The bytes can differ, as Windows writes the time of day into them, but not the pictures.</summary>
    [Fact]
    public void Mp4_Twice_HasTheSamePictures()
    {
        using var one = new Mp4Reader(Write(320, 180, 30, 60, i => Wandering(320, 180, i)));
        using var other = new Mp4Reader(Write(320, 180, 30, 60, i => Wandering(320, 180, i), name: "b.mp4"));
        Assert.All(one.Pictures().Zip(other.Pictures()), pair => Assert.True(pair.First.Picture.AsSpan().SequenceEqual(pair.Second.Picture)));
    }

    /// <summary>Such names are no addresses of the Internet, although Windows calls them so.</summary>
    [Fact]
    public void Mp4_AnyName()
    {
        var folder = Directory.CreateDirectory(In(Path.Combine(new string('長', 100), new string('い', 100)))).FullName;
        foreach (var name in new[] { "100% #1 & 踊り+%20.途中-abc.mp4", Path.Combine(folder, "a.mp4") })
        {
            var file = Write(Side, Side, 30, 3, i => Wandering(Side, Side, i), name: name);
            Assert.True(new FileInfo(file).Length > 100);
            File.Move(file, In("read.mp4"), overwrite: true);
            using var film = new Mp4Reader(In("read.mp4"));
            Assert.Equal(3, film.Pictures().Count());
        }

        // What is there is not written over.
        _folder.Write("there.mp4", [1]);
        Assert.ThrowsAny<IOException>(() => new Mp4Film(In("there.mp4"), Side, Side, 30, null, 0, Mp4Quality.Usual));
        Assert.Equal([1], File.ReadAllBytes(In("there.mp4")));
        Assert.ThrowsAny<IOException>(() => new Mp4Film(In(@"weg\a.mp4"), Side, Side, 30, null, 0, Mp4Quality.Usual));
    }
}
