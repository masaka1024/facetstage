using FacetStage.Compare;
using static FacetStage.Tests.TestImages;

namespace FacetStage.Tests;

public class ImageCompareTests
{
    private const int Size = 128;

    [Fact]
    public void SameImage_IsZero()
    {
        var image = Solid(Size, Size, 10, 20, 30).Fill(40, 0, 1, Size, 200, 100, 0);

        var result = ImageCompare.Compare(image, image, image.FullMask());

        Assert.Equal(0, result.MaskedMean);
        Assert.Equal(0, result.WorstBlock);
        Assert.Equal(Size * Size, result.MaskPixels);
    }

    [Fact]
    public void LineShiftedOnePixel_PassesBlock()
    {
        var white = Solid(Size, Size, 255, 255, 255);
        var reference = white.Fill(40, 0, 1, Size, 0, 0, 0);
        var actual = white.Fill(41, 0, 1, Size, 0, 0, 0);

        var result = ImageCompare.Compare(reference, actual, white.FullMask());

        Assert.True(result.WorstBlock < 1, $"WorstBlock = {result.WorstBlock}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingLine_IsDetected(bool lineOnlyInActual)
    {
        var white = Solid(Size, Size, 255, 255, 255);
        var line = white.Fill(40, 0, 1, Size, 0, 0, 0);
        var (reference, actual) = lineOnlyInActual ? (white, line) : (line, white);

        var result = ImageCompare.Compare(reference, actual, white.FullMask());

        Assert.True(result.WorstBlock > 12, $"WorstBlock = {result.WorstBlock}");
    }

    [Fact]
    public void SmallBrokenArea_IsNotHiddenByBackground()
    {
        var reference = Solid(1280, 720, 0, 0, 0);
        var actual = reference.Fill(640, 320, 32, 32, 255, 0, 0);

        var result = ImageCompare.Compare(reference, actual, reference.FullMask());

        Assert.True(result.WorstBlock > 50, $"WorstBlock = {result.WorstBlock}");
        Assert.Equal((640, 320), (result.WorstX, result.WorstY));
    }

    [Fact]
    public void BrokenAreaAcrossBlockBorder_IsDetected()
    {
        var reference = Solid(1280, 720, 0, 0, 0);
        var aligned = reference.Fill(640, 320, 32, 32, 255, 0, 0);
        var shifted = reference.Fill(644, 324, 32, 32, 255, 0, 0);
        var mask = reference.FullMask();

        var expected = ImageCompare.Compare(reference, aligned, mask).WorstBlock;
        var result = ImageCompare.Compare(reference, shifted, mask);

        Assert.Equal(expected, result.WorstBlock, 1.0);
    }

    [Fact]
    public void MaskedMean_AveragesRgbOverMaskOnly()
    {
        var reference = Solid(Size, Size, 0, 0, 0);
        var actual = reference.Fill(0, 0, Size, 1, 30, 60, 90).Fill(0, 1, Size, 1, 255, 255, 255);
        var mask = new bool[Size * Size];
        Array.Fill(mask, true, 0, Size);

        var result = ImageCompare.Compare(reference, actual, mask);

        Assert.Equal(60, result.MaskedMean, 9);
        Assert.Equal(Size, result.MaskPixels);
    }

    [Fact]
    public void WorstBlock_IsSeenOutsideMask()
    {
        var reference = Solid(Size, Size, 0, 0, 0);
        var actual = reference.Fill(64, 96, 32, 32, 255, 255, 255);
        var mask = new bool[Size * Size];
        mask[0] = true;

        var result = ImageCompare.Compare(reference, actual, mask);

        Assert.Equal(0, result.MaskedMean);
        Assert.Equal(255, result.WorstBlock, 9);
    }

    [Fact]
    public void PartialEdgeBlock_AveragesOnlyItsOwnPixels()
    {
        // Windows start every 8 px; the one at 32 is cut off to 12x12 by the edge.
        var reference = Solid(44, 44, 0, 0, 0);
        var actual = reference.Fill(32, 32, 12, 12, 255, 255, 255);

        var result = ImageCompare.Compare(reference, actual, reference.FullMask());

        Assert.Equal(255, result.WorstBlock, 9);
        Assert.Equal((32, 32), (result.WorstX, result.WorstY));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 3)]
    [InlineData(17, 33)]
    public void SmallOrUnevenImage_CoversEveryPixel(int width, int height)
    {
        var reference = Solid(width, height, 0, 0, 0);
        var actual = reference.Fill(width - 1, height - 1, 1, 1, 255, 255, 255);

        var result = ImageCompare.Compare(reference, actual, reference.FullMask());

        Assert.True(result.WorstBlock > 0, $"WorstBlock = {result.WorstBlock}");
    }

    [Fact]
    public void MaskFromPair_NeedsMoreThanEightInSomeChannel()
    {
        var without = Solid(4, 1, 100, 100, 100);
        var with = without
            .Fill(1, 0, 1, 1, 108, 92, 108)
            .Fill(2, 0, 1, 1, 100, 100, 109)
            .Fill(3, 0, 1, 1, 91, 100, 100);

        var mask = ImageCompare.MaskFromPair(with, without);

        Assert.Equal([false, false, true, true], mask);
    }

    [Fact]
    public void Compare_RejectsDifferentSizes()
    {
        var reference = Solid(4, 4, 0, 0, 0);

        Assert.Throws<ArgumentException>(() => ImageCompare.Compare(reference, Solid(4, 5, 0, 0, 0), reference.FullMask()));
        Assert.Throws<ArgumentException>(() => ImageCompare.Compare(reference, reference, new bool[15]));
        Assert.Throws<ArgumentException>(() => ImageCompare.MaskFromPair(reference, Solid(5, 4, 0, 0, 0)));
    }
}
