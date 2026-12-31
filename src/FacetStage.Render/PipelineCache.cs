using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Shader;
using Vortice.DXGI;
using TextureDimension = Vortice.Direct3D.ShaderResourceViewDimension;

namespace FacetStage.Render;

/// <summary>The formats a pipeline draws to. A target that is not set is null.</summary>
public readonly record struct TargetFormats(
    D3D9Format? Color0, D3D9Format? Color1 = null, D3D9Format? Color2 = null, D3D9Format? Color3 = null,
    D3D9Format? Depth = null, int Samples = 1)
{
    internal D3D9Format? this[int index] => index switch { 0 => Color0, 1 => Color1, 2 => Color2, _ => Color3 };
}

/// <summary>What the bytecode of a shader pair says about its inputs and outputs.</summary>
/// <param name="Cubes">By stage the textures that are read as cubes, among all that are used; the same for <paramref name="Volumes"/>.</param>
internal sealed record ShaderUse((string Semantic, int Index)[] Inputs, uint VertexTextures, uint PixelTextures, uint Targets, (uint Vertex, uint Pixel) Cubes = default, (uint Vertex, uint Pixel) Volumes = default)
{
    public TextureKind KindOf(ShaderStage stage, int register)
    {
        return Has(Cubes) ? TextureKind.Cube : Has(Volumes) ? TextureKind.Volume : TextureKind.Texture2D;

        bool Has((uint Vertex, uint Pixel) textures) => ((stage == ShaderStage.Vertex ? textures.Vertex : textures.Pixel) >> register & 1) != 0;
    }

    public uint Textures(ShaderStage stage) => stage == ShaderStage.Vertex ? VertexTextures : PixelTextures;
}

/// <summary>
/// Makes DX12 pipelines for D3D9 style states and keeps them: D3D9 may change any state at any time, DX12 wants
/// one object for the whole combination.
/// </summary>
public sealed class PipelineCache : IDisposable
{
    public const int MaxTargets = 4;

    private readonly Gpu _gpu;
    private readonly Dictionary<Key, ID3D12PipelineState> _pipelines = [];
    private readonly Dictionary<string, ShaderUse> _uses = [];

    /// <summary>How many effects use a shader pair, by its identity. Shaders of this program itself are not counted and stay.</summary>
    private readonly Dictionary<string, int> _users = [];

    /// <summary>What of the states counts, for one sample and for several. Forgotten together with the states.</summary>
    private readonly ConditionalWeakTable<RenderStates, StatesPart[]> _parts = [];

    internal PipelineCache(Gpu gpu)
    {
        _gpu = gpu;
        RootSignature = RootLayout.Create(gpu.Device);

        // Windows 11 knows it since version 24H2. Before that nothing is said, and nothing is set.
        var options = default(FeatureDataD3D12Options19);
        HasNarrowLines = gpu.Device.CheckFeatureSupport(Vortice.Direct3D12.Feature.Options19, ref options) && options.RasterizerDesc2Supported && options.NarrowQuadrilateralLinesSupported;
    }

    internal ID3D12RootSignature RootSignature { get; }

    /// <summary>
    /// Whether lines with several samples can be one pixel wide, as in the recordings of MMD with Vulkan (wire_on). Without that they are 1.4 pixels wide, as is usual in Direct3D 12. Set only by tests, before there
    /// is any pipeline with lines.
    /// </summary>
    public bool HasNarrowLines { get; internal set; }

    /// <summary>How many different pipelines there are.</summary>
    public int Count => _pipelines.Count;

    /// <summary>
    /// The pipeline for this combination. Without a layout the vertices are <see cref="VertexLayout.PositionUv"/>.
    /// The cache owns the result.
    /// </summary>
    public ID3D12PipelineState Get(
        ShaderPair shaders, RenderStates states, TargetFormats targets,
        VertexLayout? layout = null, PrimitiveTopologyType topology = PrimitiveTopologyType.Triangle)
    {
        var parts = _parts.GetValue(states, static states => [new StatesPart(StateMapping.PipelinePart(states, 1)), new StatesPart(StateMapping.PipelinePart(states, 2))]);
        var key = new Key(shaders.Identity, parts[targets.Samples == 1 ? 0 : 1], targets, layout ?? VertexLayout.PositionUv, topology);
        if (!_pipelines.TryGetValue(key, out var pipeline))
        {
            _pipelines.Add(key, pipeline = CreateGuarded(shaders, key));
        }

        return pipeline;
    }

    /// <summary>Apart from <see cref="Get"/>, which then needs no new memory for a pipeline that is known.</summary>
    private ID3D12PipelineState CreateGuarded(ShaderPair shaders, Key key) => _gpu.Guard("描画設定の作成", () => Create(shaders, key));

    public void Dispose()
    {
        foreach (var pipeline in _pipelines.Values)
        {
            pipeline.Dispose();
        }

        _pipelines.Clear();
        RootSignature.Dispose();
    }

    /// <summary>To be called for each effect that draws with these shaders, once for each pass.</summary>
    internal void AddUser(ShaderPair shaders) => _users[shaders.Identity] = _users.GetValueOrDefault(shaders.Identity) + 1;

    /// <summary>The effect is gone. Pipelines of shaders that no other one has are released as soon as the GPU is done with them.</summary>
    internal void RemoveUsers(IEnumerable<ShaderPair> all)
    {
        var unused = new HashSet<string>();
        foreach (var shaders in all)
        {
            if (--_users[shaders.Identity] == 0)
            {
                _users.Remove(shaders.Identity);
                _uses.Remove(shaders.Identity);
                unused.Add(shaders.Identity);
            }
        }

        if (unused.Count == 0)
        {
            return;
        }

        foreach (var (key, pipeline) in _pipelines)
        {
            if (unused.Contains(key.Shaders))
            {
                _gpu.Release(pipeline);
                _pipelines.Remove(key);
            }
        }
    }

    internal ShaderUse Inspect(ShaderPair shaders)
    {
        if (!_uses.TryGetValue(shaders.Identity, out var use))
        {
            _uses.Add(shaders.Identity, use = ReflectGuarded(shaders));
        }

        return use;
    }

    /// <summary>As <see cref="CreateGuarded"/>.</summary>
    private ShaderUse ReflectGuarded(ShaderPair shaders) => _gpu.Guard("シェーダーの確認", () => Reflect(shaders));

    private static ShaderUse Reflect(ShaderPair shaders)
    {
        using var vertex = Compiler.Reflect<ID3D12ShaderReflection>(shaders.Vs);
        var inputs = vertex.InputParameters
            .Where(input => input.SystemValueType == SystemValueType.Undefined)
            .Select(input => (input.SemanticName, (int)input.SemanticIndex))
            .ToArray();
        if (shaders.Ps.Length == 0)
        {
            return new ShaderUse(inputs, Textures(vertex), 0, 0);
        }

        using var pixel = Compiler.Reflect<ID3D12ShaderReflection>(shaders.Ps);
        var targets = 0u;
        foreach (var output in pixel.OutputParameters)
        {
            if (output.SystemValueType == SystemValueType.Target)
            {
                targets |= 1u << (int)output.SemanticIndex;
            }
        }

        return new ShaderUse(inputs, Textures(vertex), Textures(pixel), targets,
            Cubes: (Of(vertex, TextureDimension.TextureCube), Of(pixel, TextureDimension.TextureCube)), Volumes: (Of(vertex, TextureDimension.Texture3D), Of(pixel, TextureDimension.Texture3D)));
    }

    /// <summary>The textures of one kind.</summary>
    private static uint Of(ID3D12ShaderReflection shader, TextureDimension kind)
    {
        var found = 0u;
        foreach (var resource in shader.BoundResources)
        {
            for (var i = 0u; resource.Type == ShaderInputType.Texture && resource.Dimension == kind && i < resource.BindCount; i++)
            {
                found |= 1u << (int)(resource.BindPoint + i);
            }
        }

        return found;
    }

    private static uint Textures(ID3D12ShaderReflection shader)
    {
        var used = 0u;
        foreach (var resource in shader.BoundResources)
        {
            var end = resource.BindPoint + resource.BindCount;
            if (end > (resource.Type == ShaderInputType.ConstantBuffer ? RootLayout.ConstantBuffers : RootLayout.Slots))
            {
                throw new GpuException($"シェーダーの「{resource.Name}」が使う番号 {end - 1} は大きすぎます。");
            }

            for (var slot = resource.BindPoint; resource.Type == ShaderInputType.Texture && slot < end; slot++)
            {
                used |= 1u << (int)slot;
            }
        }

        return used;
    }

    private ID3D12PipelineState Create(ShaderPair shaders, Key key)
    {
        var use = Inspect(shaders);
        var (states, targets) = (key.States.States, key.Targets);
        var count = MaxTargets;
        while (count > 0 && targets[count - 1] is null)
        {
            count--;
        }

        var formats = new Format[count];
        var blend = new BlendDescription { IndependentBlendEnable = true };
        ReadOnlySpan<uint> masks = [states.ColorWriteEnable, states.ColorWriteEnable1, states.ColorWriteEnable2, states.ColorWriteEnable3];
        for (var i = 0; i < MaxTargets; i++)
        {
            var info = targets[i] is { } format ? FormatTable.Get(format) : null;
            if (info is not null)
            {
                formats[i] = info.ViewFor(states.SrgbWriteEnable);
            }

            // A target the shader does not write to keeps its contents; DX12 would leave them undefined.
            var mask = info is not null && (use.Targets & (1u << i)) != 0 ? masks[i] : 0;
            if (info is { AlphaIsAlwaysOne: true })
            {
                mask &= ~(uint)ColorWriteEnable.Alpha;
            }

            blend.RenderTarget[i] = mask == 0
                ? StateMapping.Blend(RenderStates.Default, 0)
                : StateMapping.Blend(states, mask);
        }

        var description = new GraphicsPipelineStateDescription
        {
            RootSignature = RootSignature,
            VertexShader = shaders.Vs,
            PixelShader = shaders.Ps,
            BlendState = blend,
            SampleMask = states.MultisampleMask,
            RasterizerState = StateMapping.Rasterizer(states),
            DepthStencilState = StateMapping.DepthStencil(states, targets.Depth),
            InputLayout = new InputLayoutDescription(Elements(use, key.Layout)),
            PrimitiveTopologyType = key.Topology,
            RenderTargetFormats = formats,
            DepthStencilFormat = targets.Depth is { } depth ? FormatTable.Get(depth).View : Format.Unknown,
            SampleDescription = new SampleDescription((uint)targets.Samples, 0),
        };
        return HasNarrowLines && states is { FillMode: D3D9Fill.Wireframe, MultisampleAntialias: true } ? CreateWithNarrowLines(description) : _gpu.Device.CreateGraphicsPipelineState(description);
    }

    /// <remarks>
    /// This stream has only the places of the shaders and of the inputs, and the structures of Vortice for them neither hold the arrays still nor give back what they allocate. So both is done here, until the pipeline
    /// is there.
    /// </remarks>
    private unsafe ID3D12PipelineState CreateWithNarrowLines(GraphicsPipelineStateDescription description)
    {
        var elements = description.InputLayout!.Elements ?? [];
        var inputs = stackalloc NativeInput[elements.Length];
        var names = stackalloc nint[elements.Length];
        using var vertexShader = description.VertexShader.Pin();
        using var pixelShader = description.PixelShader.Pin();
        try
        {
            for (var i = 0; i < elements.Length; i++)
            {
                names[i] = Marshal.StringToHGlobalAnsi(elements[i].SemanticName);
                inputs[i] = new NativeInput
                {
                    Name = names[i], Index = elements[i].SemanticIndex, Format = elements[i].Format, Slot = elements[i].Slot, Offset = elements[i].AlignedByteOffset,
                    Classification = elements[i].Classification, StepRate = elements[i].InstanceDataStepRate,
                };
            }

            return CreateWithNarrowLines(description, new NativeInputLayout { Type = PipelineStateSubObjectType.InputLayout, Inputs = (nint)inputs, Count = (uint)elements.Length });
        }
        finally
        {
            for (var i = 0; i < elements.Length; i++)
            {
                Marshal.FreeHGlobal(names[i]);
            }
        }
    }

    private ID3D12PipelineState CreateWithNarrowLines(GraphicsPipelineStateDescription description, NativeInputLayout inputs)
    {
        using var device = _gpu.Device.QueryInterface<ID3D12Device2>();
        return device.CreatePipelineState(new LinesStream
        {
            RootSignature = description.RootSignature!,
            VertexShader = new(description.VertexShader.Span),
            PixelShader = new(description.PixelShader.Span),
            Blend = description.BlendState,
            SampleMask = description.SampleMask,
            Rasterizer = new RasterizerDescription2(description.RasterizerState) { LineRasterizationMode = LineRasterizationMode.QuadrilateralNarrow },
            DepthStencil = description.DepthStencilState,
            InputLayout = inputs,
            Topology = description.PrimitiveTopologyType,
            Targets = description.RenderTargetFormats,
            Depth = description.DepthStencilFormat,
            Samples = description.SampleDescription,
        });
    }

    /// <summary>D3D12_INPUT_LAYOUT_DESC as a part of a stream.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInputLayout
    {
        public PipelineStateSubObjectType Type;
        public nint Inputs;
        public uint Count;
    }

    /// <summary>D3D12_INPUT_ELEMENT_DESC.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInput
    {
        public nint Name;
        public uint Index;
        public Format Format;
        public uint Slot;
        public uint Offset;
        public InputClassification Classification;
        public uint StepRate;
    }

    /// <summary>What <see cref="GraphicsPipelineStateDescription"/> has, as only this form takes the newer description of lines.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LinesStream
    {
        public PipelineStateSubObjectTypeRootSignature RootSignature;
        public PipelineStateSubObjectTypeVertexShader VertexShader;
        public PipelineStateSubObjectTypePixelShader PixelShader;
        public PipelineStateSubObjectTypeBlend Blend;
        public PipelineStateSubObjectTypeSampleMask SampleMask;
        public PipelineStateSubObjectTypeRasterizer2 Rasterizer;
        public PipelineStateSubObjectTypeDepthStencil DepthStencil;
        public NativeInputLayout InputLayout;
        public PipelineStateSubObjectTypePrimitiveTopology Topology;
        public PipelineStateSubObjectTypeRenderTargetFormats Targets;
        public PipelineStateSubObjectTypeDepthStencilFormat Depth;
        public PipelineStateSubObjectTypeSampleDescription Samples;
    }

    /// <summary>
    /// Matches what the shader reads with what the vertices have. D3D9 lets a shader read something the
    /// vertices lack; such an input reads 0, 0, 0, 1. It comes from slot 1, where the context binds zeros, and the
    /// components its one-component format does not have are the 0, 0, 1.
    /// </summary>
    private static InputElementDescription[] Elements(ShaderUse use, VertexLayout layout)
    {
        var elements = new InputElementDescription[use.Inputs.Length];
        for (var i = 0; i < elements.Length; i++)
        {
            var (semantic, index) = use.Inputs[i];
            elements[i] = new InputElementDescription(semantic, (uint)index, Format.R32_Float, 0, 1);
            foreach (var element in layout.Elements)
            {
                if (element.Index == index && element.Semantic.Equals(semantic, StringComparison.OrdinalIgnoreCase))
                {
                    elements[i] = new InputElementDescription(semantic, (uint)index, VertexFormat(element.Type), (uint)element.Offset, 0);
                    break;
                }
            }
        }

        return elements;
    }

    private static Format VertexFormat(VertexType type) => type switch
    {
        VertexType.Float1 => Format.R32_Float,
        VertexType.Float2 => Format.R32G32_Float,
        VertexType.Float3 => Format.R32G32B32_Float,
        VertexType.Float4 => Format.R32G32B32A32_Float,
        VertexType.Color => Format.B8G8R8A8_UNorm,
        _ => throw new GpuException($"頂点の形式「{type}」には対応していません。"),
    };

    /// <summary>States as a part of a key. There are so many of them that the hash is worth keeping.</summary>
    private sealed class StatesPart(RenderStates states) : IEquatable<StatesPart>
    {
        private readonly int _hash = states.GetHashCode();

        public RenderStates States { get; } = states;

        public bool Equals(StatesPart? other) => ReferenceEquals(this, other) || (other is not null && _hash == other._hash && States == other.States);

        public override bool Equals(object? obj) => Equals(obj as StatesPart);

        public override int GetHashCode() => _hash;
    }

    private readonly record struct Key(
        string Shaders, StatesPart States, TargetFormats Targets, VertexLayout Layout, PrimitiveTopologyType Topology);
}
