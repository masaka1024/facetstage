using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>
/// vsqによるリップシンク, リップフレーム時間シフト and まばたきランダム登録 of the menu 表情, each one step. What they do to the project is in <see cref="LipSync"/> and <see cref="Blink"/>; here is what the
/// user is asked and told.
/// </summary>
internal sealed class FaceEditing
{
    /// <summary>What MMD calls the folder of songs in its UserFile.</summary>
    private const string SongFolder = "Vsq";

    /// <summary>The songs of VOCALOID3 and 4, and of 5 and later.</summary>
    private static readonly string[] NewerSongs = [".vsqx", ".vpr"];

    private readonly Editor _editor;
    private readonly FileAsking _files;
    private readonly NumberAsking _asking;
    private readonly Action<string> _say;

    /// <param name="say">Tells the user something without a window in his way.</param>
    public FaceEditing(CommandTable commands, Editor editor, FileAsking files, NumberAsking asking, Action<string> say)
    {
        (_editor, _files, _asking, _say) = (editor, files, asking, say);
        commands.Attach(Command.LipSync, SyncLips, () => Model is not null);

        // Which expressions are lips only the file of the model says.
        commands.Attach(Command.ShiftLipKeys, ShiftLips, () => Model is { } model && Document.Models[model].Data is not null);
        commands.Attach(Command.Blink, AddBlinks, () => Model is not null);
    }

    private PmmDocument Document => _editor.Edit!.Document;

    /// <summary>The one that is worked on, when something can come into it now.</summary>
    private int? Model => _files.CanDo ? PanelEditing.ModelOf(Document) : null;

    /// <summary>MMD asks for the file first, and then refuses a model without all of the mouth.</summary>
    private async void SyncLips()
    {
        if (!LipSync.HasMouth(Document, Model!.Value))
        {
            _say(Texts.NoMouth(LipSync.Expressions));
        }
        else if (_files.Open(SongFolder, Texts.SongTitle, Texts.SongFilter) is { } file)
        {
            await SyncLips(file);
        }
    }

    private async Task SyncLips(string file)
    {
        if (NewerSongs.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
        {
            _say(Texts.NewerSong(Path.GetFileName(file)));
            return;
        }

        if (!_files.CanBeRead(file) || await _files.Read(file, _ => Read(file)) is not { } voices || Model is not { } model)
        {
            return;
        }

        var chosen = 0;
        if (voices.Length > 1)
        {
            var names = voices.Select((voice, i) => Texts.Voice(i + 1, voice.Name, voice.Notes.Length));
            if (_asking.Ask(new(Texts.VoiceTitle, []) { Choice = new(Texts.VoiceName, [.. names]), Note = Texts.VoiceNote }) is not { Choice: var choice })
            {
                return;
            }

            chosen = choice;
        }

        LipResult? result = null;
        var before = Document;
        _editor.Do(Texts.MovingLips, document => (result = LipSync.Apply(document, model, voices[chosen], 0)).Document);
        if (result is not null)
        {
            _say(!LipSync.IsSung(voices[chosen]) ? Texts.NoMouthInSong
                : !result.CanMove ? Texts.NoMouth(result.Missing)
                : ReferenceEquals(before, Document) ? result.Missing.IsEmpty ? Texts.SameSong : Texts.SamePart(result.Missing)
                : result.Missing.IsEmpty ? "" : Texts.PartOfTheMouth(result.Missing));
        }

        static VsqTrack[] Read(string file)
        {
            using var stream = File.OpenRead(file);
            return [.. VsqReader.Read(stream)];
        }
    }

    private void ShiftLips()
    {
        var model = Model!.Value;
        if (!LipSync.CanShift(Document, model))
        {
            _say(Texts.NothingToShift);
        }
        else if (_asking.Ask(new(Texts.ShiftTitle, [new(Texts.ShiftFrames, new NumberField("", 0, -KeyEdits.LastFrame, KeyEdits.LastFrame, IsWhole: true))]) { Note = Texts.ShiftNote })
            is { Numbers: [var frames] })
        {
            _editor.Do(Texts.ShiftingLips, document => LipSync.Shift(document, model, (int)frames));
        }
    }

    /// <summary>MMD begins with two empty boxes, wherever the user stands and however long the project is.</summary>
    private void AddBlinks()
    {
        var model = Model!.Value;
        if (!Blink.IsPossible(Document, model))
        {
            _say(Texts.CannotBlink);
            return;
        }

        var frame = new NumberField("", 0, 0, KeyEdits.LastFrame, IsWhole: true) { IsBlank = true };
        if (_asking.Ask(new(Texts.BlinkTitle, [new(Texts.BlinkFirst, frame), new(Texts.BlinkLast, frame)])) is not { Numbers: [var first, var last] })
        {
            return;
        }

        var options = new BlinkOptions((int)first, (int)last, Random.Shared.Next());
        var count = Blink.Starts(options).Length;
        _editor.Do(Texts.AddingBlinks, document => Blink.Apply(document, model, options));
        _say(count == 0 ? Texts.NoRoomToBlink : Texts.Blinked(count));
    }
}
