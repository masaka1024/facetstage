namespace FacetStage.Viewer;

/// <summary>Asks for numbers, a yes or a choice in a small window, which goes on giving messages to the window behind it: something else can come meanwhile that the answer was not meant for.</summary>
/// <param name="owner">Of the small windows.</param>
/// <param name="say">Tells the user something without a window in his way.</param>
internal sealed class NumberAsking(Editor editor, IMainDialogs dialogs, IWin32Window owner, Action<string> say)
{
    /// <returns>Null also when the project is another one than when the question came.</returns>
    public NumbersAnswer? Ask(NumbersQuestion question) => ForThis(() => dialogs.AskNumbers(owner, question), question.Rows.Length > 0 ? Texts.AskedForSomethingElse : Texts.AnsweredForSomethingElse);

    /// <param name="yes">What the button says that does it.</param>
    /// <returns>Whether the user wants it, and the project is still the one that he was asked about.</returns>
    public bool Ask(string question, string yes) => ForThis(() => dialogs.Ask(owner, question, yes) ? question : null, Texts.AnsweredForSomethingElse) is not null;

    /// <param name="choices">What the buttons say; the last does nothing.</param>
    /// <returns>One of them; null for the last, and when the project is another one than when the question came.</returns>
    public string? Choose(string heading, string text, params string[] choices) =>
        ForThis(() => dialogs.AskChoice(owner, heading, text, choices) is var chosen && chosen < choices.Length - 1 ? choices[chosen] : null, Texts.AnsweredForSomethingElse);

    /// <summary>Any other small window.</summary>
    /// <param name="ask">Gives null when the user has changed his mind.</param>
    /// <returns>Null also when the project is another one than when the question came.</returns>
    public T? Answer<T>(Func<T?> ask) where T : class => ForThis(ask, Texts.AnsweredForSomethingElse);

    /// <param name="ask">Gives null when the user has changed his mind.</param>
    /// <param name="other">Said when the answer is for something that is no more.</param>
    private T? ForThis<T>(Func<T?> ask, string other) where T : class
    {
        var (edited, before) = (editor.Edit, editor.Edit!.Document);
        var answer = ask();
        if (editor.CanEdit && editor.Edit == edited && ReferenceEquals(editor.Edit!.Document, before))
        {
            return answer;
        }

        if (answer is not null)
        {
            say(other);
        }

        return null;
    }
}
