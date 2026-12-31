using System.Runtime.CompilerServices;

namespace FacetStage.Formats;

/// <summary>
/// What reading, playing and writing a project say to the user, in both languages. The text that goes through the program is the Japanese one, as ever; the window finds the English one for it when it shows it,
/// see Speech.Details, and so it also turns when the language is changed. Only the very text that <see cref="Of"/> gave has one: who puts it into another text has to say that one in both languages too.
/// </summary>
public static class Notice
{
    private static readonly ConditionalWeakTable<string, string> English = [];

    /// <returns>The Japanese one.</returns>
    public static string Of(string japanese, string english)
    {
        English.AddOrUpdate(japanese, english);
        return japanese;
    }

    /// <summary>A name in an English sentence.</summary>
    public static string Named(string name) => name.Length == 0 ? "(no name)" : $"\"{name}\"";

    /// <summary>Null when it exists in Japanese alone.</summary>
    public static string? EnglishOf(string text) => English.TryGetValue(text, out var english) ? english : null;
}

/// <summary>A part of a <see cref="Notice"/>.</summary>
public readonly record struct Both(string Japanese, string English)
{
    public static implicit operator Both((string Japanese, string English) text) => new(text.Japanese, text.English);
}
