using System.ComponentModel;
using System.Diagnostics;
using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

internal enum SaveAnswer { Save, Discard, Cancel }

internal enum LostWorkAnswer { Later, Restore, Discard }

/// <summary>What the main window asks and says in windows of their own. Tests answer without one.</summary>
internal interface IMainDialogs
{
    /// <param name="folder">Where to begin; null for where it was the last time.</param>
    /// <returns>A PMM; null when the user has changed his mind.</returns>
    string? AskProject(IWin32Window owner, string? folder);

    /// <param name="folder">What to propose, or null.</param>
    /// <returns>A folder in which MMD is; null when the user does not want to say it now.</returns>
    string? AskMmdFolder(IWin32Window owner, string? folder);

    /// <summary>Asks itself before it gives a file that is there already.</summary>
    /// <param name="file">What to propose: a full path, or only a name.</param>
    /// <returns>A PMM; null when the user has changed his mind.</returns>
    string? AskSaveAs(IWin32Window owner, string file);

    /// <param name="project">Its name, for the user.</param>
    /// <param name="isRestored">It was brought back from the auto-save, which goes when it is not saved.</param>
    SaveAnswer AskSave(IWin32Window owner, string project, bool isRestored);

    LostWorkAnswer AskLostWork(IWin32Window owner, LostWork work);

    /// <returns>Null when the user has changed his mind.</returns>
    NumbersAnswer? AskNumbers(IWin32Window owner, NumbersQuestion question);

    /// <returns>A full path; null when the user has changed his mind.</returns>
    string? AskFile(IWin32Window owner, FileQuestion question);

    /// <summary>For a file that is to be written. Asks itself before it gives one that is there already.</summary>
    /// <inheritdoc cref="AskFile"/>
    FileAnswer? AskSaveFile(IWin32Window owner, FileQuestion question);

    /// <summary>For files whose names the program knows itself.</summary>
    /// <param name="folder">Where to begin; null for where Windows was the last time.</param>
    /// <returns>A full path; null when the user has changed his mind.</returns>
    string? AskFolder(IWin32Window owner, string title, string? folder);

    /// <summary>What the author says about a model.</summary>
    /// <returns>Whether the user still wants it.</returns>
    bool AskComment(IWin32Window owner, string model, string comment);

    /// <returns>Null when the user has changed his mind; so in the next.</returns>
    OrderAnswer? AskOrder(IWin32Window owner, OrderQuestion question);

    ParentAnswer? AskParent(IWin32Window owner, ParentQuestion question);

    EnglishNames? AskEnglishNames(IWin32Window owner, EnglishNamesQuestion question);

    /// <returns>The ten names; null when the user has changed his mind.</returns>
    string[]? AskToons(IWin32Window owner, ToonQuestion question);

    /// <summary>One of several things.</summary>
    /// <param name="choices">What the buttons say. The first is the usual one; the last does nothing, and is meant when the window is closed.</param>
    /// <returns>Which one, from 0.</returns>
    int AskChoice(IWin32Window owner, string heading, string text, string[] choices);

    /// <param name="yes">What the button says that does it.</param>
    bool Ask(IWin32Window owner, string question, string yes);

    void Tell(IWin32Window owner, string title, string text);

    /// <summary>How a film is to be written.</summary>
    /// <returns>Null when the user has changed his mind.</returns>
    ExportAnswer? AskExport(IWin32Window owner, ExportQuestion question);

    /// <summary>Shows how far a film is and lets the user stop it. Returns when it has ended, or Windows ends the program.</summary>
    void ShowExport(IWin32Window owner, RunningExport export);

    /// <summary>What of a project is to be baked, and into what.</summary>
    /// <returns>Null when the user has changed his mind.</returns>
    BakeAnswer? AskBake(IWin32Window owner, BakeQuestion question);

    /// <summary>As <see cref="ShowExport"/>, for a bake.</summary>
    void ShowBake(IWin32Window owner, RunningExport running);

    /// <summary>Whether what there is of a film shall stay.</summary>
    bool AskKeep(IWin32Window owner, string heading, string question);

    /// <summary>A film, a picture or what was baked is there; the user can have its folder opened.</summary>
    /// <param name="place">The file, or the folder of the pictures.</param>
    void TellExported(IWin32Window owner, string text, string place);
}

internal sealed class MainDialogs : IMainDialogs
{
    public string? AskProject(IWin32Window owner, string? folder)
    {
        using var dialog = new OpenFileDialog { Title = Texts.OpenTitle, Filter = Texts.ProjectFilter, InitialDirectory = folder ?? "" };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    public string? AskMmdFolder(IWin32Window owner, string? folder)
    {
        using var dialog = new MmdFolderForm(folder);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Folder : null;
    }

    public string? AskSaveAs(IWin32Window owner, string file)
    {
        using var dialog = new SaveFileDialog
        {
            Title = Texts.SaveTitle, Filter = Texts.ProjectFilter, DefaultExt = "pmm", FileName = Path.GetFileName(file), InitialDirectory = Path.GetDirectoryName(file) ?? "",
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    public SaveAnswer AskSave(IWin32Window owner, string project, bool isRestored)
    {
        var (save, discard) = (new TaskDialogButton(Texts.SaveButton), new TaskDialogButton(Texts.DiscardButton));
        var answer = Show(owner, Texts.AskSave(project, isRestored), "", true, save, discard, new TaskDialogButton(Texts.CancelButton));
        return answer == save ? SaveAnswer.Save : answer == discard ? SaveAnswer.Discard : SaveAnswer.Cancel;
    }

    public LostWorkAnswer AskLostWork(IWin32Window owner, LostWork work)
    {
        var (restore, discard) = (new TaskDialogButton(Texts.RestoreButton), new TaskDialogButton(Texts.DeleteButton));
        var answer = Show(owner, Texts.LostWorkFound, Texts.AskLostWork(work), true, restore, discard, new TaskDialogButton(Texts.LaterButton));
        return answer == restore ? LostWorkAnswer.Restore : answer == discard ? LostWorkAnswer.Discard : LostWorkAnswer.Later;
    }

    public NumbersAnswer? AskNumbers(IWin32Window owner, NumbersQuestion question)
    {
        using var dialog = new NumbersForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public string? AskFile(IWin32Window owner, FileQuestion question)
    {
        using var dialog = new OpenFileDialog { Title = question.Title, Filter = question.Filter, InitialDirectory = question.Folder ?? "" };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    public FileAnswer? AskSaveFile(IWin32Window owner, FileQuestion question)
    {
        // Without an ending the first one of the filter is added.
        using var dialog = new SaveFileDialog { Title = question.Title, Filter = question.Filter, FileName = question.Name, InitialDirectory = question.Folder ?? "", AddExtension = true };
        return dialog.ShowDialog(owner) == DialogResult.OK ? new FileAnswer(dialog.FileName, dialog.FilterIndex - 1) : null;
    }

    public string? AskFolder(IWin32Window owner, string title, string? folder)
    {
        using var dialog = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true, InitialDirectory = folder ?? "" };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    public bool AskComment(IWin32Window owner, string model, string comment)
    {
        using var dialog = new CommentForm(model, comment);
        return dialog.ShowDialog(owner) == DialogResult.OK;
    }

    public OrderAnswer? AskOrder(IWin32Window owner, OrderQuestion question)
    {
        using var dialog = new OrderForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public ParentAnswer? AskParent(IWin32Window owner, ParentQuestion question)
    {
        using var dialog = new ParentForm(question);
        return dialog.ShowDialog(owner) is DialogResult.OK or DialogResult.Yes ? dialog.Answer : null;
    }

    public EnglishNames? AskEnglishNames(IWin32Window owner, EnglishNamesQuestion question)
    {
        using var dialog = new EnglishNamesForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public string[]? AskToons(IWin32Window owner, ToonQuestion question)
    {
        using var dialog = new ToonForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public int AskChoice(IWin32Window owner, string heading, string text, string[] choices)
    {
        TaskDialogButton[] buttons = [.. choices.Select(choice => new TaskDialogButton(choice))];
        return Array.IndexOf(buttons, Show(owner, heading, text, true, buttons)) is >= 0 and var chosen ? chosen : choices.Length - 1;
    }

    public bool Ask(IWin32Window owner, string question, string yes)
    {
        var accept = new TaskDialogButton(yes);
        return Show(owner, "", question, false, accept, new TaskDialogButton(Texts.CancelButton)) == accept;
    }

    public void Tell(IWin32Window owner, string title, string text) => Show(owner, title, text, true, new TaskDialogButton(Texts.CloseBoxButton));

    public ExportAnswer? AskExport(IWin32Window owner, ExportQuestion question)
    {
        using var dialog = new ExportForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public void ShowExport(IWin32Window owner, RunningExport export)
    {
        using var dialog = new ExportProgressForm(export);
        dialog.ShowDialog(owner);
    }

    public BakeAnswer? AskBake(IWin32Window owner, BakeQuestion question)
    {
        using var dialog = new BakeForm(question);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Answer : null;
    }

    public void ShowBake(IWin32Window owner, RunningExport running)
    {
        using var dialog = new ExportProgressForm(running, isBake: true);
        dialog.ShowDialog(owner);
    }

    public bool AskKeep(IWin32Window owner, string heading, string question)
    {
        // To close it deletes nothing.
        var delete = new TaskDialogButton(Texts.DeleteButton);
        return Show(owner, heading, question, true, new TaskDialogButton(Texts.KeepButton), delete) != delete;
    }

    public void TellExported(IWin32Window owner, string text, string place)
    {
        var folder = new TaskDialogButton(Texts.OpenFolderButton);
        if (Show(owner, "", text, false, folder, new TaskDialogButton(Texts.CloseBoxButton)) != folder)
        {
            return;
        }

        try
        {
            // A file is marked in its folder.
            var isFolder = Directory.Exists(place);
            Process.Start(new ProcessStartInfo("explorer.exe", isFolder ? $"\"{place}\"" : $"/select,\"{place}\""))?.Dispose();
        }
        catch (Win32Exception)
        {
            // The text has said where it is.
        }
    }

    /// <param name="isFirstUsual">Whether the Enter key means the first button. Else it is the last, which changes nothing.</param>
    private static TaskDialogButton Show(IWin32Window owner, string heading, string text, bool isFirstUsual, params TaskDialogButton[] buttons)
    {
        using (var dialog = LongTextForm.InPlaceOfBox(heading, text, isFirstUsual, [.. buttons.Select(button => button.Text!)]))
        {
            if (dialog is not null)
            {
                dialog.ShowDialog(owner);
                return buttons[dialog.Chosen];
            }
        }

        var page = new TaskDialogPage
        {
            Caption = ProgramName.Shown, Heading = heading, Text = text, AllowCancel = true, SizeToContent = true,
            DefaultButton = isFirstUsual ? buttons[0] : buttons[^1],
        };
        foreach (var button in buttons)
        {
            page.Buttons.Add(button);
        }

        return TaskDialog.ShowDialog(owner, page);
    }
}
