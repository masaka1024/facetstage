namespace FacetStage.Fx;

/// <summary>
/// One annotation. The value is a string, float, int or bool, or an array of one of them for vectors, matrices
/// (row by row) and arrays.
/// </summary>
public sealed record Annotation(string Type, string Name, object Value);

/// <summary>A global variable the renderer can set: a number, vector, matrix, struct, texture or string.</summary>
public sealed class FxParam
{
    /// <summary>As written, for example float4x4 or texture2D.</summary>
    public required string Type { get; init; }

    public required string Name { get; init; }

    /// <summary>As written; empty when there is none. Compare it without case.</summary>
    public string Semantic { get; init; } = "";

    public Annotation[] Annotations { get; init; } = [];

    public bool Shared { get; init; }

    /// <summary>
    /// As in <see cref="Annotation.Value"/>, struct members one after the other. Null when there is none, or when
    /// it is an expression only the shader compiler can compute.
    /// </summary>
    public object? Default { get; init; }

    /// <summary>1 for scalars and vectors, 0 when the type is not numeric.</summary>
    public int Rows { get; init; }

    public int Columns { get; init; }

    /// <summary>0 when this is not an array.</summary>
    public int Elements { get; init; }

    /// <summary>The sizes that make up <see cref="Elements"/>: 2 and 3 for "a[2][3]".</summary>
    public int[] Dimensions { get; init; } = [];

    public required string File { get; init; }

    public int Line { get; init; }
}

/// <summary>A sampler variable, or one element of an array of them.</summary>
public sealed record FxSampler
{
    /// <summary>With "[n]" at the end for an array element.</summary>
    public required string Name { get; init; }

    /// <summary>The texture parameter it reads; null when the effect leaves that to the application.</summary>
    public string? Texture { get; init; }

    public SamplerStates States { get; init; } = SamplerStates.Default;

    /// <summary>Which of the <see cref="States"/> the effect names.</summary>
    public SamplerParts Said { get; init; }

    /// <summary>Whether there is a sampler_state block.</summary>
    public bool HasStates { get; init; }

    /// <summary>n of "register(sn)", which says which of the application's textures is meant; -1 without.</summary>
    public int Register { get; init; } = -1;
}

public sealed class FxTechnique
{
    public string Name { get; init; } = "";

    public Annotation[] Annotations { get; init; } = [];

    /// <summary>May be empty: such a technique means "draw nothing".</summary>
    public FxPass[] Passes { get; init; } = [];
}

public sealed class FxPass
{
    public string Name { get; init; } = "";

    public Annotation[] Annotations { get; init; } = [];

    /// <summary>Null when the pass has no vertex shader.</summary>
    public string? VsEntry => VertexShader?.Entry;

    /// <summary>The compile arguments as HLSL expressions.</summary>
    public string[] VsArgs => VertexShader?.Arguments ?? [];

    public string? PsEntry => PixelShader?.Entry;

    public string[] PsArgs => PixelShader?.Arguments ?? [];

    /// <summary>Only what the pass sets, not complete states.</summary>
    public RenderStateBlock RenderStates { get; init; } = RenderStateBlock.Empty;

    public required string File { get; init; }

    public int Line { get; init; }

    internal ShaderCall? VertexShader { get; init; }

    internal ShaderCall? PixelShader { get; init; }
}

public static class AnnotationExtensions
{
    /// <summary>The value of the annotation with this name in any case, or null.</summary>
    public static object? Find(this Annotation[] annotations, string name) =>
        Array.Find(annotations, annotation => annotation.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
}
