using System.Text.Json;

namespace FacetStage.Scene;

/// <summary>
/// Where the data that is not in the repository lives (testdata.json). Every folder is optional.
/// Paths may start with "mmd:", "ray:", "rayfull:", "ia:", "alicia:", "check:", "user:", "reference:", "motion:", "edit:", "output:" or "rest:".
/// </summary>
public sealed class TestData
{
    private const string FileName = "testdata.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string? Mmd { get; init; }
    public string? Ray { get; init; }

    /// <summary>A copy of ray-mmd with every option of ray.conf turned on.</summary>
    public string? RayFull { get; init; }

    /// <summary>The folder of a model with many materials, which must not be redistributed.</summary>
    public string? Ia { get; init; }

    /// <summary>The folder of ニコニ立体ちゃん as it is handed out, with its models and motions.</summary>
    public string? Alicia { get; init; }

    /// <summary>The folder of the model Tda式初音ミクV4X as it is handed out. Not needed: what asks for it is left out without it.</summary>
    public string? V4x { get; init; }

    /// <summary>Our own small models made for recordings of MMD.</summary>
    public string? Check { get; init; }

    public string? User { get; init; }
    public string? Reference { get; init; }

    /// <summary>The recordings of MMD's motion, a folder for each.</summary>
    public string? Motion { get; init; }

    /// <summary>The recordings of how MMD edits, a folder for each.</summary>
    public string? Edit { get; init; }

    /// <summary>The recordings of how MMD writes films and pictures, shows backgrounds and assigns effects, a folder for each.</summary>
    public string? Output { get; init; }

    /// <summary>The recordings of the rest of MMD (looks, windows, lips, blinking, bodies, noise, models, English), a folder for each.</summary>
    public string? Rest { get; init; }

    /// <summary>Loads the testdata.json of <paramref name="startDirectory"/> or its nearest parent; empty when there is none.</summary>
    public static TestData Find(string startDirectory)
    {
        for (var folder = new DirectoryInfo(startDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, FileName);
            if (File.Exists(path))
            {
                return Load(path);
            }
        }

        return new TestData();
    }

    public static TestData Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<TestData>(File.ReadAllBytes(path), Options) ?? new TestData();
        }
        catch (JsonException error)
        {
            throw new FormatException($"「{path}」を読めません（{error.Message}）。", error);
        }
    }

    /// <summary>
    /// Replaces a folder prefix with its full path. Returns null when that folder is not configured,
    /// and a path without a known prefix unchanged.
    /// </summary>
    public string? Resolve(string path)
    {
        foreach (var (prefix, root) in new[] { ("mmd:", Mmd), ("ray:", Ray), ("rayfull:", RayFull), ("ia:", Ia), ("alicia:", Alicia), ("v4x:", V4x), ("check:", Check), ("user:", User), ("reference:", Reference), ("motion:", Motion), ("edit:", Edit), ("output:", Output), ("rest:", Rest) })
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(root))
                {
                    return null;
                }

                var rest = path[prefix.Length..].TrimStart('/', '\\');
                return rest.Length == 0 ? root : Path.GetFullPath(Path.Combine(root, rest));
            }
        }

        return path;
    }
}
