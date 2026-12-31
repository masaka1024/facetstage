using System.Buffers.Binary;
using System.Collections.Immutable;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>Takes the sound out of a film that MMD wrote, which has uncompressed sound in pieces between its pictures.</summary>
internal static class AviSound
{
    /// <returns>The sound from the beginning of the film on, and the number of pictures.</returns>
    public static (WavData Sound, int Pictures) Read(string path)
    {
        using var file = File.OpenRead(path);
        using var r = new BinaryReader(file);
        var (kinds, pictures) = (new List<string>(), 0);
        byte[]? format = null;
        var samples = new MemoryStream();
        Chunks(file.Length);
        Assert.True(format is not null, "The film has no sound.");
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(format));
        return (new WavData(BinaryPrimitives.ReadUInt16LittleEndian(format.AsSpan(2)), BinaryPrimitives.ReadInt32LittleEndian(format.AsSpan(4)),
            BinaryPrimitives.ReadUInt16LittleEndian(format.AsSpan(14)), false, [.. samples.ToArray()]), pictures);

        void Chunks(long end)
        {
            while (file.Position + 8 <= end)
            {
                var (name, size) = (Name(), r.ReadUInt32());
                var next = Math.Min(file.Position + size + (size & 1), end);
                if (name is "RIFF" or "LIST")
                {
                    Name();
                    Chunks(next);
                }
                else if (name == "strh")
                {
                    kinds.Add(Name());
                }
                else if (name == "strf" && kinds[^1] == "auds")
                {
                    format = r.ReadBytes((int)size);
                }
                else if (name.Length == 4 && int.TryParse(name[..2], out var stream) && stream < kinds.Count)
                {
                    if (kinds[stream] == "auds")
                    {
                        samples.Write(r.ReadBytes((int)size));
                    }
                    else
                    {
                        pictures++;
                    }
                }

                file.Position = next;
            }
        }

        string Name() => System.Text.Encoding.Latin1.GetString(r.ReadBytes(4));
    }

    /// <summary>Seconds at which a tone begins after silence.</summary>
    public static IEnumerable<double> TickTimes(WavData sound)
    {
        Assert.Equal(16, sound.BitsPerSample);
        var quiet = int.MaxValue / 2;
        for (var i = 0; i < sound.Samples.Length / sound.BlockSize; i++)
        {
            var isLoud = Math.Abs((int)BitConverter.ToInt16(sound.Samples.AsSpan(i * sound.BlockSize, 2))) > 2000;
            if (isLoud && quiet > sound.SampleRate / 10)
            {
                yield return (double)i / sound.SampleRate;
            }

            quiet = isLoud ? 0 : quiet + 1;
        }
    }
}
