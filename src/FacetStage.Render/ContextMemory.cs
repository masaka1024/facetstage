using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>The upload memory and shader-visible heaps one submission uses, given back when the GPU is done.</summary>
internal sealed class ContextMemory(UploadMemory uploads, TableHeapPool textureHeaps, TableHeapPool samplerHeaps)
{
    private readonly List<UploadPage> _pages = [];
    private readonly List<TableHeap> _textureHeaps = [];
    private readonly List<TableHeap> _samplerHeaps = [];

    /// <summary>For the call that sets them.</summary>
    private readonly ID3D12DescriptorHeap[] _bound = new ID3D12DescriptorHeap[2];

    /// <summary>Goes up when a heap was replaced, which makes all tables set before invalid.</summary>
    public int HeapGeneration { get; private set; }

    public UploadSlice Upload(int size, uint alignment)
    {
        if (_pages.Count == 0 || !_pages[^1].TryAllocate(size, alignment, out var slice))
        {
            _pages.Add(uploads.Rent(size));
            _pages[^1].TryAllocate(size, alignment, out slice);
        }

        return slice;
    }

    public GpuDescriptorHandle TextureTable(ID3D12GraphicsCommandList list, ReadOnlySpan<View> views) =>
        Table(list, _textureHeaps, textureHeaps, views);

    public GpuDescriptorHandle SamplerTable(ID3D12GraphicsCommandList list, ReadOnlySpan<View> views) =>
        Table(list, _samplerHeaps, samplerHeaps, views);

    /// <summary>Places for views that are only needed once. As with the others, a full heap is replaced, and then no table set before is valid.</summary>
    public ViewTable TakeViews(ID3D12GraphicsCommandList list, int count)
    {
        if (!_textureHeaps[^1].TryTake(count, out var table))
        {
            _textureHeaps.Add(textureHeaps.Rent());
            _textureHeaps[^1].TryTake(count, out table);
            HeapGeneration++;
            BindHeaps(list);
        }

        return table;
    }

    public void BindHeaps(ID3D12GraphicsCommandList list)
    {
        if (_textureHeaps.Count == 0)
        {
            _textureHeaps.Add(textureHeaps.Rent());
        }

        if (_samplerHeaps.Count == 0)
        {
            _samplerHeaps.Add(samplerHeaps.Rent());
        }

        (_bound[0], _bound[1]) = (_textureHeaps[^1].Heap, _samplerHeaps[^1].Heap);
        list.SetDescriptorHeaps(_bound);
    }

    /// <summary>Call when the GPU no longer needs any of it.</summary>
    public void Return()
    {
        foreach (var page in _pages)
        {
            uploads.Return(page);
        }

        foreach (var heap in _textureHeaps)
        {
            textureHeaps.Return(heap);
        }

        foreach (var heap in _samplerHeaps)
        {
            samplerHeaps.Return(heap);
        }

        _pages.Clear();
        _textureHeaps.Clear();
        _samplerHeaps.Clear();
    }

    private GpuDescriptorHandle Table(ID3D12GraphicsCommandList list, List<TableHeap> heaps, TableHeapPool pool, ReadOnlySpan<View> views)
    {
        if (!heaps[^1].TryAdd(views, out var table))
        {
            heaps.Add(pool.Rent());
            heaps[^1].TryAdd(views, out table);
            HeapGeneration++;
            BindHeaps(list);
        }

        return table;
    }
}
