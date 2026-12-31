using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;

namespace FacetStage.Render;

/// <summary>Collects what the DX12 debug layer has to say about one device.</summary>
internal sealed class DebugMessages : IDisposable
{
    /// <summary>
    /// Warnings about things that are fine in D3D9 and well defined in DX12: clearing to another colour
    /// than the one announced at creation (only slower), a pixel shader that writes to a target or a depth buffer
    /// that is not set, and a multisample mask of 0, which draws nothing.
    /// </summary>
    private static readonly MessageId[] Harmless =
    [
        MessageId.ClearRenderTargetViewMismatchingClearValue,
        MessageId.ClearDepthStencilViewMismatchingClearValue,
        MessageId.CreateGraphicsPipelineStateRenderTargetViewNotSet,
        MessageId.CreateGraphicsPipelineStateDepthStencilViewNotSet,
        MessageId.GraphicsPipelineStateDescriptionZeroSampleMask,
    ];

    private readonly List<string> _errors = [];
    private ID3D12InfoQueue? _queue;

    public DebugMessages(ID3D12Device? debugDevice)
    {
        if (debugDevice is null)
        {
            return;
        }

        _queue = debugDevice.QueryInterface<ID3D12InfoQueue>();
        _queue.MuteDebugOutput = true;
        _queue.MessageCountLimit = ulong.MaxValue;
        _queue.PushEmptyStorageFilter();
        _queue.AddStorageFilterEntries(new InfoQueueFilter
        {
            AllowList = new InfoQueueFilterDescription(),
            DenyList = new InfoQueueFilterDescription
            {
                Severities = [MessageSeverity.Info, MessageSeverity.Message],
                Ids = Harmless,
            },
        });
        _queue.ClearStoredMessages();
    }

    public bool Active => _queue is not null;

    /// <summary>Everything reported so far; still readable after the device is gone.</summary>
    public IReadOnlyList<string> Errors
    {
        get
        {
            Drain();
            return _errors.ToArray();
        }
    }

    /// <summary>
    /// Adds the objects that still exist. Call it when everything but the device has been released. The device
    /// itself is always on that list, and so is a line with the totals.
    /// </summary>
    public void ReportLiveObjects(ID3D12Device device)
    {
        if (_queue is null)
        {
            return;
        }

        Drain();
        using var debugDevice = device.QueryInterface<ID3D12DebugDevice>();
        debugDevice.ReportLiveDeviceObjects(ReportLiveDeviceObjectFlags.Detail | ReportLiveDeviceObjectFlags.IgnoreInternal);
        Drain();
    }

    public void Dispose()
    {
        if (_queue is not null)
        {
            Drain();
            _queue.PopStorageFilter();
            _queue.Dispose();
            _queue = null;
        }
    }

    private void Drain()
    {
        if (_queue is null)
        {
            return;
        }

        var count = _queue.NumStoredMessages;
        for (ulong i = 0; i < count; i++)
        {
            var message = _queue.GetMessage(i);
            if (message.Id is not (MessageId.LiveDevice or MessageId.LiveObjectSummary))
            {
                _errors.Add($"{message.Severity} {message.Id}: {message.Description.TrimEnd('\0', '\n', ' ')}");
            }
        }

        _queue.ClearStoredMessages();
    }
}
