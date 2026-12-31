using System.Numerics;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Compare;

/// <summary>How far a bone swings that physics moves: the root mean square of its distance to its middle place, both as its bearer sees them.</summary>
public sealed record BoneSway(string Bone, double Reference, double Actual)
{
    public double Ratio => Actual / Reference;
}

/// <param name="Median">Of the ratios of all <paramref name="Bones"/>; not a number when there are none.</param>
/// <param name="Bones">Those that swing enough in the reference to say anything, the ones that are furthest off first.</param>
public sealed record ModelSway(string Model, double Median, IReadOnlyList<BoneSway> Bones)
{
    public const double LowestMedian = 0.9, HighestMedian = 1.1;

    public IEnumerable<BoneSway> Worst => Bones.Take(10);
    public bool Passed => Median is >= LowestMedian and <= HighestMedian;
}

/// <param name="Models">Those with swinging bones, in the order of the recordings.</param>
/// <param name="Problems">What could not be compared. Never a pass.</param>
/// <param name="LeftOut">Frames at the end of the longer recording that the other one does not have.</param>
public sealed record SwayResult(IReadOnlyList<ModelSway> Models, IReadOnlyList<string> Problems, int LeftOut = 0)
{
    public bool Passed => Problems.Count == 0 && Models.Count > 0 && Models.All(m => m.Passed);
}

/// <summary>
/// Compares how strongly hair and clothes swing in two recordings of the same motion. The bones cannot be compared one frame with the other, as
/// <see cref="MotionCompare"/> does, because physics never runs the same twice in MMD.
/// </summary>
public static class SwayCompare
{
    /// <summary>What swings less in the reference is left out: a ratio of two such small numbers says nothing.</summary>
    public const double SmallestSway = 0.05;

    /// <summary>So many frames one recording may be longer, but not more than a tenth of it: MMD's go on for some after the last key.</summary>
    public const int MostLeftOut = 10;

    /// <summary>Compares the longest run of each, as far as both go; they must begin at the same time.</summary>
    /// <param name="models">The models of the recordings in their order, as a recording does not tell which bones physics moves.</param>
    public static SwayResult Compare(MotionLog reference, MotionLog actual, IReadOnlyList<ModelData> models)
    {
        var (a, b) = (reference.LongestRun(), actual.LongestRun());
        var (common, leftOut) = (Math.Min(a.Count, b.Count), Math.Abs(a.Count - b.Count));
        if (common == 0 || leftOut > Math.Min(MostLeftOut, (common + leftOut) / 10) || a.Zip(b).Any(f => !FrameTime.IsSame(f.First.Time, f.Second.Time)))
        {
            return new([], [$"同じ時刻の記録ではありません（基準 {a.Count} フレーム、結果 {b.Count} フレーム）。"]);
        }

        (a, b) = ([.. a.Take(common)], [.. b.Take(common)]);
        bool HasOtherModels(MotionFrame frame) => !frame.Models.Select(m => m.Bones.Length).SequenceEqual(models.Select(m => m.Bones.Length));
        if (a.Concat(b).Any(HasOtherModels))
        {
            return new([], ["記録のモデルが、PMMのモデルと違います。"]);
        }

        var results = new List<ModelSway>();
        for (var i = 0; i < models.Count; i++)
        {
            var bones = new List<BoneSway>();
            foreach (var (bone, bearer) in Swinging(models[i]))
            {
                var sway = new BoneSway(models[i].Bones[bone].Name, Sway(a, i, bone, bearer), Sway(b, i, bone, bearer));
                if (!(sway.Reference < SmallestSway))
                {
                    bones.Add(sway);
                }
            }

            if (bones.Count > 0)
            {
                bones = [.. bones.OrderByDescending(s => double.IsFinite(Math.Log(s.Ratio)) ? Math.Abs(Math.Log(s.Ratio)) : double.PositiveInfinity)];
                results.Add(new(Path.GetFileName(a[0].Models[i].Model.File), Median([.. bones.Select(s => s.Ratio)]), bones));
            }
        }

        return new(results, results.Count > 0 ? [] : ["基準に、物理演算で揺れるボーンがありません。"], leftOut);
    }

    /// <summary>The bones that physics moves, each with the nearest one above that it does not move; -1 for none.</summary>
    private static IEnumerable<(int Bone, int Bearer)> Swinging(ModelData model)
    {
        var moved = model.RigidBodies.Where(b => b.Mode != 0 && (uint)b.Bone < (uint)model.Bones.Length).Select(b => b.Bone).ToHashSet();
        var parents = new int[model.Bones.Length];
        foreach (var step in BoneOrder.Of(model, []))
        {
            parents[step.Bone] = step.Parent;
        }

        foreach (var bone in moved.Order())
        {
            var bearer = parents[bone];
            while (moved.Contains(bearer))
            {
                bearer = parents[bearer];
            }

            yield return (bone, bearer);
        }
    }

    private static double Sway(IReadOnlyList<MotionFrame> frames, int model, int bone, int bearer)
    {
        var places = new Vector3[frames.Count];
        for (var i = 0; i < places.Length; i++)
        {
            var bones = frames[i].Models[model].Bones;
            var toBearer = Matrix4x4.Identity;
            if (bearer >= 0 && !Matrix4x4.Invert(bones[bearer], out toBearer))
            {
                return double.NaN;
            }

            places[i] = Vector3.Transform(bones[bone].Translation, toBearer);
        }

        var (x, y, z) = (places.Average(p => (double)p.X), places.Average(p => (double)p.Y), places.Average(p => (double)p.Z));
        return Math.Sqrt(places.Average(p => Square(p.X - x) + Square(p.Y - y) + Square(p.Z - z)));

        static double Square(double d) => d * d;
    }

    private static double Median(double[] values)
    {
        if (values.Any(double.IsNaN))
        {
            return double.NaN;
        }

        Array.Sort(values);
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
    }
}
