namespace FacetStage.Render;

/// <summary>The kinds of vertex data (D3DDECLTYPE, same numbers). Missing components read as 0, 0, 0, 1.</summary>
public enum VertexType
{
    Float1 = 0, Float2 = 1, Float3 = 2, Float4 = 3,

    /// <summary>0xAARRGGBB, read as red, green, blue, alpha from 0 to 1.</summary>
    Color = 4,
}

/// <summary>One entry of a vertex: the shader semantic it feeds, and where it is.</summary>
public readonly record struct VertexElement(string Semantic, int Index, VertexType Type, int Offset);

/// <summary>What a vertex buffer contains. Compared by value.</summary>
public sealed class VertexLayout : IEquatable<VertexLayout>
{
    private readonly VertexElement[] _elements;

    public VertexLayout(int stride, params VertexElement[] elements)
    {
        Stride = stride;
        _elements = elements;
    }

    /// <summary>POSITION as float3 and TEXCOORD0 as float2: a screen-filling quad.</summary>
    public static VertexLayout PositionUv { get; } = new(20,
        new VertexElement("POSITION", 0, VertexType.Float3, 0),
        new VertexElement("TEXCOORD", 0, VertexType.Float2, 12));

    public int Stride { get; }

    public IReadOnlyList<VertexElement> Elements => _elements;

    public bool Equals(VertexLayout? other) =>
        other is not null && Stride == other.Stride && _elements.AsSpan().SequenceEqual(other._elements);

    public override bool Equals(object? obj) => Equals(obj as VertexLayout);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Stride);
        foreach (var element in _elements)
        {
            hash.Add(element);
        }

        return hash.ToHashCode();
    }
}
