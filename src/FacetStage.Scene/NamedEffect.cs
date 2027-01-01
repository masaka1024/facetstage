namespace FacetStage.Scene;

/// <summary>The effect that an object gets only because of the names of the files, as MME describes it: "negi.fx" beside "negi.x", or "effect.fx" beside "negi[effect.fx].x".</summary>
public static class NamedEffect
{
    private const string Extension = ".fx";

    /// <summary>
    /// The files to look for, whether or not they are there; the first that is there counts. UNDECIDED, no recording has both: the one in brackets goes first.
    /// </summary>
    /// <param name="file">Of the object, with its folder; may be empty.</param>
    public static string[] Places(string file)
    {
        if (file.Length == 0)
        {
            return [];
        }

        var (name, same) = (Path.GetFileNameWithoutExtension(file), Path.ChangeExtension(file, Extension));
        // Many models have something else in brackets, such as a version.
        return name.EndsWith(']') && name[(name.LastIndexOf('[') + 1)..^1] is var inside && inside.Length < name.Length - 1
            && inside.Length > Extension.Length && inside.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            ? [Path.Combine(Path.GetDirectoryName(file) ?? "", inside), same]
            : [same];
    }

    /// <summary>Null when there is none.</summary>
    public static string? Find(string file) => Array.Find(Places(file), File.Exists);
}
