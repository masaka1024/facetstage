using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.Motions;
using VsqNote = FacetStage.Formats.VsqNote;

namespace FacetStage.Tests;

/// <summary>
/// The reading of songs of VOCALOID2. The songs of the recording "lips" are written by our own tool, so small files put together by hand
/// here ask also for what that tool never writes.
/// </summary>
public sealed partial class VsqTests
{
    public static TheoryData<string> Songs => [.. LipSongs.All.Select(s => s.File)];

    /// <summary>The notes that the list beside the songs names. It counts in frames from the end of the measures before the song.</summary>
    [Theory]
    [MemberData(nameof(Songs))]
    public void Vsq_ReadsNotes(string file)
    {
        var folder = Path.Combine(TestPaths.Require("rest:"), "部品");
        Assert.SkipUnless(File.Exists(Path.Combine(folder, file)), $"{file} がありません。");
        var (before, listed) = Listed(Path.Combine(folder, "歌の中身.txt"), file);

        var tracks = Read(File.ReadAllBytes(Path.Combine(folder, file)));

        Assert.Equal(listed.Count, tracks.Length);
        foreach (var (i, (track, notes)) in tracks.Zip(listed).Index())
        {
            Assert.Equal($"Voice{i + 1}", track.Name);
            Assert.Equal(notes.Select(n => (n.Lyric, n.Phonetic)), track.Notes.Select(n => (n.Lyric, n.Phonetic)));
            foreach (var (expected, note) in notes.Zip(track.Notes))
            {
                // The list has two places behind the point.
                Assert.Equal(expected.Start + before, note.Start * 30, 0.006);
                Assert.Equal(expected.End + before, note.End * 30, 0.006);
            }
        }
    }

    /// <summary>What a MIDI file may have and our tool does not write: running status, messages of channels and others, a chunk of another kind, long numbers, pieces that cut lines and letters.</summary>
    [Fact]
    public void Vsq_ReadsNotesOfAFileByHand()
    {
        var text = Encoding932.GetBytes(
            "[Common]\nVersion=DSB301\nName=歌\n[EventList]\n0=ID#0000\n96=ID#0001\n224=ID#0002,ID#0003\n500=EOS\n" +
            "[ID#0000]\nType=Singer\nIconHandle=h#0000\n" +
            "[ID#0001]\nType=Anote\nLength=48\nLyricHandle=h#0001\n[ID#0002]\nType=Anote\nLength=96\nLyricHandle=h#0002\n[ID#0003]\nType=Aicon\n" +
            "[h#0000]\nIDS=Voice\n[h#0001]\nL0=\"きゃ\",\"k' a\",0.000000,64,0,0\n[h#0002]\nL0=\"ん\",\"N\\\",0.000000,0,0\n" +
            "[DynamicsBPList]\n0=64\n");

        // Cut in the middle of the first letter of the first lyric, and in the middle of the lines around it.
        var letter = text.AsSpan().IndexOf(Encoding932.GetBytes("きゃ")) + 1;
        byte[][] pieces = [text[..5], text[5..40], text[40..letter], text[letter..(letter + 30)], text[(letter + 30)..]];

        var file = Midi(96,
            Chunk("XFKM", [1, 2, 3]),
            Track(Meta(0, 3, "Master"), Meta(0, 0x58, [4, 2, 24, 8]), Meta(0, 0x51, [0x07, 0xA1, 0x20]), Meta(0, 1, "DM is not this")),
            Track(
            [
                Meta(0, 3, "MIDI name"),
                [0, 0xB0, 0x63, 0x60],
                [0, 0x62, 0x00],
                [0x81, 0x00, 0x06, 0x0C],
                [0, 0xC0, 0x05],
                [0, 0x06],
                [0, 0xF0, 3, 1, 2, 0xF7],
                [0, 0xF7, 1, 0],
                Meta(0, 0x7F, [9, 9, 9]),
                Meta(0, 1, "a comment"),
                .. pieces.Select((piece, n) => Meta(0, 1, [.. Encoding.ASCII.GetBytes($"DM:{n:0000}:"), .. piece])),
                [0, 0x90, 60, 64],
                [0x82, 0x80, 0x00, 60, 0],
            ]));

        var track = Assert.Single(Read(file));

        Assert.Equal("歌", track.Name);
        Assert.Equal([new VsqNote(0.5, 0.75, "きゃ", "k' a"), new VsqNote(224 / 192.0, 320 / 192.0, "ん", "N\\")], track.Notes);
    }

    /// <summary>The changes stand in the track of the voice too, two of them at one place, and the first not at the start: 120 until there.</summary>
    [Fact]
    public void Vsq_TempoChanges()
    {
        var file = Midi(96,
            Track(Tempo(288, 250_000)),
            Track([Tempo(96, 1_000_000), Tempo(192, 200_000), .. Text(Notes("a", (0, 96), (48, 96), (96, 192), (288, 96)))]));

        var notes = Assert.Single(Read(file)).Notes;

        // 96 ticks are half a second until 96, then one second each, and from 288 on 0.2: of the two there the later in the file.
        var expected = new[] { (0, 0.5), (0.25, 1), (0.5, 2.5), (2.5, 2.7) };
        foreach (var ((start, end), note) in expected.Zip(notes))
        {
            Assert.Equal(start, note.Start, 9);
            Assert.Equal(end, note.End, 9);
        }

        // At the same place in the same track, the later one.
        var same = Midi(96, Track([Tempo(0, 1_000_000), Tempo(0, 200_000)]), Track(Text(Notes("a", (96, 96)))));
        Assert.Equal((0.2, 0.4), Assert.Single(Read(same)).Notes.Select(n => (Math.Round(n.Start, 9), Math.Round(n.End, 9))).Single());
    }

    [Fact]
    public void Vsq_TwoTracks()
    {
        var file = Midi(480,
            Track(Meta(0, 3, "Master Track")),
            Track([Meta(0, 3, "one"), .. Text(Notes("a", (960, 480), (0, 480)))]),
            Track(Meta(0, 3, "drums"), [0, 0x99, 36, 100]),
            Track([Meta(0, 3, "two"), .. Text(Notes("i", (480, 480)))]),
            Track([Meta(0, 3, "empty"), .. Text("[Common]\nName=\n[EventList]\n0=EOS\n")]));

        var tracks = Read(file);

        // Names from the track of MIDI, as the texts name none or an empty one; a track without a song is no voice.
        Assert.Equal(["one", "two", "empty"], tracks.Select(t => t.Name));
        Assert.Equal([new VsqNote(0, 0.5, "a", "a"), new VsqNote(1, 1.5, "a", "a")], tracks[0].Notes);
        Assert.Equal([new VsqNote(0.5, 1, "i", "i")], tracks[1].Notes);
        Assert.Empty(tracks[2].Notes);
    }

    public static TheoryData<string> Faults => [.. Faulty().Keys];

    [Theory]
    [MemberData(nameof(Faults))]
    public void Vsq_Faulty_IsRefused(string fault)
    {
        var error = Assert.Throws<FormatException>(() => Read(Faulty()[fault]));

        Assert.StartsWith("VSQ: ", error.Message);
        Assert.False(FileProblem.IsEnglish(error.Message), error.Message);
    }

    /// <summary>Whoever reads it knows what there is too much of; the number of the last note of another voice would lead him astray.</summary>
    [Fact]
    public void Vsq_TooManySections_SaysWhat()
    {
        var sections = "[EventList]\n0=ID#0,ID#1\n" + string.Concat(Enumerable.Range(0, 200_002).Select(i => $"[ID#{i}]\n"));
        var error = Assert.Throws<FormatException>(() => Read(Midi(480, Track(Text(Notes("a", (0, 480)))), Track(Text(sections)))));
        Assert.Contains("節", error.Message);
        Assert.Contains("2本目の道", error.Message);
        Assert.DoesNotContain("番目", error.Message);
        Assert.Contains("音が多すぎます", Assert.Throws<FormatException>(() => Read(Faulty()["too many notes"])).Message);
    }

    private static Dictionary<string, byte[]> Faulty()
    {
        var good = Midi(480, Track(Text(Notes("a", (0, 480)))));
        const string note = "[EventList]\n0=ID#0001\n[ID#0001]\nType=Anote\nLength=480\nLyricHandle=h#1\n[h#1]\nL0=\"a\",\"a\",0.0,0\n";
        return new()
        {
            ["empty"] = [],
            ["vsqx"] = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><vsq3></vsq3>"),
            ["no song"] = Midi(480, Track([0, 0x90, 60, 64])),
            ["cut off"] = good[..^20],
            ["a track too few"] = [.. good[..11], 2, .. good[12..]],
            ["frames for time"] = Midi(0xE728, Track(Text(note))),
            ["no division"] = Midi(0, Track(Text(note))),
            ["tempo of nothing"] = Midi(480, Track([Tempo(0, 0), .. Text(note)])),
            ["long number"] = Midi(480, Track([0x81, 0x81, 0x81, 0x81, 0x00, 0xFF, 0x2F, 0x00])),
            ["huge event"] = Midi(480, Track([0, 0xFF, 1, 0xFF, 0xFF, 0xFF, 0x7F])),
            ["huge track"] = [.. good[..14], .. "MTrk"u8, 0xFF, 0xFF, 0xFF, 0xFF],
            ["data without a kind"] = Midi(480, Track([0, 0x40, 0x40])),
            ["unknown command"] = Midi(480, Track([0, 0xF4])),
            ["no section"] = Midi(480, Track(Text("[EventList]\n0=ID#0001\n"))),
            ["no handle"] = Midi(480, Track(Text(note.Replace("[h#1]", "[h#2]")))),
            ["bad lyric"] = Midi(480, Track(Text(note.Replace("\",\"", " ")))),
            ["bad tick"] = Midi(480, Track(Text(note.Replace("0=ID", "-1=ID")))),
            ["huge length"] = Midi(480, Track(Text(note.Replace("Length=480", "Length=99999999999999999999")))),
            ["years long"] = Midi(1, Track(Text(note.Replace("Length=480", "Length=2000000000")))),
            ["long name of a section"] = Midi(480, Track(Text(note.Replace("h#1", "h#" + new string('1', 100))))),
            ["too many notes"] = Midi(480, Track(Text(Repeated(200_000, "a")))),
        };
    }

    /// <summary>One note that is named again and again, with a lyric of megabytes: read once, or refused, and never once for each time.</summary>
    [Fact]
    public void Vsq_OneNoteManyTimes_IsReadOnce()
    {
        var watch = Stopwatch.StartNew();
        var lyric = new string('a', 4_000_000);

        var notes = Assert.Single(Read(Midi(480, Track(Text(Repeated(50_000, lyric)))))).Notes;

        Assert.Equal(50_000, notes.Length);
        Assert.Same(notes[0].Lyric, notes[^1].Lyric);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    [Fact]
    public void Vsq_Damaged_NeverHangs()
    {
        var random = new Random(5);
        byte[][] songs =
        [
            .. LipSongs.All.Where(s => s.File is "lip_vowels.vsq" or "lip_tracks.vsq" or "lip_tempo.vsq").Select(s => s.Song.Write()),
            Midi(96, Track(Tempo(96, 250_000), [0, 0xB0, 0x63, 0x60], [0, 0x62, 0x00]), Track(Text(Notes("a", (0, 96), (96, 96))))),
        ];
        uint[] numbers = [0, 1, 7, 0x7F, 0x80, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0x10000];
        byte[] signs = [.. "0123456789=#[]\n\",:-"u8, 0x00, 0x2F, 0x51, 0x7F, 0x80, 0x81, 0xF0, 0xFF];
        var (read, refused) = (0, 0);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
        {
            var file = songs[i % songs.Length].ToArray();
            for (var n = random.Next(1, 9); n > 0; n--)
            {
                var at = random.Next(file.Length - 4);
                switch (random.Next(4))
                {
                    case 0:
                        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), random.Next(2) == 0 ? numbers[random.Next(numbers.Length)] : (uint)random.NextInt64());
                        break;
                    case 1:
                        // A piece from elsewhere.
                        var length = random.Next(1, Math.Min(200, file.Length - at));
                        file.AsSpan(random.Next(file.Length - length), length).CopyTo(file.AsSpan(at));
                        break;
                    default:
                        file[at] = signs[random.Next(signs.Length)];
                        break;
                }
            }

            if (random.Next(5) == 0)
            {
                file = file[..random.Next(file.Length)];
            }

            try
            {
                var tracks = Read(file);
                read++;
                Assert.All(tracks.SelectMany(t => t.Notes), note => Assert.True(note.Start >= 0 && note.End >= note.Start && note.End < 400_000, $"{i}: {note}"));
            }
            catch (FormatException error)
            {
                refused++;
                Assert.StartsWith("VSQ: ", error.Message);
                Assert.False(FileProblem.IsEnglish(error.Message), error.Message);
            }
        }

        // Both ways out were tried.
        Assert.True(read > 50 && refused > 50, $"{read} read, {refused} refused");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"{watch.Elapsed}");
    }

    private static Encoding Encoding932
    {
        get
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932);
        }
    }

    private static System.Collections.Immutable.ImmutableArray<VsqTrack> Read(byte[] file) => VsqReader.Read(new MemoryStream(file));

    private static byte[] Chunk(string name, byte[] data)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, data.Length);
        return [.. Encoding.ASCII.GetBytes(name), .. size, .. data];
    }

    private static byte[] Midi(int division, params byte[][] chunks) =>
    [
        .. "MThd"u8, 0, 0, 0, 6, 0, 1, 0, (byte)chunks.Count(c => c.AsSpan().StartsWith("MTrk"u8)), (byte)(division >> 8), (byte)division,
        .. chunks.SelectMany(c => c),
    ];

    /// <summary>A track of these events, each with the time since the one before, and its end.</summary>
    private static byte[] Track(params byte[][] events) => Chunk("MTrk", [.. events.SelectMany(e => e), 0, 0xFF, 0x2F, 0]);

    private static byte[] Meta(int delta, byte kind, byte[] data) => [.. Number(delta), 0xFF, kind, .. Number(data.Length), .. data];

    private static byte[] Meta(int delta, byte kind, string text) => Meta(delta, kind, Encoding.ASCII.GetBytes(text));

    /// <summary>A change of the tempo. The time is that since the event before: here each stands first or behind smaller ones.</summary>
    private static byte[] Tempo(int delta, int microseconds) => Meta(delta, 0x51, [(byte)(microseconds >> 16), (byte)(microseconds >> 8), (byte)microseconds]);

    private static byte[] Number(int value)
    {
        List<byte> bytes = [(byte)(value & 0x7F)];
        for (value >>= 7; value > 0; value >>= 7)
        {
            bytes.Insert(0, (byte)((value & 0x7F) | 0x80));
        }

        return [.. bytes];
    }

    /// <summary>The events of text of a voice, at the start of the file whatever stands before them.</summary>
    private static byte[][] Text(string text) => [.. Encoding932.GetBytes(text).Chunk(119).Select((piece, n) => Meta(0, 1, [.. Encoding.ASCII.GetBytes($"DM:{n:0000}:"), .. piece]))];

    /// <summary>The text of a voice with these notes, all of one sound.</summary>
    private static string Notes(string sound, params (int Tick, int Length)[] notes) =>
        "[EventList]\n" + string.Concat(notes.Select((n, i) => $"{n.Tick}=ID#{i}\n")) +
        string.Concat(notes.Select((n, i) => $"[ID#{i}]\nType=Anote\nLength={n.Length}\nLyricHandle=h#1\n")) +
        $"[h#1]\nL0=\"{sound}\",\"{sound}\",0.000000,0,0\n";

    /// <summary>A song of so many notes that touch each other, in as few letters as there can be.</summary>
    internal static byte[] Long(int notes)
    {
        string[] sounds = ["a", "i", "M", "e", "o"];
        return Midi(480, Track([Tempo(0, 500_000)]), Track(Text("[EventList]\n" + string.Concat(Enumerable.Range(0, notes).Select(i => $"{480 + (i * 80)}=ID#{i}\n"))
            + string.Concat(Enumerable.Range(0, notes).Select(i => $"[ID#{i}]\nType=Anote\nLength=80\nLyricHandle=h#{i % 5}\n"))
            + string.Concat(sounds.Select((sound, i) => $"[h#{i}]\nL0=\"{sound}\",\"{sound}\",0.0,0,0\n")))));
    }

    private static string Repeated(int times, string lyric) =>
        "[EventList]\n0=" + string.Join(',', Enumerable.Repeat("ID#1", times)) + $"\n[ID#1]\nType=Anote\nLength=1\nLyricHandle=h#1\n[h#1]\nL0=\"{lyric}\",\"a\",0.0,0\n";

    /// <summary>How many frames come before the song, and the notes of each track, from the list of the songs.</summary>
    private static (double Before, List<List<(double Start, double End, string Lyric, string Phonetic)>> Tracks) Listed(string path, string file)
    {
        var block = File.ReadAllText(path).Replace("\r", "").Split("■ ").Single(b => b.StartsWith(file + "\n", StringComparison.Ordinal));
        var before = double.Parse(Before().Match(block).Groups[1].Value, CultureInfo.InvariantCulture);
        var tracks = new List<List<(double, double, string, string)>>();
        foreach (var line in block.Split('\n'))
        {
            if (line.StartsWith("道 ", StringComparison.Ordinal))
            {
                tracks.Add([]);
            }
            else if (Note().Match(line) is { Success: true } note)
            {
                tracks[^1].Add((double.Parse(note.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(note.Groups[2].Value, CultureInfo.InvariantCulture), note.Groups[3].Value, note.Groups[4].Value));
            }
        }

        Assert.NotEmpty(tracks[0]);
        return (before, tracks);
    }

    [GeneratedRegex("（([0-9.]+) フレーム）")]
    private static partial Regex Before();

    [GeneratedRegex("^  ([0-9.]+)～([0-9.]+) 「(.+)」 (.+?)(?: 強さ[0-9]+)?$")]
    private static partial Regex Note();
}
