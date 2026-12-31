namespace FacetStage.Viewer;

/// <summary>
/// Files that were let go above the window: each goes the way of its command. ASSUMED, as no recording shows what MMD does with several: one after the other, a step each, what others need first.
/// </summary>
/// <param name="open">Opens a project; what came of it stands in the window.</param>
internal sealed class Dropping(PlayerSession session, Editor editor, ObjectEditing objects, FileEditing files, BackdropEditing backdrops, FileAsking asking, Questions dialogs, Messages messages, Func<string, Task> open)
{
    /// <summary>
    /// In this order. An accessory switches to camera mode, and a new model to itself, so that a motion and a pose that come with it are for that one; several come in the order in which
    /// they were given.
    /// </summary>
    private readonly (string[] Endings, Func<string, Task<bool>> Load)[] _kinds =
    [
        ([".x", ".vac"], objects.AddAccessory), ([".pmd", ".pmx"], objects.AddModel), ([".wav"], files.LoadSound), ([".vmd"], files.LoadMotion), ([".vpd"], files.LoadPose),
        ([".avi"], backdrops.LoadFilm), ([".bmp", ".jpg", ".jpeg", ".png"], backdrops.LoadPicture),
    ];

    private bool _isBusy;

    /// <param name="dropped">Full paths.</param>
    public async Task Take(string[] dropped)
    {
        if (dialogs.AreOpen || dialogs.AreOver)
        {
            return;
        }

        if (dropped.FirstOrDefault(ProjectFile.Is) is { } project)
        {
            if (editor.IsExporting)
            {
                messages.Owe(Texts.NotDropped(NamesOf(dropped), Texts.WhileExporting));
                messages.SayOwed();
                return;
            }

            messages.Owe(dropped.Length > 1 ? Texts.DroppedBesideProject(NamesOf(dropped.Where(file => file != project))) : "");
            await open(project);

            // It has not even begun when the user wants to keep the present one.
            messages.SayOwed();
            return;
        }

        (string File, int Kind)[] all = [.. dropped.Select(file => (file, Array.FindIndex(_kinds, kind => kind.Endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))))];
        string[] wanted = [.. all.Where(item => item.Kind >= 0).OrderBy(item => item.Kind).Select(item => item.File)];
        var unknown = wanted.Length < all.Length ? Texts.UnknownDropped(NamesOf(all.Where(item => item.Kind < 0).Select(item => item.File))) : null;
        if (wanted.Length > 0 && WhyNot() is { } reason)
        {
            messages.Owe(Texts.Lines(Texts.NotDropped(NamesOf(wanted), reason), unknown));
            messages.SayOwed();
            return;
        }

        _isBusy = true;
        var present = editor.Project;
        List<string?> said = [];
        try
        {
            foreach (var (place, file) in wanted.Index())
            {
                messages.Say("");
                var load = _kinds[all.First(item => item.File == file).Kind].Load;
                var earlier = editor.Loading;
                var isLoaded = await load(file);

                // Not all needs something read for the picture. Then the one of before still stands there, and how that went says nothing about this file.
                if (isLoaded && editor.Loading is var loading && loading != earlier)
                {
                    isLoaded = await loading;
                }

                if (dialogs.AreOver)
                {
                    return;
                }

                if (!messages.IsWaiting)
                {
                    said.Add(messages.Said);
                }

                if (editor.IsOpening || editor.Project != present)
                {
                    // The user has another one opened meanwhile. This file is in the present one, unless that has been let go already, though the window has not heard of it.
                    var isIn = isLoaded && editor.Project == present && session.Project is { } shown && shown.Document.IsOfSameProject(present!.Edit.Document);
                    string[] left = wanted[(isIn ? place + 1 : place)..];
                    said.Add(left.Length > 0 ? Texts.DroppedBeforeOpening(NamesOf(left)) : null);
                    break;
                }

                if (isLoaded)
                {
                    continue;
                }

                // What follows could be for a model that has not come.
                said.Add(place + 1 < wanted.Length ? Texts.DroppedAfter(Path.GetFileName(file), NamesOf(wanted[(place + 1)..])) : null);
                break;
            }
        }
        finally
        {
            _isBusy = false;
        }

        said.Add(unknown);
        messages.Owe(Texts.Lines([.. said.OfType<string>().SelectMany(text => text.Split(Environment.NewLine)).Distinct()]));
        messages.SayOwed();
    }

    private static string NamesOf(IEnumerable<string> files) => Texts.QuotedAll(files.Select(file => Path.GetFileName(Path.TrimEndingDirectorySeparator(file))));

    private string? WhyNot() => _isBusy || editor.IsOpening || editor.IsReading ? Texts.WhileReading
        : editor.IsExporting ? Texts.WhileExporting
        : editor.Edit is not { } edit ? Texts.WithoutProject
        : session.Playback is { IsPlaying: true } ? Texts.WhilePlaying
        : asking.CanDo ? null
        : edit.IsInGesture ? Texts.WhileDragging : Texts.WithoutProject;
}
