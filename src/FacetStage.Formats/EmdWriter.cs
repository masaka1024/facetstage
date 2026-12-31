namespace FacetStage.Formats;

/// <summary>Writes .emd as MME does, see <see cref="EmmWriter"/>.</summary>
public static class EmdWriter
{
    /// <exception cref="WriteException">A name cannot be written. Then nothing was written to the stream.</exception>
    public static void Write(Stream stream, EmdData data)
    {
        WriteException.Items(data.Unknown, "エフェクトの割り当ての分からない行");
        if (WriteException.Items(data.Tab.Entries, "エフェクトの割り当ての中身").FirstOrDefault(e => e.Id != EmdData.Id) is { } other)
        {
            throw new WriteException($"エフェクトの割り当てに「{other.Id}」があります。1つの物の割り当てには、「{EmdData.Id}」しか書けません。");
        }

        EmmWriter.Write(stream, data.Version, data.Unknown, data.Spelling, [("Effect", EmmWriter.Lines(data.Tab with { Owner = "", Default = null }))]);
    }
}
