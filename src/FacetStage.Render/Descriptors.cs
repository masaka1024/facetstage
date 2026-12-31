using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// A view kept on the CPU side. The serial number is never used twice, so it tells views apart even when a
/// place in the heap has been given to another texture.
/// </summary>
internal readonly record struct View(CpuDescriptorHandle Handle, ulong Serial, int Slot);

/// <summary>Places in a shader-visible heap, to be filled before the commands that use them are sent. They belong to one submission.</summary>
internal readonly record struct ViewTable(CpuDescriptorHandle First, GpuDescriptorHandle Start, uint Step)
{
    public CpuDescriptorHandle this[int index] => new(First, index, Step);
}

/// <summary>
/// CPU descriptors of one kind. Grows by whole heaps; freed places are used again. Freeing at once is safe,
/// because commands copy these descriptors while they are being recorded.
/// </summary>
internal sealed class ViewPool(ID3D12Device device, DescriptorHeapType type) : IDisposable
{
    private const int HeapSize = 256;

    private readonly uint _step = device.GetDescriptorHandleIncrementSize(type);
    private readonly List<ID3D12DescriptorHeap> _heaps = [];
    private readonly Stack<int> _free = new();
    private ulong _serial;

    public View Allocate()
    {
        if (_free.Count == 0)
        {
            _heaps.Add(device.CreateDescriptorHeap(new DescriptorHeapDescription(type, HeapSize)));
            for (var i = HeapSize - 1; i >= 0; i--)
            {
                _free.Push((_heaps.Count - 1) * HeapSize + i);
            }
        }

        var slot = _free.Pop();
        var start = _heaps[slot / HeapSize].GetCPUDescriptorHandleForHeapStart();
        return new View(new CpuDescriptorHandle(start, slot % HeapSize, _step), ++_serial, slot);
    }

    public void Free(View view) => _free.Push(view.Slot);

    public void Dispose()
    {
        foreach (var heap in _heaps)
        {
            heap.Dispose();
        }

        _heaps.Clear();
        _free.Clear();
    }
}

/// <summary>
/// A shader-visible heap that is filled with tables from front to back. A table that is already in it is used
/// again, which keeps the sampler heap (at most 2048 places) from filling up.
/// </summary>
internal sealed class TableHeap : IDisposable
{
    private readonly ID3D12Device _device;
    private readonly DescriptorHeapType _type;
    private readonly uint _step;
    private readonly int _capacity;
    private readonly SameViews _comparer = new();
    private readonly Dictionary<ulong[], GpuDescriptorHandle> _tables;
    private int _used;

    public TableHeap(ID3D12Device device, DescriptorHeapType type, int capacity)
    {
        _device = device;
        _type = type;
        _capacity = capacity;
        _tables = new(_comparer);
        _step = device.GetDescriptorHandleIncrementSize(type);
        Heap = device.CreateDescriptorHeap(new DescriptorHeapDescription(type, (uint)capacity, DescriptorHeapFlags.ShaderVisible));
    }

    public ID3D12DescriptorHeap Heap { get; }

    public void Reset()
    {
        _used = 0;
        foreach (var serials in _tables.Keys)
        {
            _comparer.Spare.Push(serials);
        }

        _tables.Clear();
    }

    /// <summary>False when the heap is full.</summary>
    public bool TryAdd(ReadOnlySpan<View> views, out GpuDescriptorHandle table)
    {
        var tables = _tables.GetAlternateLookup<ReadOnlySpan<View>>();
        if (tables.TryGetValue(views, out table))
        {
            return true;
        }

        if (_used + views.Length > _capacity)
        {
            return false;
        }

        var cpu = Heap.GetCPUDescriptorHandleForHeapStart();
        for (var i = 0; i < views.Length; i++)
        {
            _device.CopyDescriptorsSimple(1, new CpuDescriptorHandle(cpu, _used + i, _step), views[i].Handle, _type);
        }

        table = new GpuDescriptorHandle(Heap.GetGPUDescriptorHandleForHeapStart(), _used, _step);
        tables[views] = table;
        _used += views.Length;
        return true;
    }

    /// <summary>Takes places next to each other for views that the caller makes in them. False when the heap is full.</summary>
    public bool TryTake(int count, out ViewTable table)
    {
        if (_used + count > _capacity)
        {
            table = default;
            return false;
        }

        table = new ViewTable(
            new CpuDescriptorHandle(Heap.GetCPUDescriptorHandleForHeapStart(), _used, _step), new GpuDescriptorHandle(Heap.GetGPUDescriptorHandleForHeapStart(), _used, _step), _step);
        _used += count;
        return true;
    }

    public void Dispose() => Heap.Dispose();

    /// <summary>
    /// A table is known by the serial numbers of its views. They are only copied when a table is new, as nearly every draw asks for
    /// four of them.
    /// </summary>
    private sealed class SameViews : IEqualityComparer<ulong[]>, IAlternateEqualityComparer<ReadOnlySpan<View>, ulong[]>
    {
        /// <summary>Arrays of tables that are gone, to be used again. All tables have the same length.</summary>
        public Stack<ulong[]> Spare { get; } = new();

        public ulong[] Create(ReadOnlySpan<View> views)
        {
            var serials = Spare.TryPop(out var known) && known.Length == views.Length ? known : new ulong[views.Length];
            for (var i = 0; i < views.Length; i++)
            {
                serials[i] = views[i].Serial;
            }

            return serials;
        }

        public bool Equals(ReadOnlySpan<View> views, ulong[] serials)
        {
            if (views.Length != serials.Length)
            {
                return false;
            }

            for (var i = 0; i < views.Length; i++)
            {
                if (views[i].Serial != serials[i])
                {
                    return false;
                }
            }

            return true;
        }

        public bool Equals(ulong[]? a, ulong[]? b) => a.AsSpan().SequenceEqual(b);

        public int GetHashCode(ReadOnlySpan<View> views)
        {
            var hash = new HashCode();
            foreach (var view in views)
            {
                hash.Add(view.Serial);
            }

            return hash.ToHashCode();
        }

        public int GetHashCode(ulong[] serials)
        {
            var hash = new HashCode();
            foreach (var serial in serials)
            {
                hash.Add(serial);
            }

            return hash.ToHashCode();
        }
    }
}

/// <summary>
/// The shader-visible heaps. A submission takes one heap of each kind and another one whenever it fills up;
/// they come back once the GPU is done, so there are as many as the busiest moment needed.
/// </summary>
internal sealed class TableHeapPool(ID3D12Device device, DescriptorHeapType type, int capacity) : IDisposable
{
    private readonly Stack<TableHeap> _free = new();

    public TableHeap Rent() => _free.TryPop(out var heap) ? heap : new TableHeap(device, type, capacity);

    public void Return(TableHeap heap)
    {
        heap.Reset();
        _free.Push(heap);
    }

    public void Dispose()
    {
        while (_free.TryPop(out var heap))
        {
            heap.Dispose();
        }
    }
}
