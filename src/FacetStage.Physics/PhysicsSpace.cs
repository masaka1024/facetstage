#nullable enable
using System.Numerics;
using BulletPhysics;
using BodyMode = BulletPhysics.PhysicsMode;

namespace FacetStage.Physics;

/// <summary>A world of the engine with our settings, for one model or for all of a project.</summary>
internal sealed class PhysicsSpace
{
    /// <summary>The engine looks at every pair of bodies, so more would take far too long. A model has up to some hundreds.</summary>
    private const int MostBodies = 4096;

    /// <summary>Half the size of the floor, which has to be a box because the engine knows no planes.</summary>
    private const float FloorWidth = 1000, FloorDepth = 10;

    /// <summary>
    /// Only one world may be calculated at a time: the engine keeps the distance at which two bodies count as touching in a static field
    /// (GjkEpa._pairThreshold), so that worlds on several threads would take each other's, and the result would be another one in every run. The same goes
    /// for Joint.MaxCorrectionVel and PersistentManifold.SymmetricBreakingDistance, which <see cref="Step"/> sets, and puts back, only while it holds this. If
    /// the engine keeps all three for each world, this can go.
    /// </summary>
    internal static readonly Lock Engine = new();

    /// <summary>What the bodies need in their masks besides what the file says, so that they touch the floor.</summary>
    public ushort FloorMask { get; private set; }

    /// <summary>
    /// As public Bullet 2.75 calculates, and confirmed by all recordings with physics: whole steps of 1/60, and joints before contacts. With two halves of a
    /// step every chain is too stiff. See also <see cref="JointCorrection"/> and <see cref="MostJointSpeed"/>.
    /// </summary>
    public PhysicsWorld World { get; } = new() { FixedTimeStep = 1 / 60f, SubSteps = 1, SolverIterations = 10, SolveJointsFirst = true };

    /// <summary>How much of what has come apart a joint takes back in a step: 0.5 in public Bullet 2.75, for places and angles. The engine has 0.2.</summary>
    public const float JointCorrection = 0.5f;

    /// <summary>The most speed at which a joint pulls together what has come apart. Bullet has no limit; the engine has 10.</summary>
    private const float MostJointSpeed = 1e9f;

    /// <summary>
    /// Whether contacts are dropped that are deep and that the engine did not find again in this step. Bullet has nothing like it. The engine finds only one
    /// corner of a box in a step, so this would drop the others under load, and boxes would sink into the floor. In the original it hides that kept
    /// contacts take a gap for an overlap, which is corrected in our copy (Engine/SOURCE.md).
    /// </summary>
    private const bool DropsDeepContacts = false;

    public JointOrder Order { get; }

    /// <summary>For each body that follows a bone, where it is before and after a <see cref="Step"/>.</summary>
    private (RigidTransform From, RigidTransform To)[] _ways = [];

    public PhysicsSpace() => Order = new JointOrder(World);

    /// <summary>Forgets what touched before, for a new begin.</summary>
    public void Forget()
    {
        World.ClearContacts();
        Order.Forget();
    }

    /// <summary>What pulls from now on. Each <see cref="Step"/> sets its own.</summary>
    public void SetGravity(Vector3 gravity) => World.Gravity = new Vec3(gravity.X, gravity.Y, gravity.Z);

    public bool HasRoomFor(int bodies) => World.Bodies.Count + bodies <= MostBodies;

    /// <summary>
    /// Goes on by whole steps of the engine. In each, the bodies that follow bones move evenly, but they are put to the END of their way before it is
    /// calculated, with the speed of that way. So does Bullet, and MMD with it: it asks where such a body is before it solves, while all others still are where
    /// they were. A joint that holds something to it then finds it ahead by one step, and pulls by that much more than its speed already does. So hair and
    /// clothes are ahead of a moving bone by the way of 1/60 second, and a turning one takes them along as far.
    /// <para>
    /// Confirmed by all recordings with physics, in place and turn, at any speed. In 左リボン of sample2 the ways of the bone in this frame and the
    /// ones before count 0.394, 0.082, 0.017, 0.003: together half a frame. The engine by itself solves with these bodies at the begin of their way, and
    /// nothing is ahead; <see cref="RigidBody.KinematicTarget"/> is one way further here, so that the speed comes out right.
    /// </para>
    /// </summary>
    /// <param name="seconds">Whole steps of 1/60.</param>
    public void Step(float seconds, Vector3 gravity)
    {
        SetGravity(gravity);
        var bodies = World.Bodies;
        if (_ways.Length < bodies.Count)
        {
            _ways = new (RigidTransform, RigidTransform)[bodies.Count];
        }

        for (var i = 0; i < bodies.Count; i++)
        {
            _ways[i] = (bodies[i].WorldTransform, bodies[i].KinematicTarget);
        }

        lock (Engine)
        {
            // Not World.JointMaxCorrectionVel: that one stays in the static field, for all worlds that are calculated later.
            var ofOthers = (Joint.MaxCorrectionVel, PersistentManifold.SymmetricBreakingDistance);
            (Joint.MaxCorrectionVel, PersistentManifold.SymmetricBreakingDistance) = (MostJointSpeed, DropsDeepContacts);
            try
            {
                Run();
            }
            finally
            {
                (Joint.MaxCorrectionVel, PersistentManifold.SymmetricBreakingDistance) = ofOthers;
            }
        }

        for (var i = 0; i < bodies.Count; i++)
        {
            if (bodies[i].IsKinematic)
            {
                bodies[i].WorldTransform = bodies[i].KinematicTarget = _ways[i].To;
            }
        }

        void Run()
        {
            var steps = (int)MathF.Round(seconds / World.FixedTimeStep);
            for (var step = 1; step <= steps; step++)
            {
                for (var i = 0; i < bodies.Count; i++)
                {
                    if (bodies[i].IsKinematic)
                    {
                        var (begin, end) = (On(_ways[i], (step - 1f) / steps), On(_ways[i], (float)step / steps));
                        bodies[i].WorldTransform = end;
                        bodies[i].KinematicTarget = new RigidTransform(
                            (end.Rotation * begin.Rotation.Conjugated() * end.Rotation).Normalized, end.Origin + (end.Origin - begin.Origin));
                    }
                }

                Order.Sort();
                World.StepSimulation(World.FixedTimeStep);
            }
        }

        static RigidTransform On(in (RigidTransform From, RigidTransform To) way, float rate) =>
            new(Quat.Slerp(way.From.Rotation, way.To.Rotation, rate), way.From.Origin + ((way.To.Origin - way.From.Origin) * rate));
    }

    /// <summary>
    /// Stops all bodies that are there at the height 0. Confirmed by physics_1 and physics_1_nofloor, bone 左後髪後列先: from 340 to 388 it goes down to 0.66 with
    /// the floor, the radius of its body, and to -0.14 without. Undecided: whether MMD's floor belongs to one of the 16 groups. Here it stops every body
    /// that can touch anything.
    /// <para>
    /// Bodies touch when each has the group of the other in its mask, and none may lie on two floors at once. So the floor gets a group that no body has,
    /// which all bodies take into their masks (<see cref="FloorMask"/>); that changes nothing else. Only when all 16 are used, one box cannot be there for all:
    /// then it is as many as it takes, each with the group that serves most of the bodies that are left, and only for the groups of those. A body lies on
    /// two of these only if another one of its own group needs the second.
    /// </para>
    /// </summary>
    public void AddFloor()
    {
        var free = Enumerable.Range(0, 16).FirstOrDefault(g => World.Bodies.All(b => b.Group != g), -1);
        if (free >= 0)
        {
            FloorMask = (ushort)(1 << free);
            World.Bodies.ForEach(b => b.CollisionMask |= b.CollisionMask == 0 ? (ushort)0 : FloorMask);
            Add(free, 0xFFFF);
            return;
        }

        var bodies = World.Bodies.Where(b => b.Mode != BodyMode.BoneFollow && b.CollisionMask != 0).ToList();
        while (bodies.Count > 0)
        {
            var group = Enumerable.Range(0, 16).MaxBy(g => bodies.Count(b => (b.CollisionMask >> g & 1) != 0));
            var served = bodies.Where(b => (b.CollisionMask >> group & 1) != 0).ToList();
            bodies.RemoveAll(served.Contains);
            Add(group, served.Aggregate(0, (mask, b) => mask | 1 << b.Group));
        }

        void Add(int group, int mask)
        {
            var place = new RigidTransform(Quat.Identity, new Vec3(0, -FloorDepth, 0));
            World.AddBody(new RigidBody(new BoxShape(new Vec3(FloorWidth, FloorDepth, FloorWidth)))
            {
                Name = "床", Mode = BodyMode.BoneFollow, Group = (byte)group, CollisionMask = (ushort)mask, Friction = 0.5f, WorldTransform = place, KinematicTarget = place,
            });
        }
    }
}
