using FacetStage.Render;
using Vortice.DXGI;

namespace FacetStage.Tests;

public class FormatTableTests
{
    [Theory]
    [InlineData("A8R8G8B8", Format.B8G8R8A8_UNorm)]
    [InlineData("X8R8G8B8", Format.B8G8R8A8_UNorm)]
    [InlineData("A8B8G8R8", Format.R8G8B8A8_UNorm)]
    [InlineData("A16B16G16R16F", Format.R16G16B16A16_Float)]
    [InlineData("R16F", Format.R16_Float)]
    [InlineData("R32F", Format.R32_Float)]
    [InlineData("G16R16F", Format.R16G16_Float)]
    [InlineData("G16R16", Format.R16G16_UNorm)]
    [InlineData("A16B16G16R16", Format.R16G16B16A16_UNorm)]
    [InlineData("G32R32F", Format.R32G32_Float)]
    [InlineData("L8", Format.R8_UNorm)]
    [InlineData("A8L8", Format.R8G8_UNorm)]
    [InlineData("A8", Format.A8_UNorm)]
    [InlineData("A2B10G10R10", Format.R10G10B10A2_UNorm)]
    [InlineData("A32B32G32R32F", Format.R32G32B32A32_Float)]
    [InlineData("DXT1", Format.BC1_UNorm)]
    [InlineData("DXT2", Format.BC2_UNorm)]
    [InlineData("DXT3", Format.BC2_UNorm)]
    [InlineData("DXT4", Format.BC3_UNorm)]
    [InlineData("DXT5", Format.BC3_UNorm)]
    [InlineData("D24S8", Format.D24_UNorm_S8_UInt)]
    [InlineData("D24X8", Format.D24_UNorm_S8_UInt)]
    public void Formats_FollowTheTable(string name, Format expected)
    {
        Assert.Equal(expected, FormatTable.Get(name).View);
        Assert.Equal(expected, FormatTable.Get("D3DFMT_" + name).View);
        Assert.Equal(expected, FormatTable.Get("fmt_" + name.ToLowerInvariant()).View);
    }

    [Theory]
    [InlineData("Q16W16V16U16")]
    [InlineData("D3DFMT_YUY2")]
    [InlineData("3")]
    [InlineData("")]
    public void UnknownFormat_NamesIt(string name)
    {
        var error = Assert.Throws<GpuException>(() => FormatTable.Get(name));
        Assert.Contains($"「{name}」", error.Message);
    }
}
