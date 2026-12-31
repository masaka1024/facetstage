using System.Text;
using System.Text.RegularExpressions;

namespace FacetStage.Fx;

/// <summary>Prepares expanded effect source for the shader compiler.</summary>
internal static partial class FxShaderSource
{
    /// <summary>
    /// Blanks what only the effect framework reads, so that techniques cannot disturb the compiler and passes that
    /// differ only there share their shaders. Line numbers stay. MME's _INDEX, which the compiler does not know, gets the name of <see cref="Semantic.VertexNumber"/>.
    /// </summary>
    public static string Create(string source, FxSymbols symbols)
    {
        var text = source.ToCharArray();
        foreach (var (start, end) in symbols.EffectOnly)
        {
            for (var i = start; i < end; i++)
            {
                var line = source.AsSpan(i, end - i);
                var length = line.IndexOf('\n') is var found && found < 0 ? line.Length : found;
                if (!line.TrimStart(" \t").StartsWith("#"))
                {
                    text.AsSpan(i, length).Fill(' ');
                }

                i += length;
            }
        }

        return VertexIndex().Replace(new string(text), $"$1{Semantic.VertexNumber}");
    }

    /// <summary>"int index : _INDEX". The type and the name before it tell it from the end of "a ? b : c".</summary>
    [GeneratedRegex(@"((?!\bcase\b)\b[a-z]\w*\s+[a-z_]\w*\s*:\s*)_INDEX\b", RegexOptions.IgnoreCase)]
    private static partial Regex VertexIndex();

    /// <summary>Leaves out #line directives, empty lines and space at the ends of lines, which do not change the result.</summary>
    public static string WithoutPlaces(string source)
    {
        var text = new StringBuilder(source.Length);
        foreach (var range in source.AsSpan().Split('\n'))
        {
            var line = source.AsSpan(range).Trim();
            if (line.Length > 0 && !line.StartsWith("#line"))
            {
                text.Append(line).Append('\n');
            }
        }

        return text.ToString();
    }
}
