using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DXGI;

namespace FacetStage.Render;

/// <summary>A graphics card as Windows lists it. Tests have lists of their own.</summary>
/// <param name="Id">Its LUID.</param>
/// <param name="Open">Gives the device, or the code of the refusal. Only while the list stands at this one.</param>
internal sealed record GpuAdapter(long Id, string Name, Func<(ID3D12Device? Device, IDXGIAdapter3? Adapter, int Code)> Open);

/// <param name="PassedOver">See <see cref="Gpu.PassedOver"/>.</param>
internal sealed record OpenedCard(ID3D12Device Device, IDXGIAdapter3 Adapter, long Id, string Name, PassedOverCard? PassedOver);

/// <summary>The card that was in use when the device was lost.</summary>
/// <param name="PassedOver">See <see cref="Gpu.PassedOver"/>.</param>
internal sealed record LostCard(long Id, string Name, PassedOverCard? PassedOver);

/// <summary>Finds the adapter and creates the device.</summary>
internal static class GpuDevice
{
    /// <summary>DXGI_ERROR_UNSUPPORTED means the adapter is too old. Anything else is a fault worth telling.</summary>
    private const int Unsupported = unchecked((int)0x887A0004);

    /// <summary>The first of the list that works.</summary>
    /// <param name="adapters">The best first.</param>
    /// <param name="lost">Null when there was none before.</param>
    /// <param name="mayBeAnother">Off, only the lost one is taken, however well the others would work.</param>
    public static OpenedCard Create(bool debug, Func<IEnumerable<GpuAdapter>> adapters, LostCard? lost = null, bool mayBeAnother = true)
    {
        if (debug)
        {
            EnableDebugLayer();
        }

        var fault = 0;
        OpenedCard? opened = null;
        PassedOverCard? refused = null;
        foreach (var entry in adapters())
        {
            // Windows can give a card another LUID when its driver has changed. Another one of the same make is as fast.
            var isLost = lost is not null && (entry.Id == lost.Id || entry.Name == lost.Name);
            if (opened is not null)
            {
                if (isLost)
                {
                    // It comes behind the one that was taken, so nothing is worse than before.
                    return opened;
                }

                continue;
            }

            if (lost is not null && !mayBeAnother && !isLost)
            {
                continue;
            }

            var (device, adapter, code) = entry.Open();
            if (device is not null)
            {
                opened = new OpenedCard(device, adapter!, entry.Id, entry.Name, refused ?? (isLost ? lost!.PassedOver : null));
                if (lost is null || isLost || refused is not null)
                {
                    return opened;
                }
            }
            else
            {
                fault = fault == 0 && code != Unsupported ? code : fault;

                // One that never could do it is no loss; the lost one could.
                refused ??= code != Unsupported || isLost ? new PassedOverCard(entry.Name, code) : null;
            }
        }

        if (opened is not null)
        {
            // The lost one is not there any more. What was missing before it was lost can be just the one that works now.
            var missing = lost!.PassedOver ?? new PassedOverCard(lost.Name, 0);
            return missing.Name == opened.Name ? opened : opened with { PassedOver = missing };
        }

        throw fault != 0
            ? new GpuException($"DirectX 12のデバイスを作れません（0x{fault:X8}）。")
            : new GpuException("DirectX 12（機能レベル11_0以上）に対応したGPUが見つかりません。") { Problem = GpuProblem.NoAdapter };
    }

    /// <summary>The fastest first, without software renderers.</summary>
    public static IEnumerable<GpuAdapter> Hardware()
    {
        using var factory = CreateFactory();
        for (uint i = 0; factory.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out IDXGIAdapter1? adapter).Success && adapter is not null; i++)
        {
            using (adapter)
            {
                if ((adapter.Description1.Flags & AdapterFlags.Software) == 0)
                {
                    yield return Of(adapter);
                }
            }
        }
    }

    /// <summary>Windows' software renderer, and nothing else.</summary>
    public static IEnumerable<GpuAdapter> Warp()
    {
        using var factory = CreateFactory();
        using var adapter = factory.EnumWarpAdapter<IDXGIAdapter1>();
        yield return Of(adapter);
    }

    private static GpuAdapter Of(IDXGIAdapter1 adapter)
    {
        var description = adapter.Description1;
        return new GpuAdapter(((long)description.Luid.HighPart << 32) | description.Luid.LowPart, description.Description, () =>
        {
            var result = D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_11_0, out ID3D12Device? device);
            return result.Success && device is not null ? (device, adapter.QueryInterface<IDXGIAdapter3>(), 0) : (null, null, result.Code);
        });
    }

    private static IDXGIFactory6 CreateFactory()
    {
        try
        {
            return DXGI.CreateDXGIFactory2<IDXGIFactory6>(false);
        }
        catch (SharpGenException error)
        {
            throw new GpuException("DirectXの準備に失敗しました。Windows 10以降が必要です。", error);
        }
    }

    private static void EnableDebugLayer()
    {
        if (D3D12.D3D12GetDebugInterface(out ID3D12Debug? layer).Failure || layer is null)
        {
            throw new GpuException(
                "DirectX 12のデバッグレイヤーがありません。Windowsの「設定」→「システム」→「オプション機能」で「グラフィックス ツール」を追加してください。")
            {
                Problem = GpuProblem.NoDebugLayer,
            };
        }

        using (layer)
        {
            layer.EnableDebugLayer();
        }
    }
}
