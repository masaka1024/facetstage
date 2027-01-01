using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FacetStage.Render;

/// <summary>What <see cref="CommandContext.Clear"/> clears.</summary>
[Flags]
public enum ClearParts { None = 0, Target = 1, Depth = 2, Stencil = 4, All = 7 }

/// <summary>
/// Records commands in the manner of a D3D9 device: states stay until they are changed, coordinates are D3D9's,
/// and resource states are taken care of. Every submission starts with nothing set. Only valid inside the
/// action given to <see cref="Gpu.Submit"/>.
/// </summary>
public sealed class CommandContext
{
    /// <summary>D3D9 has pixel centres at whole numbers, DX12 at halves. Moving the viewport makes them meet.</summary>
    private const float HalfPixel = 0.5f;

    private readonly Gpu _gpu;
    private readonly ID3D12GraphicsCommandList _list;
    private readonly ContextMemory _memory;

    /// <summary>The textures that may have changed their state. They know themselves what it was before this recording.</summary>
    private readonly List<GpuTexture> _changed = [];

    /// <summary>To pass one rectangle on without a new array for it.</summary>
    private readonly RawRect[] _rect = new RawRect[1];

    private readonly GpuTexture?[] _targets = new GpuTexture?[PipelineCache.MaxTargets];
    private readonly StageBindings[] _stages = [new(), new()];
    private GpuTexture? _depth;
    private bool _hasPipeline; // whether these targets had one already, see KeepEdges
    private GpuTexture? _drawDepth; // the one bound for the last draw, see DepthForDraw
    private ShaderPair? _shaders;
    private ShaderUse? _use;
    private RenderStates _states = RenderStates.Default;
    private VertexLayout _layout = VertexLayout.PositionUv;
    private Viewport _viewport;
    private RawRect _scissor;
    private (ulong Address, uint Size) _vertices;
    private IndexBufferView? _indices;

    private ID3D12PipelineState? _pipeline;
    private bool? _targetsSrgb; // null: the targets have to be set again
    private bool _viewportChanged = true;

    internal CommandContext(Gpu gpu, ID3D12GraphicsCommandList list, ContextMemory memory)
    {
        _gpu = gpu;
        _list = list;
        _memory = memory;
    }

    /// <summary>Starts a recording with nothing set.</summary>
    internal void Begin()
    {
        Array.Clear(_targets);
        foreach (var bindings in _stages)
        {
            bindings.Clear();
        }

        (_depth, _drawDepth, _shaders, _use) = (null, null, null, null);
        (_states, _layout) = (RenderStates.Default, VertexLayout.PositionUv);
        (_viewport, _scissor, _vertices, _indices) = (default, default, default, null);
        StatesWereChanged();
    }

    /// <summary>The commands were sent: the textures stay in their new states.</summary>
    internal void End()
    {
        foreach (var texture in _changed)
        {
            texture.ForgetStates();
        }

        _changed.Clear();
    }

    internal ID3D12GraphicsCommandList List => _list;

    /// <summary>
    /// Sets the depth buffer and up to four targets; null means none. Like in D3D9 this makes the viewport and
    /// the scissor rectangle cover the whole target.
    /// <para>
    /// All may have different sizes. As measured with D3D9, a clear reaches all of each one inside the viewport and
    /// a draw what they have in common. Unlike there, a depth buffer the draw does not use does not count: MMD's own
    /// is as large as its window, so nobody ever sees that. With another number of samples (MME draws its result to the multisampled screen while an ordinary depth buffer is set) DX12
    /// cannot use it, so drawing goes on without depth and stencil.
    /// </para>
    /// </summary>
    public void SetTargets(GpuTexture? depth, params ReadOnlySpan<GpuTexture?> colors)
    {
        if (colors.Length > _targets.Length)
        {
            throw new ArgumentException($"At most {_targets.Length} render targets.", nameof(colors));
        }

        var samples = 0;
        CheckKind(depth, true);
        foreach (var texture in colors)
        {
            CheckKind(texture, false);
            if (texture is null)
            {
                continue;
            }

            if (samples != 0 && samples != texture.Samples)
            {
                throw new GpuException($"アンチエイリアスの回数が違う描画先は同時に使えません（{samples}と{texture.Samples}）。");
            }

            samples = texture.Samples;
        }

        for (var i = 1; i < colors.Length; i++)
        {
            if (colors[i] is not null && colors[..i].Contains(colors[i]))
            {
                throw new ArgumentException("The same target twice.", nameof(colors));
            }
        }

        Array.Clear(_targets);
        colors.CopyTo(_targets);
        _depth = depth;
        _drawDepth = null;
        _hasPipeline = false;
        _targetsSrgb = null;
        _pipeline = null;
        if (FirstTarget() is { } first)
        {
            SetViewport(0, 0, first.Width, first.Height);
            SetScissor(0, 0, first.Width, first.Height);
        }

        static void CheckKind(GpuTexture? texture, bool isDepth)
        {
            if (texture is not null && (!texture.CanRender || texture.Info.IsDepth != isDepth))
            {
                throw new GpuException($"形式 {texture.Format} のテクスチャは、この描画先には使えません。");
            }
        }
    }

    /// <summary>In D3D9 coordinates: whole pixels, without the half-pixel shift, which is added here.</summary>
    public void SetViewport(int x, int y, int width, int height, float minZ = 0, float maxZ = 1)
    {
        _viewport = new Viewport(x, y, width, height, minZ, maxZ);
        _viewportChanged = true;
    }

    /// <summary>In whole pixels, never shifted. Only used while <see cref="RenderStates.ScissorTestEnable"/> is on.</summary>
    public void SetScissor(int left, int top, int right, int bottom)
    {
        _scissor = new RawRect(left, top, right, bottom);
        _viewportChanged = true;
    }

    /// <summary>
    /// Clears the current targets inside the viewport. As measured with D3D9, two render states count here as
    /// well: the scissor rectangle also limits the area while ScissorTestEnable is on, and the colour is encoded
    /// while SrgbWriteEnable is on; the colour write masks do not count. The states are those last given to
    /// <see cref="SetPipeline"/> unless <paramref name="states"/> says otherwise.
    /// </summary>
    public void Clear(ClearParts parts, Vector4 color, float depth = 1, uint stencil = 0, RenderStates? states = null)
    {
        states ??= _states;
        if ((parts & ClearParts.Target) != 0)
        {
            foreach (var target in _targets)
            {
                if (target is not null && ClearRects(target, states) is { } rects)
                {
                    ClearLevel(target, 0, color, rects, states.SrgbWriteEnable);
                }
            }
        }

        var flags = (parts & ClearParts.Depth) != 0 ? ClearFlags.Depth : ClearFlags.None;
        if ((parts & ClearParts.Stencil) != 0 && _depth?.Format == D3D9Format.D24S8)
        {
            flags |= ClearFlags.Stencil;
        }

        if (_depth is not null && flags != ClearFlags.None && ClearRects(_depth, states) is { } depthRects)
        {
            Transition(_depth, ResourceStates.DepthWrite);
            // Effects may ask for anything, but a depth buffer holds only 0 to 1.
            _list.ClearDepthStencilView(_depth.DepthView().Handle, flags, float.IsNaN(depth) ? 0 : Math.Clamp(depth, 0, 1), (byte)stencil, depthRects);
        }
    }

    /// <summary>Fills one level of a texture, whatever the current targets are (D3D9's ColorFill).</summary>
    public void ClearTexture(GpuTexture texture, Vector4 color, int level = 0)
    {
        if (!texture.CanRender || texture.Info.IsDepth)
        {
            throw new GpuException($"形式 {texture.Format} のテクスチャは塗りつぶせません。");
        }

        ClearLevel(texture, level, color, [], false);
    }

    /// <summary>For <see cref="Gpu.Garbage"/>: all levels of something that can be drawn to.</summary>
    internal void FillWithGarbage(GpuTexture texture, Func<float> garbage)
    {
        if (texture.Info.IsDepth)
        {
            Transition(texture, ResourceStates.DepthWrite);
            var parts = texture.Format == D3D9Format.D24S8 ? ClearFlags.Depth | ClearFlags.Stencil : ClearFlags.Depth;
            _list.ClearDepthStencilView(texture.DepthView().Handle, parts, garbage(), (byte)(garbage() * 255), []);
            return;
        }

        for (var level = 0; level < texture.Levels; level++)
        {
            ClearLevel(texture, level, new Vector4(garbage(), garbage(), garbage(), garbage()), [], false);
        }
    }

    /// <summary>Chooses the shaders, all render states and what the vertices contain.</summary>
    public void SetPipeline(ShaderPair shaders, RenderStates states, VertexLayout? layout = null)
    {
        _shaders = shaders;
        _use = _gpu.Pipelines.Inspect(shaders);
        _states = states;
        _layout = layout ?? VertexLayout.PositionUv;
        _pipeline = null;
        _viewportChanged = true; // the scissor test may have changed
    }

    /// <summary>
    /// Copies the contents of constant buffer b0 to b2. Give the whole buffer as large as the shader declares
    /// it: what is missing at the end is undefined. A buffer that was never set reads as 0.
    /// </summary>
    public void SetConstants(ShaderStage stage, int register, ReadOnlySpan<byte> data)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)register, (uint)RootLayout.ConstantBuffers, nameof(register));
        if (data.IsEmpty)
        {
            return;
        }

        var slice = _memory.Upload((data.Length + 15) / 16 * 16, 256);
        data.CopyTo(slice.Bytes);
        slice.Bytes[data.Length..].Clear();
        var bindings = _stages[(int)stage];
        bindings.Constants[register] = slice.GpuAddress;
        bindings.ConstantsChanged = true;
    }

    /// <summary>Binds a texture to t0 to t15, all its levels. Null reads as 0 in all components, alpha too, as in D3D9.</summary>
    public void SetTexture(ShaderStage stage, int register, GpuTexture? texture, bool srgb = false)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)register, (uint)RootLayout.Slots, nameof(register));
        if (texture is not null && (texture.Samples > 1 || texture.Info.IsDepth))
        {
            throw new GpuException($"形式 {texture.Format}、アンチエイリアス {texture.Samples} 回の描画先は、テクスチャとして読めません。");
        }

        _stages[(int)stage].Textures[register] = (texture, srgb);
    }

    /// <summary>Sets the sampler s0 to s15. <see cref="SamplerStates.SrgbTexture"/> goes to <see cref="SetTexture"/> instead.</summary>
    public void SetSampler(ShaderStage stage, int register, SamplerStates states)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)register, (uint)RootLayout.Slots, nameof(register));
        _stages[(int)stage].Samplers[register] = states;
    }

    /// <summary>Copies vertices for the following draws; their layout is the one given to <see cref="SetPipeline"/>.</summary>
    public void SetVertices<T>(ReadOnlySpan<T> vertices) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(vertices);
        if (bytes.IsEmpty)
        {
            throw new ArgumentException("No vertices.", nameof(vertices));
        }

        var slice = _memory.Upload(bytes.Length, 16);
        bytes.CopyTo(slice.Bytes);
        _vertices = (slice.GpuAddress, (uint)bytes.Length);
    }

    /// <summary>Vertices and 32-bit indices that the graphics card has already.</summary>
    /// <param name="size">Of the vertices, in bytes.</param>
    internal void SetMesh(ulong vertices, long size, GpuBuffer indices)
    {
        _vertices = (vertices, checked((uint)size));
        _indices = new IndexBufferView { BufferLocation = indices.Address, SizeInBytes = checked((uint)indices.Size), Format = Format.R32_UInt };
    }

    /// <summary>Copies 16-bit indices for the following draws.</summary>
    public void SetIndices(ReadOnlySpan<ushort> indices) => _indices = CopyIndices(MemoryMarshal.AsBytes(indices), Format.R16_UInt);

    /// <summary>Copies 32-bit indices for the following draws.</summary>
    public void SetIndices(ReadOnlySpan<uint> indices) => _indices = CopyIndices(MemoryMarshal.AsBytes(indices), Format.R32_UInt);

    /// <summary>Also takes triangle fans, which DX12 does not have: they are drawn as a list of triangles.</summary>
    public void Draw(PrimitiveTopology topology, int vertexCount, int startVertex = 0)
    {
        if (topology == PrimitiveTopology.TriangleFan)
        {
            DrawFan(vertexCount, startVertex);
        }
        else if (vertexCount > 0)
        {
            Prepare(topology, null);
            _list.DrawInstanced((uint)vertexCount, 1, (uint)startVertex, 0);
        }
    }

    /// <summary>Not for triangle fans.</summary>
    public void DrawIndexed(PrimitiveTopology topology, int indexCount, int startIndex = 0, int baseVertex = 0)
    {
        if (indexCount > 0)
        {
            Prepare(topology, _indices);
            _list.DrawIndexedInstanced((uint)indexCount, 1, (uint)startIndex, baseVertex, 0);
        }
    }

    /// <summary>Copies all levels between two textures of the same size and format.</summary>
    public void Copy(GpuTexture source, GpuTexture destination)
    {
        if (source.Format != destination.Format || source.Width != destination.Width || source.Height != destination.Height
            || source.Levels != destination.Levels || source.Samples != destination.Samples)
        {
            throw new GpuException("大きさか形式の違うテクスチャは写せません。");
        }

        Transition(source, ResourceStates.CopySource);
        Transition(destination, ResourceStates.CopyDest);
        _list.CopyResource(destination.Resource, source.Resource);
    }

    /// <summary>Averages the samples of a multisampled target into level 0 of an ordinary texture, as stored (no sRGB).</summary>
    public void Resolve(GpuTexture source, GpuTexture destination)
    {
        if (source.Samples == 1 || destination.Samples != 1 || source.Info.IsDepth || source.Info.View != destination.Info.View
            || source.Width != destination.Width || source.Height != destination.Height)
        {
            throw new GpuException("この組み合わせでは、アンチエイリアスの結果をまとめられません。");
        }

        Transition(source, ResourceStates.ResolveSource);
        Transition(destination, ResourceStates.ResolveDest, 0);
        _list.ResolveSubresource(destination.Resource, 0, source.Resource, 0, source.Info.View);
        if (destination.Info.AlphaIsAlwaysOne && !source.Info.AlphaIsAlwaysOne)
        {
            _gpu.AlphaFill.Record(this, destination);
            StatesWereChanged();
        }
    }

    /// <summary>
    /// Makes every level below <paramref name="from"/> as the average of the pixels it covers in the level
    /// above, also for odd sizes, on the stored values.
    /// </summary>
    public void GenerateMips(GpuTexture texture, int from = 0)
    {
        if (from >= texture.Levels - 1)
        {
            return;
        }

        if (!texture.CanRender || texture.Info.IsDepth)
        {
            throw new GpuException($"形式 {texture.Format} のテクスチャからは、小さい段を作れません。");
        }

        _gpu.Mips.Record(this, texture, from);
        StatesWereChanged();
    }

    /// <summary>Moves one level, or all levels for -1, to a state if it is not in it yet.</summary>
    internal void Transition(GpuTexture texture, ResourceStates state, int level = -1)
    {
        var states = texture.States;
        if (texture.KeepStates())
        {
            _changed.Add(texture);
        }

        if (level < 0 && !states.AsSpan().ContainsAnyExcept(states[0]))
        {
            if (states[0] != state)
            {
                _list.ResourceBarrierTransition(texture.Resource, states[0], state);
                Array.Fill(states, state);
            }

            return;
        }

        var (first, last) = level < 0 ? (0, states.Length - 1) : (level, level);
        for (var i = first; i <= last; i++)
        {
            if (states[i] != state)
            {
                _list.ResourceBarrierTransition(texture.Resource, states[i], state, (uint)i);
                states[i] = state;
            }
        }
    }

    /// <summary>The commands will not run: the textures are still in the states they had before.</summary>
    internal void Rollback()
    {
        foreach (var texture in _changed)
        {
            texture.RestoreStates();
        }

        _changed.Clear();
    }

    internal UploadSlice Upload(int size, uint alignment) => _memory.Upload(size, alignment);

    /// <inheritdoc cref="ContextMemory.TakeViews"/>
    internal ViewTable TakeViews(int count) => _memory.TakeViews(_list, count);

    /// <summary>To be called by who has set a pipeline of its own in the list.</summary>
    internal void PipelineWasChanged() => _pipeline = null;

    /// <summary>Binds a table with one texture view in t0 of the pixel shader. For passes that bypass the states above.</summary>
    internal void SetSingleView(View view)
    {
        Span<View> views = stackalloc View[RootLayout.Slots];
        views.Fill(view);
        _list.SetGraphicsRootDescriptorTable(RootLayout.TextureParameter(ShaderStage.Pixel), _memory.TextureTable(_list, views));
    }

    /// <summary>Forgets what the command list has set, so that the next draw sets all of it again.</summary>
    internal void StatesWereChanged()
    {
        _pipeline = null;
        _targetsSrgb = null;
        _viewportChanged = true;
        _list.SetGraphicsRootSignature(_gpu.Pipelines.RootSignature);
        _memory.BindHeaps(_list);
        foreach (var bindings in _stages)
        {
            bindings.ConstantsChanged = true;
        }
    }

    private void DrawFan(int vertexCount, int startVertex)
    {
        if (vertexCount < 3)
        {
            return;
        }

        const int fewVertices = 64; // effects draw rectangles
        var indices = vertexCount <= fewVertices ? stackalloc uint[(vertexCount - 2) * 3] : new uint[(vertexCount - 2) * 3];
        for (var i = 0; i < vertexCount - 2; i++)
        {
            (indices[i * 3], indices[i * 3 + 1], indices[i * 3 + 2]) = (0, (uint)i + 1, (uint)i + 2);
        }

        Prepare(PrimitiveTopology.TriangleList, CopyIndices(MemoryMarshal.AsBytes(indices), Format.R32_UInt));
        _list.DrawIndexedInstanced((uint)indices.Length, 1, 0, startVertex, 0);
    }

    private IndexBufferView CopyIndices(ReadOnlySpan<byte> bytes, Format format)
    {
        if (bytes.IsEmpty)
        {
            throw new ArgumentException("No indices.");
        }

        var slice = _memory.Upload(bytes.Length, 16);
        bytes.CopyTo(slice.Bytes);
        return new IndexBufferView { BufferLocation = slice.GpuAddress, SizeInBytes = (uint)bytes.Length, Format = format };
    }

    private GpuTexture? FirstTarget()
    {
        foreach (var target in _targets)
        {
            if (target is not null)
            {
                return target;
            }
        }

        return _depth;
    }

    private RawRect ViewportArea(GpuTexture target) => new(
        Math.Max((int)_viewport.X, 0), Math.Max((int)_viewport.Y, 0),
        Math.Min((int)(_viewport.X + _viewport.Width), target.Width), Math.Min((int)(_viewport.Y + _viewport.Height), target.Height));

    /// <summary>The part of a target that Clear reaches: an empty list for all of it, null for nothing. Good until the next call.</summary>
    private RawRect[]? ClearRects(GpuTexture target, RenderStates states)
    {
        var area = DrawArea(target, states);
        if (area.Right <= area.Left || area.Bottom <= area.Top)
        {
            return null;
        }

        if (area.Left == 0 && area.Top == 0 && area.Right == target.Width && area.Bottom == target.Height)
        {
            return [];
        }

        _rect[0] = area;
        return _rect;
    }

    /// <summary>The viewport, cut by the scissor rectangle if that is on.</summary>
    private RawRect DrawArea(GpuTexture target, RenderStates states)
    {
        var area = ViewportArea(target);
        return !states.ScissorTestEnable ? area : new RawRect(
            Math.Max(area.Left, _scissor.Left), Math.Max(area.Top, _scissor.Top),
            Math.Min(area.Right, _scissor.Right), Math.Min(area.Bottom, _scissor.Bottom));
    }

    private void ClearLevel(GpuTexture texture, int level, Vector4 color, RawRect[] rects, bool srgb)
    {
        if (texture.Info.AlphaIsAlwaysOne)
        {
            color.W = 1;
        }

        Transition(texture, ResourceStates.RenderTarget, level);
        _list.ClearRenderTargetView(texture.TargetView(level, srgb).Handle, new Color4(color), rects);
    }

    private void Prepare(PrimitiveTopology topology, IndexBufferView? indices)
    {
        if (_shaders is null || _use is null || FirstTarget() is not { } first)
        {
            throw new InvalidOperationException("Set targets and a pipeline before drawing.");
        }

        if (DepthForDraw(first) is var depth && depth != _drawDepth)
        {
            _drawDepth = depth;
            _targetsSrgb = null;
        }

        TransitionForDraw(_use);
        BindTargets();

        // DX12 fills no triangle with points, but draws their corners. A corner that several triangles have is drawn several times, as in D3D9.
        if (_states.FillMode == D3D9Fill.Point && !CornerPoints.Serves(_shaders, _states) && topology is (PrimitiveTopology.TriangleList or PrimitiveTopology.TriangleStrip))
        {
            topology = PrimitiveTopology.PointList;
        }

        var kind = topology switch
        {
            PrimitiveTopology.TriangleList or PrimitiveTopology.TriangleStrip => PrimitiveTopologyType.Triangle,
            PrimitiveTopology.LineList or PrimitiveTopology.LineStrip => PrimitiveTopologyType.Line,
            PrimitiveTopology.PointList => PrimitiveTopologyType.Point,
            _ => throw new GpuException($"図形の種類「{topology}」には対応していません。"),
        };
        var formats = new TargetFormats(_targets[0]?.Format, _targets[1]?.Format, _targets[2]?.Format, _targets[3]?.Format, _drawDepth?.Format, first.Samples);
        var pipeline = _gpu.Pipelines.Get(_shaders, _states, formats, _layout, kind);
        if (!ReferenceEquals(pipeline, _pipeline))
        {
            _pipeline = pipeline;
            KeepEdges(formats, kind);
            _list.SetPipelineState(pipeline);
            _list.OMSetStencilRef(_states.StencilRef & 0xFF);
            _list.OMSetBlendFactor(StateMapping.Colour(_states.BlendFactor));
        }

        if (_viewportChanged)
        {
            _viewportChanged = false;
            BindViewport(first);
        }

        BindTables(_use);
        _list.IASetPrimitiveTopology(topology);
        _list.IASetVertexBuffers(0, new VertexBufferView(_vertices.Address, _vertices.Size, (uint)_layout.Stride));
        _list.IASetVertexBuffers(1, new VertexBufferView(_gpu.Zeros.GPUVirtualAddress, 16, 0));
        _list.IASetIndexBuffer(indices);
    }

    /// <summary>
    /// The first pipeline that a target with several samples gets decides on a graphics card (Radeon AI PRO R9700) whether anything drawn there has smooth edges: after lines without smoothing nothing had. In D3D9 the
    /// other things keep theirs (thirds), so such lines never are the first. The pipeline that is needs no draw.
    /// </summary>
    private void KeepEdges(TargetFormats formats, PrimitiveTopologyType kind)
    {
        if (!_hasPipeline && formats.Samples > 1 && _states is { FillMode: D3D9Fill.Wireframe, MultisampleAntialias: true })
        {
            _list.SetPipelineState(_gpu.Pipelines.Get(_shaders!, _states with { FillMode = D3D9Fill.Solid }, formats, _layout, kind));
        }

        _hasPipeline = true;
    }

    /// <summary>The depth buffer if the draw uses it and DX12 can bind it to these targets.</summary>
    private GpuTexture? DepthForDraw(GpuTexture first) =>
        first == _depth || (_depth?.Samples == first.Samples && (_states.ZEnable || _states.StencilEnable)) ? _depth : null;

    private void TransitionForDraw(ShaderUse use)
    {
        foreach (var target in _targets)
        {
            if (target is not null)
            {
                Transition(target, ResourceStates.RenderTarget, 0);
            }
        }

        if (_drawDepth is not null)
        {
            Transition(_drawDepth, ResourceStates.DepthWrite);
        }

        // Only what the shader reads: D3D9 programs leave old textures set that may be targets by now.
        for (var stage = ShaderStage.Vertex; stage <= ShaderStage.Pixel; stage++)
        {
            for (var used = use.Textures(stage); used != 0; used &= used - 1)
            {
                var register = BitOperations.TrailingZeroCount(used);
                if (_stages[(int)stage].Textures[register].Texture is not { } texture || texture.Kind != use.KindOf(stage, register))
                {
                    continue;
                }

                if (Array.IndexOf(_targets, texture) >= 0)
                {
                    throw new GpuException("描画先と同じテクスチャを読もうとしました。先に写しを作る必要があります。");
                }

                Transition(texture, ResourceStates.AllShaderResource);
            }
        }
    }

    private void BindTargets()
    {
        if (_targetsSrgb == _states.SrgbWriteEnable)
        {
            return;
        }

        _targetsSrgb = _states.SrgbWriteEnable;
        var count = Array.FindLastIndex(_targets, target => target is not null) + 1;
        Span<CpuDescriptorHandle> handles = stackalloc CpuDescriptorHandle[count];
        for (var i = 0; i < count; i++)
        {
            handles[i] = (_targets[i]?.TargetView(0, _states.SrgbWriteEnable) ?? _gpu.NoTarget).Handle;
        }

        _list.OMSetRenderTargets((uint)count, handles, false, _drawDepth?.DepthView().Handle);
    }

    private void BindViewport(GpuTexture target)
    {
        var shifted = _viewport;
        shifted.X += HalfPixel;
        shifted.Y += HalfPixel;
        _list.RSSetViewport(shifted);

        // D3D9 never draws outside the viewport. Because of the shift the DX12 viewport alone would let
        // through one more row and column, so the scissor rectangle always cuts at the real one.
        // Nor outside of the smallest of the targets and the depth buffer.
        var area = DrawArea(target, _states);
        foreach (var other in _targets)
        {
            area = Common(area, other);
        }

        area = Common(area, _drawDepth);

        _list.RSSetScissorRect(new RawRect(area.Left, area.Top, Math.Max(area.Right, area.Left), Math.Max(area.Bottom, area.Top)));

        static RawRect Common(RawRect area, GpuTexture? other) =>
            other is null ? area : new RawRect(area.Left, area.Top, Math.Min(area.Right, other.Width), Math.Min(area.Bottom, other.Height));
    }

    private void BindTables(ShaderUse use)
    {
        for (var stage = ShaderStage.Vertex; stage <= ShaderStage.Pixel; stage++)
        {
            var bindings = _stages[(int)stage];
            if (bindings.ConstantsChanged)
            {
                bindings.ConstantsChanged = false;
                for (var i = 0; i < RootLayout.ConstantBuffers; i++)
                {
                    var address = bindings.Constants[i] != 0 ? bindings.Constants[i] : _gpu.Zeros.GPUVirtualAddress;
                    _list.SetGraphicsRootConstantBufferView(RootLayout.ConstantParameter(stage, i), address);
                }
            }
        }

        // All four tables are looked up first: a full heap is replaced, and then none of the old ones is valid.
        Span<GpuDescriptorHandle> tables = stackalloc GpuDescriptorHandle[4];
        int generation;
        do
        {
            generation = _memory.HeapGeneration;
            for (var stage = ShaderStage.Vertex; stage <= ShaderStage.Pixel; stage++)
            {
                tables[(int)stage * 2] = TextureTable(use, stage);
                tables[(int)stage * 2 + 1] = SamplerTable(stage);
            }
        }
        while (generation != _memory.HeapGeneration);

        for (var stage = ShaderStage.Vertex; stage <= ShaderStage.Pixel; stage++)
        {
            _list.SetGraphicsRootDescriptorTable(RootLayout.TextureParameter(stage), tables[(int)stage * 2]);
            _list.SetGraphicsRootDescriptorTable(RootLayout.SamplerParameter(stage), tables[(int)stage * 2 + 1]);
        }
    }

    private GpuDescriptorHandle TextureTable(ShaderUse use, ShaderStage stage)
    {
        Span<View> views = stackalloc View[RootLayout.Slots];
        for (var i = 0; i < views.Length; i++)
        {
            var (texture, srgb) = _stages[(int)stage].Textures[i];
            var kind = use.KindOf(stage, i);

            // What Direct3D 9 gives for a cube that is read as a picture is not defined; here it is nothing.
            views[i] = texture is not null && texture.Kind == kind && (use.Textures(stage) & (1u << i)) != 0
                ? texture.ShaderView(srgb)
                : _gpu.NoTextureOf(kind);
        }

        return _memory.TextureTable(_list, views);
    }

    private GpuDescriptorHandle SamplerTable(ShaderStage stage)
    {
        Span<View> views = stackalloc View[RootLayout.Slots];
        for (var i = 0; i < views.Length; i++)
        {
            views[i] = _gpu.GetSampler(_stages[(int)stage].Samplers[i]);
        }

        return _memory.SamplerTable(_list, views);
    }

    private sealed class StageBindings
    {
        public void Clear()
        {
            Array.Clear(Constants);
            Array.Clear(Textures);
            Array.Fill(Samplers, SamplerStates.Default);
        }

        public ulong[] Constants { get; } = new ulong[RootLayout.ConstantBuffers];
        public bool ConstantsChanged { get; set; }
        public (GpuTexture? Texture, bool Srgb)[] Textures { get; } = new (GpuTexture?, bool)[RootLayout.Slots];
        public SamplerStates[] Samplers { get; } = new SamplerStates[RootLayout.Slots];
    }
}
