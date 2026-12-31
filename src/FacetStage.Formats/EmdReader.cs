using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>
/// The effects of one object in one tab, for another object or for a model of the same name beside the file (.emd). A relative path starts at the folder of the file.
/// </summary>
/// <param name="Tab">Without name and owner: the file does not say which tab it was. All its entries have the name <see cref="Id"/>.</param>
/// <param name="Unknown">What <see cref="EmdReader"/> does not know, for writing it back.</param>
public sealed record EmdData(EmmTab Tab, ImmutableArray<EmmUnknown> Unknown)
{
    /// <summary>The object itself, whatever its number in a project is.</summary>
    public const string Id = "Obj";

    public int Version { get; init; } = 3;

    public ImmutableArray<string> Warnings { get; init; } = [];

    /// <inheritdoc cref="EmmData.Spelling"/>
    internal ImmutableDictionary<(string Section, Cp932Text Line), Cp932Text> Spelling { get; init; } = ImmutableDictionary<(string, Cp932Text), Cp932Text>.Empty;
}

/// <summary>Reads .emd. The lines are those of .emm, see <see cref="EmmReader"/>; "Obj" is the object.</summary>
public static class EmdReader
{
    /// <summary>A line for each material at most.</summary>
    internal const int MaxSize = 4 * 1024 * 1024;

    /// <exception cref="FormatException">The file is far too large. What cannot be understood in it is only a warning.</exception>
    public static EmdData Read(Stream stream) => EmmReader.ReadOne(stream, MaxSize);
}
