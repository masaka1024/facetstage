using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>Writes BMP files with 32 bits, of the form that MMD writes: blue, green, red and opacity, the bottom row first.</summary>
public static class BmpWriter
{
    private const int HeadSize = 54, InfoSize = 40;

    /// <summary>72 dots per inch.</summary>
    private const int PerMeter = 2834;

    public static void Write(Stream stream, Image image)
    {
        PngWriter.Check(image);
        var head = new byte[HeadSize];
        var size = checked(HeadSize + image.Rgba.Length);
        "BM"u8.CopyTo(head);
        Number(2, size);
        Number(10, HeadSize);
        Number(14, InfoSize);
        Number(18, image.Width);
        Number(22, image.Height);
        BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(26), 1); // planes
        BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(28), 32);
        Number(38, PerMeter);
        Number(42, PerMeter);
        stream.Write(head);

        var row = new byte[image.Width * 4];
        for (var y = image.Height - 1; y >= 0; y--)
        {
            image.Rgba.AsSpan(y * row.Length, row.Length).CopyTo(row);
            for (var i = 0; i < row.Length; i += 4)
            {
                (row[i], row[i + 2]) = (row[i + 2], row[i]);
            }

            stream.Write(row);
        }

        void Number(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(at), value);
    }
}
