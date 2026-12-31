namespace FacetStage.Fx;

/// <summary>A semantic: its name in capitals and its number.</summary>
internal readonly record struct Semantic(string Name, int Index)
{
    /// <summary>D3DDECLUSAGE.</summary>
    private static readonly string[] Names =
        ["POSITION", "BLENDWEIGHT", "BLENDINDICES", "NORMAL", "PSIZE", "TEXCOORD", "TANGENT", "BINORMAL", "TESSFACTOR", "POSITIONT", "COLOR", "FOG", "DEPTH", "SAMPLE"];

    /// <summary>Stands for MME's _INDEX, the number of the vertex. No vertices of MMD have it.</summary>
    public static Semantic VertexNumber { get; } = new("BLENDINDICES", 15);

    public bool IsPosition => this is { Name: "POSITION", Index: 0 };

    /// <summary>From the first word of a "dcl" instruction.</summary>
    public static Semantic Of(Sm3Instruction declaration)
    {
        var usage = (int)(declaration.Words[0] & 31);
        return usage < Names.Length
            ? new Semantic(Names[usage], (int)(declaration.Words[0] >> 16 & 15))
            : throw Sm3Shader.Unsupported($"セマンティクスの番号 {usage} ");
    }

    public override string ToString() => Name + Index;
}

/// <summary>
/// Connects the two shaders of a pass. Direct3D 9 does it by semantics, DX12 by registers, so both sides get the same
/// fixed list: SV_Position, TEXCOORD0 to 15, COLOR0 and 1. Any other semantic, such as NORMAL, borrows one of the
/// TEXCOORD the pixel shader does not read; there are always enough, as a pixel shader has ten inputs at most.
/// </summary>
internal sealed class ShaderLink
{
    private const int Coordinates = 16;
    private const int Colors = 2;

    private readonly Dictionary<Semantic, string> _fields = [];
    private readonly HashSet<string> _centroid = [];
    private readonly HashSet<string> _borrowed = [];

    /// <param name="clampColors">Before shader model 3 colours are clamped to 0..1 between the shaders.</param>
    /// <exception cref="FormatException">The shaders cannot be connected.</exception>
    public ShaderLink(Sm3Shader pixel, bool clampColors)
    {
        ClampsColors = clampColors;
        var inputs = pixel.Code.Where(instruction => instruction is { Op: Sm3Op.Dcl, Destination.Register: Sm3Register.Input })
            .Select(instruction => (Semantic: Semantic.Of(instruction), instruction.Destination!.Centroid)).ToArray();
        var read = inputs.Select(input => input.Semantic).ToHashSet();
        var free = new Queue<int>(Enumerable.Range(0, Coordinates).Where(index => !read.Contains(new Semantic("TEXCOORD", index))));
        foreach (var (semantic, centroid) in inputs)
        {
            if (!_fields.TryGetValue(semantic, out var field))
            {
                field = Fixed(semantic);
                if (field is null)
                {
                    field = free.TryDequeue(out var index) ? $"t{index}" : throw new FormatException("頂点シェーダーからピクセルシェーダーへ渡す値が多すぎます。");
                    _borrowed.Add(field);
                }

                _fields.Add(semantic, field);
            }

            if (centroid)
            {
                _centroid.Add(field);
            }
        }
    }

    public bool ClampsColors { get; }

    /// <summary>The struct both sides share.</summary>
    public string Varyings =>
        "struct Varyings { float4 p : SV_Position;"
        + string.Concat(Enumerable.Range(0, Coordinates).Select(index => Field($"t{index}", $"TEXCOORD{index}")))
        + string.Concat(Enumerable.Range(0, Colors).Select(index => Field($"c{index}", $"COLOR{index}")))
        + " };\n";

    /// <summary>The field a pixel shader finds its input in.</summary>
    public string Input(Semantic semantic) => _fields[semantic];

    /// <summary>The field for an output of the vertex shader; null when nothing reads it, as with the point size.</summary>
    public string? Output(Semantic semantic) =>
        semantic.IsPosition ? "p"
        : _fields.TryGetValue(semantic, out var field) ? field
        : Fixed(semantic) is { } own && !_borrowed.Contains(own) ? own : null;

    public static bool IsColor(Semantic semantic) => semantic is { Name: "COLOR", Index: < Colors };

    private static string? Fixed(Semantic semantic) => semantic switch
    {
        { Name: "TEXCOORD", Index: < Coordinates } => $"t{semantic.Index}",
        { Name: "COLOR", Index: < Colors } => $"c{semantic.Index}",
        _ => null,
    };

    private string Field(string name, string semantic) => $" {(_centroid.Contains(name) ? "centroid " : "")}float4 {name} : {semantic};";
}
