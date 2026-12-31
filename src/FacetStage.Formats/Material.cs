using System.Numerics;

namespace FacetStage.Formats;

[Flags]
public enum MaterialFlags : byte
{
    None = 0,
    DoubleSided = 0x01,
    GroundShadow = 0x02,
    SelfShadowMap = 0x04,
    SelfShadow = 0x08,
    Edge = 0x10,

    // PMX 2.1 only.
    VertexColor = 0x20,
    PointDraw = 0x40,
    LineDraw = 0x80,
}

public enum SphereMode : byte { None, Multiply, Add, SubTexture }

public sealed class Material
{
    public string Name { get; set; } = "";
    public string NameEnglish { get; set; } = "";
    public Vector4 Diffuse { get; set; } = Vector4.One;
    public Vector3 Specular { get; set; }
    public float SpecularPower { get; set; }

    /// <summary>For a .x material this is the file's emissive colour.</summary>
    public Vector3 Ambient { get; set; }

    /// <summary>
    /// The opacity that says in a PMD or a .x: throws no self shadow. Seen in look_materials for a PMD, and in the bundled samples with stage01.x: its beams of light, the borders of its
    /// floor and what else has it throw none, but other materials that are not opaque do (0.58 and 0.83).
    /// </summary>
    internal const float ThrowsNoSelfShadow = 0.98f;

    /// <summary>A PMD and a .x have no such flags; there the readers set what MMD was seen to do.</summary>
    public MaterialFlags Flags { get; set; }

    /// <summary>
    /// PMD only: the file's edge flag byte as written.
    /// </summary>
    public byte PmdEdgeByte { get; set; }

    /// <summary>PMD only: which of the ten toon names it has, as written; 0xFF for none.</summary>
    public byte PmdToon { get; set; } = byte.MaxValue;
    public Vector4 EdgeColor { get; set; } = new(0, 0, 0, 1);
    public float EdgeSize { get; set; } = 1;
    public int TextureIndex { get; set; } = -1;
    public int SphereIndex { get; set; } = -1;
    public SphereMode SphereMode { get; set; }

    /// <summary>True when <see cref="ToonIndex"/> is one of MMD's shared toons (0-9), false when it indexes the textures.</summary>
    public bool SharedToon { get; set; }

    public int ToonIndex { get; set; } = -1;
    public string Memo { get; set; } = "";

    /// <summary>Another material like this one.</summary>
    internal Material Copy() => (Material)MemberwiseClone();

    /// <summary>The range of <see cref="ModelData.Indices"/> drawn with this material.</summary>
    public int IndexStart { get; set; }
    public int IndexCount { get; set; }
}
