using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Tests;

namespace FacetStage.WholeFilm;

/// <summary>Writes the whole work that ends stage 2 into films with the program itself, and looks at them. tools\whole_film.ps1 does all of it in order.</summary>
internal static class Program
{
    private const int Done = 0, Failed = 1, WrongArguments = 2;

    /// <summary>Milliseconds between two looks at the memory.</summary>
    private const int Interval = 500;

    /// <summary>So many bytes the memory may grow in the second half of the samples. Seen were 2 MB at most; 32 MB are some 18 KB for each picture of the whole work.</summary>
    private const long MostGrowth = 32_000_000;

    /// <summary>Seconds between a picture of an .mp4 and its time.</summary>
    private const double MostLate = 0.001;

    /// <summary>Of the samples: while effects are converted and the first pictures drawn, the memory grows as it must.</summary>
    private const double Beginning = 0.25;

    private const string Usage = """
        使い方: FacetStage.WholeFilm write <FacetStage.Viewer.exe> <PMM> <動画> <メモリーの記録.csv> --mmd <フォルダー> [exportの指定...]
                    export を動かし、終わるまでメモリーを記録して、増え方を出す。その動画がもうあれば、置き換える。
                    後半の最大が、前半の最大より32MBを超えて多ければ、1で終わる（使用中のメモリーは、Windowsが決めるので数えない）。
                FacetStage.WholeFilm check <PMM> <動画> <絵を置くフォルダー> --mmd <フォルダー> [--first 0] [--last 3616] [--frames 1,2,5-9] [--rate rounded]
                    枚数、毎秒の枚数、長さ、曲と絵のずれを見て、そのフレームの絵を取り出す。
                    絵を置くフォルダーは、新しいか、空か、この道具が前に使った物だけ（前の絵は消す）。ほかの物が入っていれば、何も消さずに断る。AVIは SHA-256 も出し、1枚ずつのハッシュを pictures.txt に書く。
                    AVIは毎秒 30/1 枚だけを合格にする。--rate rounded は、MMDなどほかのプログラムのAVI用で、1枚の時間が 1/30秒と100万分の1秒も違わなければ合格にする。
                FacetStage.WholeFilm hash <動画>
                    もう一度読んで、SHA-256 だけを出す。
                FacetStage.WholeFilm trace <PMM> <動画.avi> <ハッシュ.txt> --mmd <フォルダー> [--first 0] [--last 3616] [--garbage <番号>]
                    export と同じ部品で書き、1枚ずつのハッシュを3か所で取る（GPUから読み戻した直後、書く前、ファイルを読み直した時）。途中で変われば1で終わる。
                    --garbage は、GPUの作ったばかりの描画先やバッファーを、でたらめな値で塗る。絵は変わらないはず。
                FacetStage.WholeFilm same <ハッシュ.txt> <ハッシュ.txt>
                    trace の2つの記録を比べ、違うフレームと、どこから違うかを出す。
                FacetStage.WholeFilm repeat <PMM> <フレーム> <秒> <絵を置くフォルダー> --mmd <フォルダー> [--card <GPUの名前の一部>]
                    同じフレームを、その秒だけくり返し描いて比べる。1回でも違えば1で終わる。
                FacetStage.WholeFilm draw <PMM> <絵を置くフォルダー> --mmd <フォルダー> --frames 1,2,3 [--first 0] [--stood <フレーム>] [--steps window]
                    書き出しの部品を使わずに、--first から順に全部描き、そのフレームの絵を置く。絵を置くフォルダーは check と同じ。
                    --stood があれば、その前に1枚、カメラだけ --first で、ポーズはそのフレームの絵を描く（MMDは、動画の始めに、それまで窓に出ていたポーズで1枚描く）。
                    --steps window なら、物理演算の刻みを、動画ではなく窓の再生と同じにする。
                FacetStage.WholeFilm still <PMM> <新しいPMM>
                    物理演算をオフにした写しを、.emm と一緒に作る（MMDの静止画は、物理なしで録ってあるため）。
                FacetStage.WholeFilm compare <基準のフォルダー> <比べるフォルダー> <フレーム 1,2,5-9> [<平均の目安> <最悪の16×16の目安>]
                    そのフレームの絵を比べる。1枚でもなければ1で終わる。目安がなければ、1バイトも違わないことを求める。
                FacetStage.WholeFilm pixels <描き直した絵のフォルダー> <2本目の絵のフォルダー> <フレーム> <1本目の pictures.txt>
                    2本の動画で1枚だけ違い、1本目が残っていない時に、次に何をするかを出す。描き直した絵が1本目と同じ時だけ、違う画素の数で見分ける。いつも1で終わる。
        """;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            return args switch
            {
                ["write", var program, var project, var film, var log, .. var rest] => Write(program, project, film, log, rest),
                ["check", var project, var film, var folder, .. var rest] => Check(project, film, folder, Options(rest)),
                ["hash", var film] => Hash(film),
                ["trace", var project, var film, var notes, .. var rest] => Follow(project, film, notes, Options(rest)),
                ["same", var reference, var notes] => Trace.Same(reference, notes) ? Done : Failed,
                ["repeat", var project, var frame, var seconds, var folder, .. var rest] =>
                    Trace.Repeat(Load(project, Options(rest)), Number(frame), Number(seconds), folder, Options(rest).GetValueOrDefault("--card")) ? Done : Failed,
                ["draw", var project, var folder, .. var rest] => Draw(project, folder, Options(rest)),
                ["still", var project, var copy] => Still(project, copy),
                ["compare", var reference, var actual, var frames] => Compare(reference, actual, Frames(frames), null),
                ["compare", var reference, var actual, var frames, var mean, var block] => Compare(reference, actual, Frames(frames), (Number(mean), Number(block))),
                ["pixels", var drawn, var second, var frame, var first] => Pixels(drawn, second, Number(frame), first),
                _ => Explain(),
            };
        }
        catch (Exception error) when (error is IOException or FormatException or ArgumentException or UnauthorizedAccessException or GpuException or Xunit.Sdk.XunitException)
        {
            Console.WriteLine($"できませんでした: {error.Message}");
            return Failed;
        }
    }

    private static int Explain()
    {
        Console.WriteLine(Usage);
        return WrongArguments;
    }

    private static Dictionary<string, string> Options(string[] rest) => rest.Chunk(2).ToDictionary(pair => pair[0], pair => pair.Length == 2 ? pair[1] : throw new ArgumentException($"{pair[0]} の値がありません。"));

    private static HashSet<int> Frames(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('-')).SelectMany(ends => Enumerable.Range(Number(ends[0]), Number(ends[^1]) - Number(ends[0]) + 1))];

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static Project Load(string path, Dictionary<string, string> options)
    {
        path = Path.GetFullPath(path);
        return Project.Load(path, new AssetLocator(Path.GetFullPath(options["--mmd"]), path));
    }

    /// <summary>The hash of each picture of an .avi, with the number of its frame.</summary>
    private const string HashFile = "pictures.txt";

    private static string NameOf(int frame) => $"image_{frame:D6}.png";

    private static int Hash(string film)
    {
        using var bytes = File.OpenRead(film);
        Console.WriteLine($"SHA-256 {Convert.ToHexString(SHA256.HashData(bytes))}");
        return Done;
    }

    private static int Follow(string path, string film, string notes, Dictionary<string, string> options)
    {
        var project = Load(path, options);
        return Trace.Write(
            project, Number(options.GetValueOrDefault("--first") ?? "0"), Number(options.GetValueOrDefault("--last") ?? $"{project.LastFrame}"), film, notes,
            options.TryGetValue("--garbage", out var seed) ? Number(seed) : null) ? Done : Failed;
    }

    /// <param name="Seconds">Since the program was started.</param>
    /// <param name="Private">Bytes that only the program has, as the next ones.</param>
    /// <param name="Card">In the memory of the graphics card.</param>
    /// <param name="Shared">In the memory of the PC, for the card.</param>
    private sealed record Sample(double Seconds, long Private, long Working, long Card, long Shared);

    private static int Write(string program, string project, string film, string log, string[] rest)
    {
        var start = new ProcessStartInfo(program, ["export", project, "--out", film, "--overwrite", .. rest]) { CreateNoWindow = true, UseShellExecute = false };
        var samples = new List<Sample>();
        var watch = Stopwatch.StartNew();
        using var process = Process.Start(start)!;
        var cards = new PerformanceCounterCategory("GPU Process Memory");
        var mark = $"pid_{process.Id}_";
        while (!process.WaitForExit(Interval))
        {
            process.Refresh();
            var all = cards.ReadCategory();
            try
            {
                samples.Add(new Sample(watch.Elapsed.TotalSeconds, process.PrivateMemorySize64, process.WorkingSet64, Sum("Dedicated Usage"), Sum("Shared Usage")));
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                break; // Between the wait and the look.
            }

            long Sum(string counter) => all[counter]?.Values.Cast<InstanceData>().Where(i => i.InstanceName.StartsWith(mark, StringComparison.OrdinalIgnoreCase)).Sum(i => i.RawValue) ?? 0;
        }

        process.WaitForExit();
        var seconds = watch.Elapsed.TotalSeconds;
        File.WriteAllLines(log, samples.Select(s => string.Create(CultureInfo.InvariantCulture, $"{s.Seconds:F1},{s.Private},{s.Working},{s.Card},{s.Shared}")).Prepend("seconds,private,working,card,shared"));
        Console.WriteLine($"終わりのコード {process.ExitCode}、始めから終わりまで {seconds:F1}秒、{(File.Exists(film) ? new FileInfo(film).Length : 0):N0}バイト");
        var later = samples.Where(s => s.Seconds >= seconds * Beginning).ToList();
        if (process.ExitCode != 0 || later.Count < 4)
        {
            return process.ExitCode;
        }

        var grows = false;
        Tell("プログラムだけのメモリー", s => s.Private);
        Tell("使用中のメモリー", s => s.Working, counts: false);
        Tell("GPUのメモリー", s => s.Card);
        Tell("GPUが使うPCのメモリー", s => s.Shared);
        return grows ? Failed : Done;

        // The line through the samples, without the beginning.
        void Tell(string name, Func<Sample, long> value, bool counts = true)
        {
            var (time, size) = (later.Average(s => s.Seconds), later.Average(s => (double)value(s)));
            var slope = later.Sum(s => (s.Seconds - time) * (value(s) - size)) / later.Sum(s => (s.Seconds - time) * (s.Seconds - time));
            var half = later.Count / 2;
            var growth = later.Skip(half).Max(value) - later.Take(half).Max(value);
            var isTooMuch = counts && growth > MostGrowth;
            grows |= isTooMuch;
            Console.WriteLine($"{(isTooMuch ? "増えすぎ " : "")}{name}: {later[0].Seconds:F0}秒に {Mega(value(later[0])):F0}MB、終わりに {Mega(value(later[^1])):F0}MB、最大 {Mega(samples.Max(value)):F0}MB、傾き 1分あたり {Mega(slope * 60):+0.0;-0.0;0.0}MB（{later.Count}回）、後半の最大は前半より {Mega(growth):+0.0;-0.0;0.0}MB");
        }

        static double Mega(double bytes) => bytes / 1e6;
    }

    private static int Check(string path, string film, string folder, Dictionary<string, string> options)
    {
        WholeFilmChecks.MakeEmpty(folder, "image_*.png", HashFile);
        var project = Load(path, options);
        var (first, last) = (Number(options.GetValueOrDefault("--first") ?? "0"), Number(options.GetValueOrDefault("--last") ?? $"{project.LastFrame}"));
        var wanted = Frames(options.GetValueOrDefault("--frames") ?? "");
        var (count, expected, hasRate) = (0, last - first + 1, false);
        WavData sound;
        if (Path.GetExtension(film).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            using var reader = new Mp4Reader(film);
            Console.WriteLine($"{reader.Width}x{reader.Height}、毎秒 {reader.Rate}/{reader.RateBase} 枚");
            hasRate = reader.Rate == 30 * reader.RateBase;
            var worst = 0.0;
            foreach (var (time, picture) in reader.Pictures())
            {
                worst = Math.Max(worst, Math.Abs(time - (count / 30.0)));
                Save(first + count++, reader.Width, reader.Height, picture, isUpsideDown: false);
            }

            Console.WriteLine($"絵の時刻のずれ: 最大 {worst * 1000:F3} ms");
            hasRate &= worst <= MostLate;
            var (channels, rate, samples) = reader.Sound();
            sound = new WavData(channels, rate, 16, false, [.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan())]);
        }
        else
        {
            using (var reader = AviReader.Open(File.OpenRead(film)))
            {
                Console.WriteLine($"{reader.Video.Width}x{reader.Video.Height}、毎秒 {reader.Video.Rate}/{reader.Video.Scale} 枚、{reader.Video.BitsPerPixel}ビット");
                hasRate = WholeFilmChecks.IsThirty(reader.Video.Rate, reader.Video.Scale, isRounded: options.GetValueOrDefault("--rate") == "rounded");
                count = reader.Count;

                // When two films differ, this says which pictures do.
                var hashes = new List<string>();
                for (var frame = first; frame < first + count; frame++)
                {
                    var picture = reader.Read(frame - first);
                    hashes.Add($"{frame} {Convert.ToHexString(SHA256.HashData(picture))}");
                    Save(frame, reader.Video.Width, reader.Video.Height, picture, isUpsideDown: true);
                }

                File.WriteAllLines(Path.Combine(folder, HashFile), hashes);
            }

            (sound, var pictures) = AviSound.Read(film);
            Assert.Equal(count, pictures);

            // Not one byte is made anew. A film of MMD may be longer in sound than in pictures.
            var from = (int)((long)first * project.Sound!.SampleRate / 30) * sound.BlockSize;
            var part = project.Sound.Samples.AsSpan()[from..];
            Console.WriteLine($"曲は作品のWAVの、その区間と{(part.Length >= sound.Samples.Length && part[..sound.Samples.Length].SequenceEqual(sound.Samples.AsSpan()) ? "1バイトも違わない" : "違う")}");
            Hash(film);
        }

        var late = WholeFilmChecks.SoundBehindPictures(sound, first, last);
        Console.WriteLine($"{count}枚（計画 {expected}枚）、絵の長さ {count / 30.0:F3}秒、曲の長さ {sound.Seconds:F3}秒");
        Console.WriteLine($"曲と絵のずれ: 音 {late.Count}回、{late.Min() * 1000:F2} ～ {late.Max() * 1000:F2} ms（初め {late[0] * 1000:F2}、終わり {late[^1] * 1000:F2}）");
        if (!hasRate)
        {
            Console.WriteLine("毎秒30枚ではない");
        }

        return hasRate && count == expected && late.All(l => Math.Abs(l) <= 0.05) ? Done : Failed;

        void Save(int frame, int width, int height, ReadOnlySpan<byte> bgra, bool isUpsideDown)
        {
            if (!wanted.Contains(frame))
            {
                return;
            }

            var (rgba, row) = (new byte[bgra.Length], width * 4);
            for (var i = 0; i < bgra.Length; i += 4)
            {
                var to = isUpsideDown ? ((height - 1 - (i / row)) * row) + (i % row) : i;
                (rgba[to], rgba[to + 1], rgba[to + 2], rgba[to + 3]) = (bgra[i + 2], bgra[i + 1], bgra[i], bgra[i + 3]);
            }

            PngWriter.Save(Path.Combine(folder, NameOf(frame)), new Image(width, height, rgba));
        }
    }

    private static int Draw(string path, string folder, Dictionary<string, string> options)
    {
        WholeFilmChecks.MakeEmpty(folder, "image_*.png", HashFile);
        using var gpu = Gpu.Create(debug: false);
        int? stood = options.TryGetValue("--stood", out var before) ? Number(before) : null;
        foreach (var (frame, picture) in WholeFilmChecks.Draw(
            gpu, Load(path, options), Number(options.GetValueOrDefault("--first") ?? "0"), Frames(options.GetValueOrDefault("--frames") ?? ""), options.GetValueOrDefault("--steps") != "window", stood))
        {
            PngWriter.Save(Path.Combine(folder, NameOf(frame)), picture);
            Console.WriteLine($"描きました: {frame}（{gpu.AdapterName}）");
        }

        return Done;
    }

    private static int Still(string path, string copy)
    {
        PmmDocument document;
        using (var from = File.OpenRead(path))
        {
            document = PmmReader.Read(from, _ => null);
        }

        using (var to = File.Create(copy))
        {
            PmmWriter.Write(to, document with { Settings = document.Settings with { PhysicsMode = (int)PhysicsMode.Off } });
        }

        File.Copy(Path.ChangeExtension(path, ".emm"), Path.ChangeExtension(copy, ".emm"), overwrite: true);
        Console.WriteLine($"物理演算 {document.Settings.PhysicsMode} → 0: {copy}");
        return Done;
    }

    private static int Compare(string reference, string actual, HashSet<int> frames, (int Mean, int Block)? limits)
    {
        Assert.NotEmpty(frames);
        var differs = false;
        foreach (var name in frames.Order().Select(NameOf))
        {
            if (new[] { reference, actual }.FirstOrDefault(folder => !File.Exists(Path.Combine(folder, name))) is { } without)
            {
                differs = true;
                Console.WriteLine($"{name}: 絵がない: {without}");
                continue;
            }

            var (a, b) = (ImageLoader.Load(Path.Combine(reference, name)), ImageLoader.Load(Path.Combine(actual, name)));
            var steps = a.Rgba.Zip(b.Rgba, (x, y) => Math.Abs(x - y)).Where((_, i) => i % 4 != 3).ToList();
            var isSame = a.Rgba.AsSpan().SequenceEqual(b.Rgba);
            var result = WholeFilmChecks.Compare(a, b);
            var isOutside = limits is { } most ? result.MaskedMean > most.Mean || result.WorstBlock > most.Block : !isSame;
            differs |= isOutside;
            Console.WriteLine($"{(limits is not null && isOutside ? "目安の外 " : "")}{name}: {(isSame ? "1バイトも違わない" : $"平均 {result.MaskedMean:F3}、最悪の16×16 {result.WorstBlock:F2}（{result.WorstX},{result.WorstY}）、画面全体の平均 {steps.Average():F3}、1画素の最大 {steps.Max()}")}");
        }

        return differs ? Failed : Done;
    }

    private static int Pixels(string drawn, string second, int frame, string first)
    {
        var hash = File.ReadLines(first).Select(line => line.Split(' ')).Single(parts => Number(parts[0]) == frame)[1];
        Console.WriteLine(WholeFilmChecks.AdviceWithoutFirst(ImageLoader.Load(Path.Combine(drawn, NameOf(frame))), ImageLoader.Load(Path.Combine(second, NameOf(frame))), hash));
        return Failed;
    }
}
