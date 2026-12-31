namespace FacetStage.Viewer;

/// <summary>What FacetStage.exe does: the window of "play" for people. There is no console, so everything is said in the window, or in a box when there is no window.</summary>
internal static class WindowProgram
{
    /// <param name="box">Shows a text in a window of its own, and waits until it was read.</param>
    /// <param name="show">For tests, in place of <see cref="PlayCommand.Show"/>.</param>
    /// <returns>0 when the window was closed by the user, and 1 when something went wrong, which has been said.</returns>
    public static int Run(string[] args, Action<string> box, Func<PlayCommand.Options, string?, Exception?>? show = null)
    {
        var (options, wrong) = Parse(args);
        try
        {
            PlayCommand.Speak(new PlayerSettings(options.Settings ?? PlayerSettings.UsualFile));
            return (show ?? PlayCommand.Show)(options, wrong is null ? null : Texts.WrongStart(wrong)) is null ? 0 : 1;
        }
        catch (Exception error)
        {
            var log = ErrorLog.Beside(options.Settings ?? PlayerSettings.UsualFile);
            box(Texts.ProgramEnds(ErrorText.InWindow(error, log)));
            return 1;
        }
    }

    /// <summary>Wrong arguments open an empty window that says what is wrong with them, in the language of the settings, which are not read yet here. The settings that they name count all the same.</summary>
    private static (PlayCommand.Options Options, string? Wrong) Parse(string[] args)
    {
        try
        {
            return (PlayCommand.Checked(Program.ParsePlay(["play", .. args])), null);
        }
        catch (UsageException error)
        {
            return (new PlayCommand.Options(null, null, SettingsIn(args)), error.Message);
        }
    }

    /// <returns>Null when none are named, or not as they have to be.</returns>
    private static string? SettingsIn(string[] args)
    {
        var at = Array.IndexOf(args, "--settings") + 1;
        if (at == 0 || at == args.Length)
        {
            return null;
        }

        try
        {
            return PlayCommand.Checked(new PlayCommand.Options(null, null, args[at])).Settings;
        }
        catch (UsageException)
        {
            return null;
        }
    }
}
