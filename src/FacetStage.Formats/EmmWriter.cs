using System.Collections.Immutable;
using System.Globalization;

namespace FacetStage.Formats;

/// <summary>
/// Writes .emm as MME does. The lines that <see cref="EmmReader"/> did not know stand at the end of their section. Each line that says what it said in the file has the bytes that it had.
/// </summary>
public static class EmmWriter
{
    internal const string Show = ".show";

    /// <exception cref="WriteException">A name cannot be written. Then nothing was written to the stream.</exception>
    public static void Write(Stream stream, EmmData data)
    {
        WriteException.Items(data.Objects, "エフェクトの割り当ての物");
        WriteException.Items(data.Unknown, "エフェクトの割り当ての分からない行");
        if (WriteException.Items(data.Tabs, "エフェクトの割り当てのタブ") is [var first, ..] && first.Name != EmmTab.MainName)
        {
            throw new WriteException($"エフェクトの割り当ての最初のタブが「{first.Name}」です。最初は、いつもメインの画面でなければいけません。");
        }

        Write(stream, data.Version, data.Unknown, data.Spelling,
            [("Object", data.Objects.Select(ObjectLine)), .. data.Tabs.Select((tab, i) => ((Cp932Text)(i == 0 ? "Effect" : "Effect@" + tab.Name), Lines(tab)))]);
    }

    /// <summary>The first section, the given ones and then those of which only unknown lines are there.</summary>
    internal static void Write(
        Stream stream, int version, ImmutableArray<EmmUnknown> unknown, ImmutableDictionary<(string Section, Cp932Text Line), Cp932Text> spelling,
        IEnumerable<(Cp932Text Name, IEnumerable<Cp932Text> Lines)> sections)
    {
        var file = new MemoryStream();
        var left = unknown.ToList();
        AddUnknown("");
        if (version != 0 || left.Any(u => IsSection(u, "Info")))
        {
            Section("Info", version == 0 ? [] : [VersionLine(version)]);
        }

        foreach (var (name, lines) in sections)
        {
            Section(name, lines);
        }

        while (left.Count > 0)
        {
            Section(left[0].SectionInFile, []);
        }

        stream.Write(file.GetBuffer(), 0, (int)file.Length);

        void Section(Cp932Text name, IEnumerable<Cp932Text> lines)
        {
            var section = name.Text.ToUpperInvariant();
            foreach (var line in lines.Prepend(Heading(name)))
            {
                Add(spelling.GetValueOrDefault((section, line), line));
            }

            AddUnknown(name);
            file.Write("\r\n"u8);
        }

        void AddUnknown(Cp932Text section)
        {
            foreach (var line in left.Where(u => IsSection(u, section) && u.Line.Length > 0))
            {
                Add(line.LineInFile);
            }

            left.RemoveAll(u => IsSection(u, section));
        }

        void Add(Cp932Text line)
        {
            var bytes = line.BytesToWrite("エフェクトの割り当ての");
            file.Write(bytes.AsSpan().IndexOfAny((byte)'\r', (byte)'\n') < 0 ? bytes : throw new WriteException($"エフェクトの割り当て「{line}」に改行があるため、書けません。"));
            file.Write("\r\n"u8);
        }
    }

    internal static Cp932Text Heading(Cp932Text section) => section.Within("[", "]");

    internal static Cp932Text VersionLine(int version) => string.Create(CultureInfo.InvariantCulture, $"Version = {version}");

    internal static Cp932Text ObjectLine(EmmObject item) => item.FileInFile.Within(item.Id + " = ");

    internal static Cp932Text OwnerLine(string owner) => $"Owner = {owner}";

    internal static Cp932Text EffectLine(EmmEntry entry) => (entry.Effect == EmmEffect.None ? (Cp932Text)"none" : entry.FileInFile ?? "").Within(IdOf(entry) + " = ");

    internal static Cp932Text ShowLine(EmmEntry entry) => $"{IdOf(entry)}{Show} = {(entry.IsShown == true ? "true" : "false")}";

    private static string IdOf(EmmEntry entry) => entry.Material is { } material ? string.Create(CultureInfo.InvariantCulture, $"{entry.Id}[{material}]") : entry.Id;

    /// <summary>Damaged names can look alike.</summary>
    private static bool IsSection(EmmUnknown line, Cp932Text name) =>
        line.SectionInFile == name || (!line.SectionInFile.HasOddBytes && !name.HasOddBytes && line.Section.Equals(name.Text, StringComparison.OrdinalIgnoreCase));

    internal static IEnumerable<Cp932Text> Lines(EmmTab tab)
    {
        var entries = WriteException.Items(tab.Entries, $"エフェクトの割り当てのタブ「{tab.Name}」の中身");
        if (tab.Owner.Length > 0)
        {
            yield return OwnerLine(tab.Owner);
        }

        foreach (var entry in tab.Default is null ? entries : entries.Insert(0, tab.Default))
        {
            if (entry.Effect != EmmEffect.NotMentioned)
            {
                yield return EffectLine(entry);
            }

            if (entry.IsShown is not null)
            {
                yield return ShowLine(entry);
            }
        }
    }
}
