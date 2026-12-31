using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// Where the bones of one model are: from the movement of each bone to its matrices, over its parents. Whatever the numbers that
/// go in, the matrices contain only finite ones.
/// </summary>
internal sealed class Skeleton
{
    private readonly Vector3[] _positions;
    private readonly int[] _parents;
    private readonly int[] _parentsFirst;
    private readonly bool[] _isPut, _isOutside;

    /// <summary>See <see cref="Hold"/>; null for none.</summary>
    private bool[]? _isHeld;

    /// <summary>Of the bones that hang outside, those that hang where their own parent was; and what physics moves, itself or by a parent.</summary>
    private readonly bool[] _isOnEarlier, _isMoved;

    /// <summary>Bones of which IK gave the matrix of the turn itself, and those matrices.</summary>
    private readonly bool[] _hasSpin;
    private readonly Matrix4x4[] _spins;

    /// <summary>See <see cref="PlaceAfterIk"/>. The first is null when there are none.</summary>
    private readonly bool[]? _canStay;
    private readonly bool[] _stays;

    /// <summary>The matrices at the last <see cref="Keep"/>, for those bones; empty when there are none.</summary>
    private readonly Matrix4x4[] _keptSkins;

    private readonly Vector3[] _keptShifts;
    private readonly Quaternion[] _keptTurns;
    private readonly bool[] _keptHasSpin;
    private readonly Matrix4x4[] _keptSpins;

    /// <summary>For a bone that hangs outside, what stands in place of the matrix of its parent.</summary>
    private readonly Matrix4x4[] _outside;

    /// <summary>See <see cref="Way"/>.</summary>
    private readonly int[] _way, _seen;
    private int _wayLength, _wayNumber;
    private Matrix4x4 _root = Matrix4x4.Identity;

    /// <param name="parents">Without loops.</param>
    /// <param name="canStay">The bones that IK leaves behind, if there are any: <see cref="MmdAssumptions.IkLeavesBehind"/>.</param>
    public Skeleton(Bone[] bones, int[] parents, bool[]? canStay = null)
    {
        _positions = [.. bones.Select(b => b.Position)];
        _parents = parents;
        _parentsFirst = BoneOrder.ParentsFirst(parents);
        _isPut = new bool[bones.Length];
        _hasSpin = new bool[bones.Length];
        _spins = new Matrix4x4[bones.Length];
        _canStay = canStay;
        _stays = new bool[bones.Length];
        _keptSkins = canStay is null ? [] : new Matrix4x4[bones.Length];
        _keptShifts = new Vector3[bones.Length];
        _keptTurns = new Quaternion[bones.Length];
        _keptHasSpin = new bool[bones.Length];
        _keptSpins = new Matrix4x4[bones.Length];
        _isOutside = new bool[bones.Length];
        _isOnEarlier = new bool[bones.Length];
        _isMoved = new bool[bones.Length];
        _outside = new Matrix4x4[bones.Length];
        _way = new int[bones.Length];
        _seen = new int[bones.Length];
        Shifts = new Vector3[bones.Length];
        Turns = new Quaternion[bones.Length];
        Skin = new Matrix4x4[bones.Length];
        Worlds = new Matrix4x4[bones.Length];
        Array.Fill(Turns, Quaternion.Identity);
        PlaceAll();
    }

    /// <summary>How each bone is moved, along the axes of its parent.</summary>
    public Vector3[] Shifts { get; }

    /// <summary>How each bone is turned as its parent sees it.</summary>
    public Quaternion[] Turns { get; }

    /// <summary>See <see cref="SceneModel.Skin"/>.</summary>
    public Matrix4x4[] Skin { get; }

    /// <summary>See <see cref="SceneModel.Worlds"/>.</summary>
    public Matrix4x4[] Worlds { get; }

    /// <summary>What the whole model hangs on.</summary>
    public Matrix4x4 Root => _root;

    /// <summary>The bones of the way asked for last, each after its parent.</summary>
    public Span<int> Way => _way.AsSpan(0, _wayLength);

    /// <summary>Forgets all outside parents and all that physics said.</summary>
    /// <param name="root">What the whole model hangs on.</param>
    public void Release(in Matrix4x4 root)
    {
        Array.Clear(_isPut);
        _isHeld = null;
        Array.Clear(_hasSpin);
        Array.Clear(_isOutside);
        Array.Clear(_isOnEarlier);
        _root = IsFinite(root) ? root : Matrix4x4.Identity;
    }

    /// <summary>Remembers all movements, for <see cref="Return"/>.</summary>
    public void Keep()
    {
        Shifts.CopyTo(_keptShifts, 0);
        Turns.CopyTo(_keptTurns, 0);
        _hasSpin.CopyTo(_keptHasSpin, 0);
        _spins.CopyTo(_keptSpins, 0);
        if (_canStay is not null)
        {
            Skin.CopyTo(_keptSkins, 0);
        }
    }

    /// <summary>Gives the bones the movements that they had at the last <see cref="Keep"/>.</summary>
    public void Return()
    {
        _keptShifts.CopyTo(Shifts, 0);
        _keptTurns.CopyTo(Turns, 0);
        _keptHasSpin.CopyTo(_hasSpin, 0);
        _keptSpins.CopyTo(_spins, 0);
    }

    /// <summary>Turns a bone. In MMD the matrix stays as it is given here, and the quaternion that is made of it is for later calculations.</summary>
    /// <param name="spin">Without movement.</param>
    /// <returns>Whether that changes the bone.</returns>
    public bool Spin(int bone, in Matrix4x4 spin)
    {
        if (_hasSpin[bone] && _spins[bone] == spin)
        {
            return false;
        }

        (_hasSpin[bone], _spins[bone]) = (true, spin);
        Turns[bone] = MmdMath.Turn(spin);
        return true;
    }

    /// <summary>Turns a bone.</summary>
    /// <returns>Whether that changes the bone.</returns>
    public bool Turn(int bone, Quaternion turn)
    {
        if (!_hasSpin[bone] && Turns[bone] == turn)
        {
            return false;
        }

        (_hasSpin[bone], Turns[bone]) = (false, turn);
        return true;
    }

    /// <summary>Lets a bone hang on this instead of its parent.</summary>
    public void Hang(int bone, in Matrix4x4 outside)
    {
        if (IsFinite(outside))
        {
            (_isOutside[bone], _isOnEarlier[bone], _outside[bone]) = (true, false, outside);
        }
    }

    /// <summary>Lets a bone hang on its parent as that was in the frame before.</summary>
    /// <param name="skin">The matrix that the parent had there.</param>
    public void HangOnEarlier(int bone, in Matrix4x4 skin) => (_isOutside[bone], _isOnEarlier[bone], _outside[bone]) = (true, true, skin);

    /// <summary>
    /// The frame before was solved without physics. So a bone whose parent physics moves now, or a parent of that, hangs on its parent as it is.
    /// </summary>
    public void LetEarlierFollowPhysics()
    {
        foreach (var bone in _parentsFirst)
        {
            var isOnParent = _parents[bone] >= 0 && (!_isOutside[bone] || _isOnEarlier[bone]);
            _isMoved[bone] = _isPut[bone] || (isOnParent && _isMoved[_parents[bone]]);
            if (_isMoved[bone] && _isOnEarlier[bone])
            {
                _isOutside[bone] = false;
            }
        }
    }

    /// <summary>Puts a bone somewhere, whatever its parent and its own movement say.</summary>
    public void Put(int bone, in Matrix4x4 world)
    {
        _isPut[bone] = true;
        Worlds[bone] = world;
        Skin[bone] = MmdMath.Multiply(Matrix4x4.CreateTranslation(-_positions[bone]), world);
        if (!IsFinite(Skin[bone]))
        {
            Skin[bone] = world;
        }
    }

    /// <summary>Until the next <see cref="Release"/> these bones stay where they are, whatever happens above them.</summary>
    public void Hold(bool[] bones) => _isHeld = bones;

    private bool IsFixed(int bone) => _isPut[bone] || _isHeld?[bone] == true;

    /// <summary>Makes the movement of a bone that was put somewhere the one that leads there from its parent, whose matrix must be right.</summary>
    public void TakeMovementFromPlace(int bone)
    {
        if (MovementFromPlace(bone, out var shift, out var turn))
        {
            (Turns[bone], Shifts[bone]) = (turn, shift);
        }
    }

    /// <summary>The movement that leads from the parent, whose matrix must be right, to where the bone is.</summary>
    /// <returns>False when there is none in numbers.</returns>
    public bool MovementFromPlace(int bone, out Vector3 shift, out Quaternion turn)
    {
        var movement = Movement(_positions[bone], Skin[bone], Above(bone));
        (shift, turn) = movement ?? (default, Quaternion.Identity);
        return movement is not null;
    }

    /// <summary>The same for matrices that were copied.</summary>
    /// <param name="skin">See <see cref="Skin"/>.</param>
    /// <param name="above">See <see cref="Above"/>.</param>
    public static (Vector3 Move, Quaternion Turn)? Movement(Vector3 position, in Matrix4x4 skin, in Matrix4x4 above)
    {
        if (!Matrix4x4.Invert(above, out var toParent))
        {
            return null;
        }

        var local = skin * toParent;
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(local));
        var shift = Vector3.Transform(position, local) - position;
        return float.IsFinite(turn.LengthSquared()) && float.IsFinite(shift.LengthSquared()) ? (shift, turn) : null;
    }

    public bool IsPut(int bone) => _isPut[bone];

    /// <summary>The bone whose movement moves this one; -1 for none.</summary>
    public int ParentOf(int bone) => IsFixed(bone) || _isOutside[bone] ? -1 : _parents[bone];

    /// <summary>The matrix that a bone's own movement comes on top of.</summary>
    public ref readonly Matrix4x4 Above(int bone)
    {
        if (_isOutside[bone])
        {
            return ref _outside[bone];
        }

        return ref _parents[bone] < 0 ? ref _root : ref Skin[_parents[bone]];
    }

    public void PlaceAll()
    {
        foreach (var bone in _parentsFirst)
        {
            Place(bone);
        }
    }

    /// <summary>
    /// The same after IK, which leaves some bones behind (<see cref="MmdAssumptions.IkLeavesBehind"/>): they keep the matrices that they have.
    /// </summary>
    /// <param name="isKept">
    /// Whether these are from before physics, as at the last <see cref="Keep"/>. Then such a bone makes the same movement as its parent has made since,
    /// because physics moved that or something above it. So it keeps its place beside the parent, and nothing jumps where physics moves nothing.
    /// </param>
    public void PlaceAfterIk(bool isKept)
    {
        foreach (var bone in _parentsFirst)
        {
            _stays[bone] = _canStay is not null && _canStay[bone] && ParentOf(bone) is >= 0 and var parent && (_stays[parent] || IsFixed(parent) || !_canStay[parent]);
            if (!_stays[bone])
            {
                Place(bone);
            }
            else if (isKept)
            {
                MoveWithParent(bone);
            }
        }
    }

    private void MoveWithParent(int bone)
    {
        var parent = _parents[bone];
        var skin = _keptSkins[bone];
        if (Skin[parent] != _keptSkins[parent])
        {
            if (!Matrix4x4.Invert(_keptSkins[parent], out var toParent))
            {
                Place(bone);
                return;
            }

            skin = MmdMath.Multiply(MmdMath.Multiply(skin, toParent), Skin[parent]);
        }

        var world = skin;
        world.Translation = MmdMath.Transform(_positions[bone], skin);
        if (IsFinite(skin) && IsFinite(world))
        {
            (Skin[bone], Worlds[bone]) = (skin, world);
        }
        else
        {
            Place(bone);
        }
    }

    /// <summary>Calculates one bone; its parent must be right already.</summary>
    public void Place(int bone)
    {
        if (IsFixed(bone))
        {
            return;
        }

        var position = _positions[bone];
        ref readonly var above = ref Above(bone);
        ref var skin = ref Skin[bone];
        ref var world = ref Worlds[bone];
        if (!_hasSpin[bone] && Turns[bone].IsIdentity && Shifts[bone] == Vector3.Zero)
        {
            skin = above;    // exactly, so that a model at rest stays as its file has it
        }
        else
        {
            skin = MmdMath.Skin(position, Shifts[bone], _hasSpin[bone] ? _spins[bone] : MmdMath.Matrix(Turns[bone]), above);
        }

        world = skin;
        world.Translation = MmdMath.Transform(position, skin);
        if (!IsFinite(skin) || !IsFinite(world))
        {
            // Too far away, or the file has no real position for it: the bone does nothing by itself.
            skin = above;
            world = Matrix4x4.CreateTranslation(position) * above;
            world = IsFinite(world) ? world : above;
        }
    }

    /// <summary>Starts a new <see cref="Way"/>.</summary>
    public void BeginWay()
    {
        _wayLength = 0;
        _wayNumber++;
    }

    /// <summary>Adds a bone to the way, with all above it.</summary>
    public void AddWay(int bone)
    {
        var first = _wayLength;
        for (var at = bone; at >= 0 && _seen[at] != _wayNumber; at = ParentOf(at))
        {
            _seen[at] = _wayNumber;
            _way[_wayLength++] = at;
        }

        Array.Reverse(_way, first, _wayLength - first);
    }

    /// <summary>The last row can hold anything that is far away; the others only what turns and, from physics, a little more.</summary>
    public static bool IsFinite(in Matrix4x4 m) =>
        float.IsFinite(m.M41 + m.M42 + m.M43) && float.IsFinite(m.M11 + m.M12 + m.M13 + m.M21 + m.M22 + m.M23 + m.M31 + m.M32 + m.M33);
}
