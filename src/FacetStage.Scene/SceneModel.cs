using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>What the matrices of a model are worth. Nothing hangs on them unless they are solved, or at rest from the beginning.</summary>
internal enum MatrixState : byte { Solved, Unknown, Waiting }

/// <summary>
/// One model of a scene, used for as long as the scene exists: every frame only its values change.
/// <para>
/// In a frame: say what the motion says (<see cref="Moves"/> to <see cref="Visible"/>); <see cref="SolveBeforePhysics"/>; physics reads
/// <see cref="Worlds"/> and says with <see cref="SetPhysicsWorld"/> where it moved its bones; <see cref="SolveAfterPhysics"/>. Then <see cref="Worlds"/>,
/// <see cref="Skin"/>, <see cref="Weights"/> and <see cref="Materials"/> are those of the frame. Without physics both are called all the same. Solving again gives the
/// same: it does not change what the motion said, and allocates nothing.
/// </para>
/// <para>Solving is also the only place that applies group, flip, bone and material morphs.</para>
/// </summary>
public sealed class SceneModel
{
    /// <summary>
    /// The work that the IK of one model may take for a picture, counted in placed bones: a fraction of a second, and far more than real models ask for (a
    /// leg takes some hundreds). Both halves count together, and with them the frames before that <see cref="Project"/> solves for it.
    /// </summary>
    internal const int Budget = 3_000_000;

    /// <summary>What <see cref="SetPhysicsWorld"/> takes at most, in each direction: physics that says more has gone wrong; nothing that is seen is so far away.</summary>
    public const float Farthest = 1e6f;

    private readonly Vector3[] _moves;
    private readonly Quaternion[] _rotations;
    private readonly bool[] _ikOn;
    private readonly bool[] _physicsOff;
    private readonly OutsideParent[] _parents;
    private readonly float[] _morphs, _weights;
    private readonly GroupMorphs _groups;
    private readonly MaterialMorphs _materials;
    private readonly Skeleton _skeleton;
    private readonly InverseKinematics _ik;

    /// <summary>The bones that have more to do than to follow their parents, in their order.</summary>
    private readonly BoneStep[] _before, _after;
    private readonly IkChain?[] _chains;

    /// <summary>Null when all bones come after what they take something from.</summary>
    private readonly LaterBones? _later;

    /// <summary>Whether <see cref="_later"/> has the frame before the one that is solved next, and whether it has that of the current one.</summary>
    private bool _hasKept, _hasEarlier;
    private bool _hasPhysics, _hasSolvedIk;

    /// <summary>What is left of the <see cref="Budget"/>, and whether the next frame goes on with it.</summary>
    private int _work;
    private bool _goesOn;

    /// <summary>What keys and morphs say: the movements without append and IK.</summary>
    private readonly Vector3[] _ownShifts;
    private readonly Quaternion[] _ownTurns;

    /// <summary>For each bone, whether its keys let it start from <see cref="PhysicsPoses"/> at the moment.</summary>
    private readonly bool[] _startsFromPhysics;

    /// <summary>For each bone, whether it has something from append at the moment, and whether IK of its layer has turned it.</summary>
    private readonly bool[] _isAppended, _isLink;

    /// <summary>For each bone, what append gave it last or would have given it, had not physics or IK the last word: for <see cref="KeyOf"/>.</summary>
    private readonly Vector3[] _addedShifts;
    private readonly Quaternion[] _addedTurns;

    /// <summary>For each bone, its place in the calculation; and for <see cref="KeyOf"/> the bones of the IKs that turn it, of those that have a bone of physics in their chain. Made when it is asked for.</summary>
    private readonly BoneStep[] _stepOf;
    private int[][]? _iksOnPhysics;

    /// <summary>For each bone, whether it moves now as physics had it in the picture before, and whether it is done with the first half: see <see cref="Finished"/>.</summary>
    private readonly bool[] _swings, _isFinished;
    private readonly bool _isAllFinished;

    /// <summary>For each bone, whether IK finds it in the hands of physics: it swings, or physics is about to move it for the first time.</summary>
    private readonly bool[] _isPhysicsOwn;
    private readonly bool[] _isNever;
    private readonly Predicate<IkChain.Link> _isOwnLink;
    private bool _isLate;

    /// <summary>How the first, <see cref="_hasSolvedIk"/> and <see cref="_work"/> were when physics began.</summary>
    private readonly bool[] _keptIsAppended;
    private bool _keptHasSolvedIk;
    private int _keptWork;

    public SceneModel(ModelData data)
    {
        Data = data;
        var bones = data.Bones;
        _moves = new Vector3[bones.Length];
        _rotations = new Quaternion[bones.Length];
        _ikOn = new bool[bones.Length];
        _physicsOff = new bool[bones.Length];
        _startsFromPhysics = new bool[bones.Length];
        _parents = new OutsideParent[bones.Length];
        _morphs = new float[data.Morphs.Length];
        _weights = new float[data.Morphs.Length];
        _groups = new GroupMorphs(data.Morphs);
        _materials = new MaterialMorphs(data);
        _ownShifts = new Vector3[bones.Length];
        _ownTurns = new Quaternion[bones.Length];
        _isAppended = new bool[bones.Length];
        _addedShifts = new Vector3[bones.Length];
        _addedTurns = new Quaternion[bones.Length];
        _isLink = new bool[bones.Length];
        _keptIsAppended = new bool[bones.Length];
        _swings = new bool[bones.Length];
        _isNever = new bool[bones.Length];
        _isPhysicsOwn = new bool[bones.Length];
        _isOwnLink = link => _isPhysicsOwn[link.Bone];

        var warnings = new List<string>();
        var steps = BoneOrder.Of(data, warnings);
        var parents = new int[bones.Length];
        _stepOf = new BoneStep[bones.Length];
        foreach (var step in steps)
        {
            parents[step.Bone] = step.Parent;
            _stepOf[step.Bone] = step;
        }

        _chains = [.. Enumerable.Range(0, bones.Length).Select(i => IkChain.Of(data, i, warnings))];
        _later = LaterBones.Of(data, steps, _chains, s => LayerOf(s), warnings);
        var busy = steps.Where(s => s.AppendParent >= 0 || _chains[s.Bone] is not null).ToList();
        (_before, _after) = ([.. busy.Where(s => !s.IsAfterPhysics)], [.. busy.Where(s => s.IsAfterPhysics)]);
        _isFinished = Finished(steps, parents);
        _isAllFinished = Array.TrueForAll(_isFinished, f => f);
        Warnings = warnings;
        _skeleton = new Skeleton(bones, parents, MmdAssumptions.IkLeavesBehind(data.Format) ? LeftBehind(steps, parents) : null);
        _ik = new InverseKinematics(_skeleton);
        Reset();
    }

    public ModelData Data { get; }

    /// <summary>For each bone, as entered: from its rest position, along the axes of its parent.</summary>
    public Span<Vector3> Moves => _moves;

    /// <summary>For each bone, as entered.</summary>
    public Span<Quaternion> Rotations => _rotations;

    /// <summary>For each bone, whether its IK works; means nothing for a bone without IK.</summary>
    public Span<bool> IkOn => _ikOn;

    /// <summary>For each bone, whether it follows its keys although it has a body that physics moves.</summary>
    public Span<bool> PhysicsOff => _physicsOff;

    /// <summary>
    /// For each bone, what it hangs on instead of its own parent. Solving takes the place that the other model has at that moment, so
    /// that one should be solved before; <see cref="Project"/> sees to that. A bone of the model itself counts as none.
    /// </summary>
    public Span<OutsideParent> OutsideParents => _parents;

    /// <summary>What the model as a whole hangs on.</summary>
    public OutsideParent RootParent { get; set; }

    /// <summary>For each morph the value of its slider, as MMD exports it: without what group and flip morphs add.</summary>
    public Span<float> Morphs => _morphs;

    public bool Visible { get; set; }

    /// <summary>
    /// For each bone, the matrix of its own frame as MMD exports it: the translation is where the bone now is, so at rest it is a
    /// translation to <see cref="Bone.Position"/>. All numbers are finite.
    /// </summary>
    public ReadOnlySpan<Matrix4x4> Worlds => _skeleton.Worlds;

    /// <summary>For each bone, the matrix that takes a vertex from the model file to where it is now: translate(-Position) * Worlds.</summary>
    public ReadOnlySpan<Matrix4x4> Skin => _skeleton.Skin;

    /// <summary>
    /// For each morph the weight it acts with, including what group and flip morphs pass on: for the vertex, UV and impulse morphs, whose
    /// users must not follow the groups again.
    /// </summary>
    public ReadOnlySpan<float> Weights => _weights;

    /// <summary>For each material, what the material morphs make of it. The same objects in every frame.</summary>
    public MaterialState[] Materials => _materials.States;

    /// <summary>For the user: what about the bones of the file cannot be done as it says.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Whether the IK of the last frame was given up because the file asks for too much of it.</summary>
    public bool IsCutShort { get; private set; }

    internal MatrixState Matrices { get; set; } = MatrixState.Solved;

    /// <summary>
    /// From how many frames before a frame its matrices follow, because bones hang on others that are calculated later: 0 for nearly every model, at most
    /// <see cref="MmdAssumptions.MostEarlierFrames"/>. <see cref="Project"/> solves these frames too.
    /// </summary>
    internal int EarlierFrames => _later?.EarlierFrames ?? 0;

    /// <summary>What the IK of the last frame has cost, against <see cref="Budget"/>.</summary>
    internal int WorkDone => Budget - _work;

    /// <summary>For the test that asks a recording which of the ways is MMD's.</summary>
    internal SwingingChain IkOnSwinging { get; set; } = MmdAssumptions.IkOnSwinging;

    /// <summary>How often <see cref="SolveBeforePhysics"/> was called.</summary>
    internal int TimesSolved { get; private set; }

    /// <summary>Where the model as a whole is.</summary>
    internal Matrix4x4 Root => _skeleton.Root;

    /// <summary>The pose of the model file: nothing moved, all IK on, visible. The matrices stay until the bones are solved.</summary>
    public void Reset()
    {
        Array.Clear(_moves);
        Array.Fill(_rotations, Quaternion.Identity);
        Array.Fill(_ikOn, true);
        Array.Clear(_physicsOff);
        Array.Clear(_startsFromPhysics);
        Array.Clear(_parents);
        Array.Clear(_morphs);
        RootParent = OutsideParent.None;
        Visible = true;
    }

    /// <summary>
    /// Places all bones: morphs, append and IK in MMD's order, with what <see cref="Swing"/> says. Of the bones that MMD calculates after physics, only what keys and morphs
    /// say is in there yet. Forgets what physics said in the frame before.
    /// <para>
    /// A bone that takes something from a later one takes it from the frame that was kept with <see cref="KeepForNextFrame"/> just before, as
    /// <see cref="Project"/> does. If none was, from the same frame, as far as it is calculated.
    /// </para>
    /// </summary>
    public void SolveBeforePhysics() => SolveBeforePhysics(true);

    /// <param name="swings">False for a frame before the one that is asked for: there <see cref="Swing"/> means nothing.</param>
    internal void SolveBeforePhysics(bool swings)
    {
        TimesSolved++;
        var swing = swings ? Swing : null;
        _isLate = swing is not null;
        (_hasEarlier, _hasKept) = (_hasKept, false);
        (_work, _goesOn) = (_goesOn ? _work : Budget, false);
        IsCutShort = false;
        _hasPhysics = false;
        _groups.Apply(_morphs, _weights);
        _materials.Apply(_weights);
        var (shifts, turns) = (_skeleton.Shifts, _skeleton.Turns);
        _moves.CopyTo(shifts, 0);
        _rotations.CopyTo(turns, 0);
        Clean(shifts, turns);
        Scene.Morphs.ApplyToBones(Data.Morphs, _weights, shifts, turns);
        Clean(shifts, turns);
        for (var i = 0; i < _swings.Length; i++)
        {
            _swings[i] = swing is not null && swing.Apply(i, ref shifts[i], ref turns[i]);
            _isPhysicsOwn[i] = _swings[i] || (swings && Visible && PhysicsMoves is { } moves && moves[i] && !(KeysCanStopPhysics && _physicsOff[i]));
        }

        shifts.CopyTo(_ownShifts, 0);
        turns.CopyTo(_ownTurns, 0);
        HangOnParents();
        Array.Clear(_isAppended);
        _hasSolvedIk = false;
        Run(_before);
        Place(false);
        _skeleton.Keep();
        _isAppended.CopyTo(_keptIsAppended, 0);
        (_keptHasSolvedIk, _keptWork) = (_hasSolvedIk, _work);
        Matrices = MatrixState.Solved;
    }

    /// <summary>
    /// After both halves: what is solved next is the frame after this one, whose bones take from this one what they take from later bones. Counts for
    /// that one frame only, so that nothing remains of what was solved before.
    /// </summary>
    internal void KeepForNextFrame()
    {
        _later?.Keep(_skeleton);
        _hasKept = _later is not null;
        _goesOn = true;
    }

    /// <summary>
    /// Between the two halves of a frame: where physics has moved a bone, in the coordinates and with the meaning of <see cref="Worlds"/>. The bone
    /// stays there whatever its keys, append, parents and IK say, also in <see cref="SolveAfterPhysics"/>, which lets its children follow, and the bones after
    /// physics that take something from it (<see cref="MmdAssumptions.AppendSeesPhysics"/>). The order of the calls does not matter. A child whose bone
    /// physics moves too has to be told for itself.
    /// </summary>
    /// <param name="world">Turned and moved only, not scaled.</param>
    /// <returns>False when these are no usable numbers; then the bone stays where it is.</returns>
    public bool SetPhysicsWorld(int bone, in Matrix4x4 world)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                if (!(MathF.Abs(world[row, column]) <= Farthest))
                {
                    return false;
                }
            }
        }

        _skeleton.Put(bone, world);
        _hasPhysics = true;
        return true;
    }

    /// <summary>
    /// Lets everything follow the bones that physics moved, and calculates the bones that MMD calculates after physics. What the model hangs on
    /// stays as it was in <see cref="SolveBeforePhysics()"/>. Calling it again gives the same.
    /// <para>
    /// With <see cref="Swing"/>, as while playing, what hangs on bones of physics was placed already in the first half, from the picture before, and stays there. Without, it
    /// follows at once: that is where it comes to rest when nothing moves any more.
    /// </para>
    /// <para>
    /// The frames before, which <see cref="Project"/> solves for bones that hang on or follow later ones, know nothing of
    /// physics. MMD would take from them what physics had done there. So where physics moves such a parent or source, this takes it as it is in this
    /// frame: one frame earlier than MMD, but never away from what physics moves. A bone before physics that follows a later one of physics by append
    /// takes what the keys said there. Undecided: no project that was recorded with physics has bones that hang on or follow later ones.
    /// </para>
    /// </summary>
    public void SolveAfterPhysics()
    {
        if ((!_hasPhysics && _after.Length == 0) || (_isLate && _isAllFinished))
        {
            return;
        }

        if (_isLate)
        {
            _skeleton.Hold(_isFinished);
        }

        _skeleton.Return();
        _keptIsAppended.CopyTo(_isAppended, 0);
        (_hasSolvedIk, _work) = (_keptHasSolvedIk, _keptWork);
        if (_hasPhysics && _hasEarlier)
        {
            _skeleton.LetEarlierFollowPhysics();
        }

        Place(_hasSolvedIk);
        if (_after.Length > 0 && MmdAssumptions.AppendSeesPhysics)
        {
            for (var i = 0; i < _ownTurns.Length; i++)
            {
                if (_skeleton.IsPut(i))
                {
                    _skeleton.TakeMovementFromPlace(i);
                }
            }
        }

        Run(_after);
        Place(_keptHasSolvedIk);
    }

    /// <summary>
    /// For each bone the movement that physics left it with, or null. A bone whose next key switches physics off starts from there and not from the key
    /// before (<see cref="MmdAssumptions.IsPhysicsOff"/>); <see cref="ModelMotion"/> sees to that, and only reads them. They belong to whoever plays
    /// physics, who has them here only while calculating a time: so without physics a time is the same whatever was played before.
    /// </summary>
    public (Vector3 Move, Quaternion Turn)?[]? PhysicsPoses { get; set; }

    /// <summary>
    /// What the next <see cref="SolveBeforePhysics()"/> takes on from the picture before; null when nothing swings. Like <see cref="PhysicsPoses"/> it belongs to whoever plays
    /// physics, who has it here only while calculating.
    /// </summary>
    public BoneSwing? Swing { get; set; }

    /// <summary>
    /// For each bone, whether it has a body that physics moves; null without physics. IK leaves these alone (<see cref="MmdAssumptions.IkOnSwinging"/>) also where there is no
    /// <see cref="Swing"/>: at the beginning, and where bodies are to go before a step. Belongs, as that does, to whoever plays physics.
    /// </summary>
    public bool[]? PhysicsMoves { get; set; }

    /// <summary>Whether <see cref="PhysicsOff"/> takes a bone out of <see cref="PhysicsMoves"/>.</summary>
    public bool KeysCanStopPhysics { get; set; }

    /// <summary>Whether what hangs on bones of physics stays where the first half put it: that was solved with <see cref="Swing"/>.</summary>
    public bool IsLate => _isLate;

    internal Span<bool> StartsFromPhysics => _startsFromPhysics;

    /// <summary>
    /// After both halves: how the bones that physics moved stand to their parents, for <see cref="Swing"/>. What is there of others stays: MMD goes on from it when keys give a
    /// bone back to physics (<see cref="MmdAssumptions.SwingsOnePictureLate"/>).
    /// </summary>
    /// <param name="onlyTurns">For which bones the move is left out.</param>
    public void KeepSwing(SwungBone?[] swing, ReadOnlySpan<bool> onlyTurns)
    {
        for (var i = 0; i < swing.Length; i++)
        {
            if (_hasPhysics && _skeleton.IsPut(i) && _skeleton.MovementFromPlace(i, out var shift, out var turn))
            {
                swing[i] = new SwungBone(onlyTurns[i] ? null : shift, turn, true);
            }
        }
    }

    /// <summary>
    /// After both halves of a whole frame of the project: how the bones that physics moved now stand to their parents. What append and morphs did to the
    /// bone counts as its own movement then. A bone that is on the way from such a pose to its key keeps it; those of all others are over.
    /// </summary>
    /// <param name="poses">What this frame was calculated with.</param>
    /// <param name="next">Gets the <see cref="PhysicsPoses"/> for the times after this frame.</param>
    public void KeepPhysicsPoses((Vector3 Move, Quaternion Turn)?[] poses, (Vector3 Move, Quaternion Turn)?[] next)
    {
        for (var i = 0; i < next.Length; i++)
        {
            next[i] = _hasPhysics && _skeleton.IsPut(i) && _skeleton.MovementFromPlace(i, out var shift, out var turn) ? (shift, turn)
                : _startsFromPhysics[i] ? poses[i] : null;
        }
    }

    /// <summary>
    /// After both halves, and with everything hanging on where physics has its parent now: with which key the bone would be where it is, if keys moved it. So what append and bone morphs add
    /// is not in it. That is so without physics and without the IKs that have a bone of physics in their chain (<see cref="ProjectBones.IkOnPhysics"/>), when all other bones that these or physics have moved
    /// get their keys from here, too. A bone that nothing but its keys moves has what the keys say, to the last bit. So it is in a hidden model, too, where nothing swings, but where the IK of the hair works.
    /// </summary>
    /// <returns>Without a turn (four zeros) when there is none in usable numbers.</returns>
    public BakedPose KeyOf(int bone)
    {
        if (!IsMovedByOthers(bone))
        {
            return new BakedPose(_moves[bone], _rotations[bone]);
        }

        if (!HasMovement(bone, out var shift, out var turn))
        {
            return default;
        }

        var step = _stepOf[bone];
        if (step.AppendParent >= 0)
        {
            var (addedShift, addedTurn) = (_addedShifts[bone], _addedTurns[bone]);
            if (IsMovedByOthers(step.AppendParent) && HasMovement(step.AppendParent, out var otherShift, out var otherTurn))
            {
                // With the keys the source is there from the beginning; now append had it before physics or IK did.
                (addedShift, addedTurn) = Added(step, otherShift, otherTurn);
            }

            (shift, turn) = (shift - addedShift, MmdAssumptions.WithoutAppended(turn, addedTurn));
        }

        Scene.Morphs.TakeFromBone(Data.Morphs, _weights, bone, ref shift, ref turn);
        turn = Quaternion.Normalize(turn);
        return float.IsFinite(shift.LengthSquared()) && float.IsFinite(turn.LengthSquared()) ? new BakedPose(shift, turn) : default;
    }

    /// <summary>After both halves: whether the IK of this bone has turned its chain.</summary>
    public bool IsIkWorking(int bone) => ChainOf(bone) is not null;

    /// <summary>Whether physics has put the bone where it is, or an IK that has a bone of physics in its chain.</summary>
    private bool IsMovedByOthers(int bone)
    {
        if (_hasPhysics && _skeleton.IsPut(bone))
        {
            return true;
        }

        foreach (var ik in (_iksOnPhysics ??= IksOnPhysics())[bone])
        {
            if (IsIkWorking(ik))
            {
                return true;
            }
        }

        return false;
    }

    private int[][] IksOnPhysics()
    {
        var moved = ProjectBones.MovedIn(Data);
        var iks = Enumerable.Range(0, _chains.Length).Where(i => _chains[i] is not null && ProjectBones.IsOnPhysics(Data.Bones[i], moved)).ToArray();
        return [.. _chains.Select((_, bone) => iks.Where(ik => _chains[ik]!.Links.Any(l => l.Bone == bone)).ToArray())];
    }

    /// <summary>How the bone stands to its parent, whatever moved it.</summary>
    private bool HasMovement(int bone, out Vector3 shift, out Quaternion turn)
    {
        if (_hasPhysics && _skeleton.IsPut(bone))
        {
            return _skeleton.MovementFromPlace(bone, out shift, out turn);
        }

        (shift, turn) = (_skeleton.Shifts[bone], _skeleton.Turns[bone]);
        return true;
    }

    /// <summary>After both halves: copies the pose for others, without anything new.</summary>
    /// <param name="worlds">Gets <see cref="Worlds"/>.</param>
    /// <param name="swung">For each bone that physics moved gets what <see cref="Skeleton.Movement"/> asks for, for all others null.</param>
    /// <param name="above">Gets for each bone what its movement comes on top of.</param>
    internal void CopyPose(Span<Matrix4x4> worlds, Span<(Matrix4x4 Skin, Matrix4x4 Above)?> swung, Span<Matrix4x4> above)
    {
        Worlds.CopyTo(worlds);
        for (var i = 0; i < above.Length; i++)
        {
            above[i] = _skeleton.Above(i);
        }

        for (var i = 0; i < swung.Length; i++)
        {
            swung[i] = _hasPhysics && _skeleton.IsPut(i) ? (Skin[i], _skeleton.Above(i)) : null;
        }
    }

    /// <param name="isKept">See <see cref="Skeleton.PlaceAfterIk"/>.</param>
    private void Place(bool isKept)
    {
        if (_hasSolvedIk)
        {
            _skeleton.PlaceAfterIk(isKept);
        }
        else
        {
            _skeleton.PlaceAll();
        }
    }

    /// <summary>
    /// What is no number or beyond all bounds becomes no movement. The sum of what remains can still overflow; that is what
    /// <see cref="Skeleton.Place"/> looks at.
    /// </summary>
    private static void Clean(Vector3[] shifts, Quaternion[] turns)
    {
        for (var i = 0; i < shifts.Length; i++)
        {
            if (!float.IsFinite(shifts[i].LengthSquared()))
            {
                shifts[i] = Vector3.Zero;
            }

            if (!MmdMath.IsTurn(turns[i]))
            {
                var length = turns[i].LengthSquared();
                turns[i] = length > 1e-12f && float.IsFinite(length) ? Quaternion.Normalize(turns[i]) : Quaternion.Identity;
            }
        }
    }

    private void HangOnParents()
    {
        _skeleton.Release(IsThere(RootParent)
            ? MmdAssumptions.WholeModelOnOutsideParent(RestOf(RootParent), BoneWorlds.Solved(RootParent.Model!, RootParent.Bone))
            : Matrix4x4.Identity);
        if (_hasEarlier)
        {
            _later!.Hang(_skeleton);
        }

        for (var i = 0; i < _parents.Length; i++)
        {
            if (IsThere(_parents[i]))
            {
                var world = BoneWorlds.Solved(_parents[i].Model!, _parents[i].Bone);
                _skeleton.Hang(i, MmdAssumptions.OnOutsideParent(Data.Bones[i].Position, RestOf(_parents[i]), world));
            }
        }

        bool IsThere(OutsideParent parent) => parent.Model is { Matrices: MatrixState.Solved } model && model != this && parent.Bone < model.Data.Bones.Length;
        static Vector3 RestOf(OutsideParent parent) => parent.Bone < 0 ? Vector3.Zero : parent.Model!.Data.Bones[parent.Bone].Position;
    }

    /// <summary>
    /// MMD goes through the bones layer by layer: append, then IK with the matrices that this gives, then once more what append gives to
    /// the bones that IK did not turn, now from the turns after it.
    /// </summary>
    private void Run(BoneStep[] steps)
    {
        for (int from = 0, to; from < steps.Length; from = to)
        {
            var layer = LayerOf(steps[from]);
            var hasIk = false;
            for (to = from; to < steps.Length && LayerOf(steps[to]) == layer; to++)
            {
                hasIk |= ChainOf(steps[to].Bone) is not null;
                Append(steps[to], false);
            }

            if (!hasIk)
            {
                continue;
            }

            _work -= _skeleton.Turns.Length;
            _skeleton.PlaceAll();
            _hasSolvedIk = true;
            Array.Clear(_isLink);
            for (var i = from; i < to; i++)
            {
                if (ChainOf(steps[i].Bone) is { } chain)
                {
                    StartFromKeys(chain);
                    _ik.Solve(chain, IkOnSwinging == SwingingChain.IsTurned ? _isNever : _isPhysicsOwn, ref _work);
                    if (_work <= 0)
                    {
                        IsCutShort = true;
                        return;
                    }
                }
            }

            for (var i = from; i < to && MmdAssumptions.FollowersSeeIk; i++)
            {
                Append(steps[i], true);
            }
        }
    }

    /// <summary>All bones of a PMD are one layer; <see cref="MmdAssumptions.PmdLayer"/> is only their order.</summary>
    private int LayerOf(in BoneStep step) => Data.Format == ModelFormat.Pmd ? 0 : Data.Bones[step.Bone].Layer;

    /// <summary>The IK of a bone if it works at the moment.</summary>
    private IkChain? ChainOf(int bone) =>
        _ikOn[bone] && _chains[bone] is { } chain && !(IkOnSwinging == SwingingChain.IsLeftAlone && Array.Exists(chain.Links, _isOwnLink)) ? chain : null;

    /// <summary>Notes the links and takes from them what append gave, but not yet from their matrices.</summary>
    private void StartFromKeys(IkChain chain)
    {
        foreach (ref readonly var link in chain.Links.AsSpan())
        {
            _isLink[link.Bone] = true;
            if (_isAppended[link.Bone] && !MmdAssumptions.IkKeepsAppend)
            {
                _isAppended[link.Bone] = false;    // not again for another IK, which goes on from the turn of this one
                _skeleton.Turn(link.Bone, _ownTurns[link.Bone]);
            }
        }
    }

    /// <summary>Gives a bone its own movement and a part of what the bone does that it follows, if there is one.</summary>
    /// <param name="isAgain">After the IK of the layer. What that has turned stays as it is.</param>
    private void Append(in BoneStep step, bool isAgain)
    {
        if (step.AppendParent < 0)
        {
            return;
        }

        var bone = Data.Bones[step.Bone];
        var source = _hasEarlier && !_skeleton.IsPut(step.AppendParent) && _later!.HasTurn(step.Bone, isAgain, out var earlier) ? earlier : _skeleton.Turns[step.AppendParent];
        var (addedShift, addedTurn) = Added(step, _skeleton.Shifts[step.AppendParent], source);
        (_addedShifts[step.Bone], _addedTurns[step.Bone]) = (addedShift, addedTurn);
        if (_swings[step.Bone] || (isAgain && _isLink[step.Bone]))    // what it takes from another bone is in there
        {
            return;
        }

        var (turn, shift) = (_ownTurns[step.Bone], _ownShifts[step.Bone]);
        if ((bone.Flags & BoneFlags.AppendRotation) != 0)
        {
            var both = MmdAssumptions.WithAppended(turn, addedTurn);
            turn = float.IsFinite(both.LengthSquared()) ? both : turn;
        }

        if ((bone.Flags & BoneFlags.AppendTranslation) != 0)
        {
            var both = shift + addedShift;
            shift = float.IsFinite(both.LengthSquared()) ? both : shift;
        }

        _isAppended[step.Bone] = true;
        _skeleton.Turn(step.Bone, turn);
        _skeleton.Shifts[step.Bone] = shift;
    }

    /// <summary>What a bone takes from the one that it follows.</summary>
    private (Vector3 Shift, Quaternion Turn) Added(in BoneStep step, Vector3 shift, Quaternion turn)
    {
        var bone = Data.Bones[step.Bone];
        return (
            (bone.Flags & BoneFlags.AppendTranslation) != 0 && (!step.IsAfterPhysics || MmdAssumptions.AppendShiftsAfterPhysics) ? shift * bone.AppendRate : Vector3.Zero,
            (bone.Flags & BoneFlags.AppendRotation) != 0 ? MmdAssumptions.AppendedTurn(turn, bone.AppendRate, Data.Format == ModelFormat.Pmd) : Quaternion.Identity);
    }

    /// <summary>
    /// The bones that physics no longer moves by their parents when it is one picture late. Not those that are calculated after physics, nor what hangs on them, on links of IK after
    /// physics or on a later bone: these follow what they find.
    /// </summary>
    private bool[] Finished(BoneStep[] steps, int[] parents)
    {
        var goesOn = new bool[parents.Length];
        foreach (var step in steps)
        {
            goesOn[step.Bone] |= step.IsAfterPhysics;
            if (step.IsAfterPhysics && _chains[step.Bone] is { } chain)
            {
                Array.ForEach(chain.Links, l => goesOn[l.Bone] = true);
            }
        }

        foreach (var bone in _later?.Children ?? [])
        {
            goesOn[bone] = true;
        }

        foreach (var bone in BoneOrder.ParentsFirst(parents))
        {
            goesOn[bone] |= parents[bone] >= 0 && goesOn[parents[bone]];
        }

        return [.. goesOn.Select(g => !g)];
    }

    /// <summary>The bones that hang on links or targets of IK without being any of what IK or append moves.</summary>
    private bool[] LeftBehind(BoneStep[] steps, int[] parents)
    {
        var isMoved = new bool[parents.Length];
        var follows = new bool[parents.Length];
        foreach (var step in steps)
        {
            follows[step.Bone] = step.AppendParent >= 0;
            if (_chains[step.Bone] is { } chain)
            {
                Array.ForEach(chain.Links, l => isMoved[l.Bone] = true);
                for (var at = chain.Target; at >= 0 && !isMoved[at]; at = parents[at])
                {
                    isMoved[at] = true;    // the target and what is between it and the links
                }
            }
        }

        var stays = new bool[parents.Length];
        foreach (var bone in BoneOrder.ParentsFirst(parents))
        {
            stays[bone] = !isMoved[bone] && !follows[bone] && parents[bone] is >= 0 and var parent && (stays[parent] || isMoved[parent]);
        }

        return stays;
    }
}
