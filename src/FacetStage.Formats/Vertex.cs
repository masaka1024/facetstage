using System.Numerics;

namespace FacetStage.Formats;

public enum WeightType : byte { Bdef1, Bdef2, Bdef4, Sdef, Qdef }

/// <summary>A vertex. Unused bone slots are -1 with weight 0; weights are the file's values.</summary>
public struct Vertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 Uv;
    public Vector4 AddUv1, AddUv2, AddUv3, AddUv4;
    public WeightType WeightType;
    public int Bone0, Bone1, Bone2, Bone3;
    public float Weight0, Weight1, Weight2, Weight3;
    public Vector3 SdefC, SdefR0, SdefR1;

    /// <summary>Outline width factor; 0 turns the outline off for this vertex.</summary>
    public float EdgeScale;
}
