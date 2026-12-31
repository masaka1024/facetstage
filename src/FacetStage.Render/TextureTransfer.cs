using FacetStage.Formats;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>Moves pixels between byte arrays and textures, taking care of DX12's padded rows.</summary>
internal static class TextureTransfer
{
    /// <summary>Records the copy of the given levels, starting at level 0.</summary>
    public static void Write(ID3D12Device device, CommandContext context, GpuTexture texture, IReadOnlyList<DdsMip> levels)
    {
        var info = texture.Info;
        for (var level = 0; level < levels.Count; level++)
        {
            var layout = Layout(device, texture, level, 1, out var size)[0];
            var slice = context.Upload((int)size, 512);
            var target = slice.Bytes;

            // The layers of a volume stand one below the other, here as there.
            var (rows, rowBytes) = (info.Rows(texture.LevelHeight(level)) * texture.LevelDepth(level), info.RowBytes(texture.LevelWidth(level)));
            for (var y = 0; y < rows; y++)
            {
                var row = target.Slice(y * (int)layout.Footprint.RowPitch, rowBytes);
                levels[level].Data.AsSpan(y * levels[level].RowPitch, rowBytes).CopyTo(row);
                if (info.AlphaIsAlwaysOne)
                {
                    for (var x = 3; x < row.Length; x += 4)
                    {
                        row[x] = 255;
                    }
                }
            }

            context.Transition(texture, ResourceStates.CopyDest, level);
            layout.Offset = slice.Offset;
            context.List.CopyTextureRegion(new TextureCopyLocation(texture.Resource, (uint)level), 0, 0, 0, new TextureCopyLocation(slice.Resource, layout));
        }
    }

    /// <summary>Copies one level into a new buffer the CPU can read; the submission must have finished before <see cref="Unpack"/>.</summary>
    public static ID3D12Resource BeginRead(ID3D12Device device, CommandContext context, GpuTexture texture, int level)
    {
        // Depth and stencil are two planes, numbered like two levels.
        var layouts = Layout(device, texture, level, texture.Info.IsDepth ? 2 : 1, out var size);
        var buffer = device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(size), ResourceStates.CopyDest);
        try
        {
            context.Transition(texture, ResourceStates.CopySource, texture.Info.IsDepth ? -1 : level);
            for (var i = 0; i < layouts.Length; i++)
            {
                context.List.CopyTextureRegion(
                    new TextureCopyLocation(buffer, layouts[i]), 0, 0, 0, new TextureCopyLocation(texture.Resource, (uint)(level + i)));
            }

            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    public static unsafe byte[] Unpack(ID3D12Device device, ID3D12Resource buffer, GpuTexture texture, int level)
    {
        var info = texture.Info;
        var layouts = Layout(device, texture, level, info.IsDepth ? 2 : 1, out var size);
        void* pointer;
        buffer.Map(0, &pointer).CheckError();
        try
        {
            var source = new ReadOnlySpan<byte>(pointer, (int)size);
            var (rows, rowBytes) = (info.Rows(texture.LevelHeight(level)), info.RowBytes(texture.LevelWidth(level)));
            var result = new byte[rows * rowBytes];
            for (var y = 0; y < rows; y++)
            {
                source.Slice((int)layouts[0].Offset + y * (int)layouts[0].Footprint.RowPitch, rowBytes).CopyTo(result.AsSpan(y * rowBytes));
            }

            if (info.IsDepth)
            {
                CombineDepthStencil(result, source, layouts[1], texture);
            }

            return result;
        }
        finally
        {
            buffer.Unmap(0, new Vortice.Direct3D12.Range(0, 0));
        }
    }

    /// <summary>DX12 gives depth in the low 24 bits and stencil apart; D3D9 has depth in the high 24 bits and stencil below.</summary>
    private static void CombineDepthStencil(Span<byte> pixels, ReadOnlySpan<byte> source, PlacedSubresourceFootPrint stencil, GpuTexture texture)
    {
        for (var y = 0; y < texture.Height; y++)
        {
            for (var x = 0; x < texture.Width; x++)
            {
                var pixel = pixels.Slice((y * texture.Width + x) * 4, 4);
                var value = texture.Format == D3D9Format.D24S8
                    ? source[(int)stencil.Offset + y * (int)stencil.Footprint.RowPitch + x]
                    : (byte)0;
                (pixel[0], pixel[1], pixel[2], pixel[3]) = (value, pixel[0], pixel[1], pixel[2]);
            }
        }
    }

    public static PlacedSubresourceFootPrint[] Layout(ID3D12Device device, GpuTexture texture, int first, int count, out ulong size)
    {
        var layouts = new PlacedSubresourceFootPrint[count];
        device.GetCopyableFootprints(texture.Resource.Description, (uint)first, (uint)count, 0, layouts, new uint[count], new ulong[count], out size);
        if (size > (ulong)Array.MaxLength)
        {
            throw TooLarge(texture.Format, texture.LevelWidth(first), texture.LevelHeight(first));
        }

        return layouts;
    }

    public static GpuException TooLarge(D3D9Format format, int width, int height) =>
        new($"テクスチャ（{format}、{width}x{height}）は2GB以上あるため、一度に送ったり読み出したりできません。");
}
