using System.Numerics;

namespace FacetStage.Formats;

public enum MorphType : byte { Group, Vertex, Bone, Uv, Uv1, Uv2, Uv3, Uv4, Material, Flip, Impulse }

/// <summary>A morph. Only the array that matches <see cref="Type"/> is filled.</summary>
public sealed class Morph
{
    private Cp932Text _name = "";

    /// <summary>Set anew, it has the usual bytes.</summary>
    public string Name { get => _name; set => _name = value; }

    /// <summary><see cref="Name"/> with the bytes that a PMD has for it, for writing it into a project.</summary>
    public Cp932Text NameInFile { get => _name; set => _name = value; }

    public string NameEnglish { get; set; } = "";

    /// <summary>MMD's panel: 0 = base/system, 1 = eyebrow, 2 = eye, 3 = mouth, 4 = other.</summary>
    public byte Panel { get; set; }
    public MorphType Type { get; set; }

    /// <summary>Group and flip morphs.</summary>
    public GroupOffset[] Groups { get; set; } = [];
    public VertexOffset[] Vertices { get; set; } = [];
    public BoneOffset[] Bones { get; set; } = [];

    /// <summary>UV and additional UV 1-4 morphs.</summary>
    public UvOffset[] Uvs { get; set; } = [];
    public MaterialOffset[] Materials { get; set; } = [];
    public ImpulseOffset[] Impulses { get; set; } = [];

    /// <summary>The same morph with another English name.</summary>
    internal Morph WithEnglish(string name)
    {
        var morph = (Morph)MemberwiseClone();
        morph.NameEnglish = name;
        return morph;
    }
}

public readonly record struct GroupOffset(int Morph, float Rate);

public readonly record struct VertexOffset(int Vertex, Vector3 Offset);

public readonly record struct BoneOffset(int Bone, Vector3 Translation, Quaternion Rotation);

public readonly record struct UvOffset(int Vertex, Vector4 Offset);

/// <summary>Material -1 means every material. Operation 0 multiplies, 1 adds.</summary>
public sealed record MaterialOffset(
    int Material, byte Operation, Vector4 Diffuse, Vector3 Specular, float SpecularPower, Vector3 Ambient,
    Vector4 EdgeColor, float EdgeSize, Vector4 Texture, Vector4 Sphere, Vector4 Toon);

public readonly record struct ImpulseOffset(int RigidBody, bool Local, Vector3 Velocity, Vector3 Torque);
