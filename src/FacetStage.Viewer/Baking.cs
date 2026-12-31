using FacetStage.Edit;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>ベイク: asks what is needed, has it done by the <see cref="Baker"/> on a thread of its own, and says what came of it. The open project is only read.</summary>
internal sealed class Baking
{
    /// <summary>The name under which the last folder is remembered.</summary>
    private const string Kind = "Bake";

    private readonly PlayerSession _session;
    private readonly Editor _editor;
    private readonly PlaybackControl _playing;
    private readonly FileAsking _files;
    private readonly Questions _dialogs;
    private readonly Form _owner;
    private readonly PlayerSettings _settings;
    private readonly Messages _messages;

    /// <param name="files">Asks for the places.</param>
    public Baking(CommandTable commands, PlayerSession session, Editor editor, PlaybackControl playing, FileAsking files, Questions dialogs, Form owner, PlayerSettings settings, Messages messages)
    {
        (_session, _editor, _playing, _files, _dialogs, _owner, _settings, _messages) = (session, editor, playing, files, dialogs, owner, settings, messages);
        commands.Attach(Command.Bake, Bake, () => editor is { Edit.IsInGesture: false, IsOpening: false, IsReading: false, IsExporting: false } && session.Playback is not null);
    }

    private void Bake()
    {
        _playing.Halt();
        _editor.Settle();
        var project = _editor.Project!;

        // With all edits, also those that no picture has had yet, and as 名前を付けて保存 would write it. While that waits for a picture, Windows can bring something.
        var present = _session.Project!;
        present = present.With(_editor.ToSave(project, waits: true));
        if (!IsStillThere(project))
        {
            return;
        }

        // The one that is played still has the name under which it was opened.
        present = project.File is { } file ? present.At(file) : present;
        var options = _session.Options;
        var question = BakeQuestion.Of(present, options);
        while (_dialogs.AskBake(_owner, question) is { } answer && IsStillThere(project))
        {
            if (Prepare(project, present, options, answer) is { } wanted)
            {
                _editor.IsExporting = true;
                try
                {
                    Write(present, options, wanted);
                }
                finally
                {
                    _editor.IsExporting = false;
                }

                return;
            }

            if (!IsStillThere(project))
            {
                return;
            }

            // What was typed is not lost.
            question = question.After(answer);
        }
    }

    /// <summary>Asks for the places, and about the files that are there.</summary>
    /// <returns>Null when it cannot be done like this, which was said, or the user has changed his mind.</returns>
    private Wanted? Prepare(OpenProject project, Project present, PlayOptions options, BakeAnswer answer)
    {
        var home = Path.GetDirectoryName(project.File);
        var (pmm, folder, wasAsked) = ((string?)null, (string?)null, false);
        if (answer.WritesProject)
        {
            pmm = _files.SaveBeside(home, Kind, Texts.SaveBakedTitle, Texts.ProjectFilter, ".pmm", BakePlan.PmmNameOf(project.Name), [".pmm"]);

            // The window for names has asked about that one just now.
            (folder, wasAsked) = (Path.GetDirectoryName(pmm), File.Exists(pmm));
        }
        else
        {
            folder = _files.Folder(home, Kind, Texts.BakeFolderTitle);
        }

        if (folder is null || !IsStillThere(project))
        {
            return null;
        }

        var plan = answer.PlanFor(pmm, folder);
        var check = Baker().Check(present, plan, options);
        if (check.Refusal is { } refusal)
        {
            _dialogs.Tell(_owner, Texts.NotBaked, refusal);
            return null;
        }

        string[] others = [.. check.Replaced.Where(file => !wasAsked || !file.Equals(pmm, StringComparison.OrdinalIgnoreCase)).Select(file => Path.GetFileName(file))];
        return (others.Length == 0 || _dialogs.Ask(_owner, Texts.AskBakeOverwriting(others), Texts.OverwriteButton)) && IsStillThere(project) ? new Wanted(plan, check.Replaced) : null;
    }

    private void Write(Project present, PlayOptions options, Wanted wanted)
    {
        var (plan, baker) = (wanted.Plan, Baker());
        var running = new RunningExport(plan.Pmm ?? Viewer.Baker.MotionNamesOf(present.File, present.Document, plan.Models)[0], 2 * (plan.Last + 1));

        // It keeps the PC awake with its own thread.
        var task = Task.Factory.StartNew(() => baker.Run(present, plan, options, running.Tell, running.Cancelled, wanted.Replaced), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        running.Task = task;
        _owner.FormClosed += End;
        try
        {
            _dialogs.ShowBake(_owner, running);
        }
        finally
        {
            _owner.FormClosed -= End;
            End(null, null);
        }

        if (_dialogs.AreOver)
        {
            // Windows has ended the window. Nobody can be told anything, but a fault is still to be found.
            if (task.Exception?.InnerException is { } fault)
            {
                _settings.Errors.Write(fault);
            }

            return;
        }

        BakeResult result;
        try
        {
            result = task.GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            _dialogs.Tell(_owner, Texts.NotBaked, Speech.Details(ErrorText.InWindow(error, _settings.Errors)));
            return;
        }

        string[] names = [.. result.Files.Select(file => Path.GetFileName(file))];
        switch (result.End)
        {
            case BakeEnd.Done:
                _dialogs.TellExported(_owner, Texts.BakeIsDone(names, result.Warnings), result.Files[0]);
                break;
            case BakeEnd.Cancelled:
                _messages.Say(Texts.Lines([Texts.BakeCancelled, .. result.Warnings.Select(Speech.Details)]));
                break;
            default:
                _dialogs.Tell(_owner, names.Length == 0 ? Texts.NotBaked : Texts.BakedInPart, Texts.BakeHasFailed(result.Error!, names, result.Warnings));
                break;
        }

        // The window has gone while it was calculated, as Windows ends: the program goes with it, and must not leave anything half behind.
        void End(object? sender, FormClosedEventArgs? e)
        {
            if (!task.IsCompleted)
            {
                running.Cancel();
                Task.WaitAny(task);
            }
        }
    }

    private Baker Baker() => new() { KeepsAwake = _session.KeepsAwake, Log = _settings.Errors };

    /// <summary>While a question was open Windows can have ended the window, or the drawing can have failed.</summary>
    private bool IsStillThere(OpenProject project) => !_dialogs.AreOver && _editor.Project == project && _session.Project is not null;

    /// <param name="Replaced">What <see cref="BakeCheck.Replaced"/> has named, and the user has agreed to.</param>
    private sealed record Wanted(BakePlan Plan, IReadOnlyCollection<string> Replaced);
}
