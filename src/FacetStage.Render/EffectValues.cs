using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// The numbers of MME's TEXTUREVALUE: what is in a texture when a frame begins, as an array of parameters. For that the program has to wait for the graphics card, so only what a shader
/// reads is asked for, and only when somebody has drawn to it since.
/// </summary>
/// <remarks>
/// The numbers are what a sampler gives without sRGB: in all formats red, green, blue and alpha, with 1 for what the format does not have. ASSUMED for formats without all four, of which the
/// reference says nothing. CHOSEN: an array with one dimension takes a texture of any shape with as many pixels, row by row.
/// </remarks>
internal sealed class EffectValues(Gpu gpu) : IDisposable
{
    private const string Source = """
        Texture2D<float4> Texture : register(t0);

        float4 vs(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

        float4 ps(float4 position : SV_Position) : SV_Target { return Texture.Load(int3(position.xy, 0)); }
        """;

    private static readonly RenderStates States = new() { CullMode = D3D9Cull.None, ZEnable = false };

    private readonly Dictionary<(EffectInstance Instance, string Name), Reading> _readings = [];
    private readonly List<Reading> _wanted = [];
    private readonly DrawState _draw = new();
    private ShaderPair? _shaders;

    /// <summary>For tests: how often numbers were fetched from the graphics card.</summary>
    public int Readings { get; private set; }

    /// <summary>For tests: how many arrays have room on the graphics card.</summary>
    public int Count => _readings.Count;

    /// <summary>To be called before each frame is recorded, when all its shaders are known.</summary>
    /// <param name="wishes">See <see cref="DrawState.Wishes"/>.</param>
    /// <param name="frame">That will be the <see cref="FxRuntime.Frame"/>.</param>
    /// <exception cref="GpuException">There is no memory for it, or the graphics card is lost.</exception>
    public void Update(FrameState state, IReadOnlyList<EffectInstance> instances, TextureFiles textures, PictureWishes? wishes = null, int frame = 0)
    {
        _draw.Wishes = wishes;
        foreach (var reading in _readings.Values)
        {
            reading.IsUsed = false;
        }

        for (var i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            if (instance.Program.TextureValuesInUse.Count == 0)
            {
                continue;
            }

            instance.Values.Clear();
            _draw.Set(state, instance.Owner, 0, MmdPass.Object, -1, new Vector2(state.Width, state.Height), textures);
            foreach (var parameter in instance.Program.TextureValuesInUse)
            {
                if (Problem(instance, parameter, out var texture, out var surface) is { } problem)
                {
                    instance.Program.Warn($"「{parameter.Name}」（TEXTUREVALUE）: {problem}初めの値のまま描きます。");
                    continue;
                }

                if (surface is not null)
                {
                    surface.ReadIn = frame;
                }

                Want(instance, parameter.Name, texture, surface);
            }
        }

        _draw.Clear();
        foreach (var (key, reading) in _readings)
        {
            if (!reading.IsUsed)
            {
                reading.Dispose();
                _readings.Remove(key);
            }
        }

        Fetch();
    }

    public void Dispose()
    {
        foreach (var reading in _readings.Values)
        {
            reading.Dispose();
        }

        _readings.Clear();
        _wanted.Clear();
    }

    /// <summary>Why the texture does not go into the parameter; null when it does.</summary>
    private string? Problem(EffectInstance instance, FxParam parameter, out GpuTexture? texture, out RenderSurface? surface)
    {
        (texture, surface) = (null, null);
        if ((parameter.Rows, parameter.Columns) != (1, 4))
        {
            return "型が float4 の配列ではありません。";
        }

        if (parameter.Annotations.Find("TextureName") is not string { Length: > 0 } name)
        {
            return "注釈 TextureName がありません。";
        }

        texture = instance.FindForValues(name, _draw, out surface);
        if ((surface?.Target ?? texture) is not { } found)
        {
            return $"値を読めるテクスチャ「{name}」がありません。";
        }

        var (width, height) = (found.Width, found.Height);
        var fits = parameter.Dimensions is [var rows, var columns] ? (rows, columns) == (height, width) : parameter.Dimensions.Length < 2 && Math.Max(parameter.Elements, 1) == (long)width * height;
        return fits ? null : $"配列の大きさ {string.Concat(parameter.Dimensions.DefaultIfEmpty(1).Select(size => $"[{size}]"))} が、テクスチャ「{name}」の大きさ {width}x{height}（横x縦）と合いません。";
    }

    private void Want(EffectInstance instance, string name, GpuTexture? texture, RenderSurface? surface)
    {
        var (width, height) = (surface?.Target ?? texture!) is var like ? (like.Width, like.Height) : default;
        if (_readings.TryGetValue((instance, name), out var reading) && (reading.Width, reading.Height) != (width, height))
        {
            reading.Dispose();
            _readings.Remove((instance, name));
            reading = null;
        }

        if (reading is null)
        {
            _readings.Add((instance, name), reading = new Reading(gpu, width, height));
        }

        reading.IsUsed = true;
        instance.Values[name] = reading.Numbers;
        object source = surface is null ? texture! : surface;
        var version = surface?.Version ?? 0;
        if (reading.Source != source || reading.Version != version)
        {
            (reading.Source, reading.Version, reading.Texture, reading.Surface) = (source, version, texture, surface);
            _wanted.Add(reading);
        }
    }

    /// <summary>All of them at once, so that there is only one wait.</summary>
    private void Fetch()
    {
        if (_wanted.Count == 0)
        {
            return;
        }

        try
        {
            gpu.Submit(context =>
            {
                foreach (var reading in _wanted)
                {
                    Record(context, reading.Surface?.Read(context, false) ?? reading.Texture!, reading);
                }
            });
            gpu.WaitFor(gpu.LastSubmission);
            foreach (var reading in _wanted)
            {
                reading.Take();
                Readings++;
            }
        }
        catch
        {
            // Nothing is known of what is in them.
            _wanted.ForEach(reading => reading.Source = null);
            throw;
        }
        finally
        {
            _wanted.ForEach(reading => (reading.Texture, reading.Surface) = (null, null));
            _wanted.Clear();
        }
    }

    private void Record(CommandContext context, GpuTexture texture, Reading reading)
    {
        _shaders ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(Source, "ps", "ps_5_0"));
        var list = context.List;
        context.StatesWereChanged();
        list.SetPipelineState(gpu.Pipelines.Get(_shaders, States, new TargetFormats(reading.Floats.Format)));
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.Transition(texture, ResourceStates.AllShaderResource);
        context.Transition(reading.Floats, ResourceStates.RenderTarget, 0);
        list.OMSetRenderTargets(reading.Floats.TargetView(0, false).Handle);
        list.RSSetViewport(0, 0, reading.Width, reading.Height);
        list.RSSetScissorRect(new RawRect(0, 0, reading.Width, reading.Height));
        context.SetSingleView(texture.ShaderView(false));
        list.DrawInstanced(3, 1, 0, 0);
        reading.Copy(context);
    }

    /// <summary>The way of one texture into an array.</summary>
    private sealed class Reading : IDisposable
    {
        private readonly Gpu _gpu;
        private readonly ID3D12Resource _buffer;
        private readonly PlacedSubresourceFootPrint _layout;

        public Reading(Gpu gpu, int width, int height)
        {
            (_gpu, Width, Height, Numbers) = (gpu, width, height, new float[width * height * 4]);
            Floats = gpu.CreateTarget(width, height, D3D9Format.A32B32G32R32F);
            try
            {
                _layout = TextureTransfer.Layout(gpu.Device, Floats, 0, 1, out var size)[0];
                _buffer = gpu.Guard("テクスチャの値の読み出しの準備", () => gpu.Device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(size), ResourceStates.CopyDest));
            }
            catch
            {
                Floats.Dispose();
                throw;
            }
        }

        public int Width { get; }

        public int Height { get; }

        public GpuTexture Floats { get; }

        /// <summary>Row by row, always the same object.</summary>
        public float[] Numbers { get; }

        public bool IsUsed { get; set; }

        /// <summary>Whose pixels the numbers are, and in which state it was.</summary>
        public object? Source { get; set; }

        public int Version { get; set; }

        /// <summary>One of these two while it is being fetched.</summary>
        public GpuTexture? Texture { get; set; }

        public RenderSurface? Surface { get; set; }

        public void Copy(CommandContext context)
        {
            context.Transition(Floats, ResourceStates.CopySource, 0);
            context.List.CopyTextureRegion(new TextureCopyLocation(_buffer, _layout), 0, 0, 0, new TextureCopyLocation(Floats.Resource, 0));
        }

        public void Take()
        {
            var bytes = _gpu.Guard("テクスチャの値の読み出し", () => TextureTransfer.Unpack(_gpu.Device, _buffer, Floats, 0));
            MemoryMarshal.Cast<byte, float>(bytes).CopyTo(Numbers);
        }

        public void Dispose()
        {
            Floats.Dispose();
            _gpu.Release(_buffer);
        }
    }
}
