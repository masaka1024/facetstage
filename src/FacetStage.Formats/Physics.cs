using System.Numerics;

namespace FacetStage.Formats;

/// <summary>A display (operation panel) frame. Each element is a bone or a morph.</summary>
public sealed record DisplayFrame(string Name, string NameEnglish, bool Special, DisplayElement[] Elements);

public readonly record struct DisplayElement(bool IsMorph, int Index);

/// <summary>Position is absolute and rotation in radians, as in PMX. Shape: 0 sphere, 1 box, 2 capsule.</summary>
public sealed record RigidBody(
    string Name, string NameEnglish, int Bone, byte Group, ushort Mask, byte Shape, Vector3 Size,
    Vector3 Position, Vector3 Rotation, float Mass, float LinearDamping, float AngularDamping,
    float Restitution, float Friction, byte Mode);

public sealed record Joint(
    string Name, string NameEnglish, byte Type, int RigidBodyA, int RigidBodyB, Vector3 Position, Vector3 Rotation,
    Vector3 PositionMin, Vector3 PositionMax, Vector3 RotationMin, Vector3 RotationMax,
    Vector3 PositionSpring, Vector3 RotationSpring);
