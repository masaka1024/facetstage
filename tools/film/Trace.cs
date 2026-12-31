using System.Diagnostics;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.WholeFilm;

/// <summary>
/// Writes a film as "export" does, and notes for each picture what it was at three places, to say of two films that are not the same where they parted: as it came back from the graphics card, as it went into
/// the file, and as it is read from there. Rarely one picture is another one, and then it is so from the first place on; <see cref="Repeat"/> shows it sooner.
/// </summary>
internal static class Trace
{
    /// <summary>Behind the lines of the pictures.</summary>
    private const string Whole = "file";

    /// <summary>Of a file, read at a time.</summary>
    private const int Piece = 1 << 20;

    /// <summary>Pictures drawn before those that are compared.</summary>
    private const int Rest = 30;

    /// <summary>So many different ones are kept.</summary>
    private const int MostPictures = 10;

    /// <param name="garbage">Fills new memory of the graphics card, see <see cref="Gpu.Garbage"/>; null as usual.</param>
    /// <returns>False when a picture has changed on its way.</returns>
    public static bool Write(Project project, int first, int last, string film, string notes, int? garbage)
    {
        var plan = FilmPlan.Of(project) with { First = first, Last = last };
        var (taken, given) = (new List<string>(plan.Count), new List<string>(plan.Count));
        var exporter = new FilmExporter { Taken = picture => taken.Add(Fingerprint.OfPicture(picture, plan.Width, isUpsideDown: false)) };
        var open = plan.OpenAvi(project, null);
        using (var gpu = Gpu.Create(debug: false))
        {
            if (garbage is { } seed)
            {
                gpu.Garbage = new Random(seed).NextSingle;
            }

            var watch = Stopwatch.StartNew();
            var result = exporter.Run(gpu, project, PlayOptions.Usual, plan, path => new Watched(open(path), picture => given.Add(Fingerprint.OfPicture(picture, plan.Width, isUpsideDown: false))), film, _ => { }, CancellationToken.None);
            foreach (var warning in result.Warnings)
            {
                Console.WriteLine($"警告: {warning}");
            }

            if (result.End != FilmEnd.Done)
            {
                throw new IOException(result.Error);
            }

            Console.WriteLine($"{result.Pictures}枚、{watch.Elapsed.TotalSeconds:F1}秒（{gpu.AdapterName}）{(garbage is null ? "" : $"、でたらめな値 {garbage}")}");
        }

        var lines = new List<string>();
        var ways = new List<string>();
        using (var reader = AviReader.Open(File.OpenRead(film)))
        {
            Assert.Equal((plan.Count, plan.Count, plan.Count), (taken.Count, given.Count, reader.Count));
            for (var i = 0; i < reader.Count; i++)
            {
                var read = Read(i);
                lines.Add($"{first + i} {taken[i]} {given[i]} {read}");
                if (taken[i] != given[i] || given[i] != read)
                {
                    // Once more, as the file can be right and only the reading wrong.
                    ways.Add($"フレーム {first + i}: 読み戻し {taken[i]}、書く前 {given[i]}、ファイル {read}、もう一度読むと {Read(i)}");
                }
            }

            string Read(int picture) => Fingerprint.OfPicture(reader.Read(picture), plan.Width, isUpsideDown: true);
        }

        lines.Add($"{Whole} {OfFile(film)}");
        File.WriteAllLines(notes, lines);
        ways.ForEach(Console.WriteLine);
        Console.WriteLine($"3か所のハッシュ: {(ways.Count == 0 ? "どの絵も途中で変わっていない" : $"{ways.Count}枚が途中で変わった")}。{lines[^1]}");
        return ways.Count == 0;
    }

    /// <summary>
    /// Draws one frame again and again. All pictures have to be the same, as nothing changes and each is read back before the next is drawn. In frame 3255 of the whole work about one of 500
    /// is not (AMD Radeon AI PRO R9700): two pixels at the edge of Alicia have no depth, and the sky behind goes over them. Whether her colour was written there is
    /// not known.
    /// </summary>
    /// <param name="card">A part of the name of the graphics card; null for the fastest.</param>
    /// <returns>Whether all were the same.</returns>
    public static bool Repeat(Project project, int frame, double seconds, string folder, string? card)
    {
        using var gpu = card is null ? Gpu.Create(debug: false) : Gpu.Create(false, () => GpuDevice.Hardware().Where(one => one.Name.Contains(card, StringComparison.OrdinalIgnoreCase)));
        using var renderer = new FrameRenderer(gpu) { KeepsLog = false };
        var player = new ProjectPlayer(project) { PerSecond = 30, ShowsAxes = true };
        var state = player.Evaluate(0, true);
        for (var i = 1; i <= frame; i++)
        {
            state = player.Evaluate(i, true);
        }

        // What effects keep from one picture to the next comes to rest first.
        for (var i = 0; i < Rest; i++)
        {
            renderer.Render(state);
        }

        var seen = new Dictionary<string, int>();
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < seconds;)
        {
            var target = renderer.Render(state);
            var bytes = gpu.ReadBack(target);
            var print = Fingerprint.OfPicture(bytes, target.Width, isUpsideDown: false);
            if (!seen.TryAdd(print, 1))
            {
                seen[print]++;
            }
            else if (seen.Count <= MostPictures)
            {
                Directory.CreateDirectory(folder);
                PngWriter.Save(Path.Combine(folder, $"repeat_{seen.Count}.png"), new Image(target.Width, target.Height, Rgba(bytes)));
            }
        }

        var all = seen.Values.Sum();
        Console.WriteLine($"フレーム {frame} を {all} 回描いた（{gpu.AdapterName}）: {(seen.Count == 1 ? "全部同じ" : $"{all - seen.Values.Max()} 回が違い、絵は {seen.Count} 通り。初めの {MostPictures} 通りまでを repeat_*.png に置いた")}");
        return seen.Count == 1;
    }

    private static byte[] Rgba(byte[] bgra)
    {
        var rgba = (byte[])bgra.Clone();
        for (var i = 0; i < rgba.Length; i += 4)
        {
            (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        }

        return rgba;
    }

    /// <summary>Says which pictures of two films are others, and at which place first.</summary>
    /// <returns>Whether all is the same.</returns>
    public static bool Same(string reference, string notes)
    {
        var (before, now) = (File.ReadAllLines(reference), File.ReadAllLines(notes));
        Assert.Equal(before.Length, now.Length);
        var parted = before.Zip(now).Where(pair => pair.First != pair.Second).Select(pair => (Before: pair.First.Split(' '), Now: pair.Second.Split(' '))).ToList();
        foreach (var (old, other) in parted)
        {
            Assert.Equal(old[0], other[0]);
            var place = old[0] == Whole ? "ファイル全体" : old[1] != other[1] ? "読み戻しの直後から" : old[2] != other[2] ? "書く前から" : "ファイルを読んだ時だけ";
            Console.WriteLine($"{old[0]}: 違う（{place}）");
        }

        Console.WriteLine(parted.Count == 0 ? "1枚も違わず、ファイル全体も同じ" : $"違う行 {parted.Count} 個");
        return parted.Count == 0;
    }

    private static string OfFile(string path)
    {
        using var file = File.OpenRead(path);
        var (all, piece) = (new Fingerprint(), new byte[Piece]);
        while (file.ReadAtLeast(piece, Piece, throwOnEndOfStream: false) is > 0 and var count)
        {
            all.Add(piece.AsSpan(0, count));
        }

        return $"{all} {file.Length}";
    }

    /// <summary>Tells of each picture before it goes into the file, on the thread that writes.</summary>
    private sealed class Watched(IFilmWriter film, Action<ReadOnlySpan<byte>> look) : IFilmWriter
    {
        public void Add(ReadOnlySpan<byte> bgra)
        {
            look(bgra);
            film.Add(bgra);
        }

        public void Finish() => film.Finish();

        public void Dispose() => film.Dispose();
    }
}
