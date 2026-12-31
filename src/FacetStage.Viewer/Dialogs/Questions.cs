using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// The dialogs, and whether one is open. A dialog goes on giving messages to the window behind it: a file can be dropped there, something that was on its way arrives, or Windows ends the
/// window. Whatever would begin something new asks here first, so that an answer always belongs to what was asked.
/// </summary>
internal sealed class Questions(IMainDialogs dialogs) : IMainDialogs
{
    private int _open;

    public bool AreOpen => _open > 0;

    /// <summary>The first one is about to open: whatever would stand before it has to go now.</summary>
    public event Action? Beginning;

    /// <summary>The last one was answered.</summary>
    public event Action? Ended;

    /// <summary>
    /// The window is gone. Nothing is asked any more, and an answer that comes now changes nothing: all is as if it had not been given. Only that the project is to be saved still counts.
    /// </summary>
    public bool AreOver { get; set; }

    public string? AskProject(IWin32Window owner, string? folder) => While(() => dialogs.AskProject(owner, folder), null);

    public string? AskMmdFolder(IWin32Window owner, string? folder) => While(() => dialogs.AskMmdFolder(owner, folder), null);

    public string? AskSaveAs(IWin32Window owner, string file) => While(() => dialogs.AskSaveAs(owner, file), null);

    public SaveAnswer AskSave(IWin32Window owner, string project, bool isRestored) =>
        While(() => dialogs.AskSave(owner, project, isRestored), SaveAnswer.Cancel, answer => answer == SaveAnswer.Save);

    public LostWorkAnswer AskLostWork(IWin32Window owner, LostWork work) => While(() => dialogs.AskLostWork(owner, work), LostWorkAnswer.Later);

    public NumbersAnswer? AskNumbers(IWin32Window owner, NumbersQuestion question) => While(() => dialogs.AskNumbers(owner, question), null);

    public string? AskFile(IWin32Window owner, FileQuestion question) => While(() => dialogs.AskFile(owner, question), null);

    public FileAnswer? AskSaveFile(IWin32Window owner, FileQuestion question) => While(() => dialogs.AskSaveFile(owner, question), null);

    public string? AskFolder(IWin32Window owner, string title, string? folder) => While(() => dialogs.AskFolder(owner, title, folder), null);

    public bool AskComment(IWin32Window owner, string model, string comment) => While(() => dialogs.AskComment(owner, model, comment), false);

    public OrderAnswer? AskOrder(IWin32Window owner, OrderQuestion question) => While(() => dialogs.AskOrder(owner, question), null);

    public ParentAnswer? AskParent(IWin32Window owner, ParentQuestion question) => While(() => dialogs.AskParent(owner, question), null);

    public EnglishNames? AskEnglishNames(IWin32Window owner, EnglishNamesQuestion question) => While(() => dialogs.AskEnglishNames(owner, question), null);

    public string[]? AskToons(IWin32Window owner, ToonQuestion question) => While(() => dialogs.AskToons(owner, question), null);

    public int AskChoice(IWin32Window owner, string heading, string text, string[] choices) => While(() => dialogs.AskChoice(owner, heading, text, choices), choices.Length - 1);

    public bool Ask(IWin32Window owner, string question, string yes) => While(() => dialogs.Ask(owner, question, yes), false);

    public ExportAnswer? AskExport(IWin32Window owner, ExportQuestion question) => While(() => dialogs.AskExport(owner, question), null);

    public void ShowExport(IWin32Window owner, RunningExport export) => While(() =>
    {
        dialogs.ShowExport(owner, export);
        return true;
    }, true);

    public BakeAnswer? AskBake(IWin32Window owner, BakeQuestion question) => While(() => dialogs.AskBake(owner, question), null);

    public void ShowBake(IWin32Window owner, RunningExport running) => While(() =>
    {
        dialogs.ShowBake(owner, running);
        return true;
    }, true);

    public bool AskKeep(IWin32Window owner, string heading, string question) => While(() => dialogs.AskKeep(owner, heading, question), true);

    public void TellExported(IWin32Window owner, string text, string place) => While(() =>
    {
        dialogs.TellExported(owner, text, place);
        return true;
    }, true);

    public void Tell(IWin32Window owner, string title, string text) => While(() =>
    {
        dialogs.Tell(owner, title, text);
        return true;
    }, true);

    /// <param name="none">The answer that changes nothing.</param>
    /// <param name="alwaysCounts">Null for none.</param>
    private T While<T>(Func<T> ask, T none, Func<T, bool>? alwaysCounts = null)
    {
        if (AreOver)
        {
            return none;
        }

        if (_open++ == 0)
        {
            Beginning?.Invoke();
        }

        try
        {
            var answer = ask();
            return !AreOver || alwaysCounts?.Invoke(answer) == true ? answer : none;
        }
        finally
        {
            if (--_open == 0)
            {
                Ended?.Invoke();
            }
        }
    }
}
