using System.Globalization;
using System.Numerics;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Compare;

/// <summary>The commands about recorded motions (motion.bin). A recording may be given as its folder.</summary>
internal static class MotionCommands
{
    private const int Passed = 0, Failed = 1;

    public const string Usage = """
                FacetStage.Compare motion <基準> <結果> [--runs <基準の何回目> <結果の何回目>] [--frames <0-300>] [--whole]
                    （--frames: このフレームがすべてあることを確かめて比べる。--whole: 整数のフレームだけを比べる。30fpsと60fpsの記録など）
                FacetStage.Compare motion-info <記録>
                FacetStage.Compare motion-offset <記録> --bone <名前> [--start 0] [--step 0.1]    （時刻と値のずれ。毎フレームXが一定量動くボーンを使う）
                FacetStage.Compare motion-value <記録> --bone <名前> --frames <10,20,…> [--model <0から>]
                FacetStage.Compare motion-camera <記録> --frames <10,20,…> [--distance <カメラと見る点の距離>]
                FacetStage.Compare motion-accessory <記録> --frames <10,20,…> [--accessory <0から>]
                FacetStage.Compare motion-project <PMM> <MMDのフォルダー> <結果.bin> [--like <記録>] [--physics]
                    （MMD互換プログラムが計算したボーン、モーフ、カメラ、照明、アクセサリを、記録と同じ形で書き出す。
                    --like: 記録と同じ時刻を計算し、追従するカメラとアクセサリだけは、記録のボーンに付ける。
                    --physics: PMMの設定のとおりに物理演算もする。付けなければ、しない）
                FacetStage.Compare sway <PMM> <MMDのフォルダー> <基準> [<結果>]
                    （髪やスカートの揺れの大きさを比べる。モデルごとに、結果÷基準の中央値が0.9～1.1なら合格。
                    <結果>が無ければ、MMD互換プログラムが物理演算をして、その動きと比べる）
        """;

    /// <summary>Null when the arguments name no command of this class or miss a value.</summary>
    /// <exception cref="CannotCompareException">The recordings cannot be compared or read.</exception>
    public static int? Run(string[] args) => args switch
    {
        ["motion", var reference, var actual, .. var rest] when CompareOptions.Read(rest) is { } options => Compare(reference, actual, options),
        ["motion-info", var path] => Info(path),
        ["motion-offset", var path, .. var rest] when Options(rest) is { } o && o.TryGetValue("--bone", out var bone) =>
            Offset(Longest(path), bone, Number(o, "--start", 0), Number(o, "--step", 0.1)),
        ["motion-value", var path, .. var rest] when Options(rest) is { } o && o.TryGetValue("--bone", out var bone) && o.TryGetValue("--frames", out var frames) =>
            Values(Longest(path), bone, (int)Number(o, "--model", 0), frames),
        ["motion-camera", var path, .. var rest] when Options(rest) is { } o && o.TryGetValue("--frames", out var frames) =>
            Camera(Longest(path), frames, o.TryGetValue("--distance", out var distance) ? Number(distance) : null),
        ["motion-accessory", var path, .. var rest] when Options(rest) is { } o && o.TryGetValue("--frames", out var frames) =>
            Accessory(Longest(path), (int)Number(o, "--accessory", 0), frames),
        ["motion-project", .. var rest, "--physics"] => WriteProject(rest, true),
        ["motion-project", .. var rest] => WriteProject(rest, false),
        ["sway", var pmm, var mmd, var reference] => Sway(pmm, mmd, reference, null),
        ["sway", var pmm, var mmd, var reference, var actual] => Sway(pmm, mmd, reference, actual),
        _ => null,
    };

    /// <param name="Runs">Which run of each recording, as typed; null for the longest.</param>
    private sealed record CompareOptions((string Reference, string Actual)? Runs, (int First, int Last)? Frames, bool Whole)
    {
        /// <summary>Null when something is not an option of the command.</summary>
        public static CompareOptions? Read(string[] args)
        {
            var options = new CompareOptions(null, null, false);
            while (args.Length > 0)
            {
                switch (args)
                {
                    case ["--runs", var a, var b, .. var rest]:
                        (options, args) = (options with { Runs = (a, b) }, rest);
                        break;
                    case ["--frames", var range, .. var rest]:
                        (options, args) = (options with { Frames = Range(range) }, rest);
                        break;
                    case ["--whole", .. var rest]:
                        (options, args) = (options with { Whole = true }, rest);
                        break;
                    default:
                        return null;
                }
            }

            return options;
        }

        private static (int, int) Range(string text) =>
            text.Split('-') is [var a, var b] && int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var first)
                && int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var last) && first <= last && last < 1_000_000
                ? (first, last)
                : throw new CannotCompareException($"フレームの範囲ではありません（例: 0-300）: {text}");
    }

    private static int Compare(string referencePath, string actualPath, CompareOptions options)
    {
        var (referenceLog, actualLog) = (Read(referencePath), Read(actualPath));
        var reference = options.Runs is { } a ? NumberedRun(referenceLog, referencePath, a.Reference) : referenceLog.LongestRun();
        var actual = options.Runs is { } b ? NumberedRun(actualLog, actualPath, b.Actual) : actualLog.LongestRun();
        if (options.Whole)
        {
            (reference, actual) = ([.. reference.Where(IsWhole)], [.. actual.Where(IsWhole)]);
        }

        var result = MotionCompare.Compare(reference, actual, options.Frames, referenceLog.FramesWithoutTime + actualLog.FramesWithoutTime);
        Console.WriteLine($"比べたフレーム: {result.ComparedFrames}（基準 {FramesOf(reference)}、結果 {FramesOf(actual)}{(options.Frames is var (from, to) ? $"、指定 {from}〜{to}" : "")}）");
        if (options.Frames is null && reference.Count > 0 && reference[0].Number > 0)
        {
            Console.WriteLine($"注意: 基準はフレーム {reference[0].Number} から始まっています。0から記録したはずなら、--frames 0-{reference[^1].Number} を付けて確かめてください。");
        }

        Console.WriteLine($"カメラが無いフレーム（モデルがすべて非表示）: {result.FramesWithoutCamera}");
        Console.WriteLine($"カメラが推定のフレーム: 基準 {result.GuessedInReference}、結果 {result.GuessedInActual}（エフェクトなどがモデルを画面以外へ描いたとき）");
        foreach (var problem in result.Problems)
        {
            Console.WriteLine($"比べられない所: {problem}");
        }

        if (result.Problems.Count == 0)
        {
            if (result.UnknownBones.Count == 0)
            {
                Line("ボーンの位置", result.WorstBone, MotionResult.BoneLimit, $"{result.BoneName}、フレーム {result.BoneFrame}");
                Line("ボーンから1離れた点", result.WorstTurned, MotionResult.BoneLimit, "向きの違いを含む");
            }

            Line("モーフ", result.WorstMorph, MotionResult.MorphLimit, $"{result.MorphName}、フレーム {result.MorphFrame}");
            Line("カメラ", result.WorstCamera, MotionResult.CameraLimit, "");
            Line("照明", result.WorstLight, MotionResult.LightLimit, "");
            Line("アクセサリ", result.WorstAccessory, MotionResult.AccessoryLimit, $"{result.AccessoryName}、フレーム {result.AccessoryFrame}");
        }

        if (result.UnknownBones.Count > 0)
        {
            const int shown = 10;
            Console.WriteLine($"計算されていないボーン: 基準 {result.UnknownBones.Count(b => b.IsInReference)}、結果 {result.UnknownBones.Count(b => !b.IsInReference)}（数でない値があり、比べられません。合格にはなりません）");
            foreach (var bone in result.UnknownBones.Take(shown))
            {
                Console.WriteLine($"  {(bone.IsInReference ? "基準" : "結果")}の {bone.Model} {bone.Bone}: フレーム {bone.Frame} から {bone.Frames} フレーム");
            }

            if (result.UnknownBones.Count > shown)
            {
                Console.WriteLine($"  ほか {result.UnknownBones.Count - shown}");
            }
        }

        if (result.WorstBones.Count > 0)
        {
            Console.WriteLine("違いの大きいボーン（位置、1離れた点、フレーム、名前）:");
            foreach (var bone in result.WorstBones)
            {
                Console.WriteLine($"  {F(bone.Position)} {F(bone.Turned)}  {bone.Frame,5}  {bone.Model} {bone.Bone}{(bone.Displayed ? "" : "（非表示中）")}");
            }
        }

        if (result.Problems.Count > 0)
        {
            throw new CannotCompareException("足りない物や合わない物があります。上の「比べられない所」を見てください。");
        }

        Console.WriteLine(result.Passed ? "合格" : "不合格");
        return result.Passed ? Passed : Failed;

        static void Line(string what, double value, double limit, string note) =>
            Console.WriteLine($"{what}の最大の差: {F(value)}（基準 {limit} 以下{(note.Length > 0 && value > 0 ? $"、{note}" : "")}）");
    }

    private static int Info(string path)
    {
        var log = Read(path);
        Console.WriteLine($"記録: {log.Frames.Count} 件{(log.IsCut ? "（最後の1件は途中で切れているため除きました）" : "")}");
        Console.WriteLine($"時刻不明 {log.FramesWithoutTime} 件");
        var runs = log.Runs();
        for (var i = 0; i < runs.Count; i++)
        {
            var numbers = runs[i].Select(f => f.Number).ToHashSet();
            var gaps = numbers.Max() - numbers.Min() + 1 - numbers.Count;
            var between = runs[i].Count(f => !IsWhole(f));
            Console.WriteLine($"{i + 1}回目: フレーム {FramesOf(runs[i])}、{runs[i].Count} 件、抜け {gaps}、半端な時刻 {between}"
                + $"、カメラ不明 {runs[i].Count(f => f.Camera is null)}、照明不明 {runs[i].Count(f => f.Light is null)}"
                + $"、カメラ推定 {runs[i].Count(f => f.Camera is { IsOnBackBuffer: false })}");
        }

        foreach (var model in log.Frames.SelectMany(f => f.Models).Select(m => m.Model).Distinct(ReferenceEqualityComparer.Instance).Cast<MotionModel>())
        {
            Console.WriteLine($"モデル: {model.File}（ボーン {model.Bones.Length}、モーフ {model.Morphs.Length}）");
        }

        foreach (var file in log.Frames.SelectMany(f => f.Accessories).Select(a => a.File).Distinct())
        {
            Console.WriteLine($"アクセサリ: {file}");
        }

        return Passed;
    }

    /// <summary>Which frame the bone's X belongs to, minus the frame that the time says.</summary>
    private static int Offset(IReadOnlyList<MotionFrame> run, string name, double start, double step)
    {
        // The bone stands still before its first key and after its last one: the frames there say nothing, nor do the two at the edge.
        var places = run.Select(f => (double)Bone(f, name, null).Translation.X).ToArray();
        bool IsStill(int i) => Math.Abs(places[i] - places[i - 1]) < Math.Abs(step) * 0.001;
        var (first, last) = (1, run.Count - 2);
        while (first < run.Count && IsStill(first))
        {
            first++;
        }

        while (last > 0 && IsStill(last + 1))
        {
            last--;
        }

        if (step == 0 || last - first < 2)
        {
            throw new CannotCompareException("動いているフレームが足りません。");
        }

        double Ahead(int i) => ((places[i] - start) / step) - (run[i].Time * 30.0);
        var chosen = Enumerable.Range(first, last - first + 1).ToList();
        var typical = Math.Round(Median(chosen.Select(Ahead)) * 2) / 2;
        var off = chosen.Where(i => !(Math.Abs(Ahead(i) - typical) < 0.01)).ToList();
        var hidden = off.Where(i => IsStill(i) && run[i].Models.Any(m => !m.Displayed && m.Model.Bones.Contains(name))).ToList();
        off = [.. off.Except(hidden)];
        Console.WriteLine($"見たフレーム: {run[first].Number}〜{run[last].Number}（{chosen.Count} 件。両端の動いていない所は除く）");
        Console.WriteLine($"参考: 画面へ出した時の時刻は、描いた時より {F(Median(chosen.Select(i => (run[i].PresentTime - run[i].Time) * 30.0)))} フレーム後");
        Console.WriteLine($"非表示の間に値が止まっているフレーム: {hidden.Count}{(hidden.Count > 0 ? $"（{run[hidden[0]].Number}〜{run[hidden[^1]].Number}）" : "")}");
        var words = typical == 0 ? "時刻と値は合っています。" : string.Create(CultureInfo.InvariantCulture, $"値は時刻より {Math.Abs(typical)} フレーム{(typical > 0 ? "先" : "前")}のものです。");
        if (off.Count > 0)
        {
            Console.WriteLine($"ずれが一定ではありません。多くのフレームでは、{words}違うのは {off.Count} フレーム: "
                + string.Join("、", off.Take(10).Select(i => $"{run[i].Number}（{F(Ahead(i))}）")) + (off.Count > 10 ? "…" : ""));
            return Failed;
        }

        Console.WriteLine(words);
        return typical == 0 ? Passed : Failed;
    }

    private static int Values(IReadOnlyList<MotionFrame> run, string name, int model, string frames)
    {
        foreach (var (text, frame) in Chosen(run, frames))
        {
            var world = Bone(frame, name, model);
            Matrix4x4.Decompose(world, out _, out var turn, out var place);
            var angle = 2 * Math.Atan2(new Vector3(turn.X, turn.Y, turn.Z).Length(), Math.Abs(turn.W)) * 180 / Math.PI;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"フレーム {text}: 位置 {place.X:F4} {place.Y:F4} {place.Z:F4}  回転 {angle:F3}度 (x {turn.X:F5} y {turn.Y:F5} z {turn.Z:F5} w {turn.W:F5})"));
        }

        return Passed;
    }

    private static int Camera(IReadOnlyList<MotionFrame> run, string frames, double? distance)
    {
        foreach (var (text, frame) in Chosen(run, frames))
        {
            var camera = frame.Camera ?? throw new CannotCompareException($"フレーム {text} はカメラが分かりません。");
            if (!Matrix4x4.Invert(camera.World * camera.View, out var place))
            {
                throw new CannotCompareException($"フレーム {text} のカメラの行列が正しくありません。");
            }

            // The rows of the camera's own matrix: right, up, forward, position.
            var perspective = camera.Projection.M34 != 0;
            var forward = new Vector3(place.M31, place.M32, place.M33);
            Console.WriteLine($"フレーム {text}: 位置 {V(place.Translation)}{(distance is { } d ? $"  見る点 {V(place.Translation + (forward * (float)d))}" : "")}  前 {V(forward)}  上 {V(new(place.M21, place.M22, place.M23))}"
                + (perspective ? $"  遠近オン 視野角 {D(2 * Math.Atan(1 / camera.Projection.M22) * 180 / Math.PI)}度" : $"  遠近オフ 高さ {D(2 / camera.Projection.M22)}")
                + (frame.Light is { } light ? $"  照明の向き {V(light.Direction)} 色 {V(new(light.Specular.X, light.Specular.Y, light.Specular.Z))}" : "  照明は不明"));
        }

        return Passed;
    }

    private static int Accessory(IReadOnlyList<MotionFrame> run, int index, string frames)
    {
        foreach (var (text, frame) in Chosen(run, frames))
        {
            var accessory = frame.Accessories.ElementAtOrDefault(index)
                ?? throw new CannotCompareException($"フレーム {text} に {index} 番のアクセサリがありません。");
            var m = accessory.World;
            Console.WriteLine($"フレーム {text}: {accessory.File}{(accessory.Displayed ? "" : "（非表示）")}");
            Console.WriteLine($"  行列 X軸 {V(new(m.M11, m.M12, m.M13))}  Y軸 {V(new(m.M21, m.M22, m.M23))}  Z軸 {V(new(m.M31, m.M32, m.M33))}  位置 {V(m.Translation)}");
            Console.WriteLine($"  パネルの値 X Y Z Rx Ry Rz Si Tr: {string.Join(' ', accessory.Values.Select(v => D(v)))}");
        }

        return Passed;
    }

    private static int Sway(string pmm, string mmdFolder, string reference, string? actual)
    {
        var recorded = Read(reference);
        SwayResult result;
        try
        {
            var project = Load(pmm, mmdFolder);
            var physics = actual is null ? new ProjectPhysics(project) : null;
            var log = actual is null ? new ProjectMotionLog(project, physics).Like(recorded.LongestRun()) : Read(actual);
            Warn(physics?.Warnings ?? []);
            result = SwayCompare.Compare(recorded, log, [.. project.Models.Select(m => m.Model.Data)]);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CannotCompareException($"揺れを比べられません: {pmm}（{e.Message}）");
        }

        foreach (var problem in result.Problems)
        {
            Console.WriteLine($"問題: {problem}");
        }

        if (result.LeftOut > 0)
        {
            Console.WriteLine($"注意: 記録の長さが違うため、長いほうの終わりの {result.LeftOut} フレームは比べていません。");
        }

        foreach (var model in result.Models)
        {
            Console.WriteLine($"{model.Model}: 中央値 {Text(model.Median)}（{model.Bones.Count} ボーン）{(model.Passed ? "合格" : "不合格")}");
            foreach (var bone in model.Worst)
            {
                Console.WriteLine($"    {Text(bone.Ratio)} = {Text(bone.Actual)} / {Text(bone.Reference)}  {bone.Bone}");
            }
        }

        Console.WriteLine(result.Passed ? "合格" : "不合格");
        return result.Passed ? Passed : Failed;

        static string Text(double value) => value.ToString("F3", CultureInfo.InvariantCulture);
    }

    private static Project Load(string pmm, string mmdFolder)
    {
        var project = Project.Load(pmm, new AssetLocator(mmdFolder, pmm));
        Warn(project.Warnings);
        return project;
    }

    private static void Warn(IEnumerable<string> warnings)
    {
        foreach (var warning in warnings)
        {
            Console.WriteLine($"注意: {warning}");
        }
    }

    private static int? WriteProject(string[] args, bool hasPhysics) => args switch
    {
        [var pmm, var mmd, var result] => WriteProject(pmm, mmd, result, null, hasPhysics),
        [var pmm, var mmd, var result, "--like", var recording] => WriteProject(pmm, mmd, result, recording, hasPhysics),
        _ => null,
    };

    private static int WriteProject(string pmm, string mmdFolder, string result, string? recording, bool hasPhysics)
    {
        try
        {
            var project = Load(pmm, mmdFolder);
            var physics = hasPhysics ? new ProjectPhysics(project) : null;
            var own = new ProjectMotionLog(project, physics);
            var log = recording is null ? own.All() : own.Like(Longest(recording));
            Warn(physics?.Warnings ?? []);
            if (own.IsCutShort)
            {
                Console.WriteLine("注意: IKの計算が多すぎるモデルがあるため、途中で打ち切ったフレームがあります。");
            }

            using var file = File.Create(result);
            var writer = new MotionLogWriter(file);
            foreach (var frame in log.Frames)
            {
                writer.Write(frame);
            }

            Console.WriteLine($"書き出しました: {result}（フレーム {FramesOf(log.Frames)}）");
            return Passed;
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CannotCompareException($"PMMの動きを書き出せません: {pmm}（{e.Message}）");
        }
    }

    private static IEnumerable<(string Text, MotionFrame Frame)> Chosen(IReadOnlyList<MotionFrame> run, string frames) =>
        frames.Split(',').Select(text => (text, run.FirstOrDefault(f => Math.Abs((f.Time * 30.0) - Number(text)) < 0.01)
            ?? throw new CannotCompareException($"フレーム {text} の記録がありません。")));

    private static Matrix4x4 Bone(MotionFrame frame, string name, int? model)
    {
        foreach (var state in frame.Models.Where((_, i) => model is null || i == model))
        {
            var index = Array.IndexOf(state.Model.Bones, name);
            if (index >= 0)
            {
                return state.Bones[index];
            }
        }

        throw new CannotCompareException($"フレーム {frame.Number} に「{name}」というボーンがありません。");
    }

    private static bool IsWhole(MotionFrame frame) => Math.Abs((frame.Time * 30.0) - frame.Number) <= 0.01;

    private static IReadOnlyList<MotionFrame> Longest(string path) => Read(path).LongestRun();

    private static IReadOnlyList<MotionFrame> NumberedRun(MotionLog log, string path, string number)
    {
        var runs = log.Runs();
        var index = Number(number) - 1;
        return index >= 0 && index < runs.Count && index == Math.Floor(index)
            ? runs[(int)index]
            : throw new CannotCompareException($"{path} に {number} 回目はありません（{runs.Count} 回分あります）。");
    }

    private static MotionLog Read(string path)
    {
        try
        {
            return MotionLog.Read(Directory.Exists(path) ? Path.Combine(path, "motion.bin") : path);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CannotCompareException($"記録を読み込めません: {path}（{e.Message}）");
        }
    }

    private static Dictionary<string, string>? Options(string[] args) =>
        args.Length % 2 == 0 && args.Where((_, i) => i % 2 == 0).All(a => a.StartsWith("--", StringComparison.Ordinal))
            ? args.Chunk(2).GroupBy(p => p[0]).ToDictionary(p => p.Key, p => p.Last()[1])
            : null;

    private static double Number(Dictionary<string, string> options, string name, double otherwise) =>
        options.TryGetValue(name, out var text) ? Number(text) : otherwise;

    private static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new CannotCompareException($"数値ではありません: {text}");

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static string FramesOf(IReadOnlyList<MotionFrame> run) => run.Count == 0 ? "なし" : $"{run[0].Number}〜{run[^1].Number}";

    private static string V(Vector3 v) => $"({D(v.X)} {D(v.Y)} {D(v.Z)})";

    private static string D(double value) => (Math.Round(value, 4) + 0.0).ToString("F4", CultureInfo.InvariantCulture);

    private static string F(double value) => value.ToString("F6", CultureInfo.InvariantCulture);
}
