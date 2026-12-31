using System.Numerics;

namespace FacetStage.Formats;

/// <summary>The PMX bone flag bits; PMD bone types are converted to these.</summary>
[Flags]
public enum BoneFlags : ushort
{
    None = 0,
    TailIsBone = 0x0001,
    Rotatable = 0x0002,
    Movable = 0x0004,
    Visible = 0x0008,
    Operable = 0x0010,
    Ik = 0x0020,
    AppendLocal = 0x0080,
    AppendRotation = 0x0100,
    AppendTranslation = 0x0200,
    FixedAxis = 0x0400,
    LocalAxis = 0x0800,
    AfterPhysics = 0x1000,
    ExternalParent = 0x2000,
}

public sealed class Bone
{
    private Cp932Text _name = "";

    /// <summary>Set anew, it has the usual bytes.</summary>
    public string Name { get => _name; set => _name = value; }

    /// <summary><see cref="Name"/> with the bytes that a PMD has for it, for writing it into a project.</summary>
    public Cp932Text NameInFile { get => _name; set => _name = value; }

    public string NameEnglish { get; set; } = "";
    public Vector3 Position { get; set; }
    public int Parent { get; set; } = -1;
    public int Layer { get; set; }
    public BoneFlags Flags { get; set; }

    /// <summary>PMD only: the number of its kind, as in the file. <see cref="Flags"/> do not say all of it.</summary>
    public byte PmdKind { get; set; }

    /// <summary>Tail bone when <see cref="BoneFlags.TailIsBone"/> is set, otherwise see <see cref="TailOffset"/>.</summary>
    public int TailBone { get; set; } = -1;
    public Vector3 TailOffset { get; set; }

    public int AppendParent { get; set; } = -1;
    public float AppendRate { get; set; }
    public Vector3 FixedAxis { get; set; }
    public Vector3 LocalAxisX { get; set; }
    public Vector3 LocalAxisZ { get; set; }
    public int ExternalParentKey { get; set; }
    public IkData? Ik { get; set; }

    /// <summary>The same bone with another English name.</summary>
    internal Bone WithEnglish(string name)
    {
        var bone = (Bone)MemberwiseClone();
        bone.NameEnglish = name;
        return bone;
    }
}

public sealed class IkData
{
    public int Target { get; set; } = -1;
    public int LoopCount { get; set; }

    /// <summary>Largest rotation per step, in radians.</summary>
    public float LimitAngle { get; set; }

    /// <summary>From the target's side towards the root, as in the file.</summary>
    public IkLink[] Links { get; set; } = [];
}

public sealed record IkLink(int Bone, bool HasLimit, Vector3 Min, Vector3 Max);
