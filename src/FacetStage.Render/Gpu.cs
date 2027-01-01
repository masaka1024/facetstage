using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using SharpGen.Runtime;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FacetStage.Render;

/// <summary>A faster graphics card that could not be used.</summary>
/// <param name="Code">Why Windows gives no device; 0 when the card is not there at all.</param>
public sealed record PassedOverCard(string Name, int Code);

/// <summary>
/// The DX12 device with everything needed to draw offscreen in the manner of D3D9. Use it from one thread.
/// Windows gives a program only one device per adapter, so have one Gpu per adapter at a time; two would share
/// the debug messages.
/// </summary>
public sealed partial class Gpu : IDisposable
{
    /// <summary>The largest texture DX12 allows.</summary>
    private const int MaxSide = 16384;

    /// <summary>Enough for all constants of a shader that sets none, and for vertices without some input.</summary>
    private const int ZeroBytes = 65536;

    /// <summary>E_OUTOFMEMORY.</summary>
    internal const uint OutOfMemory = 0x8007000E;

    private readonly Stack<IDisposable> _owned = new();
    private readonly DebugMessages _messages;
    private readonly GpuTimeline _timeline;
    private readonly UploadMemory _uploads;
    private readonly TableHeapPool _textureHeaps;
    private readonly TableHeapPool _samplerHeaps;
    private readonly Dictionary<DescriptorHeapType, ViewPool> _views = [];
    private readonly Dictionary<SamplerStates, View> _samplers = [];
    private readonly Stack<Recording> _recordings = new();
    private bool _submitting;
    private readonly IDXGIAdapter3 _adapter;
    private bool _disposed;

    private readonly (bool Debug, Func<IEnumerable<GpuAdapter>> Adapters, long Id) _kind;

    private Gpu(OpenedCard card, bool debug, Func<IEnumerable<GpuAdapter>> adapters)
    {
        _kind = (debug, adapters, card.Id);
        (Device, _adapter, AdapterName, PassedOver) = (card.Device, card.Adapter, card.Name, card.PassedOver);
        var device = Device;
        try
        {
            // Released in the opposite order.
            _messages = new DebugMessages(debug ? device : null);
            _timeline = Own(new GpuTimeline(device));
            _uploads = Own(new UploadMemory(this));
            _textureHeaps = Own(new TableHeapPool(device, DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, 16384));
            _samplerHeaps = Own(new TableHeapPool(device, DescriptorHeapType.Sampler, 2048));
            foreach (var type in (ReadOnlySpan<DescriptorHeapType>)[
                DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, DescriptorHeapType.Sampler,
                DescriptorHeapType.RenderTargetView, DescriptorHeapType.DepthStencilView])
            {
                _views.Add(type, Own(new ViewPool(device, type)));
            }

            Zeros = Own(device.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer(ZeroBytes), ResourceStates.GenericRead));
            Pipelines = Own(new PipelineCache(this));
            Mips = new MipGenerator(this);
            AlphaFill = new AlphaFill(this);
            Blocks = new BlockUnpacker(this);
            Deforming = Own(new DeformShaders(this));
            NoTarget = AllocateView(DescriptorHeapType.RenderTargetView);
            device.CreateRenderTargetView(null, new RenderTargetViewDescription
            {
                Format = Format.R8G8B8A8_UNorm,
                ViewDimension = RenderTargetViewDimension.Texture2D,
            }, NoTarget.Handle);

            // What MMD reads from a sampler without a texture (recorded: tex_t1, tex_s1, tex_a1). Some effects draw nothing where the alpha is 0. The Direct3D 9 of Windows gave an alpha of 0 when it was measured by itself.
            var black = Own(Upload(new Image(1, 1, [0, 0, 0, 255])));
            NoTexture = black.ShaderView(false);

            // Nobody asks for it as a texture, so no draw would ever take it out of the state it was filled in.
            Submit(context => context.Transition(black, ResourceStates.AllShaderResource));
            Nothing = black;
            (NoCube, NoVolume) = (Missing(ShaderResourceViewDimension.TextureCube), Missing(ShaderResourceViewDimension.Texture3D));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string AdapterName { get; }

    /// <summary>Null as usual: this is the fastest card that can do DX12, as far as Windows says. Else drawing can be slow until the program is started again, and the user should know why.</summary>
    public PassedOverCard? PassedOver { get; }

    /// <summary>Bytes this program has in the memory of the graphics card. May be asked by any thread.</summary>
    public long VideoMemory => (long)_adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local).CurrentUsage;

    /// <summary>The same in the memory of the PC, which the card reads through the bus: above all what is uploaded for each picture.</summary>
    public long SharedMemory => (long)_adapter.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal).CurrentUsage;

    public PipelineCache Pipelines { get; }

    /// <summary>Whether the debug layer watches; without it <see cref="DebugErrors"/> stays empty.</summary>
    public bool DebugActive => _messages?.Active == true;

    /// <summary>
    /// Errors and warnings of the debug layer so far. After <see cref="Dispose"/> also the objects that were
    /// still alive then, such as textures nobody disposed.
    /// </summary>
    public IReadOnlyList<string> DebugErrors => _messages.Errors;

    /// <summary>For tests: called before each new texture with its size; can throw what DX12 would.</summary>
    internal Action<int, int>? Creating { get; set; }

    /// <summary>
    /// For tests: gives numbers from 0 to 1 with which new targets, depth buffers and buffers are filled, and upload memory each time before it is used. Nothing may look other with it: DX12 gives new
    /// memory full of zeros, but whoever counts on that finds something else in memory that is used again. Null as usual, and nothing is filled.
    /// </summary>
    internal Func<float>? Garbage { get; set; }

    internal ID3D12Device Device { get; }

    internal MipGenerator Mips { get; }

    internal AlphaFill AlphaFill { get; }

    internal BlockUnpacker Blocks { get; }

    internal DeformShaders Deforming { get; }

    /// <summary>A buffer full of zeros.</summary>
    internal ID3D12Resource Zeros { get; }

    internal View NoTexture { get; }

    /// <summary>What <see cref="NoTexture"/> shows.</summary>
    internal GpuTexture Nothing { get; }

    internal View NoTarget { get; }

    /// <summary>
    /// Opens the fastest GPU, or Windows' software renderer (WARP). With <paramref name="debug"/> the debug layer
    /// must be installed; a missing one is an error. The debug layer is for the whole program and has to be
    /// asked for by the first Gpu.
    /// </summary>
    public static Gpu Create(bool debug, bool warp = false) => Create(debug, warp ? GpuDevice.Warp : GpuDevice.Hardware);

    /// <param name="adapters">Among which cards to choose, the best first. For tests another list than that of Windows.</param>
    /// <param name="lost">See <see cref="GpuDevice.Create"/>, as the next.</param>
    internal static Gpu Create(bool debug, Func<IEnumerable<GpuAdapter>> adapters, LostCard? lost = null, bool mayBeAnother = true)
    {
        var card = GpuDevice.Create(debug, adapters, lost, mayBeAnother);
        try
        {
            return new Gpu(card, debug, adapters);
        }
        catch (SharpGenException error)
        {
            throw new GpuException($"GPU「{card.Name}」の準備に失敗しました（0x{(uint)error.ResultCode.Code:X8}）。", error);
        }
    }

    /// <summary>
    /// After <see cref="GpuProblem.DeviceLost"/>: opens the GPU anew, in the same way. This one is disposed, and everything made with it has to be made again;
    /// dispose that before, as Windows gives the lost device again as long as something of it is left.
    /// </summary>
    /// <param name="mayBeAnother">
    /// Whether another card is better than none now. While Windows changes the driver its card is away for a few seconds, so first ask some times without: else a PC with two of them goes on
    /// with the slow one.
    /// </param>
    public Gpu Reopen(bool mayBeAnother)
    {
        Dispose();
        return Create(_kind.Debug, _kind.Adapters, new LostCard(_kind.Id, AdapterName, PassedOver), mayBeAnother);
    }

    /// <summary>
    /// Records commands and sends them to the GPU without waiting. When the action throws, nothing of it is
    /// executed. Textures may be created inside it, but not another submission or a readback.
    /// </summary>
    public void Submit(Action<CommandContext> record)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_submitting)
        {
            throw new InvalidOperationException("Submit and ReadBack cannot be used while commands are being recorded.");
        }

        _submitting = true;
        try
        {
            Execute(record);
        }
        finally
        {
            _submitting = false;
        }
    }

    /// <summary>
    /// Waits for the GPU and returns one level: rows from top to bottom without padding, each pixel as in the
    /// D3D9 format of that name (A8R8G8B8: bytes blue, green, red, alpha; the X of X8R8G8B8 is 255; D24S8: a
    /// little-endian 32-bit value with depth in the high 24 bits). Compressed formats give rows of blocks.
    /// Multisampled targets are averaged first; multisampled depth cannot be read.
    /// </summary>
    public byte[] ReadBack(GpuTexture texture, int level = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)level, (uint)texture.Levels, nameof(level));
        if (texture.Samples > 1)
        {
            if (texture.Info.IsDepth)
            {
                throw new GpuException("アンチエイリアス付きの奥行きは読み出せません。");
            }

            using var resolved = CreateTarget(texture.Width, texture.Height, texture.Format, 1, 1);
            Submit(context => context.Resolve(texture, resolved));
            return ReadBack(resolved);
        }

        ID3D12Resource? buffer = null;
        try
        {
            Submit(context => buffer = TextureTransfer.BeginRead(Device, context, texture, level));
            return Guard("画像の読み出し", () =>
            {
                _timeline.WaitIdle();
                return TextureTransfer.Unpack(Device, buffer!, texture, level);
            });
        }
        finally
        {
            if (buffer is not null)
            {
                Release(buffer);
            }
        }
    }

    /// <summary>Waits for the GPU and returns what a picture shows, without its alpha.</summary>
    /// <param name="texture">A8R8G8B8.</param>
    public Image ReadImage(GpuTexture texture)
    {
        var pixels = ReadBack(texture);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2], pixels[i + 3]) = (pixels[i + 2], pixels[i], 255);
        }

        return new Image(texture.Width, texture.Height, pixels);
    }

    /// <summary>
    /// Creates a render target, filled with zeros. <paramref name="mips"/> is the number of levels, 0 for all
    /// down to 1x1; fill them with <see cref="CommandContext.GenerateMips"/>. With more than one sample there is
    /// one level, and the target can only be resolved, not read by a shader.
    /// <para>
    /// A8L8 becomes A8R8G8B8 (see <see cref="GpuTexture.Format"/>): D3D9 drivers cannot draw to A8L8, D3DX then
    /// takes the nearest format that works, and ray-mmd's SMAA relies on it by keeping two values in red and green.
    /// </para>
    /// </summary>
    public GpuTexture CreateTarget(int w, int h, D3D9Format f, int mips = 1, int samples = 1)
    {
        var info = FormatTable.Get(f == D3D9Format.A8L8 ? D3D9Format.A8R8G8B8 : f);
        if (info.IsDepth || info.IsCompressed)
        {
            throw new GpuException($"形式 {f} は描画先に使えません。");
        }

        return CreateTexture(info, w, h, mips, samples, ResourceFlags.AllowRenderTarget);
    }

    /// <summary>Creates a depth and stencil buffer (D24S8 or D24X8), filled with zeros: clear it before use.</summary>
    public GpuTexture CreateDepth(int w, int h, D3D9Format f = D3D9Format.D24S8, int samples = 1)
    {
        var info = FormatTable.Get(f);
        if (!info.IsDepth)
        {
            throw new GpuException($"形式 {f} は奥行きに使えません。");
        }

        return CreateTexture(info, w, h, 1, samples, ResourceFlags.AllowDepthStencil | ResourceFlags.DenyShaderResource);
    }

    /// <summary>Uploads an image as A8B8G8R8, with all smaller levels unless <paramref name="mips"/> is off.</summary>
    public GpuTexture Upload(Image image, bool mips = true) =>
        Upload(FormatTable.Get(D3D9Format.A8B8G8R8), image.Width, image.Height, [new DdsMip(image.Width, image.Height, image.Width * 4, image.Rgba)], mips);

    /// <summary>Uploads a floating point image as A32B32G32R32F.</summary>
    public GpuTexture Upload(FloatImage image, bool mips = true)
    {
        var info = FormatTable.Get(D3D9Format.A32B32G32R32F);
        CheckSize(info, image.Width, image.Height);
        var bytes = MemoryMarshal.AsBytes(image.Rgba.AsSpan()).ToArray();
        return Upload(info, image.Width, image.Height, [new DdsMip(image.Width, image.Height, image.Width * 16, bytes)], mips);
    }

    /// <summary>
    /// Uploads the levels of a DDS file; with <paramref name="mips"/> the missing smaller ones are generated. Compressed files
    /// stay compressed, unless levels are missing or DX12 does not take the size.
    /// </summary>
    /// <param name="divide">Divide the colours of DXT2 and DXT4 by alpha, which they are stored multiplied with.</param>
    public GpuTexture Upload(DdsData data, bool mips = true, bool divide = false)
    {
        var info = FormatTable.Get(data.Format);
        divide &= info.Format is D3D9Format.DXT2 or D3D9Format.DXT4;
        var isIncomplete = mips && data.Mips.Length < FullLevels(data.Width, data.Height);
        return info.IsCompressed && (divide || isIncomplete || !FitsBlocks(info, data.Width, data.Height))
            ? UploadUnpacked(info, data, mips, divide)
            : Upload(info, data.Width, data.Height, data.Mips, mips);
    }

    /// <summary>
    /// Uploads pixels that are already in a D3D9 format, from the largest level on. For compressed formats the
    /// row pitch is that of a row of blocks, and no levels are generated.
    /// </summary>
    public GpuTexture Upload(int w, int h, D3D9Format f, IReadOnlyList<DdsMip> levels, bool mips = true) =>
        Upload(FormatTable.Get(f), w, h, levels, mips);

    /// <summary>
    /// Waits for the GPU and releases everything. Dispose the textures before; those left over are reported in
    /// <see cref="DebugErrors"/>.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _timeline?.WaitIdle();
        }
        catch (SharpGenException)
        {
            // The device is lost, so the GPU does not use anything any more either.
        }

        _timeline?.RunAll();
        while (_recordings.TryPop(out var recording))
        {
            recording.Dispose();
        }

        while (_owned.TryPop(out var item))
        {
            item.Dispose();
        }

        _messages?.ReportLiveObjects(Device);
        _messages?.Dispose();
        Device.Dispose();
        _adapter.Dispose();
    }

    /// <summary>A buffer that shaders read, or that the vertices and indices of draws come from. What is in it is not defined.</summary>
    /// <param name="size">In bytes, more than 0.</param>
    /// <param name="isWritten">By compute shaders.</param>
    internal GpuBuffer CreateBuffer(long size, bool isWritten = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var description = ResourceDescription.Buffer((ulong)size, isWritten ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None);
        var buffer = new GpuBuffer(this, Guard("頂点用のメモリーの確保", () => Device.CreateCommittedResource(HeapType.Default, description, ResourceStates.Common)), size);
        if (Garbage is not null)
        {
            Execute(context =>
            {
                var slice = context.Upload((int)size, 16);
                FillWithGarbage(slice.Bytes);
                context.List.CopyBufferRegion(buffer.Resource, 0, slice.Resource, slice.Offset, (ulong)size);
            });
        }

        return buffer;
    }

    /// <summary>Only with <see cref="Garbage"/>.</summary>
    internal void FillWithGarbage(Span<byte> bytes)
    {
        if (Garbage is { } garbage)
        {
            bytes.Fill((byte)(1 + (garbage() * 254)));
        }
    }

    /// <summary>A buffer with these contents. As with textures, this may be done while commands are being recorded.</summary>
    internal GpuBuffer UploadBuffer<T>(T[] items) where T : unmanaged
    {
        var size = MemoryMarshal.AsBytes(items.AsSpan()).Length;
        var buffer = CreateBuffer(size);
        try
        {
            Execute(context =>
            {
                var slice = context.Upload(size, 16);
                MemoryMarshal.AsBytes(items.AsSpan()).CopyTo(slice.Bytes);
                context.List.CopyBufferRegion(buffer.Resource, 0, slice.Resource, slice.Offset, (ulong)size);
            });
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>Waits for the GPU and returns what is in a buffer.</summary>
    internal byte[] ReadBack(GpuBuffer buffer)
    {
        using var copy = Guard("頂点の読み出し", () => Device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer((ulong)buffer.Size), ResourceStates.CopyDest));
        Submit(context => context.List.CopyBufferRegion(copy, 0, buffer.Resource, 0, (ulong)buffer.Size));
        return Guard("頂点の読み出し", () =>
        {
            _timeline.WaitIdle();
            var bytes = new byte[buffer.Size];
            copy.GetData<byte>(bytes, 0);
            return bytes;
        });
    }

    internal View AllocateView(DescriptorHeapType type) => _views[type].Allocate();

    internal void FreeView(DescriptorHeapType type, View view)
    {
        if (!_disposed)
        {
            _views[type].Free(view);
        }
    }

    internal ID3D12CommandQueue Queue => _timeline.Queue;

    /// <summary>Waits until the GPU has nothing left to do.</summary>
    internal void Flush() => Guard<object?>("GPUの完了待ち", () =>
    {
        _timeline.Flush();
        return null;
    });

    /// <summary>For whoever has nothing to draw, and would not hear of it otherwise.</summary>
    /// <exception cref="GpuException">The graphics card is lost.</exception>
    internal void CheckDevice() => Guard<object?>("GPUの確認", () =>
    {
        Device.DeviceRemovedReason.CheckError();
        return null;
    });

    /// <summary>The number of what was sent last, for <see cref="WaitFor"/>.</summary>
    internal ulong LastSubmission => _timeline.Last;

    /// <summary>Waits until the GPU has finished what was sent up to there.</summary>
    internal void WaitFor(ulong submission) => Guard<object?>("画像の読み出し", () =>
    {
        _timeline.Wait(submission);
        return null;
    });

    /// <summary>Runs the action when the GPU has finished everything sent so far.</summary>
    internal void Afterwards(Action action) => _timeline.Afterwards(action);

    /// <summary>Releases a resource when the GPU is done with it.</summary>
    internal void Release(IDisposable resource)
    {
        if (_disposed)
        {
            resource.Dispose();
        }
        else
        {
            _timeline.Afterwards(resource.Dispose);
        }
    }

    internal View GetSampler(SamplerStates states)
    {
        if (!_samplers.TryGetValue(states, out var view))
        {
            var description = StateMapping.Sampler(states);
            view = AllocateView(DescriptorHeapType.Sampler);
            Device.CreateSampler(ref description, view.Handle);
            _samplers.Add(states, view);
        }

        return view;
    }

    /// <summary>Runs DX12 calls and turns their failure into a message for the user.</summary>
    internal T Guard<T>(string what, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (SharpGenException error)
        {
            throw Explain(what, error);
        }
    }

    private T Own<T>(T item) where T : IDisposable
    {
        _owned.Push(item);
        return item;
    }

    private GpuException Explain(string what, SharpGenException error)
    {
        var removed = Device.DeviceRemovedReason;
        if (removed.Failure)
        {
            var reason = (uint)removed.Code switch
            {
                0x887A0005 => "GPUが取り外されたか、ドライバーが更新されました",
                0x887A0006 => "GPUの処理が終わらず、Windowsが止めました",
                0x887A0007 => "GPUがリセットされました",
                0x887A0020 => "ドライバーの内部エラーです",
                0x887A0001 => "正しくない命令を送りました",
                OutOfMemory => "メモリー不足です",
                _ => "原因は不明です",
            };
            return new GpuException($"GPUが使えなくなりました（{what}）。{reason}（0x{(uint)removed.Code:X8}）。", error) { Problem = GpuProblem.DeviceLost };
        }

        var details = string.Join(" / ", DebugErrors.TakeLast(3));
        return (uint)error.ResultCode.Code == OutOfMemory
            ? new GpuException($"メモリー不足のため、{what}に失敗しました。{details}", error) { Problem = GpuProblem.OutOfMemory }
            : new GpuException($"{what}に失敗しました。エラー 0x{(uint)error.ResultCode.Code:X8}。{details}", error);
    }

    private GpuTexture Upload(FormatInfo info, int width, int height, IReadOnlyList<DdsMip> levels, bool mips)
    {
        if (info.IsDepth)
        {
            throw new GpuException($"形式 {info.Format} の画像は送れません。");
        }

        CheckSize(info, width, height);
        CheckLevels(info, width, height, levels);
        var generate = mips && !info.IsCompressed;
        var texture = CreateTexture(info, width, height, generate ? 0 : levels.Count, 1, info.IsCompressed ? ResourceFlags.None : ResourceFlags.AllowRenderTarget);
        try
        {
            Execute(context =>
            {
                TextureTransfer.Write(Device, context, texture, levels);
                context.GenerateMips(texture, levels.Count - 1);
            });
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    private GpuTexture UploadUnpacked(FormatInfo blocks, DdsData data, bool mips, bool divide)
    {
        var info = BlockUnpacker.Target(blocks);
        CheckSize(info, data.Width, data.Height);
        CheckLevels(blocks, data.Width, data.Height, data.Mips);
        var texture = CreateTexture(info, data.Width, data.Height, mips ? 0 : data.Mips.Length, 1, ResourceFlags.AllowRenderTarget);
        try
        {
            for (var i = 0; i < data.Mips.Length; i++)
            {
                var whole = BlockUnpacker.Whole(blocks, data.Mips[i]);
                using var source = Upload(blocks, whole.Width, whole.Height, [whole], false);
                var level = i;
                Execute(context => Blocks.Record(context, source, texture, level, divide));
            }

            Execute(context => context.GenerateMips(texture, data.Mips.Length - 1));
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    private static int FullLevels(int width, int height) => 1 + (int)Math.Log2(Math.Max(width, height));

    private static bool FitsBlocks(FormatInfo info, int width, int height) => width % info.BlockSize == 0 && height % info.BlockSize == 0;

    private static void CheckSize(FormatInfo info, int width, int height)
    {
        if (!PictureLimit.Allows(info.RowBytes(width), info.Rows(height)))
        {
            throw TextureTransfer.TooLarge(info.Format, width, height);
        }
    }

    private static void CheckLevels(FormatInfo info, int width, int height, IReadOnlyList<DdsMip> levels)
    {
        if (levels.Count == 0)
        {
            throw new GpuException("画像の中身がありません。");
        }

        for (var i = 0; i < levels.Count; i++)
        {
            var (w, h) = (Math.Max(width >> i, 1), Math.Max(height >> i, 1));
            var level = levels[i];
            if (level.Width != w || level.Height != h || level.RowPitch < info.RowBytes(w)
                || level.Data.Length < (long)level.RowPitch * (info.Rows(h) - 1) + info.RowBytes(w))
            {
                throw new GpuException($"画像の{i + 1}段目の大きさ {level.Width}x{level.Height} かデータの量が合いません。");
            }
        }
    }

    private GpuTexture CreateTexture(FormatInfo info, int width, int height, int levels, int samples, ResourceFlags flags, TextureKind kind = TextureKind.Texture2D, int depth = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (kind == TextureKind.Volume && Math.Max(Math.Max(width, height), depth) > MaxVolumeSide)
        {
            throw new GpuException($"3Dテクスチャの大きさ {width}x{height}x{depth} は使えません（1から{MaxVolumeSide}まで）。");
        }

        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
        {
            throw new GpuException($"テクスチャの大きさ {width}x{height} は使えません（1から{MaxSide}まで）。");
        }

        if (!FitsBlocks(info, width, height))
        {
            throw new GpuException($"圧縮形式 {info.Format} の大きさ {width}x{height} は使えません（4の倍数だけ）。");
        }

        var full = FullLevels(Math.Max(width, depth), height);
        levels = levels == 0 && samples == 1 ? full : Math.Max(levels, 1);
        if (levels > full || (samples > 1 && levels > 1))
        {
            throw new GpuException($"大きさ {width}x{height}、アンチエイリアス {samples} 回のテクスチャに {levels} 段は作れません。");
        }

        if (samples < 1 || (samples > 1 && Device.CheckMultisampleQualityLevels(info.View, (uint)samples) == 0))
        {
            throw new GpuException($"このGPUは、形式 {info.Format} の {samples} 回のアンチエイリアスに対応していません。");
        }

        var description = kind == TextureKind.Volume
            ? ResourceDescription.Texture3D(info.Resource, (uint)width, (uint)height, (ushort)depth, (ushort)levels, flags)
            : ResourceDescription.Texture2D(info.Resource, (uint)width, (uint)height, (ushort)(kind == TextureKind.Cube ? GpuTexture.Sides : 1), (ushort)levels, (uint)samples, 0, flags);
        ClearValue? clear = info.IsDepth ? new ClearValue(info.View, 1.0f, 0) : null;
        var resource = Guard(
            $"テクスチャ（{info.Format}、{width}x{height}）の作成",
            () =>
            {
                Creating?.Invoke(width, height);
                return Device.CreateCommittedResource(HeapType.Default, description, ResourceStates.Common, clear);
            });
        var canRender = (flags & (ResourceFlags.AllowRenderTarget | ResourceFlags.AllowDepthStencil)) != 0;
        var texture = new GpuTexture(this, resource, info, width, height, levels, samples, canRender, kind, depth);
        if (Garbage is { } garbage && canRender)
        {
            Execute(context => context.FillWithGarbage(texture, garbage));
        }

        if (info.AlphaIsAlwaysOne && canRender)
        {
            try
            {
                Execute(context =>
                {
                    for (var level = 0; level < levels; level++)
                    {
                        context.ClearTexture(texture, System.Numerics.Vector4.UnitW, level);
                    }
                });
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }

        return texture;
    }

    /// <summary>
    /// Records and executes. May be nested for new textures: the inner commands then run first, which is
    /// right because the outer ones can only use the texture afterwards.
    /// </summary>
    private void Execute(Action<CommandContext> record)
    {
        // Without Guard, whose delegates would be new objects for each frame.
        Recording recording;
        try
        {
            recording = _recordings.TryPop(out var known) ? known : new Recording(this);
            recording.Begin();
        }
        catch (SharpGenException error)
        {
            throw Explain("描画命令の準備", error);
        }

        _timeline.BeginRecording();
        try
        {
            record(recording.Context);
            recording.List.Close();
            _timeline.Execute(recording.List);
            recording.Context.End();
        }
        catch (Exception error)
        {
            // Not executed (or the device is lost). The list may be broken, so it is not used again.
            recording.Context.Rollback();
            _timeline.AfterExecuted(recording.Drop);
            _timeline.EndRecording();
            if (error is SharpGenException failure)
            {
                throw Explain("描画命令の送信", failure);
            }

            throw;
        }

        _timeline.AfterExecuted(recording.Return);
        _timeline.EndRecording();
    }

    /// <summary>All that one submission needs, used again when the GPU is done with it.</summary>
    private sealed class Recording : IDisposable
    {
        private readonly ID3D12CommandAllocator _allocator;
        private readonly ContextMemory _memory;
        private bool _isUsed;

        public Recording(Gpu gpu)
        {
            _allocator = gpu.Device.CreateCommandAllocator(CommandListType.Direct);
            try
            {
                List = gpu.Device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, _allocator);
            }
            catch
            {
                _allocator.Dispose();
                throw;
            }

            _memory = new ContextMemory(gpu._uploads, gpu._textureHeaps, gpu._samplerHeaps);
            Context = new CommandContext(gpu, List, _memory);
            Return = () =>
            {
                _memory.Return();
                gpu._recordings.Push(this);
            };
            Drop = () =>
            {
                _memory.Return();
                Dispose();
            };
        }

        public ID3D12GraphicsCommandList List { get; }

        public CommandContext Context { get; }

        /// <summary>To be run when the GPU is done.</summary>
        public Action Return { get; }

        /// <summary>The same for one that must not be used again.</summary>
        public Action Drop { get; }

        public void Begin()
        {
            try
            {
                if (_isUsed)
                {
                    _allocator.Reset();
                    List.Reset(_allocator);
                }

                _isUsed = true;
                Context.Begin();
            }
            catch
            {
                _memory.Return();
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            List.Dispose();
            _allocator.Dispose();
        }
    }
}
