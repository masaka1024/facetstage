using System.Collections.Immutable;
using System.Globalization;

namespace FacetStage.Formats;

/// <summary>Which effects MME uses for a project (.emm). Paths are as written; relative ones start at MMD's folder.</summary>
public sealed record EmmData
{
    public required int Version { get; init; }
    public required ImmutableArray<EmmObject> Objects { get; init; }

    /// <summary>The main screen, <see cref="EmmTab.MainName"/>, is always the first. An offscreen target can have the same name.</summary>
    public required ImmutableArray<EmmTab> Tabs { get; init; }

    /// <summary>What <see cref="EmmReader"/> does not know, for writing it back.</summary>
    public ImmutableArray<EmmUnknown> Unknown { get; init; } = [];

    public required ImmutableArray<string> Warnings { get; init; }

    /// <summary>The known lines, also headings, that a hand has written in another way than MME: by the section and the line as MME has it. As long as they say the same they are written so.</summary>
    internal ImmutableDictionary<(string Section, Cp932Text Line), Cp932Text> Spelling { get; init; } = ImmutableDictionary<(string, Cp932Text), Cp932Text>.Empty;

    /// <summary>MME does not distinguish upper and lower case here; null when the file says nothing about this target. "main" gives the main screen.</summary>
    public EmmTab? FindTab(string name) => Tabs.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A line as it stands in the file, with the spaces around it.</summary>
/// <param name="Section">The heading above it without its brackets; empty before the first.</param>
/// <param name="Line">Empty for the heading itself, when that is unknown.</param>
public sealed record EmmUnknown(string Section, string Line)
{
    private readonly Cp932Text _section = Section, _line = Line;

    public string Section { get => _section.Text; init => _section = value; }
    public string Line { get => _line.Text; init => _line = value; }

    /// <summary><see cref="Section"/> with its bytes.</summary>
    public Cp932Text SectionInFile { get => _section; init => _section = value; }

    /// <summary><see cref="Line"/> with its bytes.</summary>
    public Cp932Text LineInFile { get => _line; init => _line = value; }
}

/// <param name="Id">Such as "Pmd2"; the tabs use it.</param>
/// <param name="Number">From 1, through the accessories and then the models.</param>
public sealed record EmmObject(string Id, bool IsAccessory, int Number, string File)
{
    private readonly Cp932Text _file = File;

    public string File { get => _file.Text; init => _file = value; }

    /// <summary><see cref="File"/> with its bytes.</summary>
    public Cp932Text FileInFile { get => _file; init => _file = value; }
}

/// <param name="Name">Of the offscreen target, or <see cref="MainName"/>.</param>
/// <param name="Owner">Id of the object whose effect has the target; empty in the main tab.</param>
/// <param name="Default">For all objects that are not named, or null when the tab does not say it.</param>
public sealed record EmmTab(string Name, string Owner, EmmEntry? Default, ImmutableArray<EmmEntry> Entries)
{
    public const string MainName = "main";

    /// <summary>The id of <see cref="Default"/>.</summary>
    public const string DefaultId = "Default";

    /// <summary>The lines about a material, else those about its whole object (material null); null when there are none. That is not yet what is drawn: FacetStage.Scene.EffectLayers puts the lines together.</summary>
    /// <remarks>In the main tab MME leaves out an object with an effect file of its own name beside it.</remarks>
    public EmmEntry? Find(string id, int? material = null) =>
        (material is null ? null : Entry(id, material)) ?? Entry(id, null);

    private EmmEntry? Entry(string id, int? material) => Entries.FirstOrDefault(e => e.Material == material && e.Id == id);
}

/// <param name="Material">Null for the whole object.</param>
/// <param name="Effect">Which effect, or that the line is missing.</param>
/// <param name="File">Only for <see cref="EmmEffect.File"/>, else null.</param>
/// <param name="IsShown">False for "show = false": nothing is drawn. Null when the line is missing.</param>
public sealed record EmmEntry(string Id, int? Material, EmmEffect Effect, string? File, bool? IsShown)
{
    private readonly Cp932Text? _file = File is null ? (Cp932Text?)null : File;

    public string? File { get => _file?.Text; init => _file = value is null ? (Cp932Text?)null : value; }

    /// <summary><see cref="File"/> with its bytes.</summary>
    public Cp932Text? FileInFile { get => _file; init => _file = value; }
}

public enum EmmEffect
{
    /// <summary>Only the visibility is given; the effect stands elsewhere.</summary>
    NotMentioned,

    /// <summary>"none": the standard drawing.</summary>
    None,

    File,
}

/// <summary>
/// Reads .emm. "Pmd2 = file" sets an effect, "Pmd2[6] = file" one for material 6, "Pmd2.show = false" hides, "Default" is for all
/// others; "[Effect]" is the main screen and "[Effect@Name]" an offscreen target. The objects count for the whole file, wherever they
/// stand; "Pmd02" is "Pmd2"; of several lines about one thing the last counts, of several objects with one number the first.
/// </summary>
public static class EmmReader
{
    private const int MaxSize = 16 * 1024 * 1024;

    /// <exception cref="FormatException">The file is far too large. What cannot be understood in it is only a warning.</exception>
    public static EmmData Read(Stream stream) => new Parser(isEmd: false).Read(ByteReader.ReadAll(stream, "EMM", MaxSize));

    /// <summary>The effects of one object, in the same lines: its only name is <see cref="EmdData.Id"/>, and there are no other tabs, no owner and no default.</summary>
    /// <exception cref="FormatException">The file is too large.</exception>
    internal static EmdData ReadOne(Stream stream, int maxSize)
    {
        var data = new Parser(isEmd: true).Read(ByteReader.ReadAll(stream, "EMD", maxSize));
        return new EmdData(data.Tabs[0], data.Unknown) { Version = data.Version, Warnings = data.Warnings, Spelling = data.Spelling };
    }

    private sealed class Tab(string name)
    {
        public string Name { get; } = name;
        public string Owner { get; set; } = "";
        public EmmEntry? Default { get; set; }
        public Dictionary<(string Id, int? Material), EmmEntry> Entries { get; } = [];
        public List<(string Id, int? Material)> Order { get; } = [];
    }

    /// <param name="Text">Without the spaces around it; never empty.</param>
    private sealed record Line(byte[] Bytes, Cp932Text InFile, string Text)
    {
        /// <summary>Null when it is no assignment, or damaged so that nobody can say where its value begins.</summary>
        public (string Key, Cp932Text Value)? Assignment { get; } =
            Text[0] != ';' && Text.IndexOf('=') is > 0 and var at && Part(Bytes, InFile, Text, at + 1) is { } value ? (Text[..at].TrimEnd(), value) : null;

        /// <summary>The name in the brackets.</summary>
        public Cp932Text? Heading { get; } = Text[0] == '[' && Text[^1] == ']' ? Part(Bytes, InFile, Text, 1, 1) ?? Text[1..^1] : (Cp932Text?)null;

        /// <summary>From there to the end, without the spaces before it. It has its own bytes.</summary>
        private static Cp932Text? Part(byte[] bytes, Cp932Text inFile, string text, int from, int without = 0)
        {
            var part = text[from..^without];
            part = without == 0 ? part.TrimStart() : part;
            if (!inFile.HasOddBytes)
            {
                return part;
            }

            // Byte for byte, as a damaged character has nobody knows how many.
            var end = inFile.Text.IndexOf(text, StringComparison.Ordinal) + text.Length - without;
            var (start, count) = (end - part.Length, 0);
            var decoder = Cp932.Encoding.GetDecoder();
            var letters = new char[8];
            var (first, last) = (-1, end == inFile.Text.Length ? bytes.Length : -1);
            for (var i = 0; i < bytes.Length; i++)
            {
                count += decoder.GetChars(bytes, i, 1, letters, 0, flush: false);
                first = first < 0 && count == start ? i + 1 : first;
                last = last < 0 && count == end ? i + 1 : last;
            }

            return first >= 0 && last >= first && Cp932Text.Of(bytes.AsSpan(first, last - first)) is var found && found.Text == part ? found : (Cp932Text?)null;
        }
    }

    private sealed class Parser(bool isEmd)
    {
        private const string DefaultId = EmmTab.DefaultId, Show = EmmWriter.Show;

        private readonly WarningList _warnings = new();
        private readonly Dictionary<string, EmmObject> _objects = [];
        private readonly HashSet<string> _listed = [];
        private readonly List<EmmObject> _order = [];
        private readonly Dictionary<string, Tab> _tabs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Tab> _tabOrder = [];
        private readonly List<EmmUnknown> _unknown = [];
        private readonly Dictionary<(string Section, Cp932Text Line), Cp932Text> _spelling = [];
        private readonly HashSet<Cp932Text> _headings = [];
        private Cp932Text _section = "";
        private Line _line = new([], "", "-");
        private int _version;

        public EmmData Read(byte[] file)
        {
            _tabOrder.Add(new Tab(EmmTab.MainName));
            var lines = Split(file);
            if (isEmd)
            {
                _objects[EmdData.Id] = new EmmObject(EmdData.Id, false, 0, "");
            }
            else
            {
                FindObjects(lines);
            }

            Action<string, Cp932Text>? use = null;
            foreach (var line in lines)
            {
                _line = line;
                if (line.Text[0] == ';')
                {
                    Keep();
                }
                else if (line.Heading is { } heading)
                {
                    _section = heading;
                    use = Section(heading);
                    if (use is null)
                    {
                        _unknown.Add(new EmmUnknown("", "") { SectionInFile = _section });
                        use = (_, _) => Keep();
                    }

                    // Only the first gives a section its name.
                    if (_headings.Add(EmmWriter.Heading(_section)))
                    {
                        Remember(EmmWriter.Heading(_section));
                    }
                }
                else if (line.Assignment is { } assignment && use is not null)
                {
                    use(assignment.Key, assignment.Value);
                }
                else
                {
                    NotUnderstood(line.Text);
                }
            }

            return new EmmData
            {
                Version = _version,
                Objects = [.. _order],
                Tabs = [.. _tabOrder.Select(t => new EmmTab(t.Name, t.Owner, t.Default, [.. t.Order.Select(k => t.Entries[k])]))],
                Unknown = [.. _unknown],
                Warnings = _warnings.ToImmutable(),
                Spelling = _spelling.ToImmutableDictionary(),
            };
        }

        /// <summary>Before anything becomes letters: the end of a line must not be taken for the second half of a damaged one.</summary>
        private static List<Line> Split(byte[] file)
        {
            var lines = new List<Line>();
            foreach (var range in file.AsSpan().SplitAny((byte)'\r', (byte)'\n'))
            {
                var bytes = file[range];
                var text = Cp932Text.Of(bytes);
                if (text.Text.Trim().TrimEnd('\0') is { Length: > 0 } line && line[0] != '\0')
                {
                    lines.Add(new Line(bytes, text, line));
                }
            }

            return lines;
        }

        /// <summary>Before all else, because the tabs can stand above the objects.</summary>
        private void FindObjects(List<Line> lines)
        {
            var isObjects = false;
            foreach (var line in lines)
            {
                if (line.Heading is { } heading)
                {
                    isObjects = heading.Text.Equals("Object", StringComparison.OrdinalIgnoreCase);
                }
                else if (isObjects && line.Assignment is { } assignment && Parse(assignment.Key, assignment.Value) is { } item && _objects.TryAdd(item.Id, item))
                {
                    _order.Add(item);
                }
            }
        }

        private static EmmObject? Parse(string id, Cp932Text file)
        {
            var isAccessory = id.StartsWith("Acs", StringComparison.OrdinalIgnoreCase);
            return (isAccessory || id.StartsWith("Pmd", StringComparison.OrdinalIgnoreCase)) && Number(id[3..]) is > 0 and var number
                ? new EmmObject((isAccessory ? "Acs" : "Pmd") + number, isAccessory, number, "") { FileInFile = file } : null;
        }

        private EmmObject? FindObject(string id) => isEmd ? id.Equals(EmdData.Id, StringComparison.OrdinalIgnoreCase) ? _objects[EmdData.Id] : null
            : Parse(id, "") is { } item ? _objects.GetValueOrDefault(item.Id) : null;

        private void NotUnderstood(string line)
        {
            Keep();
            _warnings.Add(() => $"{(isEmd ? "EMD" : "EMM")}の「{(line.Length > 200 ? line[..200] + "…" : line)}」の意味が分かりません。無視します。");
        }

        private void Keep() => _unknown.Add(new EmmUnknown("", "") { SectionInFile = _section, LineInFile = _line.InFile });

        /// <param name="line">The present one as the writer would write it.</param>
        private void Remember(Cp932Text line)
        {
            if (line != _line.InFile)
            {
                _spelling[(_section.Text.ToUpperInvariant(), line)] = _line.InFile;
            }
        }

        private Action<string, Cp932Text>? Section(Cp932Text name)
        {
            const string offscreen = "Effect@";
            if (name.HasOddBytes || (isEmd && name.Text.ToUpperInvariant() is not ("INFO" or "EFFECT")))
            {
                // No effect can have such a target, and an .emd has none at all.
                return null;
            }

            if (name.Text.StartsWith(offscreen, StringComparison.OrdinalIgnoreCase))
            {
                var tab = FindTab(name.Text[offscreen.Length..]);
                _section = offscreen + tab.Name;
                return (key, value) => Assign(tab, key, value);
            }

            switch (name.Text.ToUpperInvariant())
            {
                case "INFO":
                    _section = "Info";
                    return SetVersion;
                case "OBJECT":
                    _section = "Object";
                    return AddObject;
                case "EFFECT":
                    _section = "Effect";
                    return (key, value) => Assign(_tabOrder[0], key, value);
                default:
                    return null;
            }
        }

        private void SetVersion(string key, Cp932Text value)
        {
            if (key.Equals("Version", StringComparison.OrdinalIgnoreCase) && int.TryParse(value.Text, out var version))
            {
                _version = version;
                Remember(EmmWriter.VersionLine(version));
            }
            else
            {
                Keep();
            }
        }

        private Tab FindTab(string name)
        {
            if (!_tabs.TryGetValue(name, out var tab))
            {
                _tabs[name] = tab = new Tab(name);
                _tabOrder.Add(tab);
            }

            return tab;
        }

        private void AddObject(string id, Cp932Text file)
        {
            if (Parse(id, file) is not { } item || !_listed.Add(item.Id))
            {
                NotUnderstood($"{id} = {file}");
                return;
            }

            Remember(EmmWriter.ObjectLine(item));
        }

        private void Assign(Tab tab, string key, Cp932Text value)
        {
            if (!isEmd && key.Equals("Owner", StringComparison.OrdinalIgnoreCase))
            {
                tab.Owner = FindObject(value.Text)?.Id ?? value.Text;
                Remember(EmmWriter.OwnerLine(tab.Owner));
                return;
            }

            var isShow = key.EndsWith(Show, StringComparison.OrdinalIgnoreCase);
            var id = isShow ? key[..^Show.Length] : key;
            int? material = null;
            if (id.EndsWith(']') && id.IndexOf('[') is > 0 and var at)
            {
                material = Number(id[(at + 1)..^1]) ?? -1;
                id = id[..at];
            }

            var isDefault = !isEmd && id.Equals(DefaultId, StringComparison.OrdinalIgnoreCase) && material is null;
            var item = FindObject(id);
            if (material < 0 || (item is null && !isDefault) || (isShow && !bool.TryParse(value.Text, out _)))
            {
                NotUnderstood($"{key} = {value}");
                return;
            }

            // The effect and the visibility of one thing are two lines, in any order.
            var place = (item?.Id ?? DefaultId, material);
            var entry = (isDefault ? tab.Default : tab.Entries.GetValueOrDefault(place)) ?? new EmmEntry(place.Item1, material, EmmEffect.NotMentioned, null, null);
            entry = isShow ? entry with { IsShown = bool.Parse(value.Text) }
                : value.Text.Length == 0 || value.Text.Equals("none", StringComparison.OrdinalIgnoreCase) ? entry with { Effect = EmmEffect.None, File = null }
                : entry with { Effect = EmmEffect.File, FileInFile = value };
            Remember(isShow ? EmmWriter.ShowLine(entry) : EmmWriter.EffectLine(entry));
            if (isDefault)
            {
                tab.Default = entry;
                return;
            }

            if (!tab.Entries.ContainsKey(place))
            {
                tab.Order.Add(place);
            }

            tab.Entries[place] = entry;
        }

        private static int? Number(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }
}
