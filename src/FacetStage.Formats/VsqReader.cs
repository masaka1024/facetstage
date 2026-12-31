using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;

namespace FacetStage.Formats;

/// <param name="Start">In seconds from the beginning of the file, so also the measures before the song count.</param>
/// <param name="End">In seconds, the same way.</param>
/// <param name="Phonetic">The signs of the sounds, with spaces between them.</param>
public sealed record VsqNote(double Start, double End, string Lyric, string Phonetic);

/// <summary>One voice of a song.</summary>
/// <param name="Name">Of the song itself, or when that has none of the track of MIDI. Empty when neither has one.</param>
/// <param name="Notes">In the order of their beginnings.</param>
public sealed record VsqTrack(string Name, ImmutableArray<VsqNote> Notes);

/// <summary>
/// Reads the songs of VOCALOID2 (.vsq): a MIDI file in which every voice has its notes in a text in Shift_JIS, cut into events of text that
/// begin with "DM:number:", and the changes of the tempo are events of MIDI.
/// </summary>
public static class VsqReader
{
    /// <summary>In bytes. A song of a few minutes has some hundred kilobytes.</summary>
    public const int MaxSize = 16 * 1024 * 1024;

    /// <summary>Events in all voices together: hours of singing. A file that names one note again and again would take any memory.</summary>
    private const int MaxEvents = 100_000;

    /// <summary>Of "ID#0001" and "h#0001".</summary>
    private const int MaxIdLength = 32;

    /// <summary>10 million frames of MMD, as in a motion.</summary>
    private const double MaxSeconds = 10_000_000 / 30.0;

    /// <summary>Microseconds for a quarter until the file says another tempo, as in every MIDI file.</summary>
    private const int UsualTempo = 500_000;

    private const byte TextEvent = 0x01, NameEvent = 0x03, EndEvent = 0x2F, TempoEvent = 0x51;

    /// <exception cref="FormatException">This is not a song of VOCALOID2, or it is damaged.</exception>
    public static ImmutableArray<VsqTrack> Read(Stream stream) => new Parser(stream).Read();

    /// <summary>A part of the text in brackets, with those of its lines that are used.</summary>
    private sealed class Block
    {
        public string? Name, Type, Length, LyricHandle, Lyric;

        /// <summary>Taken out of <see cref="Lyric"/> once, however many notes use it.</summary>
        public (string Lyric, string Phonetic)? Sung;
    }

    /// <summary>A track of MIDI: its name, and the text of a voice, joined as bytes because a letter may be cut in two.</summary>
    private sealed class MidiTrack
    {
        public string Name = "";
        public MemoryStream? Text;
    }

    private sealed class Parser(Stream stream)
    {
        private readonly ByteReader _r = new(stream, "VSQ", MaxSize);
        private readonly List<(long Tick, int Microseconds)> _tempos = [];
        private int _division;
        private int _events;

        /// <summary>Where each tempo begins, how long its quarters are, and the seconds up to there.</summary>
        private (long Tick, int Microseconds, double Seconds)[] _times = [];

        public ImmutableArray<VsqTrack> Read()
        {
            var tracks = Midi();
            Times();
            var voices = ImmutableArray.CreateBuilder<VsqTrack>();
            for (var i = 0; i < tracks.Count; i++)
            {
                if (tracks[i].Text is { } text)
                {
                    _r.Section($"{i + 1}本目の道の歌");
                    voices.Add(Voice(tracks[i].Name, Cp932.Encoding.GetString(text.GetBuffer(), 0, (int)text.Length)));
                }
            }

            return voices.Count > 0 ? voices.ToImmutable() : throw new FormatException("VSQ: このファイルには、VOCALOID2の歌がありません。");
        }

        private List<MidiTrack> Midi()
        {
            if (_r.Remaining < 14 || !_r.Bytes(4).SequenceEqual("MThd"u8))
            {
                throw new FormatException("VSQ: VSQファイルではありません。");
            }

            var length = U32();
            if (length < 6 || length > _r.Remaining)
            {
                throw _r.Error("長さが正しくありません");
            }

            var next = _r.Position + (int)length;
            _r.Bytes(2);
            var count = BinaryPrimitives.ReadUInt16BigEndian(_r.Bytes(2));
            _division = BinaryPrimitives.ReadUInt16BigEndian(_r.Bytes(2));
            if (_division is 0 or >= 0x8000)
            {
                throw _r.Error("時間の刻み方に対応していません");
            }

            _r.Position = next;
            var tracks = new List<MidiTrack>();
            _r.Section("道");
            while (tracks.Count < count)
            {
                _r.Item = tracks.Count;
                var isTrack = _r.Bytes(4).SequenceEqual("MTrk"u8);
                var size = U32();
                if (size > _r.Remaining)
                {
                    throw _r.Error("データが途中で終わっています");
                }

                // Chunks of other kinds are passed over, as MIDI asks.
                var end = _r.Position + (int)size;
                if (isTrack)
                {
                    tracks.Add(Track(end));
                }

                _r.Position = end;
            }

            return tracks;
        }

        private MidiTrack Track(int end)
        {
            var track = new MidiTrack();
            var tick = 0L;
            var running = 0;
            while (_r.Position < end)
            {
                tick += Number(end);
                var status = (int)Byte(end);
                switch (status)
                {
                    case 0xFF:
                        var kind = Byte(end);
                        var data = Data(end, Number(end));
                        if (kind == EndEvent)
                        {
                            return track;
                        }

                        Meta(track, tick, kind, data);
                        break;
                    case 0xF0 or 0xF7:
                        Data(end, Number(end));
                        break;
                    case > 0xF0:
                        throw _r.Error("知らない種類の命令があります");
                    default:
                        // A message of a channel. Without a status of its own it has that of the one before.
                        var read = 0;
                        if (status >= 0x80)
                        {
                            running = status;
                        }
                        else if (running != 0)
                        {
                            read = 1;
                        }
                        else
                        {
                            throw _r.Error("命令の種類がありません");
                        }

                        Data(end, (running & 0xF0) is 0xC0 or 0xD0 ? 1 - read : 2 - read);
                        break;
                }
            }

            return track;
        }

        private void Meta(MidiTrack track, long tick, byte kind, ReadOnlySpan<byte> data)
        {
            if (kind == NameEvent && track.Name.Length == 0)
            {
                track.Name = Cp932.CutString(data);
            }
            else if (kind == TempoEvent)
            {
                var microseconds = data.Length == 3 ? (data[0] << 16) | (data[1] << 8) | data[2] : 0;
                _tempos.Add((tick, microseconds > 0 ? microseconds : throw _r.Error("速さが正しくありません")));
            }
            else if (kind == TextEvent && data.StartsWith("DM:"u8))
            {
                var colon = data[3..].IndexOf((byte)':');
                if (colon >= 0)
                {
                    (track.Text ??= new MemoryStream()).Write(data[(3 + colon + 1)..]);
                }
            }
        }

        private void Times()
        {
            // Of two at the same place the one that stands later in the file counts: the order of equal ones stays.
            var (tick, microseconds, seconds) = (0L, UsualTempo, 0.0);
            var times = new List<(long, int, double)> { (tick, microseconds, seconds) };
            foreach (var tempo in _tempos.OrderBy(t => t.Tick))
            {
                seconds += Span(tempo.Tick - tick, microseconds);
                (tick, microseconds) = tempo;
                times.Add((tick, microseconds, seconds));
            }

            _times = [.. times];
        }

        private double Span(long ticks, int microseconds) => (double)ticks * microseconds / _division / 1e6;

        private double Seconds(long tick)
        {
            // The last tempo that begins here or before.
            var (low, high) = (0, _times.Length - 1);
            while (low < high)
            {
                var middle = (low + high + 1) / 2;
                (low, high) = _times[middle].Tick <= tick ? (middle, high) : (low, middle - 1);
            }

            var time = _times[low];
            return time.Seconds + Span(tick - time.Tick, time.Microseconds);
        }

        private VsqTrack Voice(string name, string text)
        {
            var blocks = new Dictionary<string, Block>(StringComparer.Ordinal);
            var events = new List<(long Tick, string Id)>();
            Block? block = null;
            var isEventList = false;
            foreach (var line in text.AsSpan().EnumerateLines())
            {
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    var title = line[1..^1];
                    isEventList = title.SequenceEqual("EventList");
                    block = null;

                    // The others, as the long lists of curves, are not needed.
                    if (title.SequenceEqual("Common") || title.StartsWith("ID#") || title.StartsWith("h#"))
                    {
                        var key = title.ToString();
                        if (!blocks.TryGetValue(key, out block))
                        {
                            if (blocks.Count > 2 * MaxEvents)
                            {
                                // The number is that of a note, which has nothing to do with it.
                                _r.Item = -1;
                                throw _r.Error("音の中身を書いた節が多すぎます");
                            }

                            blocks.Add(key, block = new Block());
                        }
                    }

                    continue;
                }

                var equals = line.IndexOf('=');
                if (equals < 0)
                {
                    continue;
                }

                var left = line[..equals];
                var right = line[(equals + 1)..];
                if (isEventList)
                {
                    Events(events, left, right);
                }
                else if (block is not null)
                {
                    switch (left)
                    {
                        case "Name": block.Name = right.ToString(); break;
                        case "Type": block.Type = right.ToString(); break;
                        case "Length": block.Length = right.ToString(); break;
                        case "LyricHandle": block.LyricHandle = right.ToString(); break;
                        case "L0": (block.Lyric, block.Sung) = (right.ToString(), null); break;
                    }
                }
            }

            var notes = new List<VsqNote>();
            for (var i = 0; i < events.Count; i++)
            {
                _r.Item = i;
                var (tick, id) = events[i];
                var found = Find(blocks, id);
                if ((found.Type ?? throw _r.Error("種類がありません")) != "Anote")
                {
                    continue;
                }

                var end = Seconds(tick + Whole(found.Length));
                if (end > MaxSeconds)
                {
                    throw _r.Error("時刻が大きすぎます");
                }

                var (lyric, phonetic) = Sung(Find(blocks, found.LyricHandle ?? throw _r.Error("歌詞がありません")));
                notes.Add(new VsqNote(Seconds(tick), end, lyric, phonetic));
            }

            var common = blocks.GetValueOrDefault("Common");
            return new VsqTrack(string.IsNullOrWhiteSpace(common?.Name) ? name : common.Name, [.. notes.OrderBy(n => n.Start)]);
        }

        /// <summary>A line of the list: a tick and what begins there, or the end.</summary>
        private void Events(List<(long Tick, string Id)> events, ReadOnlySpan<char> left, ReadOnlySpan<char> right)
        {
            _r.Item = events.Count;
            var tick = Whole(left.ToString());
            if (right.SequenceEqual("EOS"))
            {
                return;
            }

            foreach (var id in right.Split(','))
            {
                if (++_events > MaxEvents)
                {
                    throw _r.Error("音が多すぎます");
                }

                events.Add((tick, right[id].ToString()));
            }
        }

        // Both are looked at for every note: a long text in one block that many notes use would cost its length each time.
        private long Whole(string? text) =>
            text is { Length: <= 10 } && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw _r.Error("数が正しくありません");

        private Block Find(Dictionary<string, Block> blocks, string id) =>
            (id.Length <= MaxIdLength ? blocks.GetValueOrDefault(id) : null) ?? throw _r.Error("音の中身がありません");

        /// <summary>From L0="lyric","signs",and more numbers.</summary>
        private (string Lyric, string Phonetic) Sung(Block handle)
        {
            if (handle.Sung is { } sung)
            {
                return sung;
            }

            var line = handle.Lyric ?? "";
            var between = line.StartsWith('"') ? line.IndexOf("\",\"", 1, StringComparison.Ordinal) : -1;
            var end = between < 0 ? -1 : line.IndexOf('"', between + 3);
            if (end < 0)
            {
                throw _r.Error("歌詞が正しくありません");
            }

            return (handle.Sung = (line[1..between], line[(between + 3)..end])).Value;
        }

        private uint U32() => BinaryPrimitives.ReadUInt32BigEndian(_r.Bytes(4));

        private byte Byte(int end) => Data(end, 1)[0];

        /// <summary>Bytes of an event, which ends within its track.</summary>
        private ReadOnlySpan<byte> Data(int end, int count) =>
            count <= end - _r.Position ? _r.Bytes(count) : throw _r.Error("データが途中で終わっています");

        /// <summary>A number of MIDI: seven bits in each byte, the highest first, and all but the last have the eighth; four bytes at most.</summary>
        private int Number(int end)
        {
            var value = 0;
            for (var i = 0; i < 4; i++)
            {
                var b = Byte(end);
                value = (value << 7) | (b & 0x7F);
                if (b < 0x80)
                {
                    return value;
                }
            }

            throw _r.Error("数が長すぎます");
        }
    }
}
