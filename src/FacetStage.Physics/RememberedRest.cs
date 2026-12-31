#nullable enable
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Scene;

namespace FacetStage.Physics;

/// <summary>
/// The bodies of a project after they have come to rest at the begin of a film, so that a film that is repeated need not calculate it at each turn: that takes as long as several
/// pictures. It comes from the poses, the switches and the gravity alone, as all bodies are put to their places first; so it is the same again when these are the same, bit by
/// bit, whatever they were made from. The switches of IK are among them, as the bodies begin where IK has the bones, and the poses that are kept are those after it has let go. The memory is used again for each other begin.
/// </summary>
internal sealed class RememberedRest
{
    private Matrix4x4[] _worlds = [];
    private float[] _weights = [];
    private bool[] _switches = [];
    private Vector3 _gravity;
    private bool _isComplete;

    /// <summary>For each model.</summary>
    public BodyState[][] Bodies { get; private set; } = [];

    public RememberedContacts Contacts { get; } = new();

    /// <param name="models">Solved, but not yet moved by physics.</param>
    public bool IsFor(ReadOnlySpan<SceneModel> models, Vector3 gravity)
    {
        if (!_isComplete || Bodies.Length != models.Length || !AreSame<Vector3>([gravity], [_gravity]))
        {
            return false;
        }

        var (world, weight, isOn) = (0, 0, 0);
        foreach (var model in models)
        {
            if (!IsNext(model.Worlds, _worlds, ref world) || !IsNext(model.Weights, _weights, ref weight) || !IsNext<bool>(model.PhysicsOff, _switches, ref isOn)
                || !IsNext<bool>(model.IkOn, _switches, ref isOn) || !IsNext<bool>([model.Visible], _switches, ref isOn))
            {
                return false;
            }
        }

        return true;

        static bool IsNext<T>(ReadOnlySpan<T> values, T[] kept, ref int at)
            where T : unmanaged
        {
            var isSame = at + values.Length <= kept.Length && AreSame(values, kept.AsSpan(at, values.Length));
            at += values.Length;
            return isSame;
        }

        // Also where a number is none, or 0 with another sign.
        static bool AreSame<T>(ReadOnlySpan<T> a, ReadOnlySpan<T> b)
            where T : unmanaged => MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b));
    }

    /// <summary>What was there is forgotten; <see cref="Complete"/> follows when <see cref="Bodies"/> and <see cref="Contacts"/> are filled.</summary>
    /// <inheritdoc cref="IsFor"/>
    public void Begin(ReadOnlySpan<SceneModel> models, Vector3 gravity)
    {
        _isComplete = false;
        _gravity = gravity;
        if (Bodies.Length != models.Length)
        {
            var (worlds, weights, switches) = (0, 0, 0);
            foreach (var model in models)
            {
                worlds += model.Worlds.Length;
                weights += model.Weights.Length;
                switches += model.PhysicsOff.Length + model.IkOn.Length + 1;
            }

            (_worlds, _weights, _switches) = (new Matrix4x4[worlds], new float[weights], new bool[switches]);
            Bodies = [.. Enumerable.Range(0, models.Length).Select(_ => Array.Empty<BodyState>())];
        }

        var (world, weight, isOn) = (0, 0, 0);
        foreach (var model in models)
        {
            Keep(model.Worlds, _worlds, ref world);
            Keep(model.Weights, _weights, ref weight);
            Keep<bool>(model.PhysicsOff, _switches, ref isOn);
            Keep<bool>(model.IkOn, _switches, ref isOn);
            Keep<bool>([model.Visible], _switches, ref isOn);
        }

        static void Keep<T>(ReadOnlySpan<T> values, T[] kept, ref int at)
        {
            values.CopyTo(kept.AsSpan(at));
            at += values.Length;
        }
    }

    public void Complete() => _isComplete = true;
}

/// <summary>What the engine takes on of a body from one step to the next; the rest follows from it or never changes.</summary>
/// <param name="Before">Where it was one step before.</param>
internal readonly record struct BodyState(
    BulletPhysics.RigidTransform Place, BulletPhysics.RigidTransform Target, BulletPhysics.RigidTransform StepTarget, BulletPhysics.Vec3 Speed, BulletPhysics.Vec3 Spin,
    BulletPhysics.RigidTransform Before);
