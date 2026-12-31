using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>Measures how long the GPU works on a frame.</summary>
public sealed class GpuTimer : IDisposable
{
    /// <summary>More frames than can be on their way at a time.</summary>
    private const int Slots = 16;

    private readonly Gpu _gpu;
    private readonly Action<double> _measured;
    private readonly double _milliseconds;
    private readonly ID3D12QueryHeap _queries;
    private readonly ID3D12Resource _results;
    private int _slot;

    /// <summary>What <see cref="Sent"/> asks for, one for each slot.</summary>
    private readonly Action[] _reads;

    /// <param name="measured">Gets the milliseconds of each frame, a few frames later, on the thread that draws.</param>
    public GpuTimer(Gpu gpu, Action<double> measured)
    {
        _gpu = gpu;
        _measured = measured;
        _reads = [.. Enumerable.Range(0, Slots).Select(slot => (Action)(() => Read(slot)))];
        (_milliseconds, _queries, _results) = gpu.Guard("時間の測定の準備", () =>
        {
            gpu.Queue.GetTimestampFrequency(out var frequency).CheckError();
            var queries = gpu.Device.CreateQueryHeap<ID3D12QueryHeap>(new QueryHeapDescription(QueryHeapType.Timestamp, Slots * 2));
            return (1000.0 / frequency, queries, gpu.Device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(Slots * 2 * sizeof(ulong)), ResourceStates.CopyDest));
        });
    }

    internal void Start(CommandContext context) => context.List.EndQuery(_queries, QueryType.Timestamp, (uint)_slot * 2);

    internal void Stop(CommandContext context)
    {
        var first = (uint)_slot * 2;
        context.List.EndQuery(_queries, QueryType.Timestamp, first + 1);
        context.List.ResolveQueryData(_queries, QueryType.Timestamp, first, 2, _results, first * sizeof(ulong));
    }

    /// <summary>To be called when the commands were sent; those of a dropped recording do not count.</summary>
    internal void Sent()
    {
        var slot = _slot;
        _slot = (_slot + 1) % Slots;
        _gpu.Afterwards(_reads[slot]);
    }

    private void Read(int slot)
    {
        Span<ulong> times = stackalloc ulong[2];
        _results.GetData(times, slot * 2 * sizeof(ulong));
        _measured((times[1] - times[0]) * _milliseconds);
    }

    public void Dispose()
    {
        _gpu.Release(_queries);
        _gpu.Release(_results);
    }
}
