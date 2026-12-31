using FacetStage.Formats;

namespace FacetStage.Render;

/// <summary>File names as they are written in effects and models, where anything can stand.</summary>
internal static class EffectPath
{
    /// <summary>The full path; the name itself if it cannot be one, which <see cref="Openable"/> then refuses.</summary>
    public static string Full(string name, string folder) => ForeignPath.Full(name, folder) ?? name;

    /// <exception cref="IOException">It cannot be opened, whatever is on the disk.</exception>
    public static string Openable(string path) =>
        !ForeignPath.Is(path) && ForeignPath.Refusal(path) is { } reason ? throw new IOException(reason) : path;
}
