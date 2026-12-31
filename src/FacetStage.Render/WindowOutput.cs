using FacetStage.Fx;
using SharpGen.Runtime;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FacetStage.Render;

/// <summary>
/// Shows finished pictures in a window, pixel for pixel. To be used by the thread that draws; the window may belong to another
/// one, which must not wait for this one without handling sent messages.
/// </summary>
public sealed class WindowOutput : IDisposable
{
    private const int BufferCount = 3;

    /// <summary>So many pictures may wait for the screen. More would only make the mouse feel slow.</summary>
    private const int Latency = 2;

    /// <summary>Milliseconds. The screen can be gone; then nobody says that it is time for the next picture.</summary>
    private const int LongestWait = 200;

    private readonly Gpu _gpu;
    private readonly IDXGISwapChain3 _chain;
    private readonly SwapChainFlags _flags;
    private readonly AutoResetEvent _turn = new(false);
    private readonly GpuTexture?[] _buffers = new GpuTexture?[BufferCount];
    private bool _hasTurn;

    /// <param name="window">Its handle.</param>
    public WindowOutput(Gpu gpu, IntPtr window, int width, int height)
    {
        _gpu = gpu;
        (_chain, _flags) = gpu.Guard("画面の準備", () => Create(gpu, window, width, height));
        try
        {
            _turn.SafeWaitHandle.Dispose();
            _turn.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(_chain.FrameLatencyWaitableObject, true);
            FindBuffers(width, height);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int Width { get; private set; }

    public int Height { get; private set; }

    /// <summary>What the next <see cref="Present"/> shows.</summary>
    internal GpuTexture Next => _buffers[_chain.CurrentBackBufferIndex]!;

    /// <summary>Waits until the screen can take another picture, but not for ever.</summary>
    public void WaitForTurn()
    {
        if (!_hasTurn)
        {
            _turn.WaitOne(LongestWait);
            _hasTurn = true;
        }
    }

    /// <summary>Waits for the GPU. What was shown stays, stretched, until the next picture.</summary>
    public void Resize(int width, int height)
    {
        _gpu.Flush();
        ReleaseBuffers();
        _gpu.Guard<object?>("画面の大きさの変更", () =>
        {
            _chain.ResizeBuffers(BufferCount, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, _flags).CheckError();
            return null;
        });
        FindBuffers(width, height);
    }

    /// <summary>Records what puts a picture of the same size into <see cref="Next"/>.</summary>
    internal void Take(CommandContext context, GpuTexture picture)
    {
        context.Copy(picture, Next);
        Finish(context);
    }

    /// <summary>Records that <see cref="Next"/> can be shown, after something was drawn over it.</summary>
    internal void Finish(CommandContext context) => context.Transition(Next, ResourceStates.Present);

    /// <summary>Shows the picture. False when nobody can see the window.</summary>
    /// <param name="vsync">Off, a picture may replace the one before in the middle of the screen, and nothing is waited for.</param>
    public bool Present(bool vsync)
    {
        if (Next.States[0] != ResourceStates.Present)
        {
            // Somebody has read it.
            _gpu.Submit(context => context.Transition(Next, ResourceStates.Present));
        }

        var tears = !vsync && (_flags & SwapChainFlags.AllowTearing) != 0;
        var result = _gpu.Guard("画面への表示", () =>
        {
            var shown = _chain.Present(vsync ? 1u : 0, tears ? PresentFlags.AllowTearing : PresentFlags.None);
            shown.CheckError();
            return shown;
        });

        // DXGI_STATUS_OCCLUDED: the turn was not used.
        const int occluded = 0x087A0001;
        _hasTurn = result.Code == occluded;
        return !_hasTurn;
    }

    /// <summary>How often the screen has begun to show a picture, new or not, and when that was, by <see cref="System.Diagnostics.Stopwatch"/>. Null when Windows cannot tell now.</summary>
    public (uint Count, long At)? CountRefreshes() =>
        _chain.GetFrameStatistics(out var statistics).Success && statistics.SyncQPCTime != 0 ? (statistics.SyncRefreshCount, (long)statistics.SyncQPCTime) : null;

    public void Dispose()
    {
        try
        {
            _gpu.Flush();
        }
        catch (GpuException)
        {
            // The device is lost and uses nothing any more.
        }

        ReleaseBuffers();
        _chain.Dispose();
        _turn.Dispose();
    }

    private static (IDXGISwapChain3 Chain, SwapChainFlags Flags) Create(Gpu gpu, IntPtr window, int width, int height)
    {
        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory5>(false);
        var flags = SwapChainFlags.FrameLatencyWaitableObject | (factory.PresentAllowTearing ? SwapChainFlags.AllowTearing : SwapChainFlags.None);
        using var chain = factory.CreateSwapChainForHwnd(gpu.Queue, window, new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = BufferCount,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Ignore,
            Flags = flags,
        });

        // Alt+Enter would change the resolution of the screen.
        factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAll).CheckError();
        var result = chain.QueryInterface<IDXGISwapChain3>();
        result.MaximumFrameLatency = Latency;
        return (result, flags);
    }

    private void FindBuffers(int width, int height)
    {
        (Width, Height) = (width, height);
        for (var i = 0; i < BufferCount; i++)
        {
            var resource = _gpu.Guard("画面の準備", () => _chain.GetBuffer<ID3D12Resource>((uint)i));
            _buffers[i] = new GpuTexture(_gpu, resource, FormatTable.Get(D3D9Format.A8R8G8B8), width, height, 1, 1, true);
        }
    }

    /// <summary>Only when the GPU is done with them: DXGI wants nobody to have them any more.</summary>
    private void ReleaseBuffers()
    {
        for (var i = 0; i < BufferCount; i++)
        {
            _buffers[i]?.Dispose();
            _buffers[i] = null;
        }
    }
}
