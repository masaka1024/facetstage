using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Against what d3dx9_43.dll made of the same small pictures.</summary>
public sealed class D3dxImageTests
{
    /// <summary>Red runs across, green down, blue is one corner that also shows at the opposite sides.</summary>
    [Fact]
    public void Stretch_IsThatOfD3dx()
    {
        var image = new Image(3, 3, [.. from y in Enumerable.Range(0, 3) from x in Enumerable.Range(0, 3)
            from value in new[] { x * 120, new[] { 10, 200, 90 }[y], (x, y) == (0, 0) ? 250 : 0, 255 } select (byte)value]);
        int[] red = [45, 75, 165, 195, 45, 75, 165, 195, 45, 75, 165, 195, 45, 75, 165, 195];
        int[] green = [32, 31, 32, 31, 129, 128, 129, 128, 159, 159, 159, 159, 81, 81, 81, 81];
        int[] blue = [157, 74, 0, 33, 74, 35, 0, 15, 0, 0, 0, 0, 33, 15, 0, 6];

        var stretched = D3dxImage.Stretch(image);

        Assert.Equal((4, 4), (stretched.Width, stretched.Height));
        for (var i = 0; i < 16; i++)
        {
            Assert.InRange(stretched.Rgba[i * 4] - red[i], -1, 1);
            Assert.InRange(stretched.Rgba[(i * 4) + 1] - green[i], -1, 1);
            Assert.InRange(stretched.Rgba[(i * 4) + 2] - blue[i], -1, 1);
            Assert.Equal(255, stretched.Rgba[(i * 4) + 3]);
        }
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(5, 8)]
    [InlineData(4, 2)]
    public void StretchedPixel_IsThatOfTheWholePicture(int width, int height)
    {
        var image = new Image(width, height, [.. Enumerable.Range(0, width * height * 4).Select(i => (byte)(i * 37))]);
        var whole = D3dxImage.Stretch(image);
        for (var i = 0; i < whole.Width * whole.Height; i++)
        {
            Assert.Equal(whole.Rgba[(i * 4)..((i * 4) + 4)], D3dxImage.StretchedPixel(image, i % whole.Width, i / whole.Width));
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(64, 128)]
    public void Stretch_LeavesPowersOfTwoAlone(int width, int height)
    {
        var image = new Image(width, height, new byte[width * height * 4]);
        Assert.Same(image, D3dxImage.Stretch(image));
    }

    [Fact]
    public void Levels_RoundHalvesUp()
    {
        var levels = D3dxImage.Levels(new Image(2, 2, [0, 1, 255, 255, 1, 2, 255, 255, 0, 2, 254, 255, 1, 1, 255, 255])).ToArray();
        Assert.Equal(2, levels.Length);
        Assert.Equal<byte>([1, 2, 255, 255], levels[1].Rgba);
    }

    [Fact]
    public void Levels_GoDownToOnePixel()
    {
        var levels = D3dxImage.Levels(new Image(8, 2, [.. Enumerable.Range(0, 8 * 2 * 4).Select(i => (byte)(i / 4 % 8 * 10))])).ToArray();
        Assert.Equal([(8, 2), (4, 1), (2, 1), (1, 1)], levels.Select(level => (level.Width, level.Height)));
        Assert.Equal([5, 25, 45, 65], levels[1].Rgba.Where((_, i) => i % 4 == 0).Select(value => (int)value));
        Assert.Equal([15, 55], levels[2].Rgba.Where((_, i) => i % 4 == 0).Select(value => (int)value));
        Assert.Equal(35, levels[3].Rgba[0]);
    }
}
