using FacetStage.Formats;

namespace FacetStage.Tests;

public sealed class PngTests : IDisposable
{
    private readonly TempFolder _folder = new("画像");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void WrittenPng_LoadsBackUnchanged()
    {
        var rgba = new byte[5 * 3 * 4];
        new Random(1).NextBytes(rgba);
        var path = Path.Combine(_folder.Path, "画像.png");

        PngWriter.Save(path, new Image(5, 3, rgba));
        var loaded = ImageLoader.Load(path);

        Assert.Equal((5, 3), (loaded.Width, loaded.Height));
        Assert.Equal(rgba, loaded.Rgba);
    }

    [Fact]
    public void WrittenPng_EndsWithValidIendChunk()
    {
        var path = Path.Combine(_folder.Path, "end.png");

        PngWriter.Save(path, TestImages.Solid(2, 2, 1, 2, 3));

        byte[] iend = [0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82];
        Assert.Equal(iend, File.ReadAllBytes(path)[^12..]);
    }

    [Fact]
    public void Save_RejectsPixelDataOfWrongLength()
    {
        var path = Path.Combine(_folder.Path, "bad.png");

        Assert.Throws<ArgumentException>(() => PngWriter.Save(path, new Image(2, 2, new byte[15])));
    }
}
