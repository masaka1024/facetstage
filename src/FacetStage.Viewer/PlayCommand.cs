using System.Globalization;
using System.Runtime.ExceptionServices;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>"play", and all that FacetStage.exe does: the window in which projects are played.</summary>
internal static class PlayCommand
{
    /// <param name="Project">Null for an empty window.</param>
    /// <param name="Mmd">The folder of MMD for this time, or null for that of the settings.</param>
    /// <param name="Settings">Another file for the settings than the usual one.</param>
    /// <param name="Measure">Null to play for somebody.</param>
    public sealed record Options(string? Project, string? Mmd, string? Settings, Measurement? Measure = null);

    /// <param name="Size">Of the picture, in pixels.</param>
    /// <param name="WaitsForDisplay">False to draw as many pictures as the PC can make.</param>
    /// <param name="WarmUp">Seconds that are played first and do not count.</param>
    public sealed record Measurement(int Seconds, string? Log, Size Size, bool WaitsForDisplay, int WarmUp = (int)PlayMeasure.WarmUpSeconds);

    /// <summary>With full paths, as the dialogs of Windows can change the current folder.</summary>
    internal static Options Checked(Options options)
    {
        if (options.Settings is { } settings && !settings.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            // It is written over when the user chooses a folder.
            throw new UsageException($"--settings には、.json のファイルを指定してください: {settings}");
        }

        if (options.Measure?.Log is { } log)
        {
            // Known now, and not after a minute.
            if (!log.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(log))))
            {
                throw new UsageException($"--log には、今あるフォルダーの中の .json のファイルを指定してください: {log}");
            }

            OutputFiles.RefuseSame([("--log", log)], [Path.GetFullPath(options.Settings ?? PlayerSettings.UsualFile)], "設定ファイル");
        }

        var result = new Options(Full(options.Project), Full(options.Mmd), Full(options.Settings), options.Measure is { } measure ? measure with { Log = Full(measure.Log) } : null);
        return result.Mmd is { } mmd && MmdFolder.Problem(mmd) is { } problem ? throw new UsageException($"--mmd: {problem}: {mmd}") : result;

        static string? Full(string? path) => string.IsNullOrWhiteSpace(path) ? path : Path.GetFullPath(path);
    }

    public static void Run(Options options)
    {
        if (Show(options) is { } failure)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <param name="notice">Stands in the window from the start.</param>
    /// <returns>Why the drawing ended by itself, which the window has said; null when it did not.</returns>
    public static Exception? Show(Options options, string? notice = null)
    {
        options = Checked(options);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();

        // An error in the window goes to Main instead of a dialog of .NET.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var settings = new PlayerSettings(options.Settings ?? PlayerSettings.UsualFile);
        Speak(settings);

        // On whichever thread: what nobody catches ends the program.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => settings.Errors.WriteLast((Exception)e.ExceptionObject);
        using var gpu = Gpu.Create(debug: false);
        if (options.Measure is { } wanted)
        {
            return Measure(gpu, settings, options, wanted);
        }

        using var form = new MainForm(gpu, settings, options.Project, options.Mmd);
        if (notice is not null)
        {
            form.Notice.Tell(Wording.Same(notice));
        }

        Application.Run(form);
        return form.Session.Failure;
    }

    /// <summary>In the language that was chosen, or that of Windows. Whoever has something to say before there is a window calls it first.</summary>
    internal static void Speak(PlayerSettings settings) => Speech.Current = Speech.AtStart(settings.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <exception cref="MeasureException">There is no result, or one that is worth nothing.</exception>
    private static Exception? Measure(Gpu gpu, PlayerSettings settings, Options options, Measurement wanted)
    {
        using var measure = new PlayMeasure(gpu, wanted.Seconds, wanted.Size, wanted.WaitsForDisplay, wanted.WarmUp);

        // It stands before all others, as what nobody sees is shown in another way; but it does not take the focus, and asks nothing.
        using var form = new MainForm(gpu, settings, options.Project, options.Mmd, new NoDialogs(), takesFocus: false, measure: measure) { TopMost = true };
        Application.Run(form);
        if (form.Session.Failure is { } failure)
        {
            return failure;
        }

        if (measure.Result is not { } result)
        {
            throw new MeasureException($"測れませんでした。{form.MeasureProblem ?? "測り終わる前に窓が閉じられました。"}");
        }

        PlayReport.Print(Console.Out, options.Project!, gpu.AdapterName, measure, form.Warnings);
        if (wanted.Log is { } log)
        {
            PlayReport.Write(log, options.Project!, gpu.AdapterName, measure, form.Warnings);
            Console.WriteLine($"書き出しました: {log}");
        }

        return result.Problem is { } problem ? throw new MeasureException($"{problem}もう一度測ってください。") : null;
    }

    /// <summary>For a window in front of which nobody has to sit.</summary>
    private sealed class NoDialogs : IMainDialogs
    {
        public string? AskProject(IWin32Window owner, string? folder) => null;

        public string? AskMmdFolder(IWin32Window owner, string? folder) => null;

        public string? AskSaveAs(IWin32Window owner, string file) => null;

        public SaveAnswer AskSave(IWin32Window owner, string project, bool isRestored) => SaveAnswer.Cancel;

        public LostWorkAnswer AskLostWork(IWin32Window owner, LostWork work) => LostWorkAnswer.Later;

        public NumbersAnswer? AskNumbers(IWin32Window owner, NumbersQuestion question) => null;

        public string? AskFile(IWin32Window owner, FileQuestion question) => null;

        public FileAnswer? AskSaveFile(IWin32Window owner, FileQuestion question) => null;

        public string? AskFolder(IWin32Window owner, string title, string? folder) => null;

        public bool AskComment(IWin32Window owner, string model, string comment) => false;

        public OrderAnswer? AskOrder(IWin32Window owner, OrderQuestion question) => null;

        public ParentAnswer? AskParent(IWin32Window owner, ParentQuestion question) => null;

        public EnglishNames? AskEnglishNames(IWin32Window owner, EnglishNamesQuestion question) => null;

        public string[]? AskToons(IWin32Window owner, ToonQuestion question) => null;

        public int AskChoice(IWin32Window owner, string heading, string text, string[] choices) => choices.Length - 1;

        public bool Ask(IWin32Window owner, string question, string yes) => false;

        public ExportAnswer? AskExport(IWin32Window owner, ExportQuestion question) => null;

        public void ShowExport(IWin32Window owner, RunningExport export)
        {
        }

        public BakeAnswer? AskBake(IWin32Window owner, BakeQuestion question) => null;

        public void ShowBake(IWin32Window owner, RunningExport running)
        {
        }

        public bool AskKeep(IWin32Window owner, string heading, string question) => true;

        public void TellExported(IWin32Window owner, string text, string place)
        {
        }

        public void Tell(IWin32Window owner, string title, string text)
        {
        }
    }
}
