using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FacetStage.Compare;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>
/// Recordings of how MMD 9.32 with MME writes films and pictures, shows backgrounds and assigns effects: a folder for each in the folder "output" of testdata.json.
/// "tools\motions output" writes what they start from, a person in MMD the rest. A test that asks for one that is missing is skipped with its name; what is there but
/// cannot be read lets it fail.
/// </summary>
internal static class OutputRecordings
{
    /// <summary>Null when testdata.json does not say.</summary>
    public static string? Folder => TestPaths.Output;

    public static OutputRecording Get(string name) => Get(Folder, name);

    /// <summary>Skips the test when MMD has not been there, but lets it fail when only a part of the recording is there.</summary>
    internal static OutputRecording Get(string? folder, string name)
    {
        var recording = StartOf(folder, name);
        Assert.SkipUnless(recording.IsRecorded, $"出力の記録「{name}」は、MMDでまだ記録していません（手順は、そのフォルダーの 手順.md）。");
        return recording;
    }

    /// <summary>The recording as far as it is prepared.</summary>
    internal static OutputRecording StartOf(string? folder, string name)
    {
        var recipe = OutputRecipes.All.SingleOrDefault(r => r.Name == name) ?? throw new ArgumentException($"「{name}」という出力の記録は、一覧にありません。");
        Assert.SkipWhen(folder is null, $"出力の記録「{name}」がありません（testdata.json に output がありません）。");
        var recording = new OutputRecording(recipe, Path.Combine(folder!, name));
        Assert.SkipUnless(File.Exists(Path.Combine(recording.Folder, "before.pmm")), $"出力の記録「{name}」がありません（dotnet run --project tools\\motions -- output で作る）。");
        return recording;
    }
}

/// <param name="what">What the messages call it.</param>
internal sealed class OutputRecording(OutputRecipe recipe, string folder, string what = "出力の記録")
{
    private const string Steps = "手順.md";

    /// <summary>The least difference that is one: so many pixels, by more than this in one colour. Two films of the same are never as far apart.</summary>
    private const int FewestPixels = 30, LeastStep = 8;

    /// <summary>What MMD changes by itself when it saves a project of ours, as the recordings of its editing show.</summary>
    internal static readonly string[] AlwaysMay = ["照明 今の値", "設定 セルフシャドウの距離"];

    private readonly Dictionary<string, string> _leftOut = ReadReasons(folder, "省いた物.txt", isThere: false);

    /// <summary>What looks wrong, but was looked at and is what MMD does.</summary>
    private readonly Dictionary<string, string> _confirmed = ReadReasons(folder, "確かめた物.txt", isThere: true);

    public string Folder => folder;

    /// <summary>Whether any file is there that comes from MMD.</summary>
    public bool IsRecorded => _leftOut.Count > 0 || recipe.Expected.Any(f => File.Exists(Path.Combine(folder, f.Name)));

    /// <summary>A file of the recording by its name with the extension. Skips the test when it was left out on purpose.</summary>
    public string PathOf(string file)
    {
        Assert.SkipWhen(_leftOut.TryGetValue(file, out var reason), $"{what}「{recipe.Name}」の {file} は、わざと省いてあります: {reason}");
        var path = Path.Combine(folder, file);
        return File.Exists(path) ? path : throw new FileNotFoundException($"{what}「{recipe.Name}」に {file} がありません。省いたのなら、省いた物.txt に理由を書いてください。");
    }

    /// <summary>With the models where they are on this PC.</summary>
    public PmmDocument Project(string file) => PmmFiles.Read(File.ReadAllBytes(PathOf(file + ".pmm")));

    public EmmData Assignments(string file) => Read(file + ".emm", EmmReader.Read);

    public Image Picture(string file) => ImageLoader.Load(PathOf(file));

    public VmdData Motion(string file) => Read(file, VmdReader.Read);

    public ModelData Model(string file) => ModelLoader.Load(PathOf(file));

    public OutputFilm Film(string file) => new(PathOf(file));

    /// <summary>All that is wrong with it, for the person who records: what is missing, what cannot be read, what does not belong together.</summary>
    public List<string> Problems()
    {
        var problems = new List<string>();
        CheckHashes(folder, File.ReadAllText(Path.Combine(folder, Steps)).ReplaceLineEndings("\n").Split("## 始まりのファイル（SHA-256）\n")[^1], "手順が書かれたときと中身が違います（MMDが上書きした？）");
        var parts = Path.Combine(folder, OutputParts.HashesFromRecording);
        if (File.Exists(parts))
        {
            CheckHashes(Path.GetDirectoryName(parts)!, File.ReadAllText(parts), "部品が、記録の前と違います");
        }

        foreach (var file in recipe.Expected.Where(f => !_leftOut.ContainsKey(f.Name)))
        {
            if (File.Exists(Path.Combine(folder, file.Name)))
            {
                Check(file.Name, () => file.IsFree ? null : ProblemOf(file));
                if (!file.IsFree && !_confirmed.ContainsKey(file.Name) && !problems.Any(p => p.StartsWith(file.Name + ": ", StringComparison.Ordinal)))
                {
                    Check(file.Name, () => string.Join("。", DoubtsOf(file)) is { Length: > 0 } doubts ? doubts : null);
                }
            }
            else
            {
                problems.Add($"{file.Name} がありません");
            }
        }

        problems.AddRange(_leftOut.Keys.Concat(_confirmed.Keys).Except(recipe.Expected.Select(f => f.Name)).Select(f => $"省いた物.txt か 確かめた物.txt の {f} は、手順にない名前です"));
        return problems;

        void CheckHashes(string where, string list, string otherwise)
        {
            foreach (var line in list.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)))
            {
                var at = line.LastIndexOf(' ');
                var file = line[2..at];
                Check(file, () => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(where, file)))) == line[(at + 1)..] ? null : otherwise);
            }
        }

        void Check(string file, Func<string?> check)
        {
            try
            {
                if (check() is { } problem)
                {
                    problems.Add($"{file}: {problem}");
                }
            }
            catch (Exception error) when (error is IOException or FormatException or UnauthorizedAccessException or CodecException)
            {
                problems.Add($"{file}: 読めません（{error.Message}）");
            }
        }
    }

    /// <summary>What cannot be right, whatever MMD does.</summary>
    private string? ProblemOf(OutputFile file)
    {
        switch (file.Kind)
        {
            case ".avi":
                using (var film = Film(file.Name))
                {
                    if (film.Count == 0)
                    {
                        return "1枚もありません";
                    }

                    _ = film.Picture(film.Count - 1);
                    return null;
                }

            case ".bmp" or ".jpg" or ".png":
                var picture = Picture(file.Name);
                return file.IsPhoto && AreSame(picture, new Image(picture.Width, picture.Height, [.. Enumerable.Repeat(picture.Rgba[..4], picture.Width * picture.Height).SelectMany(p => p)])) ? "1色だけで、何も写っていません" : null;
            case ".vmd":
                _ = Motion(file.Name);
                return null;
            case ".pmd" or ".pmx":
                var model = Model(file.Name);
                return model.Bones.Length > 0 ? null : "ボーンが1つもありません";
            case ".pmm":
                var project = Project(Path.GetFileNameWithoutExtension(file.Name));
                return file.Start is null ? null : ProblemOfObjects(file, project, Project(file.Start));
            case ".emm":
                return Assignments(Path.GetFileNameWithoutExtension(file.Name)).Objects.Length > 0 ? null : "物が1つもありません";
            case ".txt" when Path.GetFileName(file.Name) == "done.txt":
                return ProblemOfRecorder(File.ReadAllText(PathOf(file.Name)));
            case ".txt":
                var text = File.ReadAllText(PathOf(file.Name));
                return string.IsNullOrWhiteSpace(text) ? "空です" : text.Contains("FAILED:", StringComparison.Ordinal) ? "読み取りが途中で止まっています（FAILED:）" : null;
            default:
                return new FileInfo(PathOf(file.Name)).Length > 0 ? null : "空です";
        }
    }

    /// <summary>What a project shows does not change, but for the first model when MMD goes on with the file that it has written of it. Only the end of its place counts: the recordings may have been moved.</summary>
    private string? ProblemOfObjects(OutputFile file, PmmDocument project, PmmDocument start)
    {
        if (file.Switched is not { } switched)
        {
            return Objects(project).SequenceEqual(Objects(start)) ? null : $"{file.Start}.pmm と、モデルかアクセサリが違います";
        }

        string found = project.Models.FirstOrDefault()?.File ?? "", place = Path.Combine(recipe.Name, switched);
        return found.EndsWith(Path.DirectorySeparatorChar + place, StringComparison.OrdinalIgnoreCase) && Objects(project).Skip(1).SequenceEqual(Objects(start).Skip(1))
            ? null
            : $"モデルが、最後に保存した {place} ではありません（{string.Join("、", Objects(project))}）";
    }

    /// <summary>A doubt only: what size and rate MMD makes of those that were asked for is among the questions.</summary>
    private static string? OfSize(OutputFile file, int width, int height) =>
        (width, height) == (file.Width, file.Height) ? null : $"{width}x{height} です（手順は {file.Width}x{file.Height}）";

    /// <summary>What MMD draws for a film it has recorded, so there are at least as many frames as pictures.</summary>
    private string? ProblemOfRecorder(string done)
    {
        if (!done.Contains("failures=0", StringComparison.Ordinal))
        {
            return "記録の仕掛けが失敗を数えています";
        }

        var least = 0;
        foreach (var file in recipe.Expected.Where(f => f.Kind == ".avi" && !f.IsFree && File.Exists(Path.Combine(folder, f.Name))))
        {
            using var film = Film(file.Name);
            least += film.Count;
        }

        least = Math.Max(least, recipe.Expected.First(f => Path.GetFileName(f.Name) == "done.txt").Least);
        var frames = done.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("frames=", StringComparison.Ordinal)).Select(l => int.Parse(l[7..], CultureInfo.InvariantCulture)).FirstOrDefault();
        return frames >= least ? null : $"動きの記録は {frames} 枚で、要る {least} 枚より少ないです（記録の仕掛けが途中から動いた？）";
    }

    /// <summary>What is not as the instructions expect it, and nearly always a step that did not work. A person may look at it and say that MMD is so.</summary>
    private IEnumerable<string> DoubtsOf(OutputFile file)
    {
        foreach (var other in file.Unlike.Where(o => !_leftOut.ContainsKey(o) && File.Exists(Path.Combine(folder, o))))
        {
            if (IsSame(file, other))
            {
                yield return $"{other} と同じです（操作が効いていない？）";
            }
        }

        if (file.Like is { } like && !_leftOut.ContainsKey(like) && File.Exists(Path.Combine(folder, like)) && !IsSame(file, like))
        {
            yield return $"{like} と違います（元に戻していない印がある？）";
        }

        if (file.Kind == ".pmm" && (file.Least > 0 || file.LipsEnd is not null))
        {
            var keys = FaceKeys(file.Name).Where(k => k.Frame > 0).ToList();
            if (keys.Count < file.Least)
            {
                yield return $"フレーム0より後ろの表情のキーが {keys.Count} 個です（少なくとも {file.Least} 個のはず）";
            }

            if (file.LipsEnd is var (first, last) && keys.Where(k => RestParts.LipMorphs.Contains(k.Morph)).Select(k => k.Frame).DefaultIfEmpty(0).Max() is var end && (end < first || end > last))
            {
                yield return $"口の最後のキーがフレーム{end}です（この歌なら{first}から{last}の間のはず。別の歌を選んだ？）";
            }
        }

        if (file.KeysOf is { } project && !_leftOut.ContainsKey(project) && File.Exists(Path.Combine(folder, project)) && !HasKeysOf(file.Name, project))
        {
            yield return $"{project} とキーが違います（別のときに保存した？）";
        }

        if (file.Runs.Length > 0)
        {
            foreach (var doubt in MissingRuns(MotionLog.Read(PathOf(file.Name)), file.Runs))
            {
                yield return doubt;
            }
        }

        var missing = file.Mentions.Where(m => !Texts(file).Any(t => t.Contains(m, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0)
        {
            yield return $"{string.Join("、", missing)} が出てきません";
        }

        if (file.Changes is { } changes && !_leftOut.ContainsKey(file.Against + ".pmm"))
        {
            var found = PmmCompare.Differences(Project(file.Against!), Project(Path.GetFileNameWithoutExtension(file.Name)));
            var unchanged = changes.Where(c => !found.Any(f => Is(f, c))).ToList();
            var others = found.Where(f => !changes.Concat(file.MayChange).Concat(AlwaysMay).Any(c => Is(f, c))).ToList();
            if (unchanged.Count > 0)
            {
                yield return $"{file.Against}.pmm から変わるはずの所が同じです: {string.Join("、", unchanged)}";
            }

            if (others.Count > 0)
            {
                yield return $"{file.Against}.pmm から、変わらないはずの所が変わっています: {string.Join("、", others.Take(5))}{(others.Count > 5 ? $" ほか{others.Count - 5}" : "")}";
            }

            static bool Is(string difference, string place) => difference == place || difference.StartsWith(place + " ", StringComparison.Ordinal);
        }

        if (file.Kind == ".avi")
        {
            using var film = Film(file.Name);
            if (OfSize(file, film.Video.Width, film.Video.Height) is { } size)
            {
                yield return size;
            }

            var rate = (double)film.Video.Rate / film.Video.Scale;
            if (Math.Abs(rate - file.Rate) >= 0.01)
            {
                yield return $"毎秒{rate:0.###}枚です（手順は{file.Rate}枚）";
            }

            if (film.Count != file.Count)
            {
                yield return $"{film.Count}枚です（フレーム{file.First}から{file.Last}まで、毎秒{file.Rate}枚なら{file.Count}枚）";
            }

            if (file.HasSound is { } isWanted && isWanted != HasSound(PathOf(file.Name)))
            {
                yield return isWanted ? "音がありません" : "音があります";
            }

            // The first picture may still be the one before.
            foreach (var doubt in Drawn(file, [.. new[] { film.Count - 1, film.Count / 2, 0 }.Distinct().Select(film.Picture)]))
            {
                yield return doubt;
            }
        }
        else if (file.Width > 0)
        {
            var picture = Picture(file.Name);
            if (OfSize(file, picture.Width, picture.Height) is { } size)
            {
                yield return size;
            }

            foreach (var doubt in Drawn(file, [picture]))
            {
                yield return doubt;
            }
        }
    }

    /// <param name="pictures">Those that are looked at; the first is the surest.</param>
    private static IEnumerable<string> Drawn(OutputFile file, Image[] pictures)
    {
        if (file.HasTimes && TimeReader.Read(pictures[0]) is var times && (times.Time is null || times.Elapsed is null || times.TimeSync is null || times.ElapsedSync is null))
        {
            yield return "時刻の帯（4本）が読めません（エフェクトが効いていない？）";
        }

        if (file.Grid == GridKind.NotAsked)
        {
            yield break;
        }

        var found = pictures.Select(p => GridReader.Find(p, without: file.HasBoard ? OutputScenes.Board : null)).OfType<GridPlace>().ToList();
        if (file.Grid == GridKind.None)
        {
            if (found.Count > 0)
            {
                yield return "背景の升目があります（ないはず）";
            }

            yield break;
        }

        if (found.Count == 0)
        {
            yield return "背景の升目が見つかりません";
        }
        else if (file.Grid != GridKind.Either && found.All(p => p.Number is { } number && number < OutputParts.BmpNumber != (file.Grid == GridKind.Film)))
        {
            yield return $"背景の番号は {string.Join("、", found.Select(p => p.Number).Distinct())} で、{(file.Grid == GridKind.Film ? "動画" : "画像")}の物ではありません";
        }
    }

    /// <summary>The keys of the first model's face.</summary>
    private List<(string Morph, int Frame, float Weight)> FaceKeys(string project)
    {
        var model = Project(Path.GetFileNameWithoutExtension(project)).Models[0];
        return [.. model.Morphs.SelectMany((keys, i) => keys.Select(k => (model.MorphNames[i], k.Frame, k.Weight)))];
    }

    /// <summary>MMD counts from the first selected key, and it is not known whether it selects those on the frame 0. The names are cut to 15 bytes.</summary>
    private bool HasKeysOf(string motion, string project)
    {
        var found = FromFirst(Motion(motion).Morphs.SelectMany(m => m.Keys.Select(k => (m.Name.Key, k.Frame, k.Weight))));
        var keys = FaceKeys(project).Select(k => (VmdName.ToWrite(k.Morph, VmdName.TrackSize).Key, k.Frame, k.Weight)).ToList();
        return found.SetEquals(FromFirst(keys)) || found.SetEquals(FromFirst(keys.Where(k => k.Frame > 0)));

        static HashSet<(string, int, float)> FromFirst(IEnumerable<(string Name, int Frame, float Weight)> keys)
        {
            var all = keys.ToList();
            var first = all.Select(k => k.Frame).DefaultIfEmpty(0).Min();
            return [.. all.Select(k => (k.Name, k.Frame - first, k.Weight))];
        }
    }

    /// <summary>MMD stands at the first frame before a film or a play, and goes back or stays afterwards, so that each is a part of its own.</summary>
    private static IEnumerable<string> MissingRuns(MotionLog log, MotionRun[] wanted)
    {
        if (log.IsCut)
        {
            yield return "動きの記録が途中で切れています";
        }

        var parts = log.Runs();
        var next = 0;
        foreach (var (i, run) in wanted.Index())
        {
            var at = Enumerable.Range(next, parts.Count - next).FirstOrDefault(p => Is(parts[p], run), -1);
            if (at < 0)
            {
                yield return $"{run.Model} がフレーム0から{run.Last}まで動く所の、全部で{wanted.Length}回のうち{i + 1}回目が、{run.Least}枚{(run.Most < int.MaxValue ? $"から{run.Most}枚" : "以上")}では見つかりません（抜けた、順番が違う、枚数が違う？）";
                yield break;
            }

            next = at + 1;
        }

        // A play goes by the clock, so that its ends may be off by a frame; a film that has all its pictures cannot be.
        static bool Is(IReadOnlyList<MotionFrame> part, MotionRun run) =>
            part.Count >= run.Least && part.Count <= run.Most && part[0].Number <= 1 && part[^1].Number >= run.Last - 1
            && part.All(f => f.Models.Any(m => string.Equals(Path.GetFileName(m.Model.File), run.Model, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Of two projects only the keys of the face are compared: MMD never writes the same bytes again.</summary>
    private bool IsSame(OutputFile file, string other)
    {
        if (file.Kind == ".pmm")
        {
            return FaceKeys(file.Name).ToHashSet().SetEquals(FaceKeys(other));
        }

        if (file.Width == 0)
        {
            return File.ReadAllBytes(PathOf(file.Name)).AsSpan().SequenceEqual(File.ReadAllBytes(PathOf(other)));
        }

        if (file.Kind != ".avi")
        {
            return AreSame(Picture(file.Name), Picture(other));
        }

        using var first = Film(file.Name);
        using var second = Film(other);
        return Enumerable.Range(0, Math.Min(first.Count, second.Count)).Skip(1).DefaultIfEmpty(0).All(i => AreSame(first.Picture(i), second.Picture(i)));
    }

    private static bool AreSame(Image first, Image second)
    {
        if ((first.Width, first.Height) != (second.Width, second.Height))
        {
            return false;
        }

        var others = 0;
        for (var i = 0; i < first.Rgba.Length; i += 4)
        {
            others += IsOther(i) || IsOther(i + 1) || IsOther(i + 2) ? 1 : 0;
        }

        return others < FewestPixels;

        bool IsOther(int at) => Math.Abs(first.Rgba[at] - second.Rgba[at]) > LeastStep;
    }

    private IEnumerable<string> Texts(OutputFile file)
    {
        if (file.Kind == ".pmm")
        {
            var project = Project(Path.GetFileNameWithoutExtension(file.Name));
            return Objects(project).Concat(new[] { project.Settings.Film.File.Text, project.Settings.Picture.File.Text }.Select(f => Path.GetFileName(f)));
        }

        // Of the assignments, which MME writes in Shift-JIS, all names that are asked for are ASCII.
        return [file.Kind == ".txt" ? File.ReadAllText(PathOf(file.Name)) : File.ReadAllText(PathOf(file.Name), Encoding.Latin1)];
    }

    /// <summary>The head of an .avi names its streams.</summary>
    private static bool HasSound(string path)
    {
        using var stream = File.OpenRead(path);
        var head = new byte[Math.Min(stream.Length, 1 << 17)];
        stream.ReadExactly(head);
        return head.AsSpan().IndexOf("auds"u8) >= 0;
    }

    private static IEnumerable<string> Objects(PmmDocument document) => document.Models.Select(m => m.File).Concat(document.Accessories.Select(a => a.File)).Select(f => Path.GetFileName(f).ToUpperInvariant());

    private T Read<T>(string file, Func<Stream, T> read)
    {
        using var stream = File.OpenRead(PathOf(file));
        return read(stream);
    }

    private static Dictionary<string, string> ReadReasons(string folder, string name, bool isThere)
    {
        var path = Path.Combine(folder, name);
        var all = new Dictionary<string, string>();
        foreach (var line in File.Exists(path) ? File.ReadAllLines(path).Where(l => !string.IsNullOrWhiteSpace(l)) : [])
        {
            if (line.Split(':', 2, StringSplitOptions.TrimEntries) is not [{ Length: > 0 } file, { Length: > 0 } reason] || File.Exists(Path.Combine(folder, file)) != isThere || !all.TryAdd(file, reason))
            {
                throw new FormatException($"「{path}」の行「{line}」は「ファイル名: 理由」の形でないか、そのファイルが{(isThere ? "ありません" : "あります")}。");
            }
        }

        return all;
    }
}

/// <summary>A film as pictures from the top row down, red first. The fourth byte is that of the file, or 255 when it has none.</summary>
internal sealed class OutputFilm(string path) : IDisposable
{
    private readonly AviReader _reader = AviReader.Open(File.OpenRead(path));
    private VideoCodec? _codec;

    /// <summary>The last picture that the codec has, as later ones may be made from it.</summary>
    private int _last = -1;
    private byte[] _bgra = [];

    public AviVideo Video => _reader.Video;

    public int Count => _reader.Count;

    public Image Picture(int number)
    {
        var (width, height, bytes) = (Video.Width, Video.Height, Video.BitsPerPixel / 8);
        var pixels = Video.Compression == 0 ? _reader.Read(number) : Decoded(number);
        if (Video.Compression != 0)
        {
            bytes = 4;
        }

        var row = (int)AviFormat.RowSize(width, bytes * 8);
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var from = pixels.AsSpan(((height - 1 - y) * row) + (x * bytes), bytes);
                var to = result.AsSpan(((y * width) + x) * 4, 4);
                (to[0], to[1], to[2], to[3]) = (from[2], from[1], from[0], bytes == 4 && Video.Compression == 0 ? from[3] : (byte)255);
            }
        }

        return new Image(width, height, result);
    }

    public void Dispose()
    {
        _codec?.Dispose();
        _reader.Dispose();
    }

    private byte[] Decoded(int number)
    {
        _codec ??= VideoCodec.Decompress(Video);
        if (_bgra.Length == 0)
        {
            _bgra = new byte[Video.Width * Video.Height * 4];
        }

        var first = number > _last ? _last + 1 : 0;
        for (var i = first; i <= number; i++)
        {
            // Nothing before a key picture is needed.
            if (Enumerable.Range(i + 1, number - i).Any(_reader.IsKey))
            {
                continue;
            }

            _codec.Decode(_reader.Read(i), _reader.IsKey(i), _bgra);
        }

        _last = number;
        return _bgra;
    }
}
