using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Exchange;

/// <summary>The effects that a model gets from the .emd beside it, when the project itself says nothing: whether MME has read them, and what it writes when it saves such a file itself.</summary>
internal static class OwnFiles
{
    private const string Ending = ".emd";

    /// <summary>The models with such a file.</summary>
    public static List<(string Model, string File)> Of(PmmDocument document) =>
    [
        .. document.Models.Select(model => model.File.Text).Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(model => (model, Path.ChangeExtension(model, Ending))).Where(own => File.Exists(own.Item2)),
    ];

    /// <summary>What is missing or other than the files say; that nothing was assigned at all is a difference too.</summary>
    /// <param name="saved">The .emm that MMD has written beside its project; null when there is none.</param>
    /// <param name="folder">Where the .emd are that MME has saved of these models, under the same names.</param>
    public static List<string> Differences(List<(string Model, string File)> own, EmmData? saved, string folder)
    {
        List<string> found = [];
        if (saved is null)
        {
            found.Add("MMDの方に .emm がないので、.emd が付いたか分からない");
        }

        foreach (var (model, file) in own)
        {
            var (name, expected) = (Path.GetFileName(file), Lines(file));
            if (saved is not null)
            {
                var id = saved.Objects.FirstOrDefault(o => o.File.Equals(model, StringComparison.OrdinalIgnoreCase))?.Id;
                var there = saved.Tabs.Where(tab => tab.Name == EmmTab.MainName).SelectMany(tab => tab.Entries).Where(entry => entry.Id == id).Select(entry => Say(entry, folder)).ToList();
                Add($"MMDの .emm の {id ?? "（このモデルの行がない）"} と {name}", expected, there);
            }

            var again = Path.Combine(folder, name);
            if (File.Exists(again))
            {
                Add($"MMEが保存した {name}", expected, Lines(again));
            }
            else
            {
                found.Add($"MMEが保存した {name} がない: {again}");
            }
        }

        return found;

        void Add(string where, List<string> expected, List<string> actual)
        {
            found.AddRange(expected.Except(actual).Select(line => $"{where}: ない: {line}"));
            found.AddRange(actual.Except(expected).Select(line => $"{where}: 余分: {line}"));
        }
    }

    /// <summary>
    /// What MMD and MME have saved before FacetStage wrote the project, its .emm or the .emd it belongs to: that would be compared as if it were of today. Each is saved by hand on its own, so each is looked at.
    /// </summary>
    /// <param name="own">See <see cref="Of"/>.</param>
    public static List<string> TooOld(string ours, string saved, List<(string Model, string File)> own)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(saved))!;
        var (list, savedList) = (Path.ChangeExtension(ours, ".emm"), Path.ChangeExtension(saved, ".emm"));
        List<(string Ours, string Saved)> pairs = [(ours, saved), (File.Exists(list) ? list : ours, savedList), .. File.Exists(list) ? [] : own.Select(one => (one.File, Path.Combine(folder, Path.GetFileName(one.File))))];
        return
        [
            .. from pair in pairs
               where File.Exists(pair.Saved)
               let newest = File.GetLastWriteTime(pair.Ours) > File.GetLastWriteTime(ours) ? pair.Ours : ours
               where File.GetLastWriteTimeUtc(pair.Saved) < File.GetLastWriteTimeUtc(newest)
               select $"MMDの {Path.GetFileName(pair.Saved)}（{File.GetLastWriteTime(pair.Saved):g}）の方が、FacetStageの {Path.GetFileName(newest)}（{File.GetLastWriteTime(newest):g}）より古い。作り直した後なら、MMDで保存し直す。",
        ];
    }

    private static List<string> Lines(string file) => [.. EffectFiles.ReadObject(file).Tab.Entries.Select(entry => Say(entry, Path.GetDirectoryName(file)!))];

    /// <summary>Without the name of the object, and with the file in full: MME writes one that lies near as a part of the way from the .emd.</summary>
    private static string Say(EmmEntry entry, string folder) =>
        $"{(entry.Material is { } material ? $"材質{material}" : "全体")} {(entry.File is { } file ? Path.GetFullPath(file, folder).ToUpperInvariant() : entry.Effect)}{(entry.IsShown is { } isShown ? isShown ? "（表示）" : "（表示しない）" : "")}";
}
