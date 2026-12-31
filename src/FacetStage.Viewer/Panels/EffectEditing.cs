using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// エフェクト割当 and ログウインドウ: opens the two windows, and does what the user wants in the first one. All of it are <see cref="EffectEdits"/>, by way of <see cref="Editor.EditEffects"/>; the window itself
/// only shows and chooses.
/// </summary>
internal sealed class EffectEditing
{
    /// <summary>The kind for <see cref="FileAsking"/>. MMD has no folder for effects; MME begins in that of the last one.</summary>
    private const string Kind = "Effect";

    private readonly MainForm _main;
    private readonly CommandTable _commands;
    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly PlayerSettings _settings;
    private readonly Questions _dialogs;
    private readonly NumberAsking _asking;
    private readonly FileAsking _files;
    private readonly Action<string> _sayInMain;
    private readonly bool _takesFocus;
    private EffectForm? _form;
    private EffectLogForm? _logForm;
    private Size? _size, _logSize;

    /// <param name="say">Tells the user something in the main window.</param>
    public EffectEditing(MainForm main, CommandTable commands, PlayerSession session, Editor editor, Questions dialogs, PlayerSettings settings, Action<string> say, bool takesFocus)
    {
        (_main, _commands, _session, _editor, _settings, _dialogs, _sayInMain, _takesFocus) = (main, commands, session, editor, settings, dialogs, say, takesFocus);
        var owner = new Owner(this);
        _asking = new NumberAsking(editor, dialogs, owner, Say);
        _files = new FileAsking(editor, _asking, dialogs, owner, settings, settings.Errors, Say);
        session.EffectNoted += Log.Add;
        var (soon, logSoon) = (new Soon(main, () => _form?.Refill()), new Soon(main, () => _logForm?.Refill()));
        session.TargetsChanged += soon.Ask;
        session.Ended += soon.Ask;
        Log.Changed += logSoon.Ask;
        editor.Refused += reason => _form?.Say(reason);
        commands.Refreshed += () => _form?.ShowState();
        commands.Attach(Command.AssignEffects, () => _form = Open(_form, () => new EffectForm(this, commands, dialogs, _size ?? EffectForm.Usual, takesFocus), form => (_size, _form) = (form.Unscaled, null)));
        commands.Attach(Command.EffectLog, () => _logForm = Open(_logForm, () => new EffectLogForm(Log, commands, dialogs, _logSize ?? EffectLogForm.Usual, takesFocus), form => (_logSize, _logForm) = (form.Unscaled, null)));
    }

    public EffectLog Log { get; } = new();

    /// <summary>What the last picture had; null without a project.</summary>
    public EffectsInUse? Now => _session.Effects;

    public bool UsesEffects => _settings.Options.UsesEffects;

    /// <summary>As with all other edits that a drag must not be mixed with.</summary>
    public bool CanEdit => _files.CanDo && Now is not null;

    /// <summary>Whether a question is open. It stops only its own window, and what it asks about must not change meanwhile.</summary>
    public bool IsAsking => _dialogs.AreOpen;

    /// <returns>Whether it is another project than that of the other document.</returns>
    public static bool IsAnother(PmmDocument? document, PmmDocument now) => document is null || !now.IsOfSameProject(document);

    public string? AskEffect() => _files.Open(Kind, Texts.ChooseEffectTitle, Texts.EffectFilter);

    public Task Assign(string tab, IReadOnlyList<EffectRow> rows, string file) =>
        EditMany(Texts.AssigningEffect, (content, automatic, notes) => EffectEdits.Assign(content, tab, PlacesOf(rows, content.Document), file, automatic, notes));

    public Task Remove(string tab, IReadOnlyList<EffectRow> rows) =>
        EditMany(Texts.RemovingEffect, (content, automatic, notes) => EffectEdits.Remove(content, tab, PlacesOf(rows, content.Document), automatic, notes));

    public Task Show(string tab, IReadOnlyList<EffectRow> rows, bool isShown) =>
        EditMany(isShown ? Texts.ShowingEffect : Texts.HidingEffect, (content, automatic, notes) => EffectEdits.Hide(content, tab, PlacesOf(rows, content.Document), isShown, automatic, notes));

    /// <param name="rows">Whole objects.</param>
    public Task<bool> Reset(string tab, IReadOnlyList<EffectRow> rows) => _editor.EditEffects(
        Texts.ResettingEffect, (content, automatic) => PlacesOf(rows, content.Document).Aggregate(content, (changed, place) => EffectEdits.Reset(changed, tab, place.Id, automatic)), readsAgain: true);

    /// <summary>設定を読込.</summary>
    public async Task LoadAll()
    {
        if (_files.Open(Kind, Texts.LoadAssignmentTitle, Texts.AssignmentFilter) is not { } file || !_files.CanCome(file) || await _files.Read(file, _ => EffectFiles.ReadList(file)) is not { } list)
        {
            return;
        }

        var notes = new List<string>(list.Warnings.Select(Speech.Details));
        await SayAfter(_editor.EditEffects(Texts.LoadingAssignment, (content, automatic) => EffectEdits.ReplaceAll(content, list, automatic, notes)), notes);
    }

    /// <summary>設定を保存.</summary>
    public void SaveAll()
    {
        if (_files.Save(Kind, Texts.SaveAssignmentTitle, Texts.AssignmentFilter, ".emm", [".emm"]) is not { } file)
        {
            return;
        }

        // That of the project itself is no other file for the next save.
        if (_editor.Project is not { File: { } project, Saver: var saver } || !OutputFiles.IsSame(file, ProjectSaver.ListOf(Path.GetFullPath(project))))
        {
            Write(file, content => EffectFiles.Save(file, EffectEdits.Complete(content, _session.AutomaticEffects)));
        }
        else if (saver.ListChangedOutside(project) is not { } changed || _asking.Ask(Texts.AskOverwritingOutside(changed), Texts.OverwriteButton))
        {
            Write(file, content => saver.SaveList(project, file, EffectEdits.Complete(content, _session.AutomaticEffects)));
        }
    }

    /// <summary>モデル単位で設定読込.</summary>
    public async Task LoadObject(string tab, EffectRow row)
    {
        if (_files.Open(Kind, Texts.LoadObjectTitle, Texts.ObjectEffectsFilter) is not { } file || !_files.CanCome(file) || await _files.Read(file, _ => EffectFiles.ReadObject(file)) is not { } data)
        {
            return;
        }

        var notes = new List<string>();
        await SayAfter(
            _editor.EditEffects(Texts.LoadingObjectEffects, (content, automatic) => PlacesOf([row], content.Document) is [var place]
                ? EffectEdits.ApplyEmd(content, tab, place.Id, data, Path.GetDirectoryName(file)!, automatic, notes) : content),
            notes);
    }

    /// <summary>モデル単位で設定保存.</summary>
    public void SaveObject(string tab, EffectRow row)
    {
        if (_files.SaveNamed(Kind, Texts.SaveObjectTitle, Texts.ObjectEffectsFilter, ".emd", row.Name, [".emd"]) is { } file)
        {
            Write(file, content =>
            {
                if (PlacesOf([row], content.Document) is [var place])
                {
                    EffectFiles.Save(file, EffectEdits.EmdOf(content, tab, place.Id, Path.GetDirectoryName(file)!, _session.AutomaticEffects));
                }
            });
        }
    }

    /// <summary>What was typed in the main window counts, as if the mouse had gone somewhere else there.</summary>
    public void ConfirmTyped()
    {
        if (!_dialogs.AreOpen)
        {
            _main.ConfirmTyped();
        }
    }

    /// <summary>The lines are from the last picture, and the order can be another since.</summary>
    private static EffectPlace[] PlacesOf(IReadOnlyList<EffectRow> rows, PmmDocument document)
    {
        var ids = ProjectEffects.IdsOf(document).ToDictionary(o => EffectRows.KeyOf(document, o.Key), o => o.Value);
        return [.. rows.Where(row => row.Object is null || ids.ContainsKey(row.Object.Value)).Select(row => new EffectPlace(row.Object is { } key ? ids[key] : EmmTab.DefaultId, row.Material))];
    }

    /// <summary>Once for each window: when it is open already it comes to the front.</summary>
    private T Open<T>(T? present, Func<T> make, Action<T> closed) where T : BesideForm
    {
        if (present is not null)
        {
            if (_takesFocus)
            {
                present.WindowState = present.WindowState == FormWindowState.Minimized ? FormWindowState.Normal : present.WindowState;
                present.Activate();
            }

            return present;
        }

        var form = make();
        form.FormClosed += (_, _) => closed(form);
        form.ShowBeside(_main);
        return form;
    }

    private void Write(string file, Action<ProjectContent> write)
    {
        try
        {
            write(new ProjectContent(_editor.Edit!.Document, _editor.Edit.Effects));
            Say(Texts.IsSaved(Path.GetFileName(file)));
        }
        catch (EditException error)
        {
            Say(error.Message);
        }
    }

    private Task EditMany(Wording name, Func<ProjectContent, AutomaticEffects?, List<string>, ProjectContent> change)
    {
        var notes = new List<string>();
        return SayAfter(_editor.EditEffects(name, (content, automatic) => change(content, automatic, notes)), notes);
    }

    /// <summary>What was left out, of a file or of what was chosen, when the rest is there. A refusal has said itself.</summary>
    private async Task SayAfter(Task<bool> edit, List<string> notes)
    {
        if (await edit && notes.Count > 0)
        {
            Say(string.Join(Environment.NewLine, notes.Distinct()));
        }
    }

    private void Say(string text)
    {
        if (_form is { } form)
        {
            form.Say(text);
        }
        else
        {
            _sayInMain(text);
        }
    }

    /// <summary>The small windows belong to the one that is open, so that they stand before it.</summary>
    private sealed class Owner(EffectEditing editing) : IWin32Window
    {
        public nint Handle => ((Form?)editing._form ?? editing._main).Handle;
    }
}
