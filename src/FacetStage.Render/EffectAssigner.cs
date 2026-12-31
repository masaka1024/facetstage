using System.IO.Enumeration;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>Which effect file an object gets, on the main screen or in one of the offscreen targets.</summary>
internal static class EffectAssigner
{
    public const string MainTab = "main";

    /// <summary>The effect of an object.</summary>
    /// <param name="File">Null for the standard drawing.</param>
    /// <param name="IsHidden">Nothing is drawn at all.</param>
    /// <param name="IsHiddenByDefault">Nor when <see cref="Default"/> hides the object, see <see cref="EffectAssignment"/>.</param>
    /// <param name="Refused">The name of a file that must not be looked for, see <see cref="ForeignPath"/>. The standard drawing takes its place.</param>
    /// <param name="IsAutomatic">It is shown, also where <see cref="Default"/> hides it, with the effect that it gets by itself.</param>
    public readonly record struct Choice(string? File, bool IsHidden = false, string? Refused = null, bool IsHiddenByDefault = false, bool IsAutomatic = false);

    /// <summary>What the scene says about one tab for a material (or for the whole object with -1); null when it says nothing.</summary>
    public static Choice? FindAssigned(ObjectState state, string tab, int material) => FindIn(state.Effects, tab, material);

    /// <summary>The same where "main_default" counts, for an object with an .emd: the lines of the tab lie over those of that file. Null when neither says anything of the whole object.</summary>
    public static Choice? FindOverOwn(OwnEffects own, string tab, int material) =>
        Array.Exists(own.UnderTabs, entry => entry.Tab.Equals(tab, StringComparison.OrdinalIgnoreCase)) ? FindIn(own.UnderTabs, tab, material) : FindIn(own.Alone, MainTab, material);

    private static Choice? FindIn(EffectAssignment[] effects, string tab, int material)
    {
        // An entry for single materials goes before the one for the object, the last of several wins.
        var entries = effects.Where(entry => entry.Tab.Equals(tab, StringComparison.OrdinalIgnoreCase));
        return (entries.LastOrDefault(entry => entry.Materials?.Contains(material) == true) ?? entries.LastOrDefault(entry => entry.Materials is null)) is { } found
            ? new Choice(found.File, found.IsHidden, IsHiddenByDefault: found.IsHiddenByDefault, IsAutomatic: found.IsAutomatic)
            : null;
    }

    /// <summary>The file that <see cref="MainDefault"/> looks for, whether or not it is there; null for an object that comes from no file.</summary>
    public static string? SameNameFile(ObjectState state) => state.File.Length == 0 ? null : Path.ChangeExtension(state.File, ".fx");

    /// <summary>
    /// Like MME, an effect with the name of the model next to it is used without being asked for, unless there is an .emd: that counts instead, see <see cref="ObjectState.OwnEffects"/>. An object
    /// with neither gets the "Default" of the project.
    /// </summary>
    /// <param name="isInUse">Says of a file that it need not be there any more.</param>
    public static Choice MainDefault(ObjectState state, Func<string, bool>? isInUse = null)
    {
        var file = state.OwnEffects is null ? SameNameFile(state) : null;
        return new Choice(File.Exists(file) || (file is not null && isInUse?.Invoke(file) == true) ? file : state.DefaultEffect);
    }

    /// <summary>
    /// The effect part of the first entry of a DefaultEffect annotation ("self=hide; Mirror*.x=a.fx; *=none;") that fits the
    /// object; null when none does.
    /// </summary>
    /// <param name="file">Name of the object's file, without folder.</param>
    /// <param name="isSelf">Whether the object is the one that has the effect with the annotation.</param>
    public static string? FindDefault(string text, string file, bool isSelf)
    {
        foreach (var entry in text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (entry.Split('=', 2, StringSplitOptions.TrimEntries) is [var pattern, var effect]
                && (pattern.Equals("self", StringComparison.OrdinalIgnoreCase) ? isSelf : FileSystemName.MatchesSimpleExpression(pattern, file)))
            {
                return effect;
            }
        }

        return null;
    }

    /// <summary>Whether an object gets the same there as on the main screen when nobody chooses anything.</summary>
    public static bool IsMainDefault(string annotation, ObjectState state, bool isSelf) =>
        "main_default".Equals(FindDefault(annotation, Path.GetFileName(state.File), isSelf), StringComparison.OrdinalIgnoreCase);

    /// <summary>The annotation for the user, with the files in full, as MME shows it.</summary>
    public static string Shown(string annotation, string folder) => string.Concat(annotation.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(entry =>
        (entry.Split('=', 2, StringSplitOptions.TrimEntries) is [var pattern, var effect] && effect.ToUpperInvariant() is not ("" or "NONE" or "HIDE" or "MAIN_DEFAULT")
            ? $"{pattern}={EffectPath.Full(effect, folder)}" : entry) + "; "));

    /// <param name="annotation">DefaultEffect.</param>
    /// <param name="folder">Of the effect that declares the offscreen target; paths start there.</param>
    public static Choice Default(string annotation, string folder, ObjectState state, bool isSelf, Func<string, bool>? isInUse = null) =>
        FindDefault(annotation, Path.GetFileName(state.File), isSelf) switch
        {
            null => default,
            var effect when effect.Equals("none", StringComparison.OrdinalIgnoreCase) => default,
            var effect when effect.Equals("hide", StringComparison.OrdinalIgnoreCase) => new Choice(null, true),
            var effect when effect.Equals("main_default", StringComparison.OrdinalIgnoreCase) => MainDefault(state, isInUse),
            var effect when ForeignPath.Is(effect) => new Choice(null, Refused: effect),
            var effect => new Choice(EffectPath.Full(effect, folder)),
        };
}
