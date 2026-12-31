using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DXGI;

namespace FacetStage.Tests;

/// <summary>
/// What Windows itself makes of compressed blocks: its software renderer WARP, with DX12 calls that share nothing with the
/// code under test but the compiler for the shader.
/// </summary>
internal static unsafe class WarpDecoder
{
    private const string Source = """
        Texture2D<float4> Blocks : register(t0);
        RWByteAddressBuffer Result : register(u0);

        [numthreads(1, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint width, height;
            Blocks.GetDimensions(width, height);
            Result.Store4((id.y * width + id.x) * 16, asuint(Blocks.Load(int3(id.xy, 0))));
        }
        """;

    /// <summary>All pixels of a picture whose sides are multiples of four.</summary>
    public static Vector4[] Decode(Format format, int width, int height, byte[] blocks)
    {
        var blockBytes = blocks.Length / (width / 4 * height / 4);
        using var factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
        using var adapter = factory.EnumWarpAdapter<IDXGIAdapter1>();
        D3D12.D3D12CreateDevice(adapter, FeatureLevel.Level_11_0, out ID3D12Device? created).CheckError();
        using var device = created!;
        using var queue = device.CreateCommandQueue(CommandListType.Direct);
        using var allocator = device.CreateCommandAllocator(CommandListType.Direct);
        using var list = device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, allocator);

        // The rows of blocks start at multiples of 256 bytes.
        var (rowBytes, rows) = (width / 4 * blockBytes, height / 4);
        var pitch = (rowBytes + 255) / 256 * 256;
        using var upload = device.CreateCommittedResource(HeapType.Upload, ResourceDescription.Buffer((ulong)(pitch * rows)), ResourceStates.GenericRead);
        void* memory;
        upload.Map(0, &memory).CheckError();
        for (var y = 0; y < rows; y++)
        {
            blocks.AsSpan(y * rowBytes, rowBytes).CopyTo(new Span<byte>((byte*)memory + (y * pitch), rowBytes));
        }

        upload.Unmap(0);
        using var texture = device.CreateCommittedResource(
            HeapType.Default, ResourceDescription.Texture2D(format, (uint)width, (uint)height, 1, 1), ResourceStates.CopyDest);
        var footprint = new PlacedSubresourceFootPrint { Footprint = new SubresourceFootPrint(format, (uint)width, (uint)height, 1, (uint)pitch) };
        list.CopyTextureRegion(new TextureCopyLocation(texture, 0), 0, 0, 0, new TextureCopyLocation(upload, footprint));
        list.ResourceBarrierTransition(texture, ResourceStates.CopyDest, ResourceStates.NonPixelShaderResource);

        var size = (ulong)(width * height * 16);
        using var result = device.CreateCommittedResource(
            HeapType.Default, ResourceDescription.Buffer(size, ResourceFlags.AllowUnorderedAccess), ResourceStates.Common);
        using var readback = device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(size), ResourceStates.CopyDest);
        using var heap = device.CreateDescriptorHeap(new DescriptorHeapDescription(
            DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView, 1, DescriptorHeapFlags.ShaderVisible));
        device.CreateShaderResourceView(texture, null, heap.GetCPUDescriptorHandleForHeapStart());

        var code = ShaderCompiler.CompileOwn(Source, "main", "cs_5_0");
        var layout = new RootSignatureDescription(RootSignatureFlags.None, [
            new RootParameter(new RootDescriptorTable(new DescriptorRange(DescriptorRangeType.ShaderResourceView, 1, 0)), ShaderVisibility.All),
            new RootParameter(RootParameterType.UnorderedAccessView, new RootDescriptor(0, 0), ShaderVisibility.All),
        ]);
        using var signature = device.CreateRootSignature(in layout, RootSignatureVersion.Version1);
        using var pipeline = device.CreateComputePipelineState(new ComputePipelineStateDescription { RootSignature = signature, ComputeShader = code });
        list.SetPipelineState(pipeline);
        list.SetComputeRootSignature(signature);
        list.SetDescriptorHeaps(heap);
        list.SetComputeRootDescriptorTable(0, heap.GetGPUDescriptorHandleForHeapStart());
        list.SetComputeRootUnorderedAccessView(1, result.GPUVirtualAddress);
        list.Dispatch((uint)width, (uint)height, 1);
        list.ResourceBarrierTransition(result, ResourceStates.UnorderedAccess, ResourceStates.CopySource);
        list.CopyResource(readback, result);
        list.Close();
        queue.ExecuteCommandList(list);
        using var fence = device.CreateFence();
        queue.Signal(fence, 1).CheckError();
        using (var done = new AutoResetEvent(false))
        {
            fence.SetEventOnCompletion(1, done).CheckError();
            Assert.True(done.WaitOne(TimeSpan.FromSeconds(30)), "WARP does not answer");
        }

        readback.Map(0, &memory).CheckError();
        var pixels = new ReadOnlySpan<Vector4>(memory, width * height).ToArray();
        readback.Unmap(0);
        return pixels;
    }
}

/// <summary>The picture codecs of Windows (WIC), which also read the header of the file themselves.</summary>
internal static unsafe class WicDecoder
{
    private const int Read = unchecked((int)0x80000000);

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid kind, nint outer, int context, in Guid type, out nint instance);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, int model);

    /// <summary>The first picture of a file as straight 8-bit RGBA, whatever the file has.</summary>
    /// <param name="isPremultiplied">Leave the colours as stored in a file that holds them multiplied by alpha.</param>
    public static Image Load(string file, bool isPremultiplied = false)
    {
        _ = CoInitializeEx(0, 0); // fails when it is initialised already
        nint factory = 0, decoder = 0, frame = 0, converter = 0;
        try
        {
            // CLSID_WICImagingFactory, IID_IWICImagingFactory
            Check(CoCreateInstance(new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a"), 0, 1, new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), out factory));
            fixed (char* name = file)
            {
                Check(((delegate* unmanaged<nint, char*, Guid*, int, int, nint*, int>)Method(factory, 3))(factory, name, null, Read, 0, &decoder));
            }

            Check(((delegate* unmanaged<nint, int, nint*, int>)Method(decoder, 13))(decoder, 0, &frame));
            Check(((delegate* unmanaged<nint, nint*, int>)Method(factory, 10))(factory, &converter));

            // GUID_WICPixelFormat32bppRGBA or ...PRGBA
            var format = new Guid(isPremultiplied ? "3cc4a650-a527-4d37-a916-3142c7ebedba" : "f5c7ad2d-6a8d-43dd-a7a8-a29935261ae9");
            Check(((delegate* unmanaged<nint, nint, Guid*, int, nint, double, int, int>)Method(converter, 8))(converter, frame, &format, 0, 0, 0, 0));
            int width, height;
            Check(((delegate* unmanaged<nint, int*, int*, int>)Method(converter, 3))(converter, &width, &height));
            var pixels = new byte[width * height * 4];
            fixed (byte* start = pixels)
            {
                Check(((delegate* unmanaged<nint, void*, int, int, byte*, int>)Method(converter, 7))(converter, null, width * 4, pixels.Length, start));
            }

            return new Image(width, height, pixels);
        }
        finally
        {
            foreach (var item in (ReadOnlySpan<nint>)[converter, frame, decoder, factory])
            {
                if (item != 0)
                {
                    Marshal.Release(item);
                }
            }
        }
    }

    private static nint Method(nint item, int index) => (*(nint**)item)[index];

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);
}
