using System.Text.RegularExpressions;

namespace FacetStage.Edit;

/// <summary>What the window speaks. Nothing of it goes into a project, a motion or any other file but the settings of this program.</summary>
public enum Language { Japanese, English }

/// <summary>
/// The language of all that is said to the user. Each text stands in both, one beside the other, so that none can be forgotten. Texts are made anew each time that they are asked for; so whoever keeps one keeps a
/// <see cref="Wording"/> when it is to change with the language.
/// </summary>
public static partial class Speech
{
    private static volatile Language _current;

    [ThreadStatic]
    private static Language? _here;

    /// <summary>Of the whole program. It can be switched while other threads have something to say: a text is then in one of the two.</summary>
    public static Language Current
    {
        get => _here ?? _current;
        set => _current = value;
    }

    public static bool IsEnglish => Current == Language.English;

    public static string Say(string japanese, string english) => IsEnglish ? english : japanese;

    /// <summary>What <paramref name="saying"/> gives in this language, whatever the program speaks; for this thread alone.</summary>
    public static T In<T>(Language language, Func<T> saying)
    {
        var before = _here;
        _here = language;
        try
        {
            return saying();
        }
        finally
        {
            _here = before;
        }
    }

    /// <summary>
    /// The language to begin with. Who has never chosen gets that of Windows, and English when that is not Japanese.
    /// </summary>
    /// <param name="chosen">As the settings have it; null when they do not.</param>
    /// <param name="ofWindows">In two letters, as "ja".</param>
    public static Language AtStart(Language? chosen, string ofWindows) => chosen ?? (ofWindows == "ja" ? Language.Japanese : Language.English);

    /// <summary>
    /// What reading files, drawing and effects say exists in Japanese alone, but for each <see cref="Formats.Notice"/>. In the English window it gets a heading that says so, and the name of a file or a bone alone does not count. The heading is put here and
    /// nowhere else, by the sentence of the window that takes the reason in; whatever hands a reason on, such as an error, does so without. A refusal of an edit is such a sentence itself, and can be the
    /// reason in another one: it has its heading already, at the right place.
    /// </summary>
    public static string Details(string? reason) => reason is null ? "" : IsEnglish && Formats.Notice.EnglishOf(reason) is { } english ? english : IsEnglish && HasJapanese(reason) && !reason.Contains(Heading, StringComparison.Ordinal) ? $"{Heading} {reason}" : reason;

    private const string Heading = "Details (in Japanese):";

    /// <summary>
    /// Marks an error of .NET whose text is one of ours. The Japanese ones can be told from those of .NET by their letters, the English ones cannot.
    /// </summary>
    public static T Ours<T>(T error) where T : Exception
    {
        error.Data[typeof(Speech).FullName!] = true;
        return error;
    }

    public static bool IsOurs(Exception error) => error is EditException || error.Data.Contains(typeof(Speech).FullName!) || !Formats.FileProblem.IsEnglish(error.Message);

    /// <summary>Whether there is Japanese outside of the names in it, which stand in marks.</summary>
    public static bool HasJapanese(string text) => Japanese().IsMatch(Names().Replace(text, ""));

    [GeneratedRegex(@"[\u3001-\u30ff\u4e00-\u9fff\uff01-\uffef]")]
    private static partial Regex Japanese();

    [GeneratedRegex("\"[^\"]*\"|「[^」]*」")]
    private static partial Regex Names();
}

/// <summary>A text that is kept for a while, in both languages. It turns into the one that is spoken when it is shown.</summary>
public sealed class Wording(string japanese, string english) : IEquatable<Wording>
{
    /// <summary>One that is composed of others.</summary>
    public static Wording Of(Func<string> saying) => new(Speech.In(Language.Japanese, saying), Speech.In(Language.English, saying));

    public string In(Language language) => language == Language.English ? english : japanese;

    /// <summary>Whether this is what the text says, in whichever language that was.</summary>
    public bool Says(string text) => text == japanese || text == english;

    public override string ToString() => Speech.Say(japanese, english);

    public bool Equals(Wording? other) => other is not null && (other.In(Language.Japanese), other.In(Language.English)) == (japanese, english);

    public override bool Equals(object? obj) => Equals(obj as Wording);

    public override int GetHashCode() => (japanese, english).GetHashCode();

    public static implicit operator string(Wording wording) => wording.ToString();

    /// <summary>What is the same in both, as a name out of a file. A text of the present language is no such thing; so none turns into this by itself.</summary>
    public static Wording Same(string text) => new(text, text);
}
