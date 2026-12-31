using System.Collections.Immutable;
using System.Diagnostics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.EditRuleTests;
using VsqNote = FacetStage.Formats.VsqNote;

namespace FacetStage.Tests;

/// <summary>Lips that follow a song, and eyes that blink: against the recordings lips and blink, where the whole project is compared, and what no recording asks for.</summary>
public sealed class LipSyncTests
{
    /// <summary>A sound that MMD leaves without a mouth, which is its fault: here it gets one (残りの働き.md, chapter 10).</summary>
    private const string Left = @"p\' i";

    private static readonly string[] Shapes = ["あ", "い", "う", "お"];

    /// <summary>The recordings, the project that each began with, and its song.</summary>
    private static readonly Dictionary<string, (string Before, string Song)> Songs = new()
    {
        ["vowels"] = ("before", "lip_vowels.vsq"),
        ["vowels_again"] = ("before", "lip_vowels.vsq"),
        ["pre2"] = ("before", "lip_pre2.vsq"),
        ["sounds"] = ("before", "lip_sounds.vsq"),
        ["lengths"] = ("before", "lip_lengths.vsq"),
        ["gaps"] = ("before", "lip_gaps.vsq"),
        ["dynamics"] = ("before", "lip_dynamics.vsq"),
        ["tracks"] = ("before", "lip_tracks.vsq"),
        ["from_100"] = ("before_2", "lip_vowels.vsq"),
        ["over_keys"] = ("before_3", "lip_vowels.vsq"),
        ["second_song"] = ("over_keys", "lip_tracks.vsq"),
        ["miku"] = ("before_6", "lip_vowels.vsq"),
    };

    public static TheoryData<string> SongNames => [.. Songs.Keys];

    /// <summary>All sounds of Japanese in the signs of VOCALOID2, below the mouth that they have.</summary>
    private static readonly Dictionary<Mouth, string> Sounds = new()
    {
        [Mouth.A] = @"a|k a|s a|t a|n a|h a|m a|j a|4 a|w a|g a|dz a|z a|d a|b a|p a|k' a|S a|tS a|J a|C a|m' a|4' a|g' a|dZ a|Z a|b' a|p' a|p\ a|ts a|N a|N' a",
        [Mouth.I] = @"i|k' i|S i|tS i|J i|C i|m' i|4' i|g' i|dZ i|Z i|b' i|p' i|p\' i|t' i|d' i|w i|s i|ts i|N' i",
        [Mouth.U] = @"M|k M|s M|ts M|n M|p\ M|m M|j M|4 M|g M|dz M|z M|b M|p M|k' M|S M|tS M|J M|C M|m' M|4' M|g' M|dZ M|b' M|p' M|t M|d M|t' M|d' M|p\' M",
        [Mouth.E] = @"e|k e|s e|t e|n e|h e|m e|4 e|g e|dz e|z e|d e|b e|p e|S e|tS e|dZ e|p\ e|w e|j e|ts e",
        [Mouth.O] = @"o|k o|s o|t o|n o|h o|m o|j o|4 o|g o|dz o|z o|d o|b o|p o|k' o|S o|tS o|J o|C o|m' o|4' o|g' o|dZ o|b' o|p' o|p\ o|w o|ts o",
        [Mouth.N] = @"n|m|N|N\|N'|J",
    };

    [Fact]
    public void Mouth_OfEveryJapaneseSound()
    {
        foreach (var (mouth, sounds) in Sounds)
        {
            Assert.All(sounds.Split('|'), sound => Assert.Equal((sound, mouth), (sound, LipSync.MouthOf(sound, "ら") ?? throw new InvalidOperationException(sound))));
        }

        // What is written does not count, as in MMD. Breath and silence have no mouth, and neither has a sound that is not Japanese.
        Assert.Equal((Mouth.I, Mouth.A), (LipSync.MouthOf("i", "あ"), LipSync.MouthOf("a", "い")));
        Assert.All(["", " ", "-", "Sil", "br1", "br5", "k", "@", "V", "aI", "A", "あ"], sound => Assert.Null(LipSync.MouthOf(sound, "あ")));

        // One note can have several sounds.
        Assert.Equal((Mouth.A, Mouth.O, Mouth.I), (LipSync.MouthOf(@"s a N\", "さん"), LipSync.MouthOf("k o -", "こー"), LipSync.MouthOf(" k  a i ", "かい")));
        Assert.All(LipSongs.All.Single(s => s.File == "lip_sounds.vsq").Song.Tracks[0], note =>
            Assert.True(LipSync.MouthOf(note.Phonetic, note.Lyric) is not null || note.Phonetic is "-" or "Sil" or "br1", note.Phonetic));
    }

    /// <summary>Every key, the values that the panels show, what is selected, and where one is afterwards.</summary>
    [Theory]
    [MemberData(nameof(SongNames))]
    public void Lips_MatchMmd(string name)
    {
        var recording = RestRecordings.Get("lips");
        var (from, song) = Songs[name];
        var track = Read(song);
        if (name == "sounds")
        {
            Assert.Single(track.Notes, note => note.Phonetic == Left);
            track = track with { Notes = track.Notes.RemoveAll(note => note.Phonetic == Left) };
        }

        var before = Opened(recording.Project(from));
        var (after, missing) = LipSync.Apply(before, 0, track, 0);

        Assert.Empty(missing);
        SameAsMmd(recording.Project(name), after, name);
        IsWhole(after, name);
    }

    /// <summary>
    /// MMD counts the second change of the tempo and those behind it from a wrong place. With its rule the keys are those that it has made, and with the times that the file means they are where the
    /// notes are.
    /// </summary>
    [Fact]
    public void Lips_MatchMmd_ButForTheTempo()
    {
        var recording = RestRecordings.Get("lips");
        var before = Opened(recording.Project("before"));
        var song = LipSongs.All.Single(s => s.File == "lip_tempo.vsq").Song;

        // Each place is added to the one before, though it is counted from the beginning already.
        var tick = 0;
        var wrong = song with { Tempos = [.. song.Tempos.Select(t => (tick += t.Tick, t.Tempo))] };
        SameAsMmd(recording.Project("tempo"), LipSync.Apply(before, 0, Read(wrong.Write()), 0).Document, "tempo");

        // From the list of the songs, 60 frames for the measure before it, without what is behind the point: 75, 90 | 135, 165 | 195, 232.5 | 247.5, 255 | 262.5, 289.51 | 316.51, 371.14 | 391.72, 412.29.
        var after = LipSync.Apply(before, 0, Read("lip_tempo.vsq"), 0).Document;
        Assert.Equal(
        [
            (0, 0), (73, 0), (75, 0.7f), (88, 0.7f), (90, 0), (245, 0), (247, 0.5f), (253, 0.5f), (255, 0), (314, 0), (316, 0.7f), (369, 0.7f), (371, 0),
        ], KeysOf(after, "あ"));
        Assert.Equal([(0, 0), (133, 0), (135, 0.6f), (163, 0.6f), (165, 0), (245, 0), (247, 0.3f), (253, 0.3f), (255, 0), (389, 0), (391, 0.6f), (410, 0.6f), (412, 0)], KeysOf(after, "い"));
        Assert.Equal([(0, 0), (193, 0), (195, 1), (230, 1), (232, 0)], KeysOf(after, "う"));
        Assert.Equal([(0, 0), (260, 0), (262, 1), (287, 1), (289, 0)], KeysOf(after, "お"));
        Assert.Equal(412, after.Settings.CurrentFrame);
    }

    [Fact]
    public void Lips_ForgottenSound_HasItsMouth()
    {
        var before = RestRecordings.Get("lips").Project("before");
        var track = Read("lip_sounds.vsq");
        var note = track.Notes.Single(n => n.Phonetic == Left);
        var start = (int)Math.Round(note.Start * 30);

        var keys = KeysOf(LipSync.Apply(before, 0, track, 0).Document, "い");

        Assert.Equal([(start - 2, 0), (start, 0.6f), (start + 10, 0.6f), (start + 12, 0)], keys.Where(k => k.Frame >= start - 2 && k.Frame <= start + 12));
    }

    /// <summary>MMD refuses such a model as a whole. Here it gets what it has expressions for.</summary>
    [Fact]
    public void Lips_MissingMorphs_AreNamed()
    {
        var recording = RestRecordings.Get("lips");
        var before = Opened(recording.Project("before_4"));
        var (after, missing) = LipSync.Apply(before, 0, Read("lip_vowels.vsq"), 0);

        Assert.Equal(["う", "お"], missing);
        foreach (var shape in new[] { "あ", "い" })
        {
            Assert.Equal(KeysOf(recording.Project("vowels"), shape), KeysOf(after, shape));
        }

        Assert.Equal(before.Models[0].Morphs[2].AsEnumerable(), after.Models[0].Morphs[2]);
        IsWhole(after);

        // One that the song does not need is not missed; え needs two and gets the one that is there.
        Assert.Empty(LipSync.Apply(before, 0, Song(("e", 1, 2)), 0).Missing);
        var one = LipSync.Apply(WithMorphs("い"), 1, Song(("e", 1, 2), ("a", 3, 4)), 0);
        Assert.Equal(["あ"], one.Missing);
        Assert.Equal([(0, 0), (28, 0), (30, 0.3f), (58, 0.3f), (60, 0)], KeysOf(one.Document, "い", 1));
    }

    [Fact]
    public void Lips_NoMorph_KeepsTheProject()
    {
        var before = RestRecordings.Get("lips").Project("before_5");
        var (after, missing) = LipSync.Apply(before, 0, Read("lip_vowels.vsq"), 0);
        Assert.Same(before, after);
        Assert.Equal(Shapes, missing);

        // A song in which nobody opens the mouth, and one that has no note at all.
        var doll = WithMorphs(Shapes);
        foreach (var song in new[] { Song(("n", 1, 2), ("br1", 3, 4)), Song() })
        {
            Assert.Equal((doll, 0), (LipSync.Apply(doll, 1, song, 0) is var none ? none.Document : null, none.Missing.Length));
        }
    }

    [Fact]
    public void Lips_BeginAnywhere()
    {
        var doll = WithMorphs(Shapes);

        // No key comes before the first frame. One on it takes the place of the first key, which stays when nothing comes there.
        Assert.Equal([(0, 0.7f), (28, 0.7f), (30, 0)], Of(Song(("a", 0, 1)), 0));
        Assert.Equal([(0, 0), (1, 0.7f), (28, 0.7f), (30, 0)], Of(Song(("a", 1 / 30.0 + 1e-6, 1)), 0));
        Assert.Equal([(0, 0), (98, 0), (100, 0.7f), (128, 0.7f), (130, 0)], Of(Song(("a", 0, 1)), 100));
        Assert.Equal([(0, 0)], Of(Song(("a", 0, 1)), -100));

        // Without a length what is set later counts, as MMD has it with short notes.
        Assert.Equal([(0, 0), (28, 0.7f), (30, 0)], Of(Song(("a", 1, 1)), 0));

        // Too far behind nothing changes.
        Assert.Contains("600,000", Assert.Throws<EditException>(() => LipSync.Apply(doll, 1, Song(("a", 0, 1)), KeyEdits.LastFrame)).Message);
        IsWhole(LipSync.Apply(doll, 1, Song(("a", 0, 1)), KeyEdits.LastFrame - 30).Document);

        (int, float)[] Of(VsqTrack song, int first) => KeysOf(LipSync.Apply(doll, 1, song, first).Document, "あ", 1);
    }

    [Theory]
    [InlineData("shift_plus", 10)]
    [InlineData("shift_minus", -10)]
    [InlineData("shift_far", -1000)]
    [InlineData("shift_huge", 100_000)]
    public void Shift_MatchesMmd(string name, int frames)
    {
        var recording = RestRecordings.Get("lips");
        var after = LipSync.Shift(Opened(recording.Project("before_7")), 0, frames);
        SameAsMmd(recording.Project(name), after, name);
        IsWhole(after, name);
    }

    /// <summary>What comes before the first frame is gone. ASSUMED: what comes just there takes the place of the first key, as when frames are removed.</summary>
    [Fact]
    public void Shift_BeforeZero()
    {
        var before = RestRecordings.Get("lips").Project("before_7");
        Assert.Equal([0, 30, 33, 45, 48], KeysOf(before, "あ").Select(k => k.Frame));
        var weights = KeysOf(before, "あ").Select(k => k.Weight).ToArray();

        Assert.Equal([(0, weights[2]), (12, weights[3]), (15, weights[4])], KeysOf(LipSync.Shift(before, 0, -33), "あ"));
        Assert.Equal([(0, weights[0]), (11, weights[3]), (14, weights[4])], KeysOf(LipSync.Shift(before, 0, -34), "あ"));
        Assert.Equal(KeysOf(before, "まばたき"), KeysOf(LipSync.Shift(before, 0, -33), "まばたき"));
        IsWhole(LipSync.Shift(before, 0, -33));

        Assert.Same(before, LipSync.Shift(before, 0, 0));
        var gone = LipSync.Shift(before, 0, int.MinValue);
        Assert.Equal([(0, weights[0])], KeysOf(gone, "あ"));
        Assert.Same(gone, LipSync.Shift(gone, 0, 10));
        Assert.Contains("600,000", Assert.Throws<EditException>(() => LipSync.Shift(before, 0, KeyEdits.LastFrame)).Message);
        Assert.Throws<EditException>(() => LipSync.Shift(before, 0, int.MaxValue));
        var last = KeysOf(before, "ん")[^1].Frame;
        IsWhole(LipSync.Shift(before, 0, KeyEdits.LastFrame - last));
    }

    [Fact]
    public void Lips_IsOneUndo()
    {
        var recording = RestRecordings.Get("lips");
        var start = recording.Project("before_3");
        var session = new EditSession(start);
        foreach (var edit in new Func<PmmDocument, PmmDocument>[]
        {
            d => LipSync.Apply(d, 0, Read("lip_vowels.vsq"), 0).Document, d => LipSync.Shift(d, 0, 10), d => Blink.Apply(d, 0, new BlinkOptions(0, 3000, 1)),
        })
        {
            var before = session.Document;
            session.Do("口", edit);
            var after = session.Document;
            Assert.NotSame(before, after);
            Assert.True(session.Undo());
            Assert.Same(before, session.Document);
            Assert.True(session.Redo());
            Assert.Same(after, session.Document);
        }

        // The same song a second time changes nothing, so there is nothing to be taken back.
        var again = LipSync.Apply(start, 0, Read("lip_vowels.vsq"), 0).Document;
        Assert.Same(again, LipSync.Apply(again, 0, Read("lip_vowels.vsq"), 0).Document);
        while (session.Undo())
        {
        }

        Assert.Same(start, session.Document);
    }

    /// <summary>Hours of singing. The window waits for it.</summary>
    [Fact]
    public void Lips_OfALongSong_AreQuick()
    {
        var doll = WithMorphs(Shapes);
        string[] sounds = ["a", "i", "M", "e", "o"];
        var song = new VsqTrack("", [.. Enumerable.Range(0, 20_000).Select(i => new VsqNote(1 + (i * 0.3), 1.2 + (i * 0.3), "", sounds[i % 5]))]);
        LipSync.Apply(doll, 1, Song(("a", 1, 2)), 0);
        var watch = Stopwatch.StartNew();
        var after = LipSync.Apply(doll, 1, song, 0).Document;
        var set = watch.Elapsed;
        LipSync.Shift(after, 1, 5);
        TestContext.Current.TestOutputHelper!.WriteLine($"{set.TotalMilliseconds:F0} ms, {(watch.Elapsed - set).TotalMilliseconds:F0} ms");
        Assert.Equal(1 + (2 * 4 * 4000), after.Models[1].Morphs[0].Length);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
        IsWhole(after);
    }

    /// <summary>The beginnings of the recordings, all of whose keys are those of a whole blink, and what those of now, selection and keys of before become.</summary>
    [Theory]
    [InlineData("blink", "before")]
    [InlineData("blink_again", "before")]
    [InlineData("blink_over_keys", "before_2")]
    [InlineData("blink_from_100", "before_4")]
    public void Blink_HasTheKeysOfMmd(string name, string from)
    {
        var recording = RestRecordings.Get("blink");
        var before = Opened(recording.Project(from));
        var after = Blink.Put(before, 0, StartsIn(recording.Project(name)));
        SameAsMmd(recording.Project(name), after, name);
        IsWhole(after, name);
    }

    /// <summary>All expressions were selected between the two, for a file. Where the second blinks begin cannot be told from the keys in every case, so only the selection is compared.</summary>
    [Fact]
    public void Blink_LeavesTheSelection()
    {
        var recording = RestRecordings.Get("blink");
        Assert.All(KeysIn(recording.Project("blink_twice")), key => Assert.True(key.IsSelected));
        var before = KeyRanges.SelectAll(recording.Project("blink_again"), track => track.Kind == TrackKind.Morph);
        Assert.All(KeysIn(Blink.Apply(before, 0, new(0, 18000, 1))), key => Assert.True(key.IsSelected));

        // Without that just the new ones are.
        var options = new BlinkOptions(0, 50, 1);
        Assert.Equal(Blink.Starts(options).SelectMany(s => Shape.Select(p => s + p.Frame)), KeysIn(Blink.Apply(KeySelection.None(before), 0, options)).Where(key => key.IsSelected).Select(key => key.Frame));

        static ImmutableArray<PmmMorphKey> KeysIn(PmmDocument document) => document.Models[0].Morphs[document.Models[0].MorphNames.Index().Single(m => m.Item.Text == "まばたき").Index];
    }

    [Fact]
    public void Blink_LooksLikeMmd()
    {
        var recording = RestRecordings.Get("blink");
        var theirs = new[] { ("blink", 0), ("blink_again", 0), ("blink_over_keys", 0), ("blink_from_100", 100) }.Select(r => (Starts: StartsIn(recording.Project(r.Item1)), First: r.Item2)).ToArray();
        Assert.Equal([150, 149, 148, 144], theirs.Select(r => r.Starts.Length));
        Assert.All(theirs, r => Assert.InRange(r.Starts[^1], 18000, 18000 + 228));

        // From the project, so that nothing stands between them and what the user gets.
        var before = Opened(recording.Project("before"));
        var ours = Enumerable.Range(1, 200).Select(seed => (Starts: StartsIn(Blink.Apply(before, 0, new BlinkOptions(100, 18000, seed))), First: 100)).ToArray();
        Assert.All(ours, r => Assert.True(r.Starts[0] >= 107 && r.Starts[^1] is >= 18000 and < 18000 + 230));
        Assert.All(ours.Index(), r => Assert.Equal(Blink.Starts(new BlinkOptions(100, 18000, r.Index + 1)).AsEnumerable(), r.Item.Starts));
        Assert.True(ours.Select(r => string.Join(',', r.Starts)).Distinct().Count() == 200);

        var (its, own) = (Intervals(theirs), Intervals(ours));
        string say = $"MMD {Describe(its)}, FacetStage {Describe(own)}";
        TestContext.Current.TestOutputHelper!.WriteLine(say);
        Close(its.Average(), own.Average());
        Close(Spread(its), Spread(own));
        Close(Usual(its).Average(), Usual(own).Average());
        Close(Spread(Usual(its)), Spread(Usual(own)));
        Close(Doubles(its), Doubles(own));
        Assert.Equal((7, 50, 229), (own.Min(), Usual(own).Min(), own.Max()));

        // Behind a double one come three that are none, of 50 at least; later ones are of 90 at least.
        foreach (var (starts, first) in ours.Concat(theirs))
        {
            var since = 3;
            foreach (var interval in Intervals([(starts, first)]))
            {
                Assert.True(interval == 7 ? since >= 3 : interval >= (since < 3 ? 50 : 90), $"{interval}, {since}");
                since = interval == 7 ? 0 : since + 1;
            }
        }

        void Close(double expected, double actual) => Assert.True(actual >= expected * 0.9 && actual <= expected * 1.1, $"{expected:F2} {actual:F2} {say}");
        static double[] Intervals((int[] Starts, int First)[] all) => [.. all.SelectMany(r => r.Starts.Zip([r.First, .. r.Starts], (start, last) => (double)(start - last)))];
        static double[] Usual(double[] all) => [.. all.Where(i => i > 7)];
        static double Spread(double[] all) => Math.Sqrt(all.Average(i => i * i) - Math.Pow(all.Average(), 2));
        static double Doubles(double[] all) => all.Count(i => i == 7) / (double)all.Length;
        static string Describe(double[] all) => $"{all.Length}: {all.Average():F1} ± {Spread(all):F1}, {Usual(all).Average():F1} ± {Spread(Usual(all)):F1}, {Doubles(all):P1}";
    }

    /// <summary>The number that chance begins with belongs to the edit.</summary>
    [Fact]
    public void Blink_RedoIsTheSame()
    {
        var before = RestRecordings.Get("blink").Project("before");
        var session = new EditSession(before);
        var options = new BlinkOptions(0, 18000, 7);
        session.Do("目", d => Blink.Apply(d, 0, options));
        var after = session.Document;
        session.Undo();
        session.Redo();
        Assert.Same(after, session.Document);
        Assert.Empty(PmmCompare.Differences(after, Blink.Apply(before, 0, options)));
        Assert.NotEmpty(PmmCompare.Differences(after, Blink.Apply(before, 0, options with { Seed = 8 })));

        // Twice: the keys of before stay, but for those on the same frame.
        var twice = Blink.Apply(after, 0, options with { Seed = 8 });
        Assert.Equal(FramesOf(after).Union(FramesOf(Blink.Apply(before, 0, options with { Seed = 8 }))).Order(), FramesOf(twice));
        IsWhole(twice);

        static IEnumerable<int> FramesOf(PmmDocument document) => KeysOf(document, "まばたき").Select(k => k.Frame);
    }

    [Fact]
    public void Blink_AtTheEdges()
    {
        var before = RestRecordings.Get("blink").Project("before");
        Assert.Equal(Blink.Starts(new(5, 900, 3)).AsEnumerable(), Blink.Starts(new(900, 5, 3)));
        Assert.Single(Blink.Starts(new(40, 40, 3)));

        // The last frame that there can be: the last blink ends before it.
        for (var seed = 0; seed < 20; seed++)
        {
            IsWhole(Blink.Apply(before, 0, new(KeyEdits.LastFrame - 500, KeyEdits.LastFrame, seed)));
            Assert.Same(before, Blink.Apply(before, 0, new(KeyEdits.LastFrame, KeyEdits.LastFrame, seed)));
        }

        Assert.Throws<EditException>(() => Blink.Apply(before, 0, new(-1, 10, 1)));
        Assert.Throws<EditException>(() => Blink.Apply(before, 0, new(0, KeyEdits.LastFrame + 1, 1)));

        var without = RestRecordings.Get("blink").Project("before_3");
        var refused = Assert.Throws<EditException>(() => Blink.Apply(without, 0, new(0, 100, 1))).Message;
        Assert.Contains("まばたき", refused);
        Assert.DoesNotContain("リップシンク", refused);
    }

    /// <summary>Where a whole blink begins. Every key that is no part of one is of those that were there before, on 50 and 200.</summary>
    private static int[] StartsIn(PmmDocument document)
    {
        var keys = KeysOf(document, "まばたき").ToDictionary(k => k.Frame, k => k.Weight);
        int[] starts = [.. keys.Keys.Where(s => s > 0 && Shape.All(p => keys.TryGetValue(s + p.Frame, out var weight) && weight == p.Weight)).Order()];
        Assert.Empty(keys.Keys.Except([0, 50, 200, .. starts.SelectMany(s => Shape.Select(p => s + p.Frame))]));
        return starts;
    }

    /// <summary>MMD writes another size of the picture behind the scene than our tool had there, though there is no such picture. How far the timeline goes is compared too.</summary>
    private static void SameAsMmd(PmmDocument expected, PmmDocument actual, string what)
    {
        Assert.Equal((4f, false, expected.Settings.TimelineState[1]), (expected.Settings.Picture.Size, expected.Settings.Picture.IsShown, actual.Settings.TimelineState[1]));
        Same(expected with { Settings = expected.Settings with { Picture = actual.Settings.Picture } }, actual, what);
    }

    private static readonly (int Frame, float Weight)[] Shape = [(0, 0), (2, 1), (3, 1), (6, 0)];

    private static (int Frame, float Weight)[] KeysOf(PmmDocument document, string morph, int place = 0)
    {
        var model = document.Models[place];
        return [.. model.Morphs[model.MorphNames.Index().Single(m => m.Item.Text == morph).Index].Select(k => (k.Frame, k.Weight))];
    }

    /// <summary>The first voice of a song of the recording.</summary>
    private static VsqTrack Read(string song) => Read(LipSongs.All.Single(s => s.File == song).Song.Write());

    private static VsqTrack Read(byte[] song) => VsqReader.Read(new MemoryStream(song))[0];

    private static VsqTrack Song(params (string Phonetic, double Start, double End)[] notes) => new("", [.. notes.Select(n => new VsqNote(n.Start, n.End, "ら", n.Phonetic))]);

    /// <summary>The second model of the small project has these expressions and no others.</summary>
    private static PmmDocument WithMorphs(params string[] names)
    {
        var data = new ModelData { Name = Doll.Name, Bones = Doll.Bones, IkOrder = Doll.IkOrder, RigidBodies = Doll.RigidBodies, Morphs = [.. names.Select(name => new Morph { Name = name, Panel = 3 })] };
        return ModelEdits.AddModel(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\人形.pmx", Doll), @"C:\口.pmx", data);
    }
}
