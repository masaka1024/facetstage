using FacetStage.Formats;

namespace FacetStage.Edit;

/// <summary>The lists of effects that the user reads and writes himself: a whole one (.emm) and that of one object (.emd). That of the project goes with the <see cref="ProjectSaver"/>.</summary>
public static class EffectFiles
{
    /// <exception cref="FormatException">Nothing in it is of such a list. To take its place would only clear everything.</exception>
    public static EmmData ReadList(string file)
    {
        using var stream = File.OpenRead(file);
        var list = EmmReader.Read(stream);
        return list.Version > 0 || list.Objects.Length > 0 ? list : throw Speech.Ours(new FormatException(EffectTexts.NoList));
    }

    public static EmdData ReadObject(string file)
    {
        using var stream = File.OpenRead(file);
        return EmdReader.Read(stream);
    }

    /// <inheritdoc cref="MotionFiles.Save(string, VmdData)"/>
    public static void Save(string file, EmmData effects) => MotionFiles.Save(file, stream => EmmWriter.Write(stream, effects));

    /// <inheritdoc cref="MotionFiles.Save(string, VmdData)"/>
    public static void Save(string file, EmdData effects) => MotionFiles.Save(file, stream => EmdWriter.Write(stream, effects));
}
