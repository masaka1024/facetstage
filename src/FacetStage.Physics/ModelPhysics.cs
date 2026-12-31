#nullable enable
using System.Collections.Immutable;
using System.Numerics;
using BulletPhysics;
using BulletPhysics.Pmx;
using FacetStage.Formats;
using FacetStage.Scene;
using BodyMode = BulletPhysics.PhysicsMode;
using Matrix4x4 = System.Numerics.Matrix4x4;
using RigidBody = BulletPhysics.RigidBody;

namespace FacetStage.Physics;

/// <summary>
/// The rigid bodies of one model. In a frame: <see cref="Step"/> and <see cref="WriteBack(SceneModel)"/> between <see cref="SceneModel.SolveBeforePhysics"/>
/// and <see cref="SceneModel.SolveAfterPhysics"/>. What comes out depends only on the poses, the gravity and the lengths of the steps since the last
/// <see cref="Reset"/>.
/// <para>A model made with the public constructor is alone in its world. <see cref="ProjectPhysics"/> puts all models of a project into one.</para>
/// </summary>
public sealed class ModelPhysics
{
    /// <summary>A body that hangs on a bone and is so far away from its place there has gone wrong.</summary>
    private const float Farthest = 10_000;

    /// <summary>
    /// A body of the file. <see cref="Index"/> is its place among those of the model; <see cref="Home"/> is the bone beside which it begins, see
    /// <see cref="Homes"/>, or -1: at <see cref="Rest"/>; <see cref="Offset"/> leads from there to it; <see cref="ToBone"/> from it to its own bone;
    /// <see cref="Loose"/> is -1 when joints tie it to one that follows a bone, over however many others; else the first of the bodies that they tie together.
    /// </summary>
    private readonly record struct Link(
        int Index, RigidBody Body, int Bone, int Home, BodyMode Mode, float Mass, ushort Mask, int Loose,
        RigidTransform Rest, RigidTransform Offset, RigidTransform ToBone);

    private readonly ModelData _model;
    private readonly PhysicsSpace _space;
    private readonly List<string> _warnings = [];
    private readonly Link[] _links;

    /// <summary>For each body of the file, its place in <see cref="_links"/>, or -1: for the impulse morphs.</summary>
    private readonly int[] _bodyOf;
    private readonly RigidTransform[] _before;

    /// <summary>For each bone the link that moves it, or -1; the last one of several.</summary>
    private readonly int[] _mover;
    private readonly int[] _parents;

    /// <summary>The bones that physics can move, and those that hang on them; the parents first.</summary>
    private readonly int[] _moved;
    private readonly bool[] _isMoved;

    /// <summary>While writing: how the bones stood before physics, and where those of <see cref="_moved"/> are.</summary>
    private readonly Matrix4x4[] _keyed, _placed;

    /// <summary>
    /// The <see cref="SceneModel.PhysicsPoses"/> up to the last whole frame, and those for the times after it. Two, because pictures before that frame are
    /// calculated after it.
    /// </summary>
    private (Vector3 Move, Quaternion Turn)?[] _poses, _nextPoses;

    /// <summary>For each body how its bone was shown at the last whole frame and at the one before, and whether physics moved it there.</summary>
    private (Matrix4x4 World, bool IsFree)[] _shown, _shownBefore;
    private bool _hasToldBreak, _hasToldLoss, _isAway;

    public ModelPhysics(ModelData model)
        : this(model, new PhysicsSpace())
    {
    }

    internal ModelPhysics(ModelData model, PhysicsSpace space)
    {
        (_model, _space) = (model, space);
        var bones = model.Bones;
        _bodyOf = new int[model.RigidBodies.Length];
        var source = Convert();
        var (loose, homes) = (LooseBodies(source), Homes(source));
        var built = PmxPhysicsBuilder.Build(source);
        built.Bodies.ForEach(space.World.AddBody);
        built.World.Joints.ForEach(j => j.Beta = PhysicsSpace.JointCorrection);
        built.World.Joints.ForEach(space.World.AddJoint);

        _links = [.. built.BoneLinks.Select((l, i) => new Link(
            i, l.Body, l.BoneIndex, homes[i], l.Mode, l.Body.Mass, l.Body.CollisionMask, loose[i], l.Body.WorldTransform,
            homes[i] < 0 ? RigidTransform.Identity : new RigidTransform(Quat.Identity, Vec(bones[homes[i]].Position)).Inverse() * l.Body.WorldTransform,
            l.BodyOffsetFromBone.Inverse()))];
        _before = [.. _links.Select(l => l.Rest)];
        _mover = new int[bones.Length];
        Array.Fill(_mover, -1);
        foreach (var link in _links)
        {
            if (link.Bone >= 0 && link.Mode != BodyMode.BoneFollow)
            {
                _mover[link.Bone] = link.Index;
            }
        }

        _parents = new int[bones.Length];
        foreach (var step in BoneOrder.Of(model, []))    // SceneModel tells what is wrong with the bones
        {
            _parents[step.Bone] = step.Parent;
        }

        _isMoved = new bool[bones.Length];
        var moved = new List<int>();
        foreach (var bone in BoneOrder.ParentsFirst(_parents))
        {
            _isMoved[bone] = _mover[bone] >= 0 || (_parents[bone] >= 0 && _isMoved[_parents[bone]]);
            if (_isMoved[bone])
            {
                moved.Add(bone);
            }
        }

        _moved = [.. moved];
        (_keyed, _placed) = (new Matrix4x4[bones.Length], new Matrix4x4[bones.Length]);
        (_poses, _nextPoses) = (new (Vector3, Quaternion)?[bones.Length], new (Vector3, Quaternion)?[bones.Length]);
        (_shown, _shownBefore) = (new (Matrix4x4, bool)[_links.Length], new (Matrix4x4, bool)[_links.Length]);
        Moves = [.. _mover.Select(m => m >= 0)];
        Swing = new SwingMemory([.. _mover.Select(m => m >= 0 && _links[m].Mode == BodyMode.DynamicBoneMerge)]);
    }

    /// <summary>For each bone, whether a body moves it: for <see cref="SceneModel.PhysicsMoves"/>.</summary>
    internal bool[] Moves { get; }

    /// <summary>Whether bones whose keys switch physics off (<see cref="SceneModel.PhysicsOff"/>) follow them. Their bodies then follow the bones.</summary>
    public bool FollowsKeysWithoutPhysics { get; init; }

    /// <summary>Whether bodies stop at the height 0, see <see cref="PhysicsSpace.AddFloor"/>.</summary>
    public bool HasFloor
    {
        get;
        init
        {
            field = value;
            if (value)
            {
                _space.AddFloor();
            }
        }
    }

    /// <summary>For the user: which bodies are left out or changed, that the physics broke down, and that a body was lost. Tells each of the last two once.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>How often all bodies were put back because their numbers were broken.</summary>
    public int Restarts { get; private set; }

    /// <summary>With the bodies of other models, if there are some in the same.</summary>
    internal PhysicsWorld World => _space.World;

    /// <summary>
    /// Puts all bodies where the pose has them, at rest. Nothing of what was before remains.
    /// </summary>
    /// <param name="pose">Solved, but not yet moved by physics.</param>
    public void Reset(SceneModel pose)
    {
        _isAway = false;
        foreach (ref readonly var link in _links.AsSpan())
        {
            PutBack(link, pose);
        }

        _space.Forget();
    }

    private void PutBack(in Link link, SceneModel pose)
    {
        var body = link.Body;
        SetFollows(link, IsFollower(link, pose));
        body.WorldTransform = link.Home >= 0 ? Transform(pose.Worlds[link.Home]) * link.Offset : link.Rest;
        (body.KinematicTarget, body.KinematicStepTarget) = (body.WorldTransform, body.WorldTransform);
        (body.LinearVelocity, body.AngularVelocity) = (Vec3.Zero, Vec3.Zero);
        body.ClearForces();
        body.UpdateInertiaWorld();
        _before[link.Index] = body.WorldTransform;
    }

    /// <summary>After a step.</summary>
    /// <param name="states">Is made anew when it does not fit.</param>
    internal void Keep(ref BodyState[] states)
    {
        if (states.Length != _links.Length)
        {
            states = new BodyState[_links.Length];
        }

        foreach (ref readonly var link in _links.AsSpan())
        {
            var body = link.Body;
            states[link.Index] = new BodyState(
                body.WorldTransform, body.KinematicTarget, body.KinematicStepTarget, body.LinearVelocity, body.AngularVelocity, _before[link.Index]);
        }
    }

    /// <summary>As if the steps had just been done that led to these states. What the bodies touch is put back by itself, afterwards.</summary>
    /// <param name="pose">The one of those steps.</param>
    internal void PutBack(BodyState[] states, SceneModel pose)
    {
        _isAway = false;
        foreach (ref readonly var link in _links.AsSpan())
        {
            SetFollows(link, IsFollower(link, pose));
            PutBack(link, states[link.Index]);
        }
    }

    private void PutBack(in Link link, in BodyState state)
    {
        var body = link.Body;
        (body.WorldTransform, body.KinematicTarget, body.KinematicStepTarget) = (state.Place, state.Target, state.StepTarget);
        (body.LinearVelocity, body.AngularVelocity) = (state.Speed, state.Spin);
        body.ClearForces();
        body.UpdateInertiaWorld();
        _before[link.Index] = state.Before;
    }

    /// <summary>All that a step changes, at any time and not only after one: to come back to with <see cref="PutBack(Kept)"/>. What the bodies touch is kept by itself.</summary>
    internal void Keep(Kept kept)
    {
        if (kept.Follows.Length != _links.Length || kept.Poses.Length != _poses.Length)
        {
            kept.Follows = new bool[_links.Length];
            (kept.Shown, kept.ShownBefore) = (new (Matrix4x4, bool)[_links.Length], new (Matrix4x4, bool)[_links.Length]);
            (kept.Poses, kept.NextPoses) = (new (Vector3, Quaternion)?[_poses.Length], new (Vector3, Quaternion)?[_poses.Length]);
        }

        kept.IsAway = _isAway;
        Keep(ref kept.Bodies);
        foreach (ref readonly var link in _links.AsSpan())
        {
            kept.Follows[link.Index] = link.Body.Mode == BodyMode.BoneFollow;
        }

        _shown.CopyTo(kept.Shown, 0);
        _shownBefore.CopyTo(kept.ShownBefore, 0);
        _poses.CopyTo(kept.Poses, 0);
        _nextPoses.CopyTo(kept.NextPoses, 0);
        Swing.KeepAll(ref kept.Swing);
    }

    internal void PutBack(Kept kept)
    {
        _isAway = kept.IsAway;
        foreach (ref readonly var link in _links.AsSpan())
        {
            SetFollows(link, kept.Follows[link.Index]);
            PutBack(link, kept.Bodies[link.Index]);
        }

        kept.Shown.CopyTo(_shown, 0);
        kept.ShownBefore.CopyTo(_shownBefore, 0);
        kept.Poses.CopyTo(_poses, 0);
        kept.NextPoses.CopyTo(_nextPoses, 0);
        Swing.PutBack(kept.Swing);
    }

    /// <summary>For <see cref="Keep(Kept)"/>. Its memory is used again.</summary>
    internal sealed class Kept
    {
        public BodyState[] Bodies = [];
        public (SwungBone?[] Last, SwungBone?[] From, SwungBone?[] To, float Rate) Swing;

        public bool IsAway { get; set; }

        public bool[] Follows { get; set; } = [];

        public (Matrix4x4 World, bool IsFree)[] Shown { get; set; } = [];

        public (Matrix4x4 World, bool IsFree)[] ShownBefore { get; set; } = [];

        public (Vector3 Move, Quaternion Turn)?[] Poses { get; set; } = [];

        public (Vector3 Move, Quaternion Turn)?[] NextPoses { get; set; } = [];
    }

    /// <summary>How the bones swung, for what hangs on them in the next picture.</summary>
    internal SwingMemory Swing { get; }

    /// <summary>For the frame that is calculated: where physics left the bones that it no longer moves.</summary>
    internal (Vector3 Move, Quaternion Turn)?[] Poses => _poses;

    /// <summary>Lets bones that keys take out of physics start from their keys, until physics has moved them again.</summary>
    internal void ForgetPoses()
    {
        Array.Clear(_poses);
        Array.Clear(_nextPoses);
    }

    /// <summary>Before the next whole frame is calculated: what was kept for the times after the last one counts now.</summary>
    internal void GoOn()
    {
        (_poses, _nextPoses) = (_nextPoses, _poses);
        (_shown, _shownBefore) = (_shownBefore, _shown);
    }

    /// <summary>After a whole frame: keeps what the times after it and the pictures before it need.</summary>
    /// <param name="pose">Solved to the end; null when the model is hidden, and then nothing of the bones is left.</param>
    internal void Keep(SceneModel? pose)
    {
        if (pose is null)
        {
            Array.Clear(_nextPoses);
            return;
        }

        pose.KeepPhysicsPoses(_poses, _nextPoses);
        foreach (ref readonly var link in _links.AsSpan())
        {
            if (link.Bone >= 0)
            {
                _shown[link.Index] = (pose.Worlds[link.Bone], !IsFollower(link, pose));
            }
        }
    }

    /// <param name="seconds">A frame of the project: 1/30.</param>
    /// <param name="pose">Of the end of the step: solved, but not yet moved by physics.</param>
    /// <param name="gravity">In units per second squared.</param>
    public void Step(float seconds, SceneModel pose, Vector3 gravity)
    {
        BeforeStep(pose);
        _space.Step(seconds, gravity);
        AfterStep(pose);
    }

    /// <summary>
    /// The first part of <see cref="Step"/>: says where the bodies that follow bones go. Undecided: that is where the bone would be without any physics, also when
    /// something above it swings. MMD shows such a bone where the swing of the picture before takes it (<see cref="MmdAssumptions.SwingsOnePictureLate"/>), and may well take its body there.
    /// No recording can tell: none has a body that follows such a bone, neither by its kind nor by its keys. The only bone with keys for physics in the recordings physics_2 and
    /// physics_3 is 肩髪１, and it hangs on 頭, which does not swing.
    /// </summary>
    /// <param name="push">How much of the impulses of a frame.</param>
    internal void BeforeStep(SceneModel pose, float push = 1)
    {
        var worlds = pose.Worlds;
        foreach (ref readonly var link in _links.AsSpan())
        {
            _before[link.Index] = link.Body.WorldTransform;
            SetFollows(link, IsFollower(link, pose));
            if (link.Body.IsKinematic && link.Bone >= 0)
            {
                link.Body.KinematicTarget = Transform(worlds[link.Bone]) * link.Offset;
            }
        }

        Push(pose.Weights, push);
    }

    /// <summary>The last part of <see cref="Step"/>: looks whether the numbers are still sound.</summary>
    internal void AfterStep(SceneModel pose)
    {
        if (!IsBroken(pose))
        {
            PutBackLost(pose);
            return;
        }

        Reset(pose);
        Restarts++;
        if (!_hasToldBreak)
        {
            _hasToldBreak = true;
            _warnings.Add(Notice.Of($"モデル「{_model.Name}」の物理演算の値が壊れたので、そのときの姿勢からやり直しました。",
                $"The physics of the model {EnglishName} came to unusable numbers and began anew from the pose of that moment."));
        }
    }

    /// <summary>For an English sentence.</summary>
    private string EnglishName => Notice.Named(string.IsNullOrWhiteSpace(_model.NameEnglish) ? _model.Name : _model.NameEnglish);

    /// <summary>What nothing holds may fall, but only as far as its bone can be shown: from there it begins anew, with what joints tie to it.</summary>
    private void PutBackLost(SceneModel pose)
    {
        foreach (ref readonly var lost in _links.AsSpan())
        {
            if (lost.Loose < 0 || lost.Bone < 0)
            {
                continue;
            }

            var place = (lost.Body.WorldTransform * lost.ToBone).Origin;
            if (Math.Max(Math.Abs(place.x), Math.Max(Math.Abs(place.y), Math.Abs(place.z))) <= SceneModel.Farthest)
            {
                continue;
            }

            foreach (ref readonly var link in _links.AsSpan())
            {
                if (link.Loose == lost.Loose)
                {
                    PutBack(link, pose);
                }
            }

            if (!_hasToldLoss)
            {
                _hasToldLoss = true;
                _warnings.Add(Notice.Of($"モデル「{_model.Name}」の剛体「{lost.Body.Name}」が遠くへ離れすぎたので、ボーンの位置からやり直しました。",
                    $"The rigid body {Notice.Named(lost.Body.Name)} of the model {EnglishName} went too far away and began anew at its bone."));
            }
        }
    }

    /// <summary>While the model is hidden: its bodies stand still and touch nothing, until the next <see cref="Reset"/>.</summary>
    internal void Leave()
    {
        if (_isAway)
        {
            return;
        }

        _isAway = true;
        foreach (ref readonly var link in _links.AsSpan())
        {
            SetFollows(link, true);
            link.Body.KinematicTarget = link.Body.WorldTransform;
        }
    }

    /// <summary>Tells the pose where physics has moved its bones.</summary>
    /// <param name="pose">Solved, but not yet moved by physics.</param>
    public void WriteBack(SceneModel pose) => WriteBack(pose, 1);

    /// <param name="rate">
    /// How much of the last step has gone by, for a picture between two frames. A bone that keys take out of physics or give back at the second one goes
    /// from where it was shown at the first to where it is shown at the second: its body is not there, as that comes from the other one of the two.
    /// </param>
    /// <inheritdoc cref="WriteBack(SceneModel)"/>
    public void WriteBack(SceneModel pose, float rate)
    {
        if (_moved.Length == 0)
        {
            return;
        }

        pose.Worlds.CopyTo(_keyed);
        foreach (var bone in _moved)
        {
            var mover = _mover[bone];
            var parent = _parents[bone];
            var isChanging = rate < 1 && mover >= 0 && _shown[mover].IsFree != _shownBefore[mover].IsFree;
            var isFree = isChanging || (mover >= 0 && !IsFollower(_links[mover], pose));
            _placed[bone] = (isFree || !pose.IsLate) && parent >= 0 && _isMoved[parent] && pose.OutsideParents[bone].Model is null && Matrix4x4.Invert(_keyed[parent], out var toParent)
                ? _keyed[bone] * toParent * _placed[parent]
                : _keyed[bone];
            if (!isFree)
            {
                continue;
            }

            ref readonly var link = ref _links[mover];
            var world = isChanging
                ? Matrix(Between(Transform(_shownBefore[mover].World), Transform(_shown[mover].World), rate))
                : Matrix(Between(_before[mover] * link.ToBone, link.Body.WorldTransform * link.ToBone, rate));    // the bones, as joints hold those together
            if (link.Mode == BodyMode.DynamicBoneMerge && !isChanging)
            {
                world.Translation = _placed[bone].Translation;    // physics only turns it
            }

            if (pose.SetPhysicsWorld(bone, world))
            {
                _placed[bone] = world;
            }
        }
    }

    /// <summary>The bodies that there are of the file, for 剛体表示.</summary>
    /// <param name="model">For <see cref="BodyMark.Model"/>.</param>
    /// <param name="rate">As for <see cref="WriteBack(SceneModel, float)"/>.</param>
    internal void AddBodies(ImmutableArray<BodyMark>.Builder marks, int model, float rate)
    {
        for (var i = 0; i < _bodyOf.Length; i++)
        {
            if (_bodyOf[i] >= 0)
            {
                ref readonly var link = ref _links[_bodyOf[i]];
                var body = _model.RigidBodies[i];
                marks.Add(new BodyMark(model, i, body.Shape, body.Size, Matrix(Between(_before[link.Index], link.Body.WorldTransform, rate)), body.Mode != 0));
            }
        }
    }

    private bool IsFollower(in Link link, SceneModel pose) =>
        link.Mode == BodyMode.BoneFollow || (FollowsKeysWithoutPhysics && link.Bone >= 0 && pose.PhysicsOff[link.Bone]);

    private void SetFollows(in Link link, bool follows)
    {
        var mode = follows ? BodyMode.BoneFollow : link.Mode;
        var mask = _isAway || link.Mask == 0 ? (ushort)0 : (ushort)(link.Mask | _space.FloorMask);
        if (link.Body.Mode == mode && link.Body.CollisionMask == mask)
        {
            return;
        }

        link.Body.CollisionMask = mask;
        link.Body.Mode = mode;    // first, as the engine gives a follower no mass
        link.Body.SetMassProps(follows ? 0 : link.Mass);
        World.InvalidateCollisionPairs();
    }

    /// <summary>
    /// Impulse morphs of PMX 2.1. Undecided, as no recording has one: they push once per frame of the project, as strongly as the weight says, and one
    /// that holds only zeros stops its body, as the description of the format has it.
    /// </summary>
    private void Push(ReadOnlySpan<float> weights, float share)
    {
        for (var i = 0; i < weights.Length; i++)
        {
            if (_model.Morphs[i].Type != MorphType.Impulse || weights[i] == 0 || !float.IsFinite(weights[i]))
            {
                continue;
            }

            foreach (var impulse in _model.Morphs[i].Impulses)
            {
                if ((uint)impulse.RigidBody >= (uint)_bodyOf.Length || _bodyOf[impulse.RigidBody] is not (>= 0 and var index))
                {
                    continue;
                }

                var body = _links[index].Body;
                if (impulse.Velocity == Vector3.Zero && impulse.Torque == Vector3.Zero)
                {
                    (body.LinearVelocity, body.AngularVelocity) = (Vec3.Zero, Vec3.Zero);
                    continue;
                }

                var (push, turn) = (Vec(impulse.Velocity * (weights[i] * share)), Vec(impulse.Torque * (weights[i] * share)));
                var frame = impulse.Local ? body.WorldTransform.Rotation : Quat.Identity;
                body.ApplyCentralImpulse(frame * push);
                body.ApplyTorqueImpulse(frame * turn);
            }
        }
    }

    /// <summary>
    /// Whether something is no number any more, or a held body is far from where its bone is without physics. How far it is from the middle of the world says
    /// nothing, as a file may place a model anywhere; and what nothing holds may fall, see <see cref="PutBackLost"/>.
    /// </summary>
    private bool IsBroken(SceneModel pose)
    {
        var worlds = pose.Worlds;
        foreach (ref readonly var link in _links.AsSpan())
        {
            var (place, turn) = (link.Body.WorldTransform.Origin, link.Body.WorldTransform.Rotation);
            var (speed, spin) = (link.Body.LinearVelocity, link.Body.AngularVelocity);
            var home = link.Home >= 0 ? Vec(Vector3.Transform(new Vector3(link.Offset.Origin.x, link.Offset.Origin.y, link.Offset.Origin.z), worlds[link.Home])) : link.Rest.Origin;
            var way = (place - home).LengthSquared;
            if (!float.IsFinite(way) || (link.Loose < 0 && way > Farthest * Farthest) || !float.IsFinite(turn.x + turn.y + turn.z + turn.w)
                || !float.IsFinite(speed.LengthSquared) || !float.IsFinite(spin.LengthSquared))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// For each body its <see cref="Link.Home"/>: its own bone, or for one without, that of the nearest body that joints tie to it, over as few others as can
    /// be. Without that it would begin at its place in the file while the model stands elsewhere, and its joints would drag the others there. One that is
    /// tied to nothing stays at its place in the file. Undecided: what MMD does with one that should follow the bone it does not have. Here it stays there too,
    /// and holds what is tied to it there, wherever the model stands; no model of the recordings has one.
    /// </summary>
    private static int[] Homes(PmxPhysicsModel model)
    {
        var homes = model.RigidBodies.Select(b => b.BoneIndex).ToArray();
        var found = new List<(int Body, int Home)>();
        do
        {
            found.Clear();
            foreach (var joint in model.Joints)
            {
                Look(joint.RigidBodyAIndex, joint.RigidBodyBIndex);
                Look(joint.RigidBodyBIndex, joint.RigidBodyAIndex);
            }

            found.ForEach(f => homes[f.Body] = f.Home);
        }
        while (found.Count > 0);

        return homes;

        void Look(int body, int neighbour)
        {
            if (homes[body] < 0 && homes[neighbour] >= 0 && model.RigidBodies[body].PhysicsMode != (byte)BodyMode.BoneFollow)
            {
                found.Add((body, homes[neighbour]));
            }
        }
    }

    /// <summary>For each body its <see cref="Link.Loose"/>.</summary>
    private static int[] LooseBodies(PmxPhysicsModel model)
    {
        var loose = model.RigidBodies.Select((b, i) => b.PhysicsMode == (byte)BodyMode.BoneFollow ? -1 : i).ToArray();
        for (var isNew = true; isNew;)
        {
            isNew = false;
            foreach (var joint in model.Joints)
            {
                var (a, b) = (joint.RigidBodyAIndex, joint.RigidBodyBIndex);
                if (loose[a] != loose[b])
                {
                    loose[a] = loose[b] = Math.Min(loose[a], loose[b]);
                    isNew = true;
                }
            }
        }

        return loose;
    }

    /// <summary>The form that the engine takes, without what would break it.</summary>
    private PmxPhysicsModel Convert()
    {
        var result = new PmxPhysicsModel();
        foreach (var bone in _model.Bones)
        {
            result.BoneNames.Add(bone.Name);
            result.BonePositions.Add(Vec(bone.Position));
            result.BoneParents.Add(bone.Parent);
        }

        Array.Fill(_bodyOf, -1);
        if (!_space.HasRoomFor(_model.RigidBodies.Length))
        {
            _warnings.Add($"モデル「{_model.Name}」の剛体（{_model.RigidBodies.Length} 個）を入れると多すぎるので、このモデルの物理演算はしません。");
            return result;
        }

        var bad = new List<string>();
        for (var i = 0; i < _model.RigidBodies.Length; i++)
        {
            var body = _model.RigidBodies[i];
            var bone = (uint)body.Bone < (uint)_model.Bones.Length ? body.Bone : -1;
            if (!IsUsable(body.Position) || !IsUsable(body.Rotation) || !IsUsable(body.Size) || !float.IsFinite(body.Mass)
                || (bone >= 0 && !IsUsable(_model.Bones[bone].Position)))
            {
                bad.Add(body.Name);
                continue;
            }

            _bodyOf[i] = result.RigidBodies.Count;
            result.RigidBodies.Add(new PmxRigidBody
            {
                Name = body.Name, BoneIndex = bone, Group = (byte)(body.Group & 15), NonCollisionGroup = body.Mask, ShapeType = body.Shape,
                Size = Vec(Vector3.Max(body.Size, Vector3.Zero)), Position = Vec(body.Position), Rotation = Vec(body.Rotation), Mass = Math.Max(body.Mass, 0),
                LinearDamping = Rate(body.LinearDamping), AngularDamping = Rate(body.AngularDamping),    // the engine cuts these at 1; there are files with more
                Restitution = Rate(body.Restitution), Friction = Rate(body.Friction),
                PhysicsMode = body.Mode <= 2 ? body.Mode : (byte)0,
            });
        }

        Warn("剛体", bad);
        bad.Clear();
        foreach (var joint in _model.Joints)
        {
            var (a, b) = (BodyOf(joint.RigidBodyA), BodyOf(joint.RigidBodyB));
            if (a < 0 || b < 0 || a == b || !IsUsable(joint.Position) || !IsUsable(joint.Rotation) || !IsUsable(joint.PositionMin) || !IsUsable(joint.PositionMax)
                || !IsUsable(joint.RotationMin) || !IsUsable(joint.RotationMax) || !IsUsable(joint.PositionSpring) || !IsUsable(joint.RotationSpring))
            {
                bad.Add(joint.Name);
                continue;
            }

            result.Joints.Add(new PmxJoint
            {
                Name = joint.Name, JointType = joint.Type, RigidBodyAIndex = a, RigidBodyBIndex = b, Position = Vec(joint.Position), Rotation = Vec(joint.Rotation),
                LinearLowerLimit = Vec(joint.PositionMin), LinearUpperLimit = Vec(joint.PositionMax),
                AngularLowerLimit = Vec(joint.RotationMin), AngularUpperLimit = Vec(joint.RotationMax),
                SpringLinear = Vec(joint.PositionSpring), SpringAngular = Vec(joint.RotationSpring),
            });
        }

        Warn("ジョイント", bad);
        return result;

        int BodyOf(int index) => (uint)index < (uint)_bodyOf.Length ? _bodyOf[index] : -1;
        static bool IsUsable(Vector3 v) => v.LengthSquared() < 1e12f;    // false also for no number
        static float Rate(float rate) => float.IsFinite(rate) ? Math.Max(rate, 0) : 0;
        void Warn(string what, List<string> names)
        {
            if (names.Count > 0)
            {
                _warnings.Add($"モデル「{_model.Name}」の{what}{string.Join("、", names.Take(5).Select(n => $"「{n}」"))}"
                    + $"{(names.Count > 5 ? $"など {names.Count} 個" : "")}は、値が正しくないので使いません。");
            }
        }
    }

    private static Vec3 Vec(Vector3 v) => new(v.X, v.Y, v.Z);

    private static RigidTransform Transform(in Matrix4x4 world)
    {
        var turn = Quaternion.CreateFromRotationMatrix(world);
        return new RigidTransform(new Quat(turn.X, turn.Y, turn.Z, turn.W).Normalized, Vec(world.Translation));
    }

    private static Matrix4x4 Matrix(in RigidTransform transform)
    {
        var turn = transform.Rotation;
        return Matrix4x4.CreateFromQuaternion(new Quaternion(turn.x, turn.y, turn.z, turn.w)) with
        {
            Translation = new Vector3(transform.Origin.x, transform.Origin.y, transform.Origin.z),
        };
    }

    private static RigidTransform Between(in RigidTransform from, in RigidTransform to, float rate)
    {
        if (rate >= 1)
        {
            return to;
        }

        var turn = Quaternion.Slerp(
            new Quaternion(from.Rotation.x, from.Rotation.y, from.Rotation.z, from.Rotation.w), new Quaternion(to.Rotation.x, to.Rotation.y, to.Rotation.z, to.Rotation.w), rate);
        return new RigidTransform(new Quat(turn.X, turn.Y, turn.Z, turn.W), from.Origin + ((to.Origin - from.Origin) * rate));
    }
}
