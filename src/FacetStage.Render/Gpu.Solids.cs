using FacetStage.Formats;
using FacetStage.Fx;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>Textures that are more than one picture: the six sides of a cube, and volumes. Only read by shaders, never drawn to by effects.</summary>
public sealed partial class Gpu
{
    /// <summary>The largest side of a volume that DX12 allows.</summary>
    private const int MaxVolumeSide = 2048;

    private View NoCube { get; }

    private View NoVolume { get; }

    /// <summary>What a shader reads where there is no texture of the kind it wants.</summary>
    internal View NoTextureOf(TextureKind kind) => kind switch { TextureKind.Cube => NoCube, TextureKind.Volume => NoVolume, _ => NoTexture };

    /// <summary>
    /// Uploads a file that was read as a cube or a volume; <see cref="Upload(DdsData, bool, bool)"/> says what happens to its levels and blocks.
    /// </summary>
    public GpuTexture UploadSolid(DdsData data, bool mips = true, bool divide = false) => data.Shape switch
    {
        DdsShape.Cube => UploadCube(data, mips, divide),
        DdsShape.Volume => UploadVolume(data, mips, divide),
        _ => throw new ArgumentException("A picture.", nameof(data)),
    };

    /// <summary>A view of nothing: all components read as 0.</summary>
    private View Missing(ShaderResourceViewDimension kind)
    {
        var view = AllocateView(DescriptorHeapType.ConstantBufferViewShaderResourceViewUnorderedAccessView);
        var description = new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.R8G8B8A8_UNorm,
            ViewDimension = kind,
            Shader4ComponentMapping = ShaderComponentMapping.Default,
        };
        if (kind == ShaderResourceViewDimension.TextureCube)
        {
            description.TextureCube = new TextureCubeShaderResourceView { MipLevels = 1 };
        }
        else
        {
            description.Texture3D = new Texture3DShaderResourceView { MipLevels = 1 };
        }

        Device.CreateShaderResourceView(null, description, view.Handle);
        return view;
    }

    /// <summary>Each side becomes a picture as any other and is copied.</summary>
    private GpuTexture UploadCube(DdsData data, bool mips, bool divide)
    {
        var levels = data.Mips.Length / GpuTexture.Sides;
        GpuTexture? cube = null;
        try
        {
            for (var side = 0; side < GpuTexture.Sides; side++)
            {
                using var picture = Upload(new DdsData(data.Width, data.Height, data.Format, data.Mips[(side * levels)..((side + 1) * levels)]), mips, divide);
                var target = cube ??= CreateTexture(picture.Info, data.Width, data.Height, picture.Levels, 1, ResourceFlags.None, TextureKind.Cube);
                var first = side * picture.Levels;
                Execute(context =>
                {
                    for (var level = 0; level < picture.Levels; level++)
                    {
                        CopyLevel(context, picture, level, target, first + level, 0);
                    }
                });
            }

            return cube!;
        }
        catch
        {
            cube?.Dispose();
            throw;
        }
    }

    private GpuTexture UploadVolume(DdsData data, bool mips, bool divide)
    {
        var info = FormatTable.Get(data.Format);
        divide &= info.Format is D3D9Format.DXT2 or D3D9Format.DXT4;
        var isIncomplete = mips && data.Mips.Length < FullLevels(Math.Max(data.Width, data.Depth), data.Height);
        var isUnpacked = info.IsCompressed && (divide || isIncomplete || !FitsBlocks(info, data.Width, data.Height));
        var target = isUnpacked ? BlockUnpacker.Target(info) : info;
        CheckSize(target, data.Width, data.Height);
        var texture = CreateTexture(
            target, data.Width, data.Height, isIncomplete ? 0 : data.Mips.Length, 1, target.IsCompressed ? ResourceFlags.None : ResourceFlags.AllowRenderTarget, TextureKind.Volume, data.Depth);
        try
        {
            if (!isUnpacked)
            {
                Execute(context => TextureTransfer.Write(Device, context, texture, data.Mips));
            }

            for (var level = 0; isUnpacked && level < data.Mips.Length; level++)
            {
                var whole = data.Mips[level];
                var size = whole.Data.Length / texture.LevelDepth(level);
                for (var layer = 0; layer < texture.LevelDepth(level); layer++)
                {
                    var one = whole with { Data = whole.Data[(layer * size)..((layer + 1) * size)] };
                    using var picture = UploadUnpacked(info, new DdsData(one.Width, one.Height, data.Format, [one]), false, divide);
                    var (to, z) = (level, layer);
                    Execute(context => CopyLevel(context, picture, 0, texture, to, z));
                }
            }

            Execute(context => context.GenerateMips(texture, data.Mips.Length - 1));
            return texture;
        }
        catch
        {
            texture.Dispose();
            throw;
        }
    }

    /// <param name="part">Of the target: the level, for a cube counted through all sides.</param>
    private static void CopyLevel(CommandContext context, GpuTexture picture, int level, GpuTexture target, int part, int layer)
    {
        context.Transition(picture, ResourceStates.CopySource, level);
        context.Transition(target, ResourceStates.CopyDest, part);
        context.List.CopyTextureRegion(new TextureCopyLocation(target.Resource, (uint)part), 0, 0, (uint)layer, new TextureCopyLocation(picture.Resource, (uint)level));
    }
}
