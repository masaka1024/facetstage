#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BulletPhysics;

namespace FacetStage.Physics;

/// <summary>
/// What touches in a world, with the forces of the last step, from which the engine starts in the next one, and the bodies that are near each other. All else that the engine takes on
/// from step to step is in the bodies: joints have nothing of their own, as UseJointWarmStart is off.
/// <para>
/// The engine can only forget its contacts, and has no other way to them. So this reaches into its field _manifolds. The copy of the engine cannot change without a test noticing
/// (Engine_IsUnchanged), and without the field this throws instead of calculating something else.
/// </para>
/// </summary>
internal sealed class RememberedContacts
{
    private readonly List<(long Key, RigidBody A, RigidBody B, int Points)> _contacts = [];
    private readonly List<ContactPoint> _points = [];
    private readonly List<long> _near = [];

    public void Keep(PhysicsSpace space)
    {
        _contacts.Clear();
        _points.Clear();
        foreach (var (key, contact) in Of(space.World))
        {
            _contacts.Add((key, contact.BodyA, contact.BodyB, contact.Points.Count));
            _points.AddRange(contact.Points);
        }

        space.Order.Keep(_near);
    }

    public void PutBack(PhysicsSpace space)
    {
        space.Forget();
        var contacts = Of(space.World);
        var at = 0;
        foreach (var (key, a, b, count) in _contacts)
        {
            var contact = new PersistentManifold(a, b);
            contact.Points.AddRange(CollectionsMarshal.AsSpan(_points).Slice(at, count));
            contacts.Add(key, contact);
            at += count;
        }

        space.Order.PutBack(_near);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_manifolds")]
    private static extern ref Dictionary<long, PersistentManifold> Of(PhysicsWorld world);
}
