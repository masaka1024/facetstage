#nullable enable
using System.Runtime.InteropServices;
using BulletPhysics;

namespace FacetStage.Physics;

/// <summary>
/// Puts the joints of a world into the order in which Bullet 2.75 solves them. That counts, as ten rounds do not solve a chain to the end: what comes
/// last is held best.
/// <para>
/// Bullet sorts the joints before each step by the island that they are in, always from the order in which they were added. Its quicksort does not keep the
/// order of what is equal, but changes it in a way that is always the same. An island is what joints tie together, and what is so near that their boxes
/// overlap; bodies that follow bones tie nothing. This is after the public source of Bullet 2.75 (btUnionFind, btSimulationIslandManager,
/// btDiscreteDynamicsWorld, btAlignedObjectArray; zlib licence, see THIRD-PARTY-NOTICES.md).
/// </para>
/// <para>
/// What the recordings say: against the order of the file, hair and clothes are nearer to MMD in all six with physics. アホ毛 of 弱音ハク in sample2 leans by
/// 24 degrees in MMD, by 25 here, but by 78 in the order of the file. What goes deeper than 0.5 into bodies is well under half in sample2 and sample3; in
/// physics_2 it is no better, and in physics_3 worse: 3.59, against 2.99 in the order of the file.
/// </para>
/// <para>
/// The list of what is near is kept from step to step: a new pair goes to its end, and when one comes apart, the last one takes its place
/// (btHashedOverlappingPairCache). Undecided: what is new or comes apart in the same step, as that depends on which broadphase MMD uses. Here first all that
/// comes apart leaves, then comes what is new, body by body in the order in which they were added.
/// </para>
/// <para>
/// Undecided too: when a pair begins and ends. Here it is there exactly while the boxes overlap. In Bullet's tree of boxes (btDbvtBroadphase) the box of what
/// has moved is larger by 0.05, and pairs live some steps longer. And the box of a turned capsule: ours is tight, Bullet's is supposed to be that of the
/// box around the capsule, so larger; not looked up.
/// </para>
/// </summary>
internal sealed class JointOrder(PhysicsWorld world)
{
    /// <summary>Bullet makes the boxes larger by this, the distance at which bodies count as touching.</summary>
    private const float Reach = 0.02f;

    /// <summary>In the order in which they were added.</summary>
    private readonly List<Joint> _added = [];
    private Joint[] _joints = [];
    private int[] _keys = [];

    /// <summary>For each body another one of its island, or itself: then that is the number of the island.</summary>
    private int[] _next = [];
    private (Vec3 Low, Vec3 High)[] _boxes = [];

    /// <summary>The bodies that can touch anything, by the low ends of their boxes.</summary>
    private int[] _sorted = [];
    private Comparison<int>? _byLowEnd;

    /// <summary>
    /// The bodies whose boxes overlap, each pair as one number: the body that was added first in the upper half. Kept from step to step, in the order in which
    /// they came to be so near.
    /// </summary>
    private readonly List<long> _pairs = [];

    /// <summary>The same for this step alone, in the order of the numbers; and which of them are among <see cref="_pairs"/>.</summary>
    private readonly List<long> _near = [];
    private readonly List<bool> _isKnown = [];

    /// <summary>For tests.</summary>
    internal IEnumerable<(int First, int Second)> Pairs => _pairs.Select(p => (First(p), Second(p)));

    /// <summary>For the step that comes next.</summary>
    public void Sort()
    {
        for (var i = _added.Count; i < world.Joints.Count; i++)
        {
            _added.Add(world.Joints[i]);
        }

        if (_added.Count < 2)
        {
            return;
        }

        FindIslands();
        if (_joints.Length != _added.Count)
        {
            (_joints, _keys) = (new Joint[_added.Count], new int[_added.Count]);
        }

        _added.CopyTo(_joints);
        for (var i = 0; i < _joints.Length; i++)
        {
            var island = IslandOf(_joints[i].BodyA);
            _keys[i] = island >= 0 ? island : IslandOf(_joints[i].BodyB);
        }

        Quicksort(0, _joints.Length - 1);
        for (var i = 0; i < _joints.Length; i++)
        {
            world.Joints[i] = _joints[i];
        }
    }

    /// <summary>So that what comes next does not depend on what was before.</summary>
    public void Forget() => _pairs.Clear();

    /// <summary>All that stays from step to step.</summary>
    public void Keep(List<long> pairs)
    {
        pairs.Clear();
        pairs.AddRange(_pairs);
    }

    public void PutBack(List<long> pairs)
    {
        _pairs.Clear();
        _pairs.AddRange(pairs);
    }

    private void FindIslands()
    {
        var bodies = world.Bodies;
        if (_next.Length != bodies.Count)
        {
            (_next, _boxes, _sorted) = (new int[bodies.Count], new (Vec3, Vec3)[bodies.Count], new int[bodies.Count]);
        }

        for (var i = 0; i < _next.Length; i++)
        {
            _next[i] = i;
        }

        UpdatePairs();
        foreach (var pair in _pairs)
        {
            Unite(bodies[First(pair)], bodies[Second(pair)]);
        }

        foreach (var joint in _added)
        {
            Unite(joint.BodyA, joint.BodyB);
        }
    }

    /// <summary>What has come apart leaves the list, and the last pair takes its place; then what is new goes to the end.</summary>
    private void UpdatePairs()
    {
        FindNear();
        _isKnown.Clear();
        CollectionsMarshal.SetCount(_isKnown, _near.Count);
        CollectionsMarshal.AsSpan(_isKnown).Clear();
        for (var i = 0; i < _pairs.Count;)
        {
            var at = _near.BinarySearch(_pairs[i]);
            if (at >= 0)
            {
                _isKnown[at] = true;
                i++;
                continue;
            }

            _pairs[i] = _pairs[^1];
            _pairs.RemoveAt(_pairs.Count - 1);
        }

        for (var i = 0; i < _near.Count; i++)
        {
            if (!_isKnown[i])
            {
                _pairs.Add(_near[i]);
            }
        }
    }

    private void FindNear()
    {
        var bodies = world.Bodies;
        var count = 0;
        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].CollisionMask != 0)
            {
                _boxes[i] = Box(bodies[i]);
                _sorted[count++] = i;
            }
        }

        _near.Clear();
        var bodiesAlongX = _sorted.AsSpan(0, count);
        bodiesAlongX.Sort(_byLowEnd ??= (a, b) => _boxes[a].Low.x.CompareTo(_boxes[b].Low.x));
        for (var i = 0; i < count; i++)
        {
            var a = bodiesAlongX[i];
            ref readonly var box = ref _boxes[a];
            for (var k = i + 1; k < count && _boxes[bodiesAlongX[k]].Low.x <= box.High.x; k++)
            {
                var b = bodiesAlongX[k];
                ref readonly var other = ref _boxes[b];
                if (box.Low.y <= other.High.y && other.Low.y <= box.High.y && box.Low.z <= other.High.z && other.Low.z <= box.High.z
                    && !(bodies[a].IsStaticOrKinematic && bodies[b].IsStaticOrKinematic) && PhysicsWorld.ShouldCollide(bodies[a], bodies[b]))
                {
                    _near.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b));
                }
            }
        }

        _near.Sort();
    }

    private static int First(long pair) => (int)(pair >> 32);

    private static int Second(long pair) => (int)pair;

    private int IslandOf(RigidBody body) => body.IsStaticOrKinematic ? -1 : Root(body.Index);

    private int Root(int body)
    {
        while (_next[body] != body)
        {
            body = _next[body] = _next[_next[body]];
        }

        return body;
    }

    private void Unite(RigidBody first, RigidBody second)
    {
        if (!first.IsStaticOrKinematic && !second.IsStaticOrKinematic)
        {
            _next[Root(first.Index)] = Root(second.Index);
        }
    }

    private static (Vec3 Low, Vec3 High) Box(RigidBody body)
    {
        var turn = Matrix3x3.FromQuat(body.WorldTransform.Rotation);
        var half = body.Shape switch
        {
            BoxShape box => Abs(turn.Column(0) * box.HalfExtents.x) + Abs(turn.Column(1) * box.HalfExtents.y) + Abs(turn.Column(2) * box.HalfExtents.z),
            CapsuleShape capsule => Abs(turn.Column(1) * (capsule.Height / 2)) + new Vec3(capsule.Radius),
            _ => new Vec3(body.Shape.BoundingRadius),
        };
        half += new Vec3(Reach);
        return (body.WorldTransform.Origin - half, body.WorldTransform.Origin + half);

        static Vec3 Abs(Vec3 v) => new(MathF.Abs(v.x), MathF.Abs(v.y), MathF.Abs(v.z));
    }

    /// <summary>As that of Bullet: what is equal to the one in the middle changes places too.</summary>
    private void Quicksort(int low, int high)
    {
        var (i, j, middle) = (low, high, _keys[(low + high) / 2]);
        do
        {
            while (_keys[i] < middle)
            {
                i++;
            }

            while (middle < _keys[j])
            {
                j--;
            }

            if (i <= j)
            {
                (_joints[i], _joints[j]) = (_joints[j], _joints[i]);
                (_keys[i], _keys[j]) = (_keys[j], _keys[i]);
                i++;
                j--;
            }
        }
        while (i <= j);

        if (low < j)
        {
            Quicksort(low, j);
        }

        if (i < high)
        {
            Quicksort(i, high);
        }
    }
}
