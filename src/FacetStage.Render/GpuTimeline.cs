using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// The command queue with its fence: numbers every submission, waits for them, and runs clean-up work once the
/// GPU is past the submission that could still need the object.
/// </summary>
internal sealed class GpuTimeline : IDisposable
{
    /// <summary>More submissions than this do not queue up; the CPU waits, which also bounds the memory in use.</summary>
    private const int MaxInFlight = 8;

    private readonly ID3D12Device _device;
    private readonly ID3D12CommandQueue _queue;
    private readonly ID3D12Fence _fence;
    private readonly AutoResetEvent _event = new(false);
    private readonly Queue<(ulong Value, Action Action)> _afterwards = new();
    private readonly List<Action> _duringRecording = [];
    private ulong _last;
    private int _recordings;

    public GpuTimeline(ID3D12Device device)
    {
        _device = device;
        _queue = device.CreateCommandQueue(CommandListType.Direct);
        try
        {
            _fence = device.CreateFence();
        }
        catch
        {
            _queue.Dispose();
            throw;
        }
    }

    public ID3D12CommandQueue Queue => _queue;

    /// <summary>The number of the last submission, for <see cref="Wait"/>.</summary>
    public ulong Last => _last;

    public void BeginRecording() => _recordings++;

    /// <summary>Call after the list was executed or dropped. What was let go meanwhile now gets its number.</summary>
    public void EndRecording()
    {
        if (--_recordings == 0)
        {
            foreach (var action in _duringRecording)
            {
                _afterwards.Enqueue((_last, action));
            }

            _duringRecording.Clear();
        }

        Collect();
    }

    /// <summary>Runs the action when the GPU has finished everything submitted or being recorded now.</summary>
    public void Afterwards(Action action)
    {
        // A list being recorded has no number yet but may use the object.
        if (_recordings > 0)
        {
            _duringRecording.Add(action);
        }
        else
        {
            _afterwards.Enqueue((_last, action));
            Collect();
        }
    }

    /// <summary>Runs the action when the GPU has finished what was executed so far, not counting lists still being recorded.</summary>
    public void AfterExecuted(Action action) => _afterwards.Enqueue((_last, action));

    public void Execute(ID3D12CommandList list)
    {
        _queue.ExecuteCommandList(list);
        _queue.Signal(_fence, _last + 1).CheckError();
        _last++;
        if (_last > MaxInFlight)
        {
            Wait(_last - MaxInFlight);
        }
    }

    /// <summary>Also waits for what others have put into the queue, as showing a picture does.</summary>
    public void Flush()
    {
        _queue.Signal(_fence, _last + 1).CheckError();
        _last++;
        WaitIdle();
    }

    public void WaitIdle()
    {
        Wait(_last);
        Collect();
    }

    /// <summary>Runs all that is left. Only when the GPU is idle or the device is lost: nothing is in use then.</summary>
    public void RunAll()
    {
        while (_afterwards.TryDequeue(out var next))
        {
            next.Action();
        }
    }

    public void Dispose()
    {
        _fence.Dispose();
        _queue.Dispose();
        _event.Dispose();
    }

    /// <summary>Until the GPU has finished the submission with this number. Throws when the device is lost, also when it was before.</summary>
    public void Wait(ulong value)
    {
        while (_fence.CompletedValue < value)
        {
            _fence.SetEventOnCompletion(value, _event).CheckError();
            _event.WaitOne(1000);
            _device.DeviceRemovedReason.CheckError();
        }

        // A lost device completes every fence at once, with the largest value.
        if (_fence.CompletedValue == ulong.MaxValue)
        {
            _device.DeviceRemovedReason.CheckError();
        }
    }

    private void Collect()
    {
        while (_afterwards.TryPeek(out var next) && next.Value <= _fence.CompletedValue)
        {
            _afterwards.Dequeue();
            next.Action();
        }
    }
}
