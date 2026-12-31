using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>Memory of the graphics card without a format. May be disposed at any time, as <see cref="GpuTexture"/>.</summary>
internal sealed class GpuBuffer(Gpu gpu, ID3D12Resource resource, long size) : IDisposable
{
    private bool _disposed;

    public ulong Address { get; } = resource.GPUVirtualAddress;

    /// <summary>In bytes.</summary>
    public long Size { get; } = size;

    public ID3D12Resource Resource
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return resource;
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            gpu.Release(resource);
        }
    }
}
