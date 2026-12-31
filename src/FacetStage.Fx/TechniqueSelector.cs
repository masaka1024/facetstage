using System.Globalization;

namespace FacetStage.Fx;

/// <summary>What MMD draws of an object (the annotation MMDPass).</summary>
public enum MmdPass
{
    /// <summary>The object itself without self shadow.</summary>
    Object,

    /// <summary>The object itself with self shadow.</summary>
    ObjectSs,

    /// <summary>Depth for the self shadow.</summary>
    ZPlot,

    /// <summary>The shadow on the ground.</summary>
    Shadow,

    /// <summary>The outline.</summary>
    Edge,
}

/// <summary>Finds the technique of an effect for one thing MMD draws, from the annotations of the techniques.</summary>
public static class TechniqueSelector
{
    /// <summary>
    /// The first technique whose conditions hold, in the order of the file or of the annotation Script of
    /// STANDARDSGLOBAL. Null means that MMD's standard drawing is to be used; a technique without passes means that
    /// nothing is drawn.
    /// </summary>
    /// <param name="subset">Number of the material.</param>
    /// <param name="tex">Whether the material has a texture.</param>
    /// <param name="sphere">Whether it has a sphere map or sub texture.</param>
    /// <param name="toon">Whether the object is drawn with a toon texture: true for models, false for accessories.</param>
    public static FxTechnique? Select(FxEffect effect, MmdPass pass, int subset, bool tex, bool sphere, bool toon) =>
        InOrder(effect).FirstOrDefault(technique =>
            IsPass(Find(technique, "MMDPass"), pass)
            && (Find(technique, "Subset") is not { } ranges || Contains(Convert.ToString(ranges, CultureInfo.InvariantCulture)!, subset))
            && Matches(Find(technique, "UseTexture"), tex)
            && Matches(Find(technique, "UseSphereMap"), sphere)
            && Matches(Find(technique, "UseToon"), toon));

    /// <summary>
    /// Whether an annotation of a technique or pass has a value of the kind MME expects, if it knows the name. Others
    /// count as if they were not there, as D3DX gives no value for them (text for a switch, say).
    /// </summary>
    internal static bool IsReadable(Annotation annotation) => annotation.Name.ToUpperInvariant() switch
    {
        "MMDPASS" or "SCRIPT" => annotation.Value is string,
        "SUBSET" => annotation.Value is string or int,
        "USETEXTURE" or "USESPHEREMAP" or "USETOON" => annotation.Value is not (string or Array),
        _ => true,
    };

    private static object? Find(FxTechnique technique, string name) =>
        Array.Find(technique.Annotations, annotation => annotation.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } found && IsReadable(found) ? found.Value : null;

    /// <summary>"Technique=A;" or "Technique=Technique?A:B;" names the only techniques to be looked at.</summary>
    private static IEnumerable<FxTechnique> InOrder(FxEffect effect)
    {
        var global = Array.Find(effect.Params, parameter => parameter.Semantic.Equals("STANDARDSGLOBAL", StringComparison.OrdinalIgnoreCase));
        if (global?.Annotations.Find("Script") is not string script)
        {
            return effect.Techniques;
        }

        foreach (var command in script.Split(';', StringSplitOptions.TrimEntries))
        {
            if (command.Split('=', 2, StringSplitOptions.TrimEntries) is [var name, var value] && name.Equals("Technique", StringComparison.OrdinalIgnoreCase))
            {
                var names = value[(value.IndexOf('?') + 1)..].Split(':', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                return names.Select(wanted => Array.Find(effect.Techniques, technique => technique.Name == wanted)).OfType<FxTechnique>();
            }
        }

        return effect.Techniques;
    }

    private static bool IsPass(object? annotation, MmdPass pass) => (annotation as string ?? "object").Trim().Equals(
        pass switch
        {
            MmdPass.Object => "object",
            MmdPass.ObjectSs => "object_ss",
            MmdPass.ZPlot => "zplot",
            MmdPass.Shadow => "shadow",
            _ => "edge",
        },
        StringComparison.OrdinalIgnoreCase);

    private static bool Matches(object? annotation, bool value) => annotation is null || Convert.ToBoolean(annotation, CultureInfo.InvariantCulture) == value;

    /// <summary>"0,3,5", "6-10", "12-". What cannot be read fits no number.</summary>
    private static bool Contains(string ranges, int number)
    {
        foreach (var range in ranges.Split(','))
        {
            var ends = range.Split('-', StringSplitOptions.TrimEntries);
            if (int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first))
            {
                var last = ends switch
                {
                    [_] => first,
                    [_, ""] => int.MaxValue,
                    [_, var end] when int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out var value) => value,
                    _ => -1,
                };
                if (number >= first && number <= last)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
