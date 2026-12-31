namespace FacetStage.Motions;

/// <summary>The sound for the work: a short tone at each whole second, a higher one at every tenth, and silence between. So a tone belongs to the frames 0, 30, 60 and so on.</summary>
public static class Ticks
{
    public const int Rate = 44100, Channels = 2;

    /// <summary>Of one tone.</summary>
    public const double Length = 0.03;

    public static byte[] Write(int seconds)
    {
        const int bytes = 2;
        var samples = Rate * seconds;
        var size = samples * Channels * bytes;
        var stream = new MemoryStream(size + 44);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(size + 36);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((ushort)1);
        w.Write((ushort)Channels);
        w.Write(Rate);
        w.Write(Rate * Channels * bytes);
        w.Write((ushort)(Channels * bytes));
        w.Write((ushort)(8 * bytes));
        w.Write("data"u8);
        w.Write(size);
        for (var i = 0; i < samples; i++)
        {
            var (second, at) = (i / Rate, (double)(i % Rate) / Rate);

            // Begins at full strength in its first quarter wave, so that its begin can be found to a sample or two.
            var value = at < Length ? (short)(12000 * (1 - (at / Length)) * Math.Cos(2 * Math.PI * (second % 10 == 0 ? 2000 : 1000) * at)) : (short)0;
            for (var channel = 0; channel < Channels; channel++)
            {
                w.Write(value);
            }
        }

        w.Flush();
        return stream.ToArray();
    }
}
