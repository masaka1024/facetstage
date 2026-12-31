using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>What became of looking for a file that a project names.</summary>
/// <param name="Written">The name as it stands in the project.</param>
/// <param name="File">Full path of the file that exists, or null.</param>
/// <param name="LookedAt">All places that were tried, in this order.</param>
/// <param name="Refusal">Why a name was not looked for as it is written, or why the file cannot be read, for the user; null normally.</param>
/// <param name="IsThere">The file is there, but cannot be read.</param>
public sealed record AssetSearch(string Written, string? File, IReadOnlyList<string> LookedAt, string? Refusal, bool IsThere = false);

/// <param name="File">The .x file that exists.</param>
/// <param name="Vac">What the .vac says that the project names, or null when it names the .x itself.</param>
/// <param name="NamedFile">The file that the project names, which exists too: <paramref name="File"/> itself, or the .vac that leads to it. MMD calls the accessory by this one.</param>
public sealed record LocatedAccessory(string File, VacData? Vac, string NamedFile);

/// <summary>
/// Finds the files that a project names, which often comes from another PC: where the project says, else below UserFile in the
/// user's own MMD, else next to the project. The names may come from a stranger: see <see cref="ForeignPath"/>. Only the two
/// folders of the constructor, which the user chose, may be on a server. Not for use by several threads at once.
/// </summary>
/// <param name="mmdFolder">The folder of MikuMikuDance.exe; relative names start here, as in MMD.</param>
/// <param name="projectFile">Full path of the PMM.</param>
public sealed class AssetLocator(string mmdFolder, string projectFile)
{
    private const string UserFile = "UserFile";

    private static readonly string[] FoldersBesideProject = ["", "Model", "Accessory", "Wave"];

    private readonly string _mmdFolder = Path.GetFullPath(mmdFolder);
    private readonly string _projectFolder = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
    private readonly Dictionary<string, AssetSearch> _missing = [];
    private readonly Dictionary<string, bool> _drives = new(StringComparer.OrdinalIgnoreCase);

    public string MmdFolder => _mmdFolder;

    internal Func<string, bool> FileExists { get; init; } = File.Exists;
    internal Func<string, DriveType> KindOfDrive { get; init; } = root => new DriveInfo(root).DriveType;

    /// <summary>How long a drive that may be on the network can take to answer.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Every name that was not found so far, once.</summary>
    public IReadOnlyList<AssetSearch> Missing => [.. _missing.Values];

    /// <summary>Full path of a file that exists, or null; then <see cref="Missing"/> says where it was looked for.</summary>
    public string? Find(string written) => Search(written).File;

    public AssetSearch Search(string written) => Search(written, _mmdFolder);

    /// <summary>Like <see cref="Find"/>; for a .vac it goes on to the .x that this names.</summary>
    public LocatedAccessory? FindAccessory(string written)
    {
        if (Find(written) is not { } file)
        {
            return null;
        }

        if (!Path.GetExtension(file).Equals(".vac", StringComparison.OrdinalIgnoreCase))
        {
            return new LocatedAccessory(file, null, file);
        }

        try
        {
            using var stream = File.OpenRead(file);
            var vac = VacReader.Read(stream);
            return Search(vac.File, Path.GetDirectoryName(file)!).File is { } mesh ? new LocatedAccessory(mesh, vac, file) : null;
        }
        catch (Exception error) when (error is FormatException or IOException or UnauthorizedAccessException)
        {
            _missing[written] = new AssetSearch(written, null, [file], $"「{file}」を読めません。{FileProblem.Reason(error)}", IsThere: true);
            return null;
        }
    }

    /// <param name="start">Where relative names begin.</param>
    private AssetSearch Search(string written, string start)
    {
        if (written.Length == 0)
        {
            return new AssetSearch(written, null, [], null);
        }

        var lookedAt = new List<string>();
        var refusal = ForeignPath.Refusal(written);
        string? file = null;
        if (refusal is null)
        {
            file = FirstThatExists(Places(written, start), lookedAt);
        }
        else if (ForeignPath.Is(written) && ForeignPath.Refusal(Rest(written)) is null)
        {
            file = FirstThatExists(OwnPlaces(written), lookedAt);
        }

        var search = new AssetSearch(written, file, lookedAt, refusal);
        if (file is null)
        {
            _missing[written] = search;
        }
        else
        {
            _missing.Remove(written);
        }

        return search;
    }

    private string? FirstThatExists(IEnumerable<string> places, List<string> lookedAt)
    {
        foreach (var place in places.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            lookedAt.Add(place);
            if (Exists(place))
            {
                return place;
            }
        }

        return null;
    }

    private IEnumerable<string> Places(string written, string start) => new[] { Path.GetFullPath(written, start) }.Concat(OwnPlaces(written));

    /// <summary>The places in the user's own folders.</summary>
    private IEnumerable<string> OwnPlaces(string written)
    {
        var parts = Parts(written);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            // Nothing after UserFile may lead out of it again.
            if (parts[i].Equals(UserFile, StringComparison.OrdinalIgnoreCase) && !parts.AsSpan(i).Contains(".."))
            {
                yield return Path.GetFullPath(Path.Combine([_mmdFolder, UserFile, .. parts[(i + 1)..]]));
            }
        }

        if (parts.Length > 0 && parts[^1] is not (".." or "."))
        {
            foreach (var folder in FoldersBesideProject)
            {
                yield return Path.Combine(_projectFolder, folder, parts[^1]);
            }
        }
    }

    private static string[] Parts(string path)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts is [[_, ':'], ..] ? parts[1..] : parts;
    }

    /// <summary>What remains of a name that says which machine it means: the part from UserFile on, or the file's own name.</summary>
    private static string Rest(string written)
    {
        var parts = Parts(written);
        var at = Array.FindIndex(parts, p => p.Equals(UserFile, StringComparison.OrdinalIgnoreCase));
        return string.Join('\\', at < 0 ? parts.TakeLast(1) : parts[at..]);
    }

    /// <summary>
    /// Whether the file exists. A drive that is not there is not asked. One that may be on the network or without a disk is asked
    /// in a thread of its own, and never again if it does not answer in time: each file would make the user wait again.
    /// </summary>
    private bool Exists(string path)
    {
        var root = Path.GetPathRoot(path) ?? "";
        var kind = Kind(root);
        if (!_drives.GetValueOrDefault(root, kind != DriveType.NoRootDirectory))
        {
            return false;
        }

        if (kind is DriveType.Fixed or DriveType.Ram)
        {
            return FileExists(path);
        }

        var exists = false;
        var thread = new Thread(() => Volatile.Write(ref exists, FileExists(path))) { IsBackground = true };
        thread.Start();
        if (!thread.Join(Patience))
        {
            _drives[root] = false;
            return false;
        }

        return Volatile.Read(ref exists);
    }

    private DriveType Kind(string root)
    {
        // The user's own folder may be on a server; then its root is no drive.
        return ForeignPath.Is(root) || root.Length == 0 ? DriveType.Network : KindOfDrive(root);
    }
}
