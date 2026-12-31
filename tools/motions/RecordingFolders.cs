using System.Security.Cryptography;
using System.Text;

namespace FacetStage.Motions;

/// <summary>What the folders of some recordings are written from.</summary>
/// <param name="Recipes">All of them, in the order of work.</param>
/// <param name="Create">The projects of a recording, by its name.</param>
/// <param name="Inputs">The other files in the folder of a recording that MMD opens, by their paths there.</param>
/// <param name="WriteParts">Writes the parts, with <see cref="OutputParts.Hashes"/>, into a folder.</param>
/// <param name="IsInput">Whether a file in the folder of a recording is one of its inputs: first its name, then the path of the file there.</param>
/// <param name="List">The text of 一覧.md.</param>
/// <param name="ToLookAt">The text of 見る点.md.</param>
internal sealed record RecordingSet(
    OutputRecipe[] Recipes, Func<string, Folders, OutputProject[]> Create, Func<string, Folders, IEnumerable<(string Path, byte[] Bytes)>> Inputs, Action<string> WriteParts,
    Func<string, string, bool> IsInput, Func<string> List, Func<string> ToLookAt);

/// <summary>
/// Writes the parts and a folder for each recording: the projects that MMD opens, and 手順.md; and 一覧.md and 見る点.md for all.
/// A folder that holds anything of the recording itself is left as it is, and the parts are no longer changed.
/// </summary>
internal static class RecordingFolders
{
    private const string Steps = "手順.md";

    private static readonly UTF8Encoding Utf8 = new(false);

    /// <returns>For each recording whether its folder was written; false for one that is recorded already.</returns>
    public static List<(OutputRecipe Recipe, bool IsWritten)> Write(RecordingSet set, Folders folders)
    {
        WriteParts(set, folders.Out);
        var done = set.Recipes.Select(r => (r, WriteRecipe(set, r, folders))).ToList();
        File.WriteAllText(Path.Combine(folders.Out, "一覧.md"), set.List(), Utf8);
        File.WriteAllText(Path.Combine(folders.Out, "見る点.md"), set.ToLookAt(), Utf8);
        return done;
    }

    /// <summary>Writes the projects of a recording again, in case MMD saved over one, but never other bytes than those it was recorded from.</summary>
    /// <returns>Null when done, else why not.</returns>
    public static string? Restore(RecordingSet set, Folders folders, string name)
    {
        var steps = Path.Combine(folders.Out, name, Steps);
        if (set.Recipes.All(r => r.Name != name) || !File.Exists(steps))
        {
            return $"記録「{name}」がありません。";
        }

        // The models beside the projects come first: a project is made by reading them.
        var text = File.ReadAllText(steps);
        var inputs = set.Inputs(name, folders).ToList();
        if (!inputs.All(IsNamed))
        {
            return Other();
        }

        WriteAll(folders, name, inputs);
        var projects = Projects(set.Create(name, folders)).ToList();
        if (!projects.All(IsNamed))
        {
            return Other();
        }

        WriteAll(folders, name, projects);
        return null;

        bool IsNamed((string Path, byte[] Bytes) file) => text.Contains($"- {file.Path} {HashOf(file.Bytes)}\n", StringComparison.Ordinal);

        string Other() => $"「{name}」は、今の作り方とは違うファイルから始まっています。書き直しませんでした。";
    }

    private static bool WriteRecipe(RecordingSet set, OutputRecipe recipe, Folders folders)
    {
        if (IsRecorded(set, recipe.Name, folders))
        {
            return false;
        }

        var inputs = set.Inputs(recipe.Name, folders).ToList();
        WriteAll(folders, recipe.Name, inputs);
        var projects = set.Create(recipe.Name, folders);
        var files = Projects(projects).ToList();
        WriteAll(folders, recipe.Name, files);
        var hashes = files.Concat(inputs).ToDictionary(f => f.Path, f => HashOf(f.Bytes));
        hashes[OutputParts.HashesFromRecording] = HashOf(File.ReadAllBytes(Path.Combine(folders.Out, recipe.Name, OutputParts.HashesFromRecording)));
        File.WriteAllText(Path.Combine(folders.Out, recipe.Name, Steps), recipe.Write(projects, f => hashes[f], inputs.Select(i => i.Path)), Utf8);
        return true;
    }

    private static IEnumerable<(string Path, byte[] Bytes)> Projects(IEnumerable<OutputProject> projects)
    {
        foreach (var project in projects)
        {
            yield return (project.File + ".pmm", project.Write());
            if (project.Emm is { } emm)
            {
                yield return (project.File + ".emm", PmmWriter.Bytes(emm));
            }
        }
    }

    private static void WriteAll(Folders folders, string name, IEnumerable<(string Path, byte[] Bytes)> files)
    {
        foreach (var (path, bytes) in files)
        {
            var full = Path.Combine(folders.Out, name, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
    }

    private static void WriteParts(RecordingSet set, string output)
    {
        var made = Directory.CreateTempSubdirectory("facetstage-parts-");
        try
        {
            set.WriteParts(made.FullName);
            var folder = Path.Combine(output, OutputParts.Folder);
            var changed = made.GetFiles().Where(f => !IsSame(Path.Combine(folder, f.Name), f.FullName)).ToList();
            var gone = Directory.Exists(folder) ? Directory.GetFiles(folder).Where(f => !File.Exists(Path.Combine(made.FullName, Path.GetFileName(f)))).ToList() : [];
            var folders = new Folders("", "", output) { Recordings = "" };
            if (changed.Count + gone.Count > 0 && set.Recipes.FirstOrDefault(r => IsRecorded(set, r.Name, folders)) is { } recorded)
            {
                throw new IOException($"部品「{changed.Select(f => f.Name).Concat(gone.Select(Path.GetFileName)).First()}」が変わりますが、記録「{recorded.Name}」がもうあります。記録した物を別の場所へ移してから、やり直してください。");
            }

            Directory.CreateDirectory(folder);
            gone.ForEach(File.Delete);
            foreach (var file in changed)
            {
                file.CopyTo(Path.Combine(folder, file.Name), overwrite: true);
            }
        }
        finally
        {
            made.Delete(recursive: true);
        }
    }

    /// <summary>Whether there is anything that was not written here.</summary>
    private static bool IsRecorded(RecordingSet set, string name, Folders folders)
    {
        var folder = Path.Combine(folders.Out, name);
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).Any(f => f != Steps && !IsOurs(f));

        bool IsOurs(string file) =>
            (!file.Contains(Path.DirectorySeparatorChar) && file.StartsWith("before", StringComparison.Ordinal) && Path.GetExtension(file) is ".pmm" or ".emm")
            || set.IsInput(name, file);
    }

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool IsSame(string path, string other) => File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(other));
}
