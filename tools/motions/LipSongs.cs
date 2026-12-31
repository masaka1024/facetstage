using static FacetStage.Motions.VsqSong;

namespace FacetStage.Motions;

/// <summary>The songs from which MMD moves the lips in the recording "lips". Each asks one thing.</summary>
internal static class LipSongs
{
    public static readonly (string File, VsqSong Song)[] All =
    [
        ("lip_vowels.vsq", Vowels(1)),
        ("lip_pre2.vsq", Vowels(2, (360, 15, "あ", "a"))),
        ("lip_sounds.vsq", Sounds()),
        ("lip_lengths.vsq", Lengths()),
        ("lip_gaps.vsq", Gaps()),
        ("lip_tempo.vsq", Tempo()),
        ("lip_dynamics.vsq", Dynamics()),
        ("lip_tracks.vsq", new([(0, 120)], [InFrames(1, (30, 20, "あ", "a"), (60, 20, "う", "M")), InFrames(1, (45, 20, "い", "i"), (75, 20, "お", "o"))])),
    ];

    /// <summary>Behind the last note of a song, in frames from its beginning.</summary>
    public static int End(string file)
    {
        var song = All.Single(s => s.File == file).Song;
        return (int)Math.Round((song.Tracks.SelectMany(t => t).Max(n => song.Seconds(n.Tick + n.Length)) - song.Seconds(song.PreMeasures * Measure)) * 30);
    }

    /// <summary>Six notes with rests between them, then the same without.</summary>
    /// <param name="more">So that two such songs are told apart even if MMD puts them on the same frames.</param>
    private static VsqSong Vowels(int preMeasures, params (int, int, string, string)[] more) => new([(0, 120)],
        [InFrames(preMeasures, [.. Six().Select((v, i) => (30 + (30 * i), 15, v.Lyric, v.Phonetic)), .. Six().Select((v, i) => (240 + (15 * i), 15, v.Lyric, v.Phonetic)), .. more])], preMeasures);

    private static (string Lyric, string Phonetic)[] Six() => [("あ", "a"), ("い", "i"), ("う", "M"), ("え", "e"), ("お", "o"), ("ん", "n")];

    /// <summary>Every sound once, each 12 frames long, one in every 30: from the frame a key belongs to, one knows its sound.</summary>
    private static VsqSong Sounds()
    {
        const string sounds = """
            あ a|い i|う M|え e|お o|か k a|き k' i|く k M|け k e|こ k o|さ s a|し S i|す s M|せ s e|そ s o|た t a|ち tS i|つ ts M|て t e|と t o
            |な n a|に J i|ぬ n M|ね n e|の n o|は h a|ひ C i|ふ p\ M|へ h e|ほ h o|ま m a|み m' i|む m M|め m e|も m o|や j a|ゆ j M|よ j o
            |ら 4 a|り 4' i|る 4 M|れ 4 e|ろ 4 o|わ w a|を o|ん n|ん m|ん N|ん N\
            |が g a|ぎ g' i|ぐ g M|げ g e|ご g o|ざ dz a|じ dZ i|ず dz M|ぜ dz e|ぞ dz o|だ d a|ぢ dZ i|づ dz M|で d e|ど d o
            |ば b a|び b' i|ぶ b M|べ b e|ぼ b o|ぱ p a|ぴ p' i|ぷ p M|ぺ p e|ぽ p o
            |きゃ k' a|きゅ k' M|きょ k' o|しゃ S a|しゅ S M|しょ S o|ちゃ tS a|ちゅ tS M|ちょ tS o|にゃ J a|にゅ J M|にょ J o|ひゃ C a|ひゅ C M|ひょ C o
            |みゃ m' a|みゅ m' M|みょ m' o|りゃ 4' a|りゅ 4' M|りょ 4' o|ぎゃ g' a|ぎゅ g' M|ぎょ g' o|じゃ dZ a|じゅ dZ M|じょ dZ o|びゃ b' a|びゅ b' M|びょ b' o|ぴゃ p' a|ぴゅ p' M|ぴょ p' o
            |ふぁ p\ a|ふぃ p\' i|ふぇ p\ e|ふぉ p\ o|てぃ t' i|とぅ t M|ー -|っ Sil|ア a|ラ 4 a|la 4 a|a a|あ i|い a|あー a|息 br1
            """;
        var all = sounds.ReplaceLineEndings("").Split('|').Select(s => s.Trim().Split(' ', 2));
        return new([(0, 120)], [InFrames(1, [.. all.Select((s, i) => (30 + (30 * i), 12, s[0], s[1]))])]);
    }

    /// <summary>Notes of 1 to 300 frames, always 30 frames of rest between them.</summary>
    private static VsqSong Lengths()
    {
        var notes = new List<(int, int, string, string)>();
        var at = 30;
        foreach (var length in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15, 20, 30, 60, 120, 300 })
        {
            notes.Add((at, length, "あ", "a"));
            at += length + 30;
        }

        return new([(0, 120)], [InFrames(1, [.. notes])]);
    }

    /// <summary>Two notes of 12 frames with 0 to 20 frames between them, 60 frames before the next two: first with another mouth, then with the same one, then from and to "ん".</summary>
    private static VsqSong Gaps()
    {
        var notes = new List<(int, int, string, string)>();
        var at = 30;
        foreach (var (first, second) in new[] { (("あ", "a"), ("い", "i")), (("あ", "a"), ("あ", "a")), (("あ", "a"), ("ん", "n")), (("ん", "n"), ("お", "o")) })
        {
            foreach (var gap in new[] { 0, 1, 2, 3, 4, 5, 6, 8, 10, 15, 20 })
            {
                notes.Add((at, 12, first.Item1, first.Item2));
                notes.Add((at + 12 + gap, 12, second.Item1, second.Item2));
                at += 24 + gap + 60;
            }
        }

        return new([(0, 120)], [InFrames(1, [.. notes])]);
    }

    /// <summary>The tempo changes in a rest, within a note, at the beginning of one, and to numbers that do not fit the frames.</summary>
    private static VsqSong Tempo()
    {
        const int begin = Measure;
        VsqNote Note(int quarters, int length, string lyric, string phonetic) => new(begin + (quarters * TicksPerQuarter), length * TicksPerQuarter, lyric, phonetic);
        return new(
            [(0, 120), (begin + (3 * TicksPerQuarter), 60), (begin + (7 * TicksPerQuarter), 240), (begin + (12 * TicksPerQuarter), 133.33), (begin + (17 * TicksPerQuarter), 87.5)],
            [[Note(1, 1, "あ", "a"), Note(4, 1, "い", "i"), Note(6, 2, "う", "M"), Note(10, 1, "え", "e"), Note(12, 2, "お", "o"), Note(16, 3, "あ", "a"), Note(20, 1, "い", "i")]]);
    }

    /// <summary>The strength of the notes, and a loudness that changes within the last ones.</summary>
    private static VsqSong Dynamics()
    {
        int[] strengths = [0, 1, 32, 64, 96, 127];
        VsqNote[] notes = [.. InFrames(1, [.. Enumerable.Range(0, strengths.Length + 2).Select(i => (30 + (60 * i), 30, "あ", "a"))])];
        for (var i = 0; i < strengths.Length; i++)
        {
            notes[i] = notes[i] with { Dynamics = strengths[i] };
        }

        return new([(0, 120)], [notes], Loudness: [(0, 64), (Of(1, 30 + (60 * 6) + 10), 20), (Of(1, 30 + (60 * 6) + 20), 120), (Of(1, 30 + (60 * 7)), 0)]);
    }

    /// <param name="notes">Frames from the beginning of the song at the tempo 120, and lengths.</param>
    private static VsqNote[] InFrames(int preMeasures, params (int Frame, int Frames, string Lyric, string Phonetic)[] notes) =>
        [.. notes.Select(n => new VsqNote(Of(preMeasures, n.Frame), n.Frames * TicksPerFrame, n.Lyric, n.Phonetic))];

    private static int Of(int preMeasures, int frame) => (preMeasures * Measure) + (frame * TicksPerFrame);
}
