using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>A piece of memory the CPU writes and the GPU reads.</summary>
internal readonly unsafe struct UploadSlice(ID3D12Resource resource, ulong offset, byte* data, int size)
{
    public ID3D12Resource Resource { get; } = resource;
    public ulong Offset { get; } = offset;
    public ulong GpuAddress => Resource.GPUVirtualAddress + Offset;
    public Span<byte> Bytes => new(data, size);
}

/// <summary>A mapped upload buffer that is filled from front to back.</summary>
internal sealed unsafe class UploadPage : IDisposable
{
    private readonly ID3D12Resource _buffer;
    private readonly byte* _data;
    private ulong _used;

    public UploadPage(ID3D12Device device, ulong size)
    {
        Size = size;
        _buffer = device.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer(size), ResourceStates.GenericRead);
        try
        {
            void* data;
            _buffer.Map(0, &data).CheckError();
            _data = (byte*)data;
        }
        catch
        {
            _buffer.Dispose();
            throw;
        }
    }

    public ulong Size { get; }

    public void Reset() => _used = 0;

    /// <summary>The whole page, only for <see cref="Gpu.Garbage"/>.</summary>
    public Span<byte> Bytes => new(_data, checked((int)Size));

    public bool TryAllocate(int size, uint alignment, out UploadSlice slice)
    {
        var start = (_used + alignment - 1) / alignment * alignment;
        if (start + (ulong)size > Size)
        {
            slice = default;
            return false;
        }

        _used = start + (ulong)size;
        slice = new UploadSlice(_buffer, start, _data + start, size);
        return true;
    }

    public void Dispose() => _buffer.Dispose();
}

/// <summary>
/// Hands out upload memory for one submission. Pages of a fixed size come from a shared pool and go back when
/// the GPU is done; something larger than a page gets a buffer of its own, which is then released.
/// </summary>
internal sealed class UploadMemory(Gpu gpu) : IDisposable
{
    private const ulong PageSize = 4 << 20;

    private readonly Stack<UploadPage> _free = new();

    public UploadPage Rent(int size)
    {
        var page = (ulong)size > PageSize ? Create((ulong)size) : _free.TryPop(out var known) ? known : Create(PageSize);
        if (gpu.Garbage is not null)
        {
            gpu.FillWithGarbage(page.Bytes);
        }

        return page;
    }

    public void Return(UploadPage page)
    {
        if (page.Size == PageSize)
        {
            page.Reset();
            _free.Push(page);
        }
        else
        {
            page.Dispose();
        }
    }

    private UploadPage Create(ulong size) => gpu.Guard("描画データ用のメモリーの確保", () => new UploadPage(gpu.Device, size));

    public void Dispose()
    {
        while (_free.TryPop(out var page))
        {
            page.Dispose();
        }
    }
}
