using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>Our own songs for the recording "lips", read by a small reader of this test, not by the program's: the form that VOCALOID2 has, and the notes that the list names.</summary>
public sealed partial class VsqSongTests
{
    public static TheoryData<string> Names => [.. LipSongs.All.Select(s => s.File)];

    private static VsqSong Song(string file) => LipSongs.All.Single(s => s.File == file).Song;

    [Theory]
    [MemberData(nameof(Names))]
    public void Song_ReadBack_HasItsNotes(string file)
    {
        var song = Song(file);
        var read = Midi.Read(song.Write());
        Assert.Equal(1 + song.Tracks.Length, read.Tracks.Count);
        Assert.Equal(480, read.Division);

        // The tempo stands in the first track, as time between the ticks.
        Assert.Equal(song.Tempos.Select(t => (t.Tick, (int)Math.Round(60_000_000 / t.Tempo))), read.Tempos);
        Assert.All(read.Tracks.Skip(1), t => Assert.DoesNotContain(t, e => e.Kind == 0x51));

        foreach (var (track, notes) in read.Tracks.Skip(1).Zip(song.Tracks))
        {
            var text = Text(track);
            var sections = Sections(text);
            Assert.Equal(song.PreMeasures.ToString(CultureInfo.InvariantCulture), sections["Master"]["PreMeasure"]);
            Assert.Equal(song.Tracks.Length.ToString(CultureInfo.InvariantCulture), sections["Mixer"]["Tracks"]);
            var events = sections["EventList"];
            Assert.Equal("EOS", events.Last().Value);
            Assert.True(int.Parse(events.Last().Key, CultureInfo.InvariantCulture) >= notes.Max(n => n.Tick + n.Length));
            var found = events.SkipLast(1).Select(e => (Tick: int.Parse(e.Key, CultureInfo.InvariantCulture), Event: sections[e.Value]))
                .Where(e => e.Event["Type"] == "Anote").Select(e =>
                {
                    var lyric = Lyric().Match(sections[e.Event["LyricHandle"]]["L0"]);
                    Assert.True(lyric.Success);

                    // One number for each sound behind the lyric, then the sign for "protected".
                    Assert.Equal(lyric.Groups[2].Value.Split(' ').Length + 1, lyric.Groups[3].Value.Split(',').Length);
                    return new VsqNote(e.Tick, int.Parse(e.Event["Length"], CultureInfo.InvariantCulture), lyric.Groups[1].Value, lyric.Groups[2].Value, int.Parse(e.Event["Dynamics"], CultureInfo.InvariantCulture));
                });
            Assert.Equal(notes, found);
        }
    }

    /// <summary>What the recording asks about must be in the songs: rests, long notes, notes without a rest between, changes of the tempo within a note and between two.</summary>
    [Fact]
    public void Songs_HaveWhatIsAsked()
    {
        foreach (var (file, song) in LipSongs.All)
        {
            foreach (var track in song.Tracks)
            {
                Assert.True(track[0].Tick >= song.PreMeasures * VsqSong.Measure, file);
                Assert.All(track.Zip(track.Skip(1)), p => Assert.True(p.First.Tick + p.First.Length <= p.Second.Tick, $"{file}: {p}"));
            }
        }

        var lengths = Song("lip_lengths.vsq").Tracks[0];
        Assert.Contains(lengths, n => n.Length == VsqSong.TicksPerFrame);
        Assert.Contains(lengths, n => n.Length >= 240 * VsqSong.TicksPerFrame);
        var gaps = Song("lip_gaps.vsq").Tracks[0];
        Assert.Contains(gaps.Zip(gaps.Skip(1)), p => p.First.Tick + p.First.Length == p.Second.Tick && p.First.Lyric == p.Second.Lyric);
        Assert.Contains(gaps.Zip(gaps.Skip(1)), p => p.First.Tick + p.First.Length == p.Second.Tick && p.First.Lyric != p.Second.Lyric);

        var tempo = Song("lip_tempo.vsq");
        Assert.Contains(tempo.Tempos, t => tempo.Tracks[0].Any(n => n.Tick < t.Tick && t.Tick < n.Tick + n.Length));
        Assert.Contains(tempo.Tempos.Skip(1), t => !tempo.Tracks[0].Any(n => n.Tick <= t.Tick && t.Tick < n.Tick + n.Length));
        Assert.Equal(2, Song("lip_tracks.vsq").Tracks.Length);

        // Every sound of Japanese that a mouth can tell apart, and each phonetic sign once.
        var sounds = Song("lip_sounds.vsq").Tracks[0];
        foreach (var kana in "あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよらりるれろわをんがぎぐげござじずぜぞだぢづでどばびぶべぼぱぴぷぺぽ")
        {
            Assert.Contains(sounds, n => n.Lyric == kana.ToString());
        }
    }

    [Fact]
    public void Seconds_FollowTheTempo()
    {
        var song = new VsqSong([(0, 120), (960, 60), (1440, 240)], [[new(0, 1, "あ", "a")]]);
        Assert.Equal([0, 0.5, 1, 1.5, 2, 2.25], new[] { 0, 480, 960, 1200, 1440, 1920 }.Select(t => Math.Round(song.Seconds(t), 9)));
    }

    private static string Text(List<Midi.Event> track)
    {
        var bytes = new List<byte>();
        foreach (var (number, part) in track.Where(e => e.Kind == 1).Index())
        {
            Assert.True(part.Data.Length <= 127);
            Assert.Equal($"DM:{number:0000}:", Encoding.ASCII.GetString(part.Data, 0, 8));
            bytes.AddRange(part.Data[8..]);
        }

        // Joined as bytes: a letter may be cut in two.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(932).GetString([.. bytes]);
    }

    private static Dictionary<string, Dictionary<string, string>> Sections(string text)
    {
        var all = new Dictionary<string, Dictionary<string, string>>();
        Assert.DoesNotContain('\r', text);
        foreach (var line in text.TrimEnd('\n').Split('\n'))
        {
            if (line.StartsWith('['))
            {
                all.Add(line.Trim('[', ']'), []);
            }
            else
            {
                all.Last().Value.Add(line[..line.IndexOf('=')], line[(line.IndexOf('=') + 1)..]);
            }
        }

        return all;
    }

    [GeneratedRegex("^\"([^\"]+)\",\"([^\"]+)\",0\\.000000,([0-9,]+)$")]
    private static partial Regex Lyric();

    private sealed record Midi(int Division, List<List<Midi.Event>> Tracks)
    {
        /// <param name="Kind">Of a meta event; -1 for all others.</param>
        public sealed record Event(int Tick, int Kind, byte[] Data);

        public IEnumerable<(int Tick, int Microseconds)> Tempos => Tracks[0].Where(e => e.Kind == 0x51).Select(e => (e.Tick, (e.Data[0] << 16) | (e.Data[1] << 8) | e.Data[2]));

        public static Midi Read(byte[] file)
        {
            Assert.Equal("MThd"u8.ToArray(), file[..4]);
            Assert.Equal([0, 0, 0, 6, 0, 1], file[4..10]);
            var count = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(10));
            var at = 14;
            var tracks = new List<List<Event>>();
            for (var i = 0; i < count; i++)
            {
                Assert.Equal("MTrk"u8.ToArray(), file[at..(at + 4)]);
                var end = at + 8 + BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at + 4));
                at += 8;
                var (tick, events) = (0, new List<Event>());
                while (at < end)
                {
                    tick += Number();
                    Assert.Equal(0xFF, file[at]);
                    var kind = file[at + 1];
                    at += 2;
                    var size = Number();
                    events.Add(new Event(tick, kind, file[at..(at + size)]));
                    at += size;
                }

                Assert.Equal(end, at);
                Assert.Equal((0x2F, 0), (events[^1].Kind, events[^1].Data.Length));
                tracks.Add(events);
            }

            Assert.Equal(file.Length, at);
            return new Midi(BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(12)), tracks);

            int Number()
            {
                var value = 0;
                do
                {
                    value = (value << 7) | (file[at] & 0x7F);
                }
                while (file[at++] >= 0x80);
                return value;
            }
        }
    }
}
