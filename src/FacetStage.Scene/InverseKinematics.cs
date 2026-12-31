using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>One IK of a model, prepared so that solving it needs no more looking up.</summary>
internal sealed class IkChain
{
    /// <summary>No real model has more; a file may name thousands.</summary>
    public const int MaxLinks = 256;

    /// <summary>In which order a turn is taken apart into angles, by which bone axis it goes round first, second and third.</summary>
    public enum AngleOrder : byte { Zxy, Xyz, Yzx }

    /// <param name="Axis">0, 1 or 2 when the limits allow turning about X, Y or Z only, otherwise -1.</param>
    /// <param name="IsFixed">The limits allow no turn at all.</param>
    /// <param name="FixedAxis">Of length 1, for a bone that turns about this axis only.</param>
    /// <param name="IsPmdKnee">See <see cref="MmdAssumptions.IsPmdKnee"/>. It has no other limits.</param>
    public readonly record struct Link(int Bone, bool HasLimit, Vector3 Min, Vector3 Max, int Axis, bool IsFixed, AngleOrder Order, Vector3? FixedAxis, bool IsPmdKnee);

    /// <summary>The direction of the only axis about which a bone turns, if it has one.</summary>
    public static Vector3? FixedAxisOf(Bone bone) =>
        (bone.Flags & BoneFlags.FixedAxis) != 0 && bone.FixedAxis.LengthSquared() is > 1e-12f and < float.PositiveInfinity ? Vector3.Normalize(bone.FixedAxis) : null;

    private IkChain(int goal, IkData data, Link[] links)
    {
        (Goal, Target, Step, Loops, Links) = (goal, data.Target, data.LimitAngle, data.LoopCount, links);
        HasLimits = Array.Exists(links, l => l.HasLimit);
    }

    /// <summary>The bone with the IK, which the target is to reach.</summary>
    public int Goal { get; }
    public int Target { get; }

    /// <summary>Largest turn in one step, for the first link.</summary>
    public float Step { get; }
    public int Loops { get; }
    public Link[] Links { get; }
    public bool HasLimits { get; }

    /// <summary>Null when the bone has no IK that could do anything.</summary>
    public static IkChain? Of(ModelData model, int bone, ICollection<string> warnings)
    {
        var bones = model.Bones;
        if (bones[bone].Ik is not { LimitAngle: > 0, LoopCount: > 0 } ik || (uint)ik.Target >= (uint)bones.Length)
        {
            return null;
        }

        var links = ik.Links.Where(l => (uint)l.Bone < (uint)bones.Length).ToArray();
        if (links.Length > MaxLinks)
        {
            warnings.Add($"ボーン「{bones[bone].Name}」のIKは、つながるボーンが {links.Length} 本あります。先の {MaxLinks} 本だけを使います。");
            links = links[..MaxLinks];
        }

        return links.Length == 0 ? null : new IkChain(bone, ik, [.. links.Select(l => Prepare(l, model))]);
    }

    private static Link Prepare(IkLink link, ModelData model)
    {
        var bone = model.Bones[link.Bone];
        var fixedAxis = FixedAxisOf(bone);
        if (MmdAssumptions.IsPmdKnee(model.Format, bone.Name))
        {
            return new Link(link.Bone, false, default, default, 0, false, default, fixedAxis, true);
        }

        if (!link.HasLimit)
        {
            return new Link(link.Bone, false, default, default, -1, false, default, fixedAxis, false);
        }

        var (min, max) = (Vector3.Min(link.Min, link.Max), Vector3.Max(link.Min, link.Max));
        var (x, y, z) = (min.X != 0 || max.X != 0, min.Y != 0 || max.Y != 0, min.Z != 0 || max.Z != 0);
        var axis = (x, y, z) switch { (true, false, false) => 0, (false, true, false) => 1, (false, false, true) => 2, _ => -1 };
        return new Link(link.Bone, true, min, max, axis, !(x || y || z), MmdAssumptions.OrderOfAngles(min, max), fixedAxis, false);
    }
}

/// <summary>
/// IK by cyclic coordinate descent: each link in turn is rotated so that the IK's target points at the IK bone, by at most the IK's
/// limit angle and within the limits of the link, for the IK's loop count. MMD does this even in the rest pose. The matrices are those that the
/// bones have when it begins; of them only those of the links and of what leads from them to the target and the goal change.
/// </summary>
internal sealed class InverseKinematics(Skeleton skeleton)
{
    /// <summary>For each bone of the moving part of the way: where it is there, and the last step that moved it.</summary>
    private readonly int[] _places = new int[skeleton.Turns.Length];
    private readonly int[] _moved = new int[skeleton.Turns.Length];
    private int _step;

    private enum Step : byte { Turned, Unchanged, Done }

    /// <param name="fixes">For each bone, whether it keeps its turn.</param>
    /// <param name="work">What is left to spend, in placed bones and looks at them; nothing is done without any.</param>
    public void Solve(IkChain ik, ReadOnlySpan<bool> fixes, ref int work)
    {
        skeleton.BeginWay();
        skeleton.AddWay(ik.Goal);
        skeleton.AddWay(ik.Target);
        foreach (ref readonly var link in ik.Links.AsSpan())
        {
            skeleton.AddWay(link.Bone);
        }

        work -= skeleton.Way.Length;
        var moving = KeepMoving(ik);
        var passes = MmdAssumptions.IkPasses(ik.Loops, ik.Links.Length);
        for (var pass = 0; pass < passes; pass++)
        {
            var seeksBend = MmdAssumptions.IkSeeksBend(pass, passes);
            var hasTurned = false;
            for (var i = 0; i < ik.Links.Length; i++)
            {
                if (work <= 0)
                {
                    return;
                }

                work--;
                ref readonly var link = ref ik.Links[i];
                if (link.IsFixed || fixes[link.Bone] || skeleton.IsPut(link.Bone))
                {
                    continue;
                }

                switch (Turn(ik, link, MmdAssumptions.IkStep(ik.Step, i), seeksBend))
                {
                    case Step.Done:
                        return;
                    case Step.Turned:
                        hasTurned = true;
                        var part = moving[_places[link.Bone]..];
                        work -= part.Length;
                        PlaceBelow(link.Bone, part);
                        break;
                }
            }

            if (!hasTurned)
            {
                if (!seeksBend || !ik.HasLimits)
                {
                    return;
                }

                // The rest of the first half would find the same; the second half has other rules.
                while (pass + 1 < passes && MmdAssumptions.IkSeeksBend(pass + 1, passes))
                {
                    pass++;
                }
            }
        }
    }

    /// <summary>Reduces the way to the links and what is below them, still parents first.</summary>
    private Span<int> KeepMoving(IkChain ik)
    {
        _step++;
        foreach (ref readonly var link in ik.Links.AsSpan())
        {
            _moved[link.Bone] = _step;
        }

        var way = skeleton.Way;
        var count = 0;
        foreach (var bone in way)
        {
            if (_moved[bone] == _step || (skeleton.ParentOf(bone) is >= 0 and var parent && _moved[parent] == _step))
            {
                _moved[bone] = _step;
                _places[bone] = count;
                way[count++] = bone;
            }
        }

        return way[..count];
    }

    private void PlaceBelow(int link, ReadOnlySpan<int> part)
    {
        _step++;
        foreach (var bone in part)
        {
            if (bone == link || (skeleton.ParentOf(bone) is >= 0 and var parent && _moved[parent] == _step))
            {
                _moved[bone] = _step;
                skeleton.Place(bone);
            }
        }
    }

    /// <summary>Turns a link towards the goal.</summary>
    private Step Turn(IkChain ik, in IkChain.Link link, float largest, bool seeksBend)
    {
        if (link.Bone == ik.Target)
        {
            // It cannot turn itself anywhere. The others go on (recorded with effects_ray: SpotLight.pmx of ray-mmd names the target as its first link).
            return Step.Unchanged;
        }

        var worlds = skeleton.Worlds;
        var origin = worlds[link.Bone].Translation;
        var from = MmdMath.Unit(worlds[ik.Target].Translation - origin);
        var to = MmdMath.Unit(worlds[ik.Goal].Translation - origin);
        var across = MmdMath.Cross(from, to);
        if (MmdAssumptions.IkIsDone(across))    // also when there is no direction
        {
            return Step.Done;
        }

        var angle = MmdTrigonometry.Acos(Math.Clamp(MmdMath.Dot(from, to), -1, 1));
        var axis = MmdMath.Unit(MmdMath.Into(skeleton.Above(link.Bone), across));
        if (link.FixedAxis is { } only)
        {
            var along = MmdMath.Dot(axis, only);
            axis = along < 0 ? -only : only;
            angle *= MathF.Abs(along);
        }
        else if (link.Axis >= 0 && (seeksBend || link.IsPmdKnee))
        {
            var sign = axis[link.Axis] >= 0 ? 1 : -1;
            axis = Vector3.Zero;
            axis[link.Axis] = sign;
        }

        var next = MmdMath.Multiply(MmdMath.About(axis, Math.Min(angle, largest)), skeleton.Turns[link.Bone]);
        if (!float.IsFinite(next.LengthSquared()))
        {
            return Step.Unchanged;
        }

        var isChanged = link.HasLimit
            ? skeleton.Spin(link.Bone, Within(MmdMath.Matrix(next), link, seeksBend))
            : skeleton.Turn(link.Bone, link.IsPmdKnee ? MmdAssumptions.BendKnee(next) : next);
        return isChanged ? Step.Turned : Step.Unchanged;
    }

    /// <summary>The turn whose three angles are inside the limits.</summary>
    private static Matrix4x4 Within(in Matrix4x4 m, in IkChain.Link link, bool seeksBend)
    {
        Vector3 angles;
        switch (link.Order)
        {
            case IkChain.AngleOrder.Zxy:
                angles.X = Middle(-m.M32, out var by);
                angles.Y = Angle(m.M31 / by, m.M33 / by);
                angles.Z = Angle(m.M12 / by, m.M22 / by);
                break;
            case IkChain.AngleOrder.Xyz:
                angles.Y = Middle(-m.M13, out by);
                angles.X = Angle(m.M23 / by, m.M33 / by);
                angles.Z = Angle(m.M12 / by, m.M11 / by);
                break;
            default:
                angles.Z = Middle(-m.M21, out by);
                angles.X = Angle(m.M23 / by, m.M22 / by);
                angles.Y = Angle(m.M31 / by, m.M11 / by);
                break;
        }

        var x = MmdMath.TurnAboutX(MmdAssumptions.IkAngle(angles.X, link.Min.X, link.Max.X, seeksBend));
        var y = MmdMath.TurnAboutY(MmdAssumptions.IkAngle(angles.Y, link.Min.Y, link.Max.Y, seeksBend));
        var z = MmdMath.TurnAboutZ(MmdAssumptions.IkAngle(angles.Z, link.Min.Z, link.Max.Z, seeksBend));
        return link.Order switch
        {
            IkChain.AngleOrder.Zxy => MmdMath.Multiply(MmdMath.Multiply(z, x), y),
            IkChain.AngleOrder.Xyz => MmdMath.Multiply(MmdMath.Multiply(x, y), z),
            _ => MmdMath.Multiply(MmdMath.Multiply(y, z), x),
        };

        static float Middle(float sine, out float cosine)
        {
            var angle = Math.Clamp(MmdTrigonometry.Asin(Math.Clamp(sine, -1, 1)), -MmdAssumptions.IkSteepest, MmdAssumptions.IkSteepest);
            cosine = MmdTrigonometry.Cos(angle);
            return angle;
        }

        static float Angle(float sine, float cosine) => MmdTrigonometry.Angle(sine, cosine);
    }
}
