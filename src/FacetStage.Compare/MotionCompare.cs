using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Compare;

/// <summary>Where one bone is furthest off.</summary>
/// <param name="Position">Distance between the two positions of the bone.</param>
/// <param name="Turned">Largest distance between the two places of a point one unit from the bone, on any of its three axes.</param>
/// <param name="Displayed">Whether the reference showed the model in that frame.</param>
public sealed record BoneDifference(string Model, string Bone, int Frame, double Position, double Turned, bool Displayed)
{
    public double Largest => Math.Max(Position, Turned);
}

/// <summary>A bone of which a recording does not say where it is: some of its numbers are none.</summary>
/// <param name="Frame">The first one.</param>
/// <param name="Frames">In how many of the compared frames.</param>
public sealed record UnknownBone(string Model, string Bone, bool IsInReference, int Frame, int Frames);

/// <summary>
/// The largest differences of two recordings. When anything is missing, <see cref="Problems"/> says what, and the worst values are
/// infinite, so that nobody who looks only at them takes it for a pass.
/// </summary>
/// <param name="WorstBone">Largest distance between two bone positions; infinite when there are <see cref="UnknownBones"/>.</param>
/// <param name="WorstCamera">Largest difference between two numbers of the view (with MMD's world matrix) or projection.</param>
public sealed record MotionResult(
    double WorstBone, string BoneName, int BoneFrame, double WorstMorph, string MorphName, int MorphFrame, double WorstCamera)
{
    public const double BoneLimit = 0.001, MorphLimit = 0.0001, CameraLimit = 0.001, LightLimit = 0.001, AccessoryLimit = 0.001;

    /// <summary>See <see cref="BoneDifference.Turned"/>.</summary>
    public double WorstTurned { get; init; }
    public double WorstLight { get; init; }

    /// <summary>Largest difference in place (as for bones, with the size) or in a number of the panel.</summary>
    public double WorstAccessory { get; init; }
    public string AccessoryName { get; init; } = "";
    public int AccessoryFrame { get; init; }

    /// <summary>Up to ten different bones that are not equal, the worst first, judged by the frames in which both are known.</summary>
    public IReadOnlyList<BoneDifference> WorstBones { get; init; } = [];

    /// <summary>What could not be compared. Never a pass.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
    public int ComparedFrames { get; init; }

    /// <summary>Compared frames for which the reference has no camera, because all its models were hidden.</summary>
    public int FramesWithoutCamera { get; init; }

    /// <summary>Compared frames whose models an effect drew into a texture, so that the camera is only the best guess.</summary>
    public int GuessedInReference { get; init; }
    public int GuessedInActual { get; init; }

    /// <summary>Bones without a place in some compared frame, at most one entry for each side. Never a pass; the other bones and values are judged all the same.</summary>
    public IReadOnlyList<UnknownBone> UnknownBones { get; init; } = [];

    public bool Passed => Problems.Count == 0 && UnknownBones.Count == 0 && WorstBone <= BoneLimit && WorstTurned <= BoneLimit && WorstMorph <= MorphLimit
        && WorstCamera <= CameraLimit && WorstLight <= LightLimit && WorstAccessory <= AccessoryLimit;
}

/// <summary>Compares two recordings of the same motion. Frames belong together by time, models and accessories by their order.</summary>
public static class MotionCompare
{
    private const int WorstCount = 10;

    /// <summary>Compares the longest run of each. Entries without a time are a problem: nobody knows where they belong.</summary>
    public static MotionResult Compare(MotionLog reference, MotionLog actual) =>
        Compare(reference.LongestRun(), actual.LongestRun(), withoutTime: reference.FramesWithoutTime + actual.FramesWithoutTime);

    /// <param name="reference">One entry per time, in the order of time, as <see cref="MotionLog.Runs"/> gives them.</param>
    /// <param name="actual">The same.</param>
    /// <param name="expected">Compare only these frames, and expect every whole one of them. Null for what is there.</param>
    /// <param name="withoutTime">Number of entries left out because their time is unknown.</param>
    public static MotionResult Compare(
        IReadOnlyList<MotionFrame> reference, IReadOnlyList<MotionFrame> actual, (int First, int Last)? expected = null, int withoutTime = 0)
    {
        var comparison = new Comparison(expected, withoutTime);
        if (expected is var (first, last))
        {
            bool IsInside(MotionFrame f) => f.Time * 30.0 > first - 0.01 && f.Time * 30.0 < last + 0.01;
            (reference, actual) = ([.. reference.Where(IsInside)], [.. actual.Where(IsInside)]);
        }

        var pairs = comparison.Match(reference, actual);
        foreach (var (a, b) in pairs)
        {
            comparison.CompareFrames(a, b);
        }

        return comparison.Result(pairs.Count);
    }

    private sealed class Comparison((int First, int Last)? expected, int withoutTime)
    {
        private readonly List<string> _problems = withoutTime == 0 ? [] : [$"時刻が分からない記録が {withoutTime} 件あります。"];
        private readonly Dictionary<(int Model, int Bone), BoneDifference> _bones = [];
        private readonly Dictionary<(int Model, int Bone, bool IsInReference), UnknownBone> _unknown = [];
        private Worst _position, _turned, _morph, _camera, _light, _accessory;
        private int _hiddenWithoutCamera, _cameraMissing, _lightMissing, _guessedInReference, _guessedInActual, _frame;
        private bool _hasModel, _hasCamera;

        public List<(MotionFrame Reference, MotionFrame Actual)> Match(IReadOnlyList<MotionFrame> reference, IReadOnlyList<MotionFrame> actual)
        {
            var pairs = new List<(MotionFrame, MotionFrame)>();
            var (missing, extra) = (new List<int>(), new List<int>());
            var (i, k) = (0, 0);
            while (i < reference.Count || k < actual.Count)
            {
                if (i < reference.Count && k < actual.Count && FrameTime.IsSame(reference[i].Time, actual[k].Time))
                {
                    pairs.Add((reference[i++], actual[k++]));
                }
                else if (k == actual.Count || (i < reference.Count && reference[i].Time < actual[k].Time))
                {
                    missing.Add(reference[i++].Number);
                }
                else
                {
                    extra.Add(actual[k++].Number);
                }
            }

            if (reference.Count == 0 || actual.Count == 0)
            {
                Problem($"{(reference.Count == 0 ? "基準" : "結果")}に記録がありません。");
            }

            Missing("結果に無いフレーム", missing);
            Missing("基準に無いフレーム", extra);
            var numbers = pairs.Select(p => p.Item1.Number).ToList();
            if (expected is var (first, last))
            {
                Missing("どちらにも無いフレーム", [.. Enumerable.Range(first, last - first + 1).Except(numbers).Except(missing).Except(extra)]);
                return pairs;
            }

            Missing("どちらにも無いフレーム", [.. numbers.Zip(numbers.Skip(1)).SelectMany(n => Enumerable.Range(n.First + 1, Math.Max(0, n.Second - n.First - 1)))]);
            return pairs;
        }

        public void CompareFrames(MotionFrame reference, MotionFrame actual)
        {
            _frame = reference.Number;
            _hasModel |= reference.Models.Length > 0;
            if (HasSameCount("モデル", reference.Models.Length, actual.Models.Length))
            {
                for (var i = 0; i < reference.Models.Length; i++)
                {
                    CompareModels(i, reference.Models[i], actual.Models[i]);
                }
            }

            if (HasSameCount("アクセサリ", reference.Accessories.Length, actual.Accessories.Length))
            {
                for (var i = 0; i < reference.Accessories.Length; i++)
                {
                    CompareAccessories(reference.Accessories[i], actual.Accessories[i]);
                }
            }

            var isShown = Array.Exists(reference.Models, m => m.Displayed);
            CompareCameras(reference.Camera, actual.Camera, isShown);
            CompareLights(reference.Light, actual.Light, isShown);
        }

        public MotionResult Result(int frames)
        {
            if (frames > 0 && !_hasModel)
            {
                Problem("どのフレームにもモデルがありません。");
            }
            else if (frames > 0 && !_hasCamera && _cameraMissing == 0)
            {
                Problem("どのフレームにもカメラがありません。");
            }

            Unknown("カメラ", _cameraMissing);
            Unknown("照明", _lightMissing);

            var isWhole = _problems.Count == 0;
            double Value(Worst worst) => isWhole ? worst.Value : double.PositiveInfinity;
            return new MotionResult(
                Value(_position), _position.Name, _position.Frame, Value(_morph), _morph.Name, _morph.Frame, Value(_camera))
            {
                WorstTurned = Value(_turned),
                WorstLight = Value(_light),
                WorstAccessory = Value(_accessory),
                AccessoryName = _accessory.Name,
                AccessoryFrame = _accessory.Frame,
                WorstBones = [.. _bones.Values.OrderByDescending(b => b.Largest).Take(WorstCount)],
                Problems = _problems,
                ComparedFrames = frames,
                FramesWithoutCamera = _hiddenWithoutCamera,
                GuessedInReference = _guessedInReference,
                GuessedInActual = _guessedInActual,
                UnknownBones = [.. _unknown.OrderBy(u => u.Key).Select(u => u.Value)],
            };
        }

        private void CompareModels(int index, MotionModelState reference, MotionModelState actual)
        {
            var name = FileName(reference.Model.File);
            if (!HasSameName("モデル", name, FileName(actual.Model.File))
                || !HasSameNames($"{name} のボーン", reference.Model.Bones, actual.Model.Bones)
                || !HasSameNames($"{name} のモーフ", reference.Model.Morphs, actual.Model.Morphs))
            {
                return;
            }

            CompareDisplay(name, reference.Displayed, actual.Displayed);
            for (var i = 0; i < reference.Bones.Length; i++)
            {
                var bone = reference.Model.Bones[i];
                var (position, turned) = Distances(reference.Bones[i], actual.Bones[i]);
                var isUnknown = IsUnknown(i, reference.Bones[i], true) | IsUnknown(i, actual.Bones[i], false);
                _position.Add(isUnknown ? double.PositiveInfinity : position, bone, _frame);
                _turned.Add(isUnknown ? double.PositiveInfinity : turned, bone, _frame);
                if (isUnknown)
                {
                    continue;    // it would hide by how much the others are off
                }

                var difference = new BoneDifference(name, bone, _frame, position, turned, reference.Displayed);
                if (difference.Largest > (_bones.TryGetValue((index, i), out var worst) ? worst.Largest : 0))
                {
                    _bones[(index, i)] = difference;
                }
            }

            for (var i = 0; i < reference.Morphs.Length; i++)
            {
                _morph.Add(Difference(reference.Morphs[i], actual.Morphs[i]), reference.Model.Morphs[i], _frame);
            }

            bool IsUnknown(int bone, in Matrix4x4 world, bool isInReference)
            {
                if (IsFinite(world))
                {
                    return false;
                }

                var key = (index, bone, isInReference);
                _unknown[key] = _unknown.TryGetValue(key, out var known)
                    ? known with { Frames = known.Frames + 1 }
                    : new UnknownBone(name, reference.Model.Bones[bone], isInReference, _frame, 1);
                return true;
            }
        }

        private void CompareAccessories(MotionAccessoryState reference, MotionAccessoryState actual)
        {
            var name = FileName(reference.File);
            if (!HasSameName("アクセサリ", name, FileName(actual.File)))
            {
                return;
            }

            CompareDisplay(name, reference.Displayed, actual.Displayed);
            var (position, turned) = Distances(reference.World, actual.World);
            _accessory.Add(Math.Max(position, turned), name, _frame);
            _accessory.Add(Largest(reference.Values, actual.Values), name, _frame);
        }

        private void CompareCameras(MotionCamera? reference, MotionCamera? actual, bool isShown)
        {
            _hasCamera |= reference is not null;
            _guessedInReference += reference is { IsOnBackBuffer: false } ? 1 : 0;
            _guessedInActual += actual is { IsOnBackBuffer: false } ? 1 : 0;
            if (reference is null)
            {
                _cameraMissing += isShown ? 1 : 0;
                _hiddenWithoutCamera += isShown ? 0 : 1;
            }
            else if (actual is null)
            {
                Problem("結果のカメラが分からないフレームがあります", _frame);
            }
            else
            {
                _camera.Add(Largest(Numbers(reference.World * reference.View), Numbers(actual.World * actual.View)), "", _frame);
                _camera.Add(Largest(Numbers(reference.Projection), Numbers(actual.Projection)), "", _frame);
            }
        }

        private void CompareLights(MotionLight? reference, MotionLight? actual, bool isShown)
        {
            if (reference is null)
            {
                _lightMissing += isShown ? 1 : 0;
                return;
            }

            if (actual is null)
            {
                Problem("結果の照明が分からないフレームがあります", _frame);
                return;
            }

            _light.Add(Largest(Numbers(reference), Numbers(actual)), "", _frame);
        }

        private void CompareDisplay(string name, bool reference, bool actual)
        {
            if (reference != actual)
            {
                Problem($"{name} の表示と非表示が違います", _frame);
            }
        }

        private bool HasSameCount(string what, int reference, int actual)
        {
            if (reference != actual)
            {
                Problem($"{what}の数が違います（基準 {reference}、結果 {actual}）", _frame);
            }

            return reference == actual;
        }

        private bool HasSameName(string what, string reference, string actual)
        {
            var same = string.Equals(reference, actual, StringComparison.OrdinalIgnoreCase);
            if (!same)
            {
                Problem($"{what}が違います（基準 {reference}、結果 {actual}）", _frame);
            }

            return same;
        }

        private bool HasSameNames(string what, string[] reference, string[] actual)
        {
            if (ReferenceEquals(reference, actual))
            {
                return true;
            }

            if (reference.Length != actual.Length)
            {
                Problem($"{what}の数が違います（基準 {reference.Length}、結果 {actual.Length}）", _frame);
                return false;
            }

            for (var i = 0; i < reference.Length; i++)
            {
                if (reference[i] != actual[i])
                {
                    Problem($"{what}{i}番の名前が違います（基準 {reference[i]}、結果 {actual[i]}）", _frame);
                    return false;
                }
            }

            return true;
        }

        /// <summary>Two recordings that both know nothing are equal, but prove nothing.</summary>
        private void Unknown(string what, int frames)
        {
            if (frames > 0)
            {
                _problems.Add($"モデルが見えているのに、基準の{what}が分からないフレームが {frames} あります。");
            }
        }

        private void Missing(string what, List<int> frames)
        {
            if (frames.Count > 0)
            {
                _problems.Add($"{what}が {frames.Count} あります: {string.Join("、", frames.Take(10))}{(frames.Count > 10 ? "…" : "")}");
            }
        }

        /// <summary>Notes what also goes on in later frames only once.</summary>
        private void Problem(string text, int? frame = null)
        {
            if (!_problems.Exists(p => p.StartsWith(text, StringComparison.Ordinal)))
            {
                _problems.Add(frame is null ? text : $"{text}。最初はフレーム {frame}");
            }
        }
    }

    private record struct Worst(double Value, string? NameOrNull, int Frame)
    {
        public readonly string Name => NameOrNull ?? "";

        public void Add(double value, string name, int frame)
        {
            if (value > Value)
            {
                (Value, NameOrNull, Frame) = (value, name, frame);
            }
        }
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>The distance of the positions, and the largest one of the points one unit along each axis.</summary>
    private static (double Position, double Turned) Distances(in Matrix4x4 a, in Matrix4x4 b)
    {
        if (a == b)
        {
            return (0, 0);
        }

        var move = a.Translation - b.Translation;
        var turned = Math.Max(
            Length(new Vector3(a.M11 - b.M11, a.M12 - b.M12, a.M13 - b.M13) + move), Math.Max(
            Length(new Vector3(a.M21 - b.M21, a.M22 - b.M22, a.M23 - b.M23) + move),
            Length(new Vector3(a.M31 - b.M31, a.M32 - b.M32, a.M33 - b.M33) + move)));
        return (Length(move), turned);
    }

    /// <summary>A number that is not one counts as infinitely far off, also from its like.</summary>
    private static double Length(Vector3 v) => Finite(Math.Sqrt(((double)v.X * v.X) + ((double)v.Y * v.Y) + ((double)v.Z * v.Z)));

    private static double Difference(float a, float b) => Finite(Math.Abs((double)a - b));

    private static double Finite(double value) => double.IsNaN(value) ? double.PositiveInfinity : value;

    private static bool IsFinite(in Matrix4x4 m) => float.IsFinite(
        m.M11 + m.M12 + m.M13 + m.M14 + m.M21 + m.M22 + m.M23 + m.M24 + m.M31 + m.M32 + m.M33 + m.M34 + m.M41 + m.M42 + m.M43 + m.M44);

    private static double Largest(float[] a, float[] b) => a.Zip(b, Difference).Max();

    private static float[] Numbers(Matrix4x4 m) =>
        [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];

    private static float[] Numbers(MotionLight light) =>
        [.. Numbers(light.Diffuse), .. Numbers(light.Ambient), .. Numbers(light.Specular), light.Direction.X, light.Direction.Y, light.Direction.Z];

    private static float[] Numbers(Vector4 v) => [v.X, v.Y, v.Z, v.W];
}
