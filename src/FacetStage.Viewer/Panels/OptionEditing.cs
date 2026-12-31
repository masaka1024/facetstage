using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>
/// The items of 表示 and 物理演算 that a project has no place for, and 美影. They go for all projects, are no change and no step of undo, and are there again at the next start. ASSUMED: MMD
/// has them in no file that was recorded, so whether it keeps them is not known.
/// </summary>
internal sealed class OptionEditing
{
    private readonly PlayerSettings _settings;
    private readonly PlayerSession _session;
    private readonly EditingView _view;
    private readonly Messages _messages;

    /// <summary>What was switched while a project opened could not be written down, and nobody has said so yet.</summary>
    private bool _owesProblem;

    public OptionEditing(PlayerSettings settings, CommandTable commands, PlayerSession session, Editor editor, EditingView view, Messages messages)
    {
        (_settings, _session, _view, _messages) = (settings, session, view, messages);
        (session.Options, session.FollowsEffectFiles, session.SavesEnergy) = (settings.Options, settings.Window.FollowsEffectFiles, settings.Window.SavesEnergy);
        view.Follow(settings.FollowsCamera, null);
        Switch(Command.Antialiasing, o => o with { Antialiases = !o.Antialiases });
        Switch(Command.Translucent, o => o with { IsTranslucent = !o.IsTranslucent });
        Switch(Command.HideModel, o => o with { HidesModels = !o.HidesModels });

        // The readme has one name for the key and another for the menu, and the same meaning for both.
        Switch(Command.Transparent, o => o with { HidesModels = !o.HidesModels });
        Switch(Command.FineShadow, o => o with { HasFineShadows = !o.HasFineShadows });
        Switch(Command.OnOffWhilePlaying, o => o with { OnOffWhilePlaying = !o.OnOffWhilePlaying });

        // ASSUMED: it is on again at the next start, so that nobody misses his effects because of what he has looked at once.
        Switch(Command.UseEffects, o => o with { UsesEffects = !o.UsesEffects });

        // As recorded: MMD has these two as usual again at the next start, and leaves them when another project is opened. So they are in no file; that of 省エネモード is remembered.
        Switch(Command.Wireframe, o => o with { IsWireframe = !o.IsWireframe });
        Switch(Command.Mipmaps, o => o with { HasMipmaps = !o.HasMipmaps });

        // Not as MMD, which shows none after another project was opened though the mark stays: who has them on sees them. As in MMD they are off at the next start.
        Switch(Command.ShowBodies, o => o with { ShowsBodies = !o.ShowsBodies });
        SwitchWindow(Command.SaveEnergy, o => o with { SavesEnergy = !o.SavesEnergy });
        SwitchWindow(Command.SoundWhenStepping, o => o with { SoundsWhenStepping = !o.SoundsWhenStepping });
        SwitchWindow(Command.SilenceSound, o => o with { SilencesSound = !o.SilencesSound });
        SwitchWindow(Command.KeepLastFolder, o => o with { KeepsLastFolder = !o.KeepsLastFolder });
        SwitchWindow(Command.RefreshEffects, o => o with { FollowsEffectFiles = !o.FollowsEffectFiles });
        commands.Attach(Command.FollowCamera, () =>
        {
            CameraValues? present = editor.Edit is { } edit && PanelEditing.ModelOf(edit.Document) is not null && session.Pose is { } pose ? view.At(pose.Camera) : null;
            view.Follow(!view.FollowsCamera, editor.Edit is { } its ? SavedView.Standing(its.Document, view, () => session.Pose) : null);
            if (!view.FollowsCamera)
            {
                // It stands still from now on. ASSUMED: the view from before does not come back.
                view.Own = present;
            }

            Keep(settings.Options);
            commands.Refresh();
        }, () => session.Playback is null || editor.CanEdit);

        // No edit: what swings is in no project.
        commands.Attach(Command.ResetBodies, session.ResetBodies, () => session.Playback is not null);

        // Also without a project: whoever cannot open one because of a switch must be able to take it back.
        void Switch(Command command, Func<PlayOptions, PlayOptions> change) => commands.Attach(command, () => Keep(change(settings.Options)));

        void SwitchWindow(Command command, Func<WindowOptions, WindowOptions> change) => commands.Attach(command, () => Keep(change(settings.Window)));
    }

    /// <summary>Something is switched.</summary>
    public event Action? Changed;

    public bool IsOn(Command command) => command switch
    {
        Command.Antialiasing => _settings.Options.Antialiases,
        Command.Translucent => _settings.Options.IsTranslucent,
        Command.HideModel or Command.Transparent => _settings.Options.HidesModels,
        Command.FineShadow => _settings.Options.HasFineShadows,
        Command.OnOffWhilePlaying => _settings.Options.OnOffWhilePlaying,
        Command.FollowCamera => _view.FollowsCamera,
        Command.UseEffects => _settings.Options.UsesEffects,
        Command.Wireframe => _settings.Options.IsWireframe,
        Command.ShowBodies => _settings.Options.ShowsBodies,
        Command.Mipmaps => _settings.Options.HasMipmaps,
        Command.SaveEnergy => _settings.Window.SavesEnergy,
        Command.SoundWhenStepping => _settings.Window.SoundsWhenStepping,
        Command.SilenceSound => _settings.Window.SilencesSound,
        Command.KeepLastFolder => _settings.Window.KeepsLastFolder,
        Command.RefreshEffects => _settings.Window.FollowsEffectFiles,
        _ => false,
    };

    /// <summary>WAVファイルを鳴らさない, when it was switched elsewhere.</summary>
    public void Silence(bool isSilent)
    {
        if (isSilent != _settings.Window.SilencesSound)
        {
            Keep(_settings.Window with { SilencesSound = isSilent });
        }
    }

    /// <summary>What is said when an opening is over, whatever became of it: also what could not be said meanwhile, and that the models are hidden, as without them a project looks lost.</summary>
    /// <param name="text">What the opening itself has to say.</param>
    public string AfterOpening(string text, bool hasProject)
    {
        // By now it may be possible.
        var problem = _owesProblem ? _settings.Keep(_settings.Options, _settings.FollowsCamera) : null;
        _owesProblem = false;
        return Texts.Lines(
            text, problem is null ? null : Texts.OptionsNotKept(problem), hasProject && _settings.Options.HidesModels && !text.Contains(Texts.ModelsAreHidden) ? Texts.ModelsAreHidden.ToString() : null);
    }

    /// <summary>別窓 and 別窓最前列表示, which are switched where the windows are.</summary>
    public void Keep(Func<WindowOptions, WindowOptions> change) => Keep(change(_settings.Window));

    private void Keep(WindowOptions options)
    {
        var problem = _settings.Keep(options);
        (_session.FollowsEffectFiles, _session.SavesEnergy) = (options.FollowsEffectFiles, options.SavesEnergy);
        Changed?.Invoke();
        if (_messages.IsWaiting)
        {
            _owesProblem = problem is not null;
        }
        else if (problem is not null)
        {
            _messages.Say(Texts.OptionsNotKept(problem));
        }
    }

    private void Keep(PlayOptions options)
    {
        var (hid, hadLines) = (_settings.Options.HidesModels, _settings.Options.IsWireframe);
        var problem = _settings.Keep(options, _view.FollowsCamera);
        _session.Options = options;
        Changed?.Invoke();
        if (hid && !options.HidesModels)
        {
            _messages.TakeBack(Texts.ModelsAreHidden);
        }

        if (hadLines && !options.IsWireframe)
        {
            _messages.TakeBack(Texts.LinesAreWide);
        }

        // The notice of an opening has the button that ends it. What is to be said comes when that is over.
        if (_messages.IsWaiting)
        {
            _owesProblem = problem is not null;
            return;
        }

        var about = Texts.Lines(problem is null ? null : Texts.OptionsNotKept(problem), !hid && options.HidesModels ? Texts.ModelsAreHidden.ToString() : null,
            !hadLines && options.IsWireframe && !_session.Gpu.Pipelines.HasNarrowLines ? Texts.LinesAreWide.ToString() : null);
        if (about.Length > 0)
        {
            _messages.Say(about);
        }
    }
}
