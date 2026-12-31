using System.Text;

namespace FacetStage.Motions;

internal static class Gif
{
    /// <summary>An animation of up to four plain pictures (8x8) that repeats for ever.</summary>
    /// <param name="delay">Hundredths of a second for each picture.</param>
    public static byte[] Write(int delay, int[] colors)
    {
        const int size = 8, codeSize = 2, clear = 1 << codeSize, end = clear + 1, bits = codeSize + 1;
        var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.ASCII);
        w.Write("GIF89a"u8);
        w.Write((ushort)size);
        w.Write((ushort)size);
        w.Write([0x91, 0, 0]);    // a palette of four colours
        for (var i = 0; i < 4; i++)
        {
            var color = i < colors.Length ? colors[i] : 0;
            w.Write([(byte)(color >> 16), (byte)(color >> 8), (byte)color]);
        }

        w.Write([0x21, 0xFF, 11]);
        w.Write("NETSCAPE2.0"u8);
        w.Write([3, 1, 0, 0, 0]);
        for (var i = 0; i < colors.Length; i++)
        {
            w.Write([0x21, 0xF9, 4, 4]);
            w.Write((ushort)delay);
            w.Write([0, 0, 0x2C, 0, 0, 0, 0]);
            w.Write((ushort)size);
            w.Write((ushort)size);
            w.Write([(byte)0, (byte)codeSize]);

            // Starting the table anew after every two pixels keeps all codes at the same length, so nothing needs to be packed.
            var codes = new List<int>();
            for (var pixel = 0; pixel < size * size; pixel++)
            {
                if (pixel % 2 == 0)
                {
                    codes.Add(clear);
                }

                codes.Add(i);
            }

            codes.Add(end);
            var data = new byte[((codes.Count * bits) + 7) / 8];
            for (var bit = 0; bit < codes.Count * bits; bit++)
            {
                data[bit / 8] |= (byte)(((codes[bit / bits] >> (bit % bits)) & 1) << (bit % 8));
            }

            w.Write((byte)data.Length);
            w.Write(data);
            w.Write((byte)0);
        }

        w.Write((byte)0x3B);
        w.Flush();
        return stream.ToArray();
    }
}
