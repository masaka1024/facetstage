using System.Globalization;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>
/// Recordings of how MMD 9.32 edits: a folder for each in the folder "edit" of testdata.json, with the project before and after one operation. "tools\motions edit"
/// writes what they start from, a person in MMD the rest. A test that asks for one that is missing is skipped with its name; what is there but cannot be read lets it fail.
/// </summary>
internal static class EditRecordings
{
    /// <summary>Null when testdata.json does not say.</summary>
    public static string? Folder => TestPaths.Edit;

    /// <summary>The recording, with all files that its instructions name. A name that no recording has is a mistake in the test and lets it fail.</summary>
    public static EditRecording Get(string name) => Get(Folder, name);

    internal static EditRecording Get(string? folder, string name)
    {
        var recipe = EditRecipes.All.SingleOrDefault(r => r.Name == name) ?? throw new ArgumentException($"「{name}」という編集の記録は、一覧にありません。");
        var recording = StartOf(folder, name);
        recording.RequireAll(recipe.Expected);
        return recording;
    }

    /// <summary>One of the recordings of the commands that came last: they stand in a folder of their own beside the others, and their 観察.md says how they were made.</summary>
    public static EditRecording More(string name)
    {
        var recording = StartOf(MoreFolder, name);
        recording.RequireAll(["after.pmm"]);
        return recording;
    }

    /// <summary>A file of <see cref="More"/> that belongs to no edit. Skips the test when it is not there.</summary>
    public static string MoreFile(string name)
    {
        var path = MoreFolder is null ? null : Path.Combine(MoreFolder, name);
        Assert.SkipUnless(File.Exists(path), $"編集の記録「{name}」が、testdata.json の edit の隣の reference_more にありません。");
        return path!;
    }

    private static string? MoreFolder => Folder is null ? null : Path.GetFullPath(Path.Combine(Folder, "..", "reference_more"));

    /// <summary>The recording as far as it is prepared: MMD need not have been there yet.</summary>
    public static EditRecording StartOf(string name) => StartOf(Folder, name);

    internal static EditRecording StartOf(string? folder, string name)
    {
        Assert.SkipWhen(folder is null, $"編集の記録「{name}」がありません（testdata.json に edit がありません）。");
        var recording = new EditRecording(name, Path.Combine(folder!, name));
        _ = recording.PathOf("before.pmm");
        return recording;
    }
}

internal sealed class EditRecording(string name, string folder)
{
    /// <summary>In the folder: what was not recorded on purpose, a line for each, "after_3.pmm: why". "after_5.pmm から先: why" means all from that number on.</summary>
    private const string LeftOut = "省いた物.txt";

    private const string AndLater = " から先";

    /// <summary>More than any instructions ask for.</summary>
    private const int MostSaves = 99;

    private readonly Dictionary<string, string> _leftOut = ReadLeftOut(folder);

    public string Name => name;

    /// <summary>Read anew for each test, and with the models where they are on this PC.</summary>
    public PmmDocument Before => Project("before");

    public PmmDocument After => Project("after");

    /// <summary>A further project that MMD saved in the same session: "after_2" and so on, or "after_undo" for the one behind Ctrl+Z.</summary>
    public PmmDocument Project(string file) => PmmFiles.Read(File.ReadAllBytes(PathOf(file + ".pmm")));

    /// <summary>All that MMD saved in the order of the work: after, after_2, after_3 and so on, without those left out on purpose.</summary>
    public IReadOnlyList<(string File, PmmDocument Project)> Series() =>
        [.. Enumerable.Range(1, Last).Select(FileOf).Where(f => !_leftOut.ContainsKey(f + ".pmm")).Select(f => (f, Project(f)))];

    /// <summary>Skips the test when one of these, or one within the series, is neither there nor stated as left out.</summary>
    internal void RequireAll(IEnumerable<string> files)
    {
        foreach (var file in files.Concat(Enumerable.Range(1, Last).Select(n => FileOf(n) + ".pmm")).Where(f => !_leftOut.ContainsKey(f)))
        {
            _ = PathOf(file);
        }
    }

    private static string FileOf(int number) => number == 1 ? "after" : $"after_{number}";

    /// <summary>The highest number in the folder.</summary>
    private int Last => Directory.EnumerateFiles(folder, "after_*.pmm").Select(f => Path.GetFileNameWithoutExtension(f)["after_".Length..])
        .Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 1).Append(1).Max();

    public VmdData Motion(string file) => Read(file, VmdReader.Read);

    public VpdData Pose(string file) => Read(file, VpdReader.Read);

    /// <summary>Any file of the recording by its name with the extension. Skips the test when it is not there.</summary>
    public string PathOf(string file)
    {
        var path = Path.Combine(folder, file);
        Assert.SkipWhen(_leftOut.TryGetValue(file, out var reason), $"編集の記録「{name}」の {file} は、わざと省いてあります: {reason}");
        Assert.SkipUnless(File.Exists(path), $"編集の記録「{name}」に {file} がありません{(file == "before.pmm" ? "（dotnet run --project tools\\motions -- edit で作る）" : "（MMDでまだ記録していません。手順は、そのフォルダーの 手順.md）")}。");
        return path;
    }

    private T Read<T>(string file, Func<Stream, T> read)
    {
        using var stream = File.OpenRead(PathOf(file));
        return read(stream);
    }

    private static Dictionary<string, string> ReadLeftOut(string folder)
    {
        var path = Path.Combine(folder, LeftOut);
        var all = new Dictionary<string, string>();
        foreach (var line in File.Exists(path) ? File.ReadAllLines(path).Where(l => !string.IsNullOrWhiteSpace(l)) : [])
        {
            var parts = line.Split(':', 2, StringSplitOptions.TrimEntries);
            // One that ends like this but gives no number would be the name of a file that nobody misses.
            if (parts is not [{ Length: > 0 } file, { Length: > 0 } reason] || (file.EndsWith(AndLater.Trim(), StringComparison.Ordinal) && Meant(file).Contains(file))
                || !Meant(file).All(f => !File.Exists(Path.Combine(folder, f)) && all.TryAdd(f, reason)))
            {
                throw new FormatException($"「{path}」の行「{line}」は「ファイル名: 理由」の形でないか、そのファイルがあります。");
            }
        }

        return all;

        static IEnumerable<string> Meant(string file) =>
            file.EndsWith(AndLater, StringComparison.Ordinal) && Path.GetFileNameWithoutExtension(file[..^AndLater.Length]).Split('_') is ["after", var number]
                && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var first) && first <= MostSaves
                ? Enumerable.Range(first, MostSaves - first + 1).Select(n => FileOf(n) + ".pmm")
                : [file];
    }
}
