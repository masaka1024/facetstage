namespace FacetStage.Fx;

/// <summary>
/// The Direct3D 9 render states a pass can set, starting from D3D9's own defaults. Compared by value.
/// Colours are 0xAARRGGBB as in D3D9.
/// </summary>
public sealed record RenderStates
{
    public static RenderStates Default { get; } = new();

    public D3D9Cull CullMode { get; init; } = D3D9Cull.Ccw;
    public D3D9Fill FillMode { get; init; } = D3D9Fill.Solid;

    public bool ZEnable { get; init; } = true;
    public bool ZWriteEnable { get; init; } = true;
    public D3D9Compare ZFunc { get; init; } = D3D9Compare.LessEqual;

    /// <summary>In units of depth (0 to 1), not in steps of the depth format.</summary>
    public float DepthBias { get; init; }

    public float SlopeScaleDepthBias { get; init; }

    public bool StencilEnable { get; init; }
    public D3D9StencilOp StencilFail { get; init; } = D3D9StencilOp.Keep;
    public D3D9StencilOp StencilZFail { get; init; } = D3D9StencilOp.Keep;
    public D3D9StencilOp StencilPass { get; init; } = D3D9StencilOp.Keep;
    public D3D9Compare StencilFunc { get; init; } = D3D9Compare.Always;
    public uint StencilRef { get; init; }
    public uint StencilMask { get; init; } = 0xFFFFFFFF;
    public uint StencilWriteMask { get; init; } = 0xFFFFFFFF;

    /// <summary>When on, counter-clockwise triangles use the Ccw states below; otherwise all use the ones above.</summary>
    public bool TwoSidedStencilMode { get; init; }

    public D3D9StencilOp CcwStencilFail { get; init; } = D3D9StencilOp.Keep;
    public D3D9StencilOp CcwStencilZFail { get; init; } = D3D9StencilOp.Keep;
    public D3D9StencilOp CcwStencilPass { get; init; } = D3D9StencilOp.Keep;
    public D3D9Compare CcwStencilFunc { get; init; } = D3D9Compare.Always;

    public bool AlphaBlendEnable { get; init; }
    public D3D9Blend SrcBlend { get; init; } = D3D9Blend.One;
    public D3D9Blend DestBlend { get; init; } = D3D9Blend.Zero;
    public D3D9BlendOp BlendOp { get; init; } = D3D9BlendOp.Add;
    public bool SeparateAlphaBlendEnable { get; init; }
    public D3D9Blend SrcBlendAlpha { get; init; } = D3D9Blend.One;
    public D3D9Blend DestBlendAlpha { get; init; } = D3D9Blend.Zero;
    public D3D9BlendOp BlendOpAlpha { get; init; } = D3D9BlendOp.Add;
    public uint BlendFactor { get; init; } = 0xFFFFFFFF;

    /// <summary>Bits: 1 red, 2 green, 4 blue, 8 alpha. One mask per render target.</summary>
    public uint ColorWriteEnable { get; init; } = 0xF;

    public uint ColorWriteEnable1 { get; init; } = 0xF;
    public uint ColorWriteEnable2 { get; init; } = 0xF;
    public uint ColorWriteEnable3 { get; init; } = 0xF;

    // DX12 has no alpha test: the pixel shader made for the pass does it from these three.
    public bool AlphaTestEnable { get; init; }
    public uint AlphaRef { get; init; }
    public D3D9Compare AlphaFunc { get; init; } = D3D9Compare.Always;

    public bool SrgbWriteEnable { get; init; }
    public bool ScissorTestEnable { get; init; }

    /// <summary>
    /// DX12 cannot turn multisampling off for triangles on a multisampled target. To draw without
    /// antialiasing, use a target with one sample.
    /// </summary>
    public bool MultisampleAntialias { get; init; } = true;

    public uint MultisampleMask { get; init; } = 0xFFFFFFFF;
}
