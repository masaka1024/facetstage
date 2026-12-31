using FacetStage.Fx;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// A texture, render target or depth buffer. Made by <see cref="Gpu"/>; may be disposed at any time, the memory
/// is released once the GPU no longer needs it.
/// </summary>
public sealed class GpuTexture : IDisposable
{
    private readonly Gpu _gpu;
    private readonly ID3D12Resource _resource;
    private readonly Dictionary<(ViewKind Kind, int Level, bool Srgb, int Layer), View> _views = [];
    private readonly ResourceStates[] _kept;
    private bool _hasKept;
    private bool _disposed;

    internal GpuTexture(Gpu gpu, ID3D12Resource resource, FormatInfo info, int width, int height, int levels, int samples, bool canRender, TextureKind kind = TextureKind.Texture2D, int depth = 1)
    {
        (Kind, Depth) = (kind, depth);
        _gpu = gpu;
        _resource = resource;
        Info = info;
        Width = width;
        Height = height;
        Levels = levels;
        Samples = samples;
        CanRender = canRender;
        States = new ResourceStates[kind == TextureKind.Cube ? levels * Sides : levels];
        _kept = new ResourceStates[States.Length];
    }

    /// <summary>Of a cube.</summary>
    internal const int Sides = 6;

    private enum ViewKind { Shader, StoredLevel, Target, Depth }

    public int Width { get; }

    public int Height { get; }

    public TextureKind Kind { get; }

    /// <summary>The layers of a volume, otherwise 1.</summary>
    public int Depth { get; }

    public int Levels { get; }

    public int Samples { get; }

    public D3D9Format Format => Info.Format;

    public FormatInfo Info { get; }

    /// <summary>Whether it can be drawn to, which generating mip levels also needs.</summary>
    internal bool CanRender { get; }

    /// <summary>The state of each level, of a cube of those of one side after the other, after everything recorded so far. Only the command context changes it.</summary>
    internal ResourceStates[] States { get; }

    /// <summary>
    /// Remembers the states from before a recording, for the case that it is dropped. False when that was done already; the
    /// recording that got true has to say with one of the next two how it ended.
    /// </summary>
    internal bool KeepStates()
    {
        if (_hasKept)
        {
            return false;
        }

        States.CopyTo(_kept, 0);
        return _hasKept = true;
    }

    internal void ForgetStates() => _hasKept = false;

    internal void RestoreStates()
    {
        _kept.CopyTo(States, 0);
        _hasKept = false;
    }

    internal ID3D12Resource Resource
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _resource;
        }
    }

    public int LevelWidth(int level) => Math.Max(Width >> level, 1);

    public int LevelHeight(int level) => Math.Max(Height >> level, 1);

    public int LevelDepth(int level) => Math.Max(Depth >> level, 1);

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (var (key, view) in _views)
            {
                _gpu.FreeView(Heap(key.Kind), view);
            }

            _views.Clear();
            _gpu.Release(_resource);
        }
    }

    /// <summary>All levels, with the components a D3D9 shader expects.</summary>
    internal View ShaderView(bool srgb) => GetView(ViewKind.Shader, 0, srgb && Info.SrgbView != Vortice.DXGI.Format.Unknown);

    private const int AllLayers = -1;

    /// <summary>One level as it is stored, without the D3D9 component rules.</summary>
    internal View StoredLevelView(int level) => GetView(ViewKind.StoredLevel, level, false);

    internal View TargetView(int level, bool srgb, int layer = AllLayers) => GetView(ViewKind.Target, level, srgb && Info.SrgbView != Vortice.DXGI.Format.Unknown, layer);

    internal View DepthView() => GetView(ViewKind.Depth, 0, false);

    private static DescriptorHeapType Heap(ViewKind kind) => kind switch
    {
        ViewKind.Target => DescriptorHeapType.RenderTargetView,
        ViewKind.Depth => DescriptorHeapType.DepthStencilView,
        _ => DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView,
    };

    private View GetView(ViewKind kind, int level, bool srgb, int layer = AllLayers)
    {
        var resource = Resource;
        if (_views.TryGetValue((kind, level, srgb, layer), out var view))
        {
            return view;
        }

        view = _gpu.AllocateView(Heap(kind));
        var format = Info.ViewFor(srgb);
        switch (kind)
        {
            case ViewKind.Target when Kind == TextureKind.Volume:
                _gpu.Device.CreateRenderTargetView(resource, new RenderTargetViewDescription
                {
                    Format = format,
                    ViewDimension = RenderTargetViewDimension.Texture3D,
                    Texture3D = new Texture3DRenderTargetView { MipSlice = (uint)level, FirstWSlice = (uint)Math.Max(layer, 0), WSize = layer == AllLayers ? uint.MaxValue : 1 },
                }, view.Handle);
                break;
            case ViewKind.Target:
                _gpu.Device.CreateRenderTargetView(resource, new RenderTargetViewDescription
                {
                    Format = format,
                    ViewDimension = Samples > 1 ? RenderTargetViewDimension.Texture2DMultisampled : RenderTargetViewDimension.Texture2D,
                    Texture2D = new Texture2DRenderTargetView { MipSlice = (uint)level },
                }, view.Handle);
                break;
            case ViewKind.Depth:
                _gpu.Device.CreateDepthStencilView(resource, new DepthStencilViewDescription
                {
                    Format = format,
                    ViewDimension = Samples > 1 ? DepthStencilViewDimension.Texture2DMultisampled : DepthStencilViewDimension.Texture2D,
                }, view.Handle);
                break;
            default:
                if (Kind != TextureKind.Texture2D)
                {
                    _gpu.Device.CreateShaderResourceView(resource, SolidView(kind == ViewKind.StoredLevel, level, format), view.Handle);
                    break;
                }

                var single = kind == ViewKind.StoredLevel;
                _gpu.Device.CreateShaderResourceView(resource, Samples > 1 ? new ShaderResourceViewDescription
                {
                    Format = format,
                    ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2DMultisampled,
                    Shader4ComponentMapping = ShaderComponentMapping.Default,
                } : new ShaderResourceViewDescription
                {
                    Format = format,
                    ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture2D,
                    Shader4ComponentMapping = single ? ShaderComponentMapping.Default : Info.Mapping,
                    Texture2D = new Texture2DShaderResourceView { MostDetailedMip = (uint)level, MipLevels = single ? 1 : (uint)Levels },
                }, view.Handle);
                break;
        }

        _views.Add((kind, level, srgb, layer), view);
        return view;
    }

    private ShaderResourceViewDescription SolidView(bool isSingle, int level, Vortice.DXGI.Format format)
    {
        var levels = isSingle ? 1 : (uint)Levels;
        var view = new ShaderResourceViewDescription { Format = format, Shader4ComponentMapping = isSingle ? ShaderComponentMapping.Default : Info.Mapping };
        if (Kind == TextureKind.Cube)
        {
            view.ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.TextureCube;
            view.TextureCube = new TextureCubeShaderResourceView { MostDetailedMip = (uint)level, MipLevels = levels };
        }
        else
        {
            view.ViewDimension = Vortice.Direct3D12.ShaderResourceViewDimension.Texture3D;
            view.Texture3D = new Texture3DShaderResourceView { MostDetailedMip = (uint)level, MipLevels = levels };
        }

        return view;
    }
}
