using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace FacetStage.Motions;

/// <summary>A note as the editor of VOCALOID2 has it.</summary>
/// <param name="Tick">From the beginning of the file, so behind the measures that come before the song.</param>
/// <param name="Phonetic">The signs of the sounds, with spaces between them.</param>
/// <param name="Dynamics">From 0 to 127; 64 is usual.</param>
internal sealed record VsqNote(int Tick, int Length, string Lyric, string Phonetic, int Dynamics = 64);

/// <summary>A song without music or a voice, for asking MMD which mouth it makes of what: written by us, in the form of VOCALOID2 (.vsq).</summary>
/// <param name="Tempos">Tick and quarter notes in a minute; the first at 0.</param>
/// <param name="Tracks">The notes of each voice.</param>
/// <param name="PreMeasures">Measures of four quarters before the song.</param>
/// <param name="Loudness">Changes of the loudness within the notes, for all tracks: tick and 0 to 127.</param>
internal sealed record VsqSong((int Tick, double Tempo)[] Tempos, VsqNote[][] Tracks, int PreMeasures = 1, (int Tick, int Value)[]? Loudness = null)
{
    public const int TicksPerQuarter = 480, Measure = 4 * TicksPerQuarter;

    /// <summary>With the tempo 120, so that notes can begin and end exactly on frames.</summary>
    public const int TicksPerFrame = 32;

    /// <summary>The text events of a track hold this many bytes at most, with the "DM:0000:" in front.</summary>
    private const int EventSize = 127;

    private const byte TextEvent = 1, NameEvent = 3, EndEvent = 0x2F, TempoEvent = 0x51, MeasureEvent = 0x58;

    /// <summary>The tempo as the file has it: whole microseconds for a quarter.</summary>
    private static int Microseconds(double tempo) => (int)Math.Round(60_000_000 / tempo);

    /// <summary>From the beginning of the file.</summary>
    public double Seconds(int tick)
    {
        var seconds = 0.0;
        for (var i = 0; i < Tempos.Length && Tempos[i].Tick < tick; i++)
        {
            var end = i + 1 < Tempos.Length ? Math.Min(tick, Tempos[i + 1].Tick) : tick;
            seconds += (double)(end - Tempos[i].Tick) / TicksPerQuarter * Microseconds(Tempos[i].Tempo) / 1e6;
        }

        return seconds;
    }

    /// <summary>For the person who reads the recording: each note with its frames, counted from the beginning of the song.</summary>
    public string Describe()
    {
        var start = Seconds(PreMeasures * Measure);
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"前の小節 {PreMeasures}（{start * 30:0.##} フレーム）。速さ: {string.Join("、", Tempos.Select(t => $"{Frame(t.Tick)} から毎分 {t.Tempo:0.###}"))}\n"));
        foreach (var (number, track) in Tracks.Index())
        {
            text.Append(CultureInfo.InvariantCulture, $"道 {number + 1}\n");
            foreach (var note in track)
            {
                text.Append(CultureInfo.InvariantCulture, $"  {Frame(note.Tick)}～{Frame(note.Tick + note.Length)} 「{note.Lyric}」 {note.Phonetic}{(note.Dynamics == 64 ? "" : $" 強さ{note.Dynamics}")}\n");
            }
        }

        foreach (var (tick, value) in Loudness ?? [])
        {
            text.Append(CultureInfo.InvariantCulture, $"  {Frame(tick)} から音量 {value}\n");
        }

        return text.ToString();

        string Frame(int tick) => ((Seconds(tick) - start) * 30).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>A MIDI file: the first track has the tempo, every other one the notes of a voice as a text in pieces.</summary>
    public byte[] Write()
    {
        var end = Tracks.SelectMany(t => t).Max(n => n.Tick + n.Length) + Measure;
        var file = new List<byte>();
        file.AddRange("MThd"u8);
        file.AddRange([0, 0, 0, 6, 0, 1, 0, (byte)(Tracks.Length + 1), TicksPerQuarter >> 8, TicksPerQuarter & 0xFF]);
        file.AddRange(Track(
        [
            (0, NameEvent, Encoding.ASCII.GetBytes("Master Track")),
            (0, MeasureEvent, [4, 2, 24, 8]),
            .. Tempos.Select(t => (t.Tick, TempoEvent, new[] { (byte)(Microseconds(t.Tempo) >> 16), (byte)(Microseconds(t.Tempo) >> 8), (byte)Microseconds(t.Tempo) })),
        ], end));
        for (var i = 0; i < Tracks.Length; i++)
        {
            // Cut by bytes, also in the middle of a letter, as the editor does.
            var name = $"Voice{i + 1}";
            var pieces = PmmWriter.Bytes(Text(i, name, end)).Chunk(EventSize - 8).Select((piece, n) => (0, TextEvent, (byte[])[.. Encoding.ASCII.GetBytes($"DM:{n:0000}:"), .. piece]));
            file.AddRange(Track([(0, NameEvent, Encoding.ASCII.GetBytes(name)), .. pieces], end));
        }

        return [.. file];
    }

    private static byte[] Track((int Tick, byte Kind, byte[] Data)[] events, int end)
    {
        var bytes = new List<byte>();
        var tick = 0;
        foreach (var (at, kind, data) in events.Append((end, EndEvent, [])))
        {
            bytes.AddRange(Number(at - tick));
            bytes.AddRange([0xFF, kind]);
            bytes.AddRange(Number(data.Length));
            bytes.AddRange(data);
            tick = at;
        }

        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, bytes.Count);
        return [.. "MTrk"u8, .. size, .. bytes];
    }

    /// <summary>Seven bits in each byte, the highest first; all but the last have the eighth.</summary>
    private static byte[] Number(int value)
    {
        var bytes = new Stack<byte>([(byte)(value & 0x7F)]);
        for (value >>= 7; value > 0; value >>= 7)
        {
            bytes.Push((byte)((value & 0x7F) | 0x80));
        }

        return [.. bytes];
    }

    private string Text(int track, string name, int end)
    {
        var notes = Tracks[track];
        var text = new StringBuilder($"[Common]\nVersion=DSB301\nName={name}\nColor=179,181,123\nDynamicsMode=1\nPlayMode=1\n[Master]\nPreMeasure={PreMeasures}\n[Mixer]\nMasterFeder=0\nMasterPanpot=0\nMasterMute=0\nOutputMode=0\nTracks={Tracks.Length}\n");
        for (var i = 0; i < Tracks.Length; i++)
        {
            text.Append(CultureInfo.InvariantCulture, $"Feder{i}=0\nPanpot{i}=0\nMute{i}=0\nSolo{i}=0\n");
        }

        text.Append("[EventList]\n0=ID#0000\n");
        foreach (var (i, note) in notes.Index())
        {
            text.Append(CultureInfo.InvariantCulture, $"{note.Tick}=ID#{i + 1:0000}\n");
        }

        text.Append(CultureInfo.InvariantCulture, $"{end}=EOS\n[ID#0000]\nType=Singer\nIconHandle=h#0000\n");
        foreach (var (i, note) in notes.Index())
        {
            text.Append(CultureInfo.InvariantCulture, $"[ID#{i + 1:0000}]\nType=Anote\nLength={note.Length}\nNote#=60\nDynamics={note.Dynamics}\nPMBendDepth=8\nPMBendLength=0\nPMbPortamentoUse=0\nDEMdecGainRate=50\nDEMaccent=50\nLyricHandle=h#{i + 1:0000}\n");
        }

        text.Append("[h#0000]\nIconID=$07010000\nIDS=Voice\nOriginal=0\nCaption=\nLength=1\nLanguage=0\nProgram=0\n");
        foreach (var (i, note) in notes.Index())
        {
            var sounds = string.Concat(note.Phonetic.Split(' ').Select(s => s is "a" or "i" or "M" or "e" or "o" ? "0," : "64,"));
            text.Append(CultureInfo.InvariantCulture, $"[h#{i + 1:0000}]\nL0=\"{note.Lyric}\",\"{note.Phonetic}\",0.000000,{sounds}0\n");
        }

        text.Append("[PitchBendBPList]\n0=0\n[PitchBendSensBPList]\n0=2\n[DynamicsBPList]\n");
        foreach (var (tick, value) in Loudness ?? [(0, 64)])
        {
            text.Append(CultureInfo.InvariantCulture, $"{tick}={value}\n");
        }

        return text.ToString();
    }
}
