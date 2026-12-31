using System.Reflection;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What works in the main window. A part that comes later attaches its commands here or itself, and with that its menu items, buttons and keys work.</summary>
internal static class WindowCommands
{
    /// <param name="takesFocus">Whether the windows beside the main one do when they open.</param>
    /// <returns>What takes dropped files.</returns>
    public static Dropping Attach(MainForm form, CommandTable commands, PlayerSession session, Editor editor, Saving saving, ModelSaving models, PlaybackControl playing, PanelEditing panels, Questions dialogs,
        Func<PmmDocument, PoseState?> poseOf, PlayerSettings settings, AutoSave? auto, Messages messages, bool takesFocus)
    {
        AttachProject(form, commands, editor, saving, dialogs);
        AttachFrames(form, commands, session, editor, playing);
        AttachEdits(form, commands, editor, panels);
        AttachModels(commands, editor);
        AttachEffects(commands, session);
        _ = new EffectEditing(form, commands, session, editor, dialogs, settings, messages.SayWhenFree, takesFocus);

        // Their commands hold them.
        Action<string> say = messages.Say;
        var asking = new NumberAsking(editor, dialogs, form, say);
        var files = new FileAsking(editor, asking, dialogs, form, settings, settings.Errors, messages.SayWhenFree, (text, begins) => messages.WaitMeanwhile(text, begins, editor.GiveUpReading));
        _ = new NumberEditing(commands, editor, asking, panels.Angles);
        _ = new KeyEditing(commands, editor, dialogs, form, asking, say);
        var objects = new ObjectEditing(commands, editor, files, asking, dialogs, form, () => panels.Options, poseOf, models, messages.SayWhenFree);
        _ = new DraftEditing(commands, editor, files, asking, dialogs, form, models, () => session.Project is not null, messages.SayWhenFree);
        var motions = new FileEditing(commands, editor, files, asking, say);
        _ = new FaceEditing(commands, editor, files, asking, messages.SayWhenFree);
        var backdrops = new BackdropEditing(commands, session, editor, files);
        _ = new SettingsEditing(commands, editor, asking);
        _ = new GravityEditing(commands, editor, asking, () => panels.Options);
        _ = new Exporting(commands, session, editor, playing, files, dialogs, form, settings, auto, messages, () => form.Codecs);
        _ = new Baking(commands, session, editor, playing, files, dialogs, form, settings, messages);
        return new Dropping(session, editor, objects, motions, backdrops, files, dialogs, messages, form.Open);
    }

    private static void AttachProject(MainForm form, CommandTable commands, Editor editor, Saving saving, IMainDialogs dialogs)
    {
        commands.Attach(Command.New, form.Create, CanOpen);
        commands.Attach(Command.Open, form.AskProject, CanOpen);
        commands.Attach(Command.Save, () => saving.Save(), CanSave);
        commands.Attach(Command.SaveAs, () => saving.SaveAs(), CanSave);
        commands.Attach(Command.Quit, form.Close);
        commands.Attach(Command.ChooseMmd, form.AskMmdFolder, CanOpen);
        commands.Attach(Command.PlaybackOnly, () => form.IsPlaybackOnly = !form.IsPlaybackOnly);
        commands.Attach(Command.EnglishMode, form.SwitchLanguage);
        commands.Attach(Command.About, () => dialogs.Tell(form, ProgramName.Shown, Texts.AboutProgram(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3))));
        commands.Attach(Command.AboutPhysics, () => dialogs.Tell(form, Texts.PhysicsMenuName, Texts.AboutPhysics));
        commands.Attach(Command.AboutEffects, () => dialogs.Tell(form, Texts.EffectMenu, Texts.AboutEffects));

        bool CanOpen() => !form.HasEnded && !editor.IsExporting;

        bool CanSave() => editor.Project is not null && !editor.IsOpening && !editor.IsExporting;
    }

    private static void AttachFrames(MainForm form, CommandTable commands, PlayerSession session, Editor editor, PlaybackControl playing)
    {
        commands.Attach(Command.Play, playing.PlayOrStop, () => session.Playback is not null && !editor.IsExporting);
        Go(Command.NextFrame, edit => edit.Frame + 1);
        Go(Command.PreviousFrame, edit => edit.Frame - 1);
        Go(Command.NextKey, edit => FrameSteps.NextKey(edit.Document, edit.Frame));
        Go(Command.KeyBefore, edit => FrameSteps.KeyBefore(edit.Document, edit.Frame));
        Go(Command.FirstFrame, _ => 0);
        Go(Command.LastFrame, edit => FrameSteps.LastKey(edit.Document));
        commands.Attach(Command.ShowCurrentFrame, form.Side.Timeline.View.ShowCurrentFrame, () => editor.Edit is not null);
        commands.Attach(Command.KeepFrame, () => form.Head.KeptBox.Show(editor.Edit!.Frame), () => editor.CanEdit);
        commands.Attach(Command.GoToKept, () => editor.GoTo((int)form.Head.KeptBox.Value), () => editor.CanEdit);

        void Go(Command command, Func<EditSession, int?> frame) => commands.Attach(command, () =>
        {
            editor.Settle();
            if (frame(editor.Edit!) is { } to)
            {
                editor.GoTo(to);
                playing.Look();
            }
        }, () => editor.CanEdit);
    }

    private static void AttachEdits(MainForm form, CommandTable commands, Editor editor, PanelEditing panels)
    {
        var timeline = form.Side.Timeline.View;
        commands.Attach(Command.Undo, editor.Undo, () => editor.CanEdit && editor.Edit!.UndoName is not null);
        commands.Attach(Command.Redo, editor.Redo, () => editor.CanEdit && editor.Edit!.RedoName is not null);
        commands.Attach(Command.Delete, () => editor.Do(Texts.DeletingKeys, document => KeyEdits.Delete(document, panels.Options.SetsCurves)), () => editor.CanEdit);

        // In MMD the button of each panel does it too. In camera mode it is for all rows whose names are chosen.
        commands.Attach(Command.Register, () => Register(PanelEditing.ModelOf(editor.Edit!.Document) is not null ? Texts.RegisteringBones
                : Chosen() is [var row] ? Texts.Registering(NameOf(row.Tracks[0])) : Texts.RegisteringRows, ToRegister),
            () => editor.CanEdit && ToRegister(editor.Edit!.Document).Length > 0);

        TrackRef[] ToRegister(PmmDocument document) => PanelEditing.ModelOf(document) is not null ? SelectedBones(document) : [.. Chosen().SelectMany(row => row.Tracks)];

        // The rows themselves are in the language of now.
        Wording NameOf(TrackRef track) => Wording.Of(() => TimelineRows.Of(editor.Edit!.Document).First(row => row.Tracks[0] == track).Name);

        TimelineRow[] Chosen() => [.. timeline.Rows.Where(row => row.IsSelected)];

        void Register(Wording name, Func<PmmDocument, TrackRef[]> tracks) =>
            editor.Do(name, document => KeyEdits.Register(document, tracks(document), document.Settings.CurrentFrame, panels.Options));
    }

    /// <summary>No edits, and possible also while the film plays.</summary>
    private static void AttachEffects(CommandTable commands, PlayerSession session)
    {
        commands.Attach(Command.ReloadTextures, session.ReloadTextures, () => session.Playback is not null);
        commands.Attach(Command.UpdateEffects, session.UpdateEffects, () => session.Playback is not null);
    }

    private static void AttachModels(CommandTable commands, Editor editor)
    {
        // A file that was saved in カメラ編 can have any number there.
        commands.Attach(Command.SwitchMode, () => editor.WorkOn(editor.Edit!.Document is { View: { IsEditingCamera: true, SelectedModel: var model }, Models.Length: var count } ? Math.Clamp(model, 0, count - 1) : null), HasModels);
        commands.Attach(Command.NextModel, () => editor.WorkOn(Step(editor.Edit!.Document, 1)), HasModels);
        commands.Attach(Command.PreviousModel, () => editor.WorkOn(Step(editor.Edit!.Document, -1)), HasModels);

        bool HasModels() => editor.CanEdit && !editor.Edit!.Document.Models.IsEmpty;
    }

    private static TrackRef[] SelectedBones(PmmDocument document) => PanelEditing.ModelOf(document) is not { } model ? []
        : [.. document.Models[model].Now.Bones.Select((bone, i) => (bone, i)).Where(item => item.bone.IsSelected).Select(item => new TrackRef(TrackKind.Bone, model, item.i))];

    /// <summary>As the Tab key of MMD: the camera, then the models in the order of drawing, and around again.</summary>
    /// <returns>Null for the camera.</returns>
    private static int? Step(PmmDocument document, int by)
    {
        int?[] places = [null, .. document.Models.Select((model, i) => (model.DrawOrder, i)).OrderBy(item => item.DrawOrder).Select(item => (int?)item.i)];
        return places[(Array.IndexOf(places, PanelEditing.ModelOf(document)) + by + places.Length) % places.Length];
    }
}
