namespace FacetStage.Fx;

/// <summary>An effect file that cannot be used, with the place in the original file and a message for the user.</summary>
public sealed class FxException(string file, int line, string reason, Exception? inner = null)
    : Exception($"「{file}」{(line > 0 ? $"の{line}行目" : "")}: {reason}", inner)
{
    /// <summary>Full path of the file the problem is in: the effect itself or one it includes.</summary>
    public string File { get; } = file;

    /// <summary>Counted from 1; 0 when the problem belongs to no line.</summary>
    public int Line { get; } = line;

    public string Reason { get; } = reason;

    /// <summary>
    /// Full paths of the files that decide whether it fails again: those that were read, and those that were looked for and not found.
    /// </summary>
    internal string[] Dependencies { get; init => field = value.Contains(File, StringComparer.OrdinalIgnoreCase) ? value : [.. value, File]; } = [file];

    /// <summary>The same with other <see cref="Dependencies"/>.</summary>
    internal FxException With(IEnumerable<string> dependencies) => new(File, Line, Reason, InnerException) { Dependencies = [.. dependencies] };

    /// <summary>Whether the compiler crashed or reached a limit, or could not run at all. Null for an error in the text.</summary>
    internal ShaderHostException? HostFailure => InnerException as ShaderHostException;
}
