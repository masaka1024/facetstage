using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// Motions, poses and a sound come into the project from files, each as one step, and what is selected goes into files. What a motion does is the business of <see cref="MotionFiles"/>. Nothing
/// changes before all is read.
/// </summary>
internal sealed class FileEditing
{
    private const string MotionFolder = "Motion", PoseFolder = "Pose", SoundFolder = "Wave";

    private readonly Editor _editor;
    private readonly FileAsking _files;
    private readonly NumberAsking _asking;
    private readonly Action<string> _say;

    /// <param name="say">Tells the user something without a window in his way.</param>
    public FileEditing(CommandTable commands, Editor editor, FileAsking files, NumberAsking asking, Action<string> say)
    {
        (_editor, _files, _asking, _say) = (editor, files, asking, say);
        Load(Command.LoadMotion, MotionFolder, Texts.MotionTitle, Texts.MotionFilter, LoadMotion);
        Load(Command.LoadPose, PoseFolder, Texts.PoseTitle, Texts.PoseFilter, LoadPose, () => Model is not null);
        Load(Command.LoadSound, SoundFolder, Texts.SoundFileTitle, Texts.SoundFilter, LoadSound);
        commands.Attach(Command.SaveMotion, SaveMotion, () => files.CanDo);
        commands.Attach(Command.SavePose, SavePose, () => files.CanDo && Model is not null);

        void Load(Command command, string kind, string title, string filter, Func<string, Task<bool>> load, Func<bool>? canRun = null) => commands.Attach(command, async () =>
        {
            if (files.Open(kind, title, filter) is { } file)
            {
                await load(file);
            }
        }, () => files.CanDo && canRun?.Invoke() != false);
    }

    private PmmDocument Document => _editor.Edit!.Document;

    private int? Model => PanelEditing.ModelOf(Document);

    /// <summary>For the model that is worked on, or in camera mode for camera, light and self shadow. What comes of it stands in the window.</summary>
    /// <returns>Whether the project has it now.</returns>
    public async Task<bool> LoadMotion(string file)
    {
        if (!_files.CanBeRead(file) || await _files.Read(file, _ => Read(file, VmdReader.Read)) is not { } motion || !_files.CanDo)
        {
            return false;
        }

        if (Model is not { } model)
        {
            return Do(Texts.LoadingMotion, (document, _) => MotionFiles.LoadCamera(document, motion, document.Settings.CurrentFrame));
        }

        // As MMD, but not for one of the camera: that is refused anyway.
        var isForModels = motion is not { Bones.IsEmpty: true, Morphs.IsEmpty: true, Display.IsEmpty: true };
        if (isForModels && !MotionFiles.IsMadeFor(Document.Models[model], motion) && !_asking.Ask(Texts.AskMotionOfAnother(motion.ModelName), Texts.OkButton))
        {
            return false;
        }

        // Together with the keys one step.
        var setsMode = false;
        if (BakeEdits.NeedsOnOffMode(Document, model, motion))
        {
            var why = Texts.Joined(Texts.MarksDoNotCount, BakeEdits.HasMarksElsewhere(Document, model) ? Texts.OtherMarksCountToo : "");
            if (_asking.Choose(Texts.AskOnOffMode, why, Texts.SetOnOffAndLoad, Texts.LoadWithoutOnOff, Texts.CancelButton) is not { } answer)
            {
                return false;
            }

            setsMode = answer == Texts.SetOnOffAndLoad;
        }

        return Do(Texts.LoadingMotion, (document, notes) =>
        {
            var loaded = MotionFiles.LoadMotion(document, model, motion, document.Settings.CurrentFrame, notes);
            return setsMode ? BakeEdits.WithOnOffMode(loaded) : loaded;
        });
    }

    /// <inheritdoc cref="LoadMotion"/>
    public async Task<bool> LoadPose(string file)
    {
        if (!_files.CanBeRead(file) || await _files.Read(file, _ => Read(file, VpdReader.Read)) is not { } pose || !_files.CanDo)
        {
            return false;
        }

        if (Model is not { } model)
        {
            _say(Texts.NotLoaded(Path.GetFileName(file), Texts.PoseNeedsModel));
            return false;
        }

        return Do(Texts.LoadingPose, (document, notes) => MotionFiles.LoadPose(document, model, pose, notes));
    }

    /// <summary>In place of the sound that the project has. It is read before as a project reads it, so that one that cannot be played does not take the place of a good one.</summary>
    /// <returns>Whether the project has it now.</returns>
    public async Task<bool> LoadSound(string file)
    {
        if (!_files.CanCome(file) || !_files.CanDo || await _files.Read(file, _ => Read(file, WavReader.Read)) is null || !_files.CanDo)
        {
            return false;
        }

        if (Document.Settings is { PlaysSound: true, SoundFile: var present } && present.Text == file)
        {
            // It can have been changed. For the project that is no step.
            _editor.ReadAgain();
            return true;
        }

        return Do(Texts.LoadingSound, (document, _) => document with { Settings = document.Settings with { PlaysSound = true, SoundFile = file } });
    }

    private static T Read<T>(string file, Func<Stream, T> read)
    {
        using var stream = File.OpenRead(file);
        return read(stream);
    }

    private void SaveMotion()
    {
        var model = Model;
        Save(() => model is { } its ? MotionFiles.SaveMotion(Document, its) : MotionFiles.SaveCamera(Document),
            model is { } place ? MotionFiles.LostWhenSaved(Document, place, isPose: false) : [], MotionFolder, Texts.SaveMotionTitle, Texts.MotionFilter, ".vmd", MotionFiles.Save);
    }

    private void SavePose()
    {
        var model = Model!.Value;
        Save(() => MotionFiles.SavePose(Document, model), MotionFiles.LostWhenSaved(Document, model, isPose: true), PoseFolder, Texts.SavePoseTitle, Texts.PoseFilter, ".vpd", MotionFiles.Save);
    }

    /// <param name="lost">What the file will not have, for the user, who can still do something about it.</param>
    private void Save<T>(Func<T> take, IReadOnlyList<string> lost, string kind, string title, string filter, string ending, Action<string, T> write)
    {
        try
        {
            var data = take();
            if ((lost.Count == 0 || _asking.Ask(Texts.AskSavingWithout(lost), Texts.SaveButton)) && _files.Save(kind, title, filter, ending) is { } file)
            {
                write(file, data);
                _say(Texts.IsSaved(Path.GetFileName(file)));
            }
        }
        catch (EditException refused)
        {
            _say(refused.Message);
        }
    }

    /// <summary>Tells what the edit has to say when it is done.</summary>
    /// <returns>False when it was refused, which was said.</returns>
    private bool Do(Wording name, Func<PmmDocument, List<string>, PmmDocument> change)
    {
        _editor.Settle();
        var (before, notes) = (Document, new List<string>());
        _editor.Do(name, (PmmDocument document) => change(document, notes));
        if (ReferenceEquals(before, Document))
        {
            return false;
        }

        if (notes.Count > 0)
        {
            _say(Texts.Lines([.. notes]));
        }

        return true;
    }
}
