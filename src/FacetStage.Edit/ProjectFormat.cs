using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>The files of a project as bytes, and whether what came to the disk is them.</summary>
internal static class ProjectFormat
{
    /// <exception cref="WriteException">Something does not fit into the format.</exception>
    public static byte[] Bytes(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return stream.ToArray();
    }

    /// <inheritdoc cref="Bytes(PmmDocument)"/>
    public static byte[] Bytes(EmmData effects)
    {
        var stream = new MemoryStream();
        EmmWriter.Write(stream, effects);
        return stream.ToArray();
    }

    /// <summary>What the file has must be what was meant to be written, and that must mean the project.</summary>
    /// <exception cref="IOException">It does not.</exception>
    public static void Check(Stream file, byte[] bytes, PmmDocument document) => Check(file, bytes, stream => PmmCompare.Differences(document, PmmReader.Read(stream, _ => null)).IsEmpty);

    /// <inheritdoc cref="Check(Stream, byte[], PmmDocument)"/>
    public static void Check(Stream file, byte[] bytes, EmmData effects) => Check(file, bytes, stream => EffectNumbers.AreSame(effects, EmmReader.Read(stream)));

    private static void Check(Stream file, byte[] bytes, Func<Stream, bool> isRight)
    {
        var read = new MemoryStream();
        file.CopyTo(read);
        read.Position = 0;
        try
        {
            if (read.GetBuffer().AsSpan(0, (int)read.Length).SequenceEqual(bytes) && isRight(read))
            {
                return;
            }
        }
        catch (FormatException)
        {
        }

        throw Speech.Ours(new IOException(SaveTexts.Differs));
    }
}
