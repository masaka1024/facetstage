using FacetStage.Fx;
using Vortice.Direct3D12;
using Vortice.Mathematics;

namespace FacetStage.Render;

/// <summary>Turns D3D9 states into the DX12 descriptions that mean the same.</summary>
internal static class StateMapping
{
    /// <summary>Steps of a 24-bit depth buffer from 0 to 1.</summary>
    private const double DepthSteps = 1 << 24;

    /// <summary>
    /// The states that matter for a pipeline. The others are set by commands (stencil reference, blend factor,
    /// scissor) or done in the shader (alpha test), and must not make separate pipelines. D3D9 ignores the multisample mask on a target with one sample (measured).
    /// </summary>
    public static RenderStates PipelinePart(RenderStates states, int samples) => states with
    {
        MultisampleMask = samples == 1 ? 0xFFFFFFFF : states.MultisampleMask,
        StencilRef = 0,
        BlendFactor = 0,
        ScissorTestEnable = false,
        AlphaTestEnable = false,
        AlphaRef = 0,
        AlphaFunc = D3D9Compare.Always,
    };

    /// <summary>Finds out whether pipelines can be made with these states, without making one.</summary>
    /// <exception cref="GpuException">One of them has a value that is not supported.</exception>
    public static void Check(RenderStates states)
    {
        _ = Rasterizer(states);
        _ = DepthStencil(states, D3D9Format.D24S8);
        if ((states.ColorWriteEnable & 0xF) != 0)
        {
            _ = Blend(states, states.ColorWriteEnable);
        }
    }

    /// <summary>
    /// D3D9 and DX12 agree on what the winding looks like on the screen. Clockwise counts as the front here, so
    /// "cull counter-clockwise" (D3D9's default) is "cull back".
    /// </summary>
    public static RasterizerDescription Rasterizer(RenderStates states) => new()
    {
        FillMode = states.FillMode switch
        {
            D3D9Fill.Solid or D3D9Fill.Point => FillMode.Solid, // Points are drawn as such, see CommandContext.
            D3D9Fill.Wireframe => FillMode.Wireframe,
            _ => throw Unsupported("FILLMODE", states.FillMode),
        },
        CullMode = states.CullMode switch
        {
            D3D9Cull.None => CullMode.None,
            D3D9Cull.Cw => CullMode.Front,
            D3D9Cull.Ccw => CullMode.Back,
            _ => throw Unsupported("CULLMODE", states.CullMode),
        },
        FrontCounterClockwise = false,
        DepthBias = DepthBias(states.DepthBias),
        SlopeScaledDepthBias = states.SlopeScaleDepthBias,
        DepthClipEnable = true,

        // With it lines are 1.4 pixels wide. Those of Direct3D 9 are one pixel wide and have no smooth edges, whether an effect draws them or the menu (recorded: line_1, line_4, base5, wire_on).
        MultisampleEnable = states.MultisampleAntialias && states.FillMode != D3D9Fill.Wireframe,
    };

    /// <summary>
    /// D3D9 adds the bias to the depth as it is. DX12 takes an integer and multiplies it with the smallest step
    /// of the depth format, which is 1/2^24 for the only depth format used here. The slope part is the same.
    /// </summary>
    public static int DepthBias(float bias) => (int)Math.Clamp(Math.Round(bias * DepthSteps), int.MinValue, int.MaxValue);

    public static DepthStencilDescription DepthStencil(RenderStates states, D3D9Format? depth)
    {
        // Like in D3D9, nothing is written to the depth buffer when ZENABLE is off.
        var zEnable = states.ZEnable && depth is not null;
        var front = new DepthStencilOperationDescription(
            Operation(states.StencilFail), Operation(states.StencilZFail), Operation(states.StencilPass), Compare(states.StencilFunc));
        var back = states.TwoSidedStencilMode
            ? new DepthStencilOperationDescription(
                Operation(states.CcwStencilFail), Operation(states.CcwStencilZFail), Operation(states.CcwStencilPass), Compare(states.CcwStencilFunc))
            : front;
        return new DepthStencilDescription
        {
            DepthEnable = zEnable,
            DepthWriteMask = zEnable && states.ZWriteEnable ? DepthWriteMask.All : DepthWriteMask.Zero,
            DepthFunc = Compare(states.ZFunc),
            StencilEnable = states.StencilEnable && depth == D3D9Format.D24S8,
            StencilReadMask = (byte)states.StencilMask,
            StencilWriteMask = (byte)states.StencilWriteMask,
            FrontFace = front,
            BackFace = back,
        };
    }

    public static RenderTargetBlendDescription Blend(RenderStates states, uint writeMask)
    {
        var (source, destination) = Pair(states.SrcBlend, states.DestBlend);
        var operation = states.BlendOp;
        var (sourceAlpha, destinationAlpha) = (source, destination);
        var operationAlpha = operation;
        if (states.SeparateAlphaBlendEnable)
        {
            (sourceAlpha, destinationAlpha) = Pair(states.SrcBlendAlpha, states.DestBlendAlpha);
            operationAlpha = states.BlendOpAlpha;
        }

        // Min and max have no factors, on either side. The debug layer warns of others than 1, and MMD sets such for its alpha.
        (source, destination) = operation is D3D9BlendOp.Min or D3D9BlendOp.Max ? (D3D9Blend.One, D3D9Blend.One) : (source, destination);
        (sourceAlpha, destinationAlpha) = operationAlpha is D3D9BlendOp.Min or D3D9BlendOp.Max ? (D3D9Blend.One, D3D9Blend.One) : (sourceAlpha, destinationAlpha);

        return new RenderTargetBlendDescription
        {
            BlendEnable = states.AlphaBlendEnable,
            SourceBlend = Factor(source),
            DestinationBlend = Factor(destination),
            BlendOperation = Operation(operation),
            SourceBlendAlpha = AlphaFactor(sourceAlpha),
            DestinationBlendAlpha = AlphaFactor(destinationAlpha),
            BlendOperationAlpha = Operation(operationAlpha),
            LogicOp = LogicOp.Noop,
            RenderTargetWriteMask = (ColorWriteEnable)(writeMask & 0xF),
        };
    }

    public static SamplerDescription Sampler(SamplerStates states)
    {
        var linearMin = states.MinFilter == D3D9Filter.Linear;
        var linearMag = states.MagFilter is D3D9Filter.Linear or D3D9Filter.Anisotropic;
        var linearMip = states.MipFilter is D3D9Filter.Linear or D3D9Filter.Anisotropic;

        // DX12 has anisotropic filtering only for all three at once.
        var filter = states.MinFilter == D3D9Filter.Anisotropic
            ? Filter.Anisotropic
            : (linearMin, linearMag, linearMip) switch
            {
                (false, false, false) => Filter.MinMagMipPoint,
                (false, false, true) => Filter.MinMagPointMipLinear,
                (false, true, false) => Filter.MinPointMagLinearMipPoint,
                (false, true, true) => Filter.MinPointMagMipLinear,
                (true, false, false) => Filter.MinLinearMagMipPoint,
                (true, false, true) => Filter.MinLinearMagPointMipLinear,
                (true, true, false) => Filter.MinMagLinearMipPoint,
                (true, true, true) => Filter.MinMagMipLinear,
            };

        // Without a mip filter only the top level counts. The limit is a little above it, because DX12 picks
        // the magnifying filter for everything when the level cannot rise above 0; rounding still gives the top.
        var top = (float)states.MaxMipLevel;
        var last = states.MipFilter != D3D9Filter.None ? float.MaxValue : filter == Filter.Anisotropic ? top : top + 0.25f;
        return new SamplerDescription(
            filter, Address(states.AddressU), Address(states.AddressV), Address(states.AddressW),
            Math.Clamp(states.MipMapLodBias, -16, 15.99f), (uint)Math.Clamp(states.MaxAnisotropy ?? 1, 1, 16),
            ComparisonFunction.Never, Colour(states.BorderColor), top, last);
    }

    public static Color4 Colour(uint argb) => new(
        ((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f, (argb >> 24) / 255f);

    /// <summary>The two old D3D9 factors that stand for a whole pair and are set as the source factor.</summary>
    private static (D3D9Blend Source, D3D9Blend Destination) Pair(D3D9Blend source, D3D9Blend destination) => source switch
    {
        D3D9Blend.BothSrcAlpha => (D3D9Blend.SrcAlpha, D3D9Blend.InvSrcAlpha),
        D3D9Blend.BothInvSrcAlpha => (D3D9Blend.InvSrcAlpha, D3D9Blend.SrcAlpha),
        _ => (source, destination),
    };

    private static Blend Factor(D3D9Blend factor) => factor switch
    {
        D3D9Blend.Zero => Vortice.Direct3D12.Blend.Zero,
        D3D9Blend.One => Vortice.Direct3D12.Blend.One,
        D3D9Blend.SrcColor => Vortice.Direct3D12.Blend.SourceColor,
        D3D9Blend.InvSrcColor => Vortice.Direct3D12.Blend.InverseSourceColor,
        D3D9Blend.SrcAlpha => Vortice.Direct3D12.Blend.SourceAlpha,
        D3D9Blend.InvSrcAlpha => Vortice.Direct3D12.Blend.InverseSourceAlpha,
        D3D9Blend.DestAlpha => Vortice.Direct3D12.Blend.DestinationAlpha,
        D3D9Blend.InvDestAlpha => Vortice.Direct3D12.Blend.InverseDestinationAlpha,
        D3D9Blend.DestColor => Vortice.Direct3D12.Blend.DestinationColor,
        D3D9Blend.InvDestColor => Vortice.Direct3D12.Blend.InverseDestinationColor,
        D3D9Blend.SrcAlphaSat => Vortice.Direct3D12.Blend.SourceAlphaSaturate,
        D3D9Blend.BlendFactor => Vortice.Direct3D12.Blend.BlendFactor,
        D3D9Blend.InvBlendFactor => Vortice.Direct3D12.Blend.InverseBlendFactor,
        _ => throw Unsupported("SRCBLEND / DESTBLEND", factor),
    };

    /// <summary>In the alpha channel a colour factor means its alpha; DX12 wants that spelled out.</summary>
    private static Blend AlphaFactor(D3D9Blend factor) => factor switch
    {
        D3D9Blend.SrcColor => Vortice.Direct3D12.Blend.SourceAlpha,
        D3D9Blend.InvSrcColor => Vortice.Direct3D12.Blend.InverseSourceAlpha,
        D3D9Blend.DestColor => Vortice.Direct3D12.Blend.DestinationAlpha,
        D3D9Blend.InvDestColor => Vortice.Direct3D12.Blend.InverseDestinationAlpha,
        D3D9Blend.SrcAlphaSat => Vortice.Direct3D12.Blend.One,
        _ => Factor(factor),
    };

    private static BlendOperation Operation(D3D9BlendOp operation) => operation switch
    {
        D3D9BlendOp.Add => BlendOperation.Add,
        D3D9BlendOp.Subtract => BlendOperation.Subtract,
        D3D9BlendOp.RevSubtract => BlendOperation.RevSubtract,
        D3D9BlendOp.Min => BlendOperation.Min,
        D3D9BlendOp.Max => BlendOperation.Max,
        _ => throw Unsupported("BLENDOP", operation),
    };

    private static ComparisonFunction Compare(D3D9Compare function) => function switch
    {
        D3D9Compare.Never => ComparisonFunction.Never,
        D3D9Compare.Less => ComparisonFunction.Less,
        D3D9Compare.Equal => ComparisonFunction.Equal,
        D3D9Compare.LessEqual => ComparisonFunction.LessEqual,
        D3D9Compare.Greater => ComparisonFunction.Greater,
        D3D9Compare.NotEqual => ComparisonFunction.NotEqual,
        D3D9Compare.GreaterEqual => ComparisonFunction.GreaterEqual,
        D3D9Compare.Always => ComparisonFunction.Always,
        _ => throw Unsupported("ZFUNC / STENCILFUNC", function),
    };

    private static StencilOperation Operation(D3D9StencilOp operation) => operation switch
    {
        D3D9StencilOp.Keep => StencilOperation.Keep,
        D3D9StencilOp.Zero => StencilOperation.Zero,
        D3D9StencilOp.Replace => StencilOperation.Replace,
        D3D9StencilOp.IncrSat => StencilOperation.IncrementSaturate,
        D3D9StencilOp.DecrSat => StencilOperation.DecrementSaturate,
        D3D9StencilOp.Invert => StencilOperation.Invert,
        D3D9StencilOp.Incr => StencilOperation.Increment,
        D3D9StencilOp.Decr => StencilOperation.Decrement,
        _ => throw Unsupported("STENCILPASS / STENCILFAIL / STENCILZFAIL", operation),
    };

    private static TextureAddressMode Address(D3D9Address address) => address switch
    {
        D3D9Address.Wrap => TextureAddressMode.Wrap,
        D3D9Address.Mirror => TextureAddressMode.Mirror,
        D3D9Address.Clamp => TextureAddressMode.Clamp,
        D3D9Address.Border => TextureAddressMode.Border,
        D3D9Address.MirrorOnce => TextureAddressMode.MirrorOnce,
        _ => throw Unsupported("ADDRESSU / ADDRESSV / ADDRESSW", address),
    };

    private static GpuException Unsupported(string state, object value) =>
        new($"描画状態 {state} の値「{value}」には対応していません。");
}
