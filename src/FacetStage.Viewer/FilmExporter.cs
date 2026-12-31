using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Fx;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <param name="Done">Pictures that are written.</param>
/// <param name="Prepared">How much of what comes before the first picture is done, in percent, see <see cref="FilmExporter.Adaptation"/>; null when that is not what goes on now.</param>
internal sealed record FilmProgress(int Done, int Count, int? Prepared = null);

internal enum FilmEnd { Done, Cancelled, Failed }

/// <param name="Pictures">So many are written.</param>
/// <param name="File">The film, or the folder of the pictures. After <see cref="FilmEnd.Cancelled"/> and <see cref="FilmEnd.Failed"/> what there is so far: a file with another name beside
/// the place of the film, which any program can read if <see cref="IsReadable"/>. Whoever asked for the film decides whether it stays. Null when there is nothing.</param>
/// <param name="Error">For the user when it failed.</param>
internal sealed record FilmResult(FilmEnd End, int Pictures, string? File, string? Error)
{
    /// <summary>For the user: what is missing in the pictures, or not as it should be, such as effects that cannot be used.</summary>
    public ImmutableArray<string> Warnings { get; init; } = [];

    /// <summary>False when <see cref="File"/> is a film whose last step has failed too, so that no program can be expected to play it.</summary>
    public bool IsReadable { get; init; } = true;
}

/// <summary>Something went wrong that nobody expects, but a part of the film is there; the message says where, and what went wrong is inside.</summary>
/// <param name="file">As in <see cref="FilmResult.File"/>.</param>
/// <param name="isReadable">As in <see cref="FilmResult.IsReadable"/>.</param>
internal sealed class FilmBrokenException(string file, bool isReadable, Exception error) : Exception(Texts.FilmIsBroken(file, isReadable), error)
{
    public string File => file;

    public bool IsReadable => isReadable;
}

/// <summary>What is known about a film before it is written, all for the user.</summary>
/// <param name="Refusal">There can be no such film.</param>
/// <param name="Questions">To go on only when the user says so.</param>
/// <param name="Notes">Only to know.</param>
internal sealed record FilmCheck(string? Refusal, ImmutableArray<string> Questions, ImmutableArray<string> Notes);

/// <summary>
/// Writes a project into a film, picture by picture. It has a player and a renderer of its own and no clock, so the same project always gives the same file, whatever the PC does meanwhile. It
/// knows no window: a command or another program can use it as well.
/// <para>Three things go on at the same time: drawing, getting the pictures back from the graphics card, and compressing and writing. The pictures stay in their order.</para>
/// </summary>
internal sealed partial class FilmExporter
{
    /// <summary>Pictures on their way back from the graphics card, and such that wait to be written.</summary>
    private const int Reading = 3, Waiting = 4;

    /// <summary>The disk is looked at after so many pictures.</summary>
    private const int SpaceInterval = 100;

    /// <summary>Bytes: with less the film ends, as Windows and other programs need some; and with less the user hears of it before.</summary>
    private const long LeastSpace = 200_000_000, LittleSpace = 1_000_000_000;

    /// <summary>For the heads and the indexes of each picture in an AVI, more than it takes.</summary>
    private const int BesidePicture = 64;

    /// <summary>
    /// So long the scene of the first picture is looked at before the film, in seconds, when an effect gets used to it, see <see cref="FrameRenderer.Adapts"/>; and so much passes from one of
    /// these drawings to the next, about as much as MMD tells effects when it begins with a film (0.096 to 0.143). MMD has stood there for longer. After this time ray-mmd is nearer than 0.1 of 255 to
    /// where it ends, also from black on. Always the same, so that the same project gives the same film.
    /// <para>
    /// The whole scene is drawn meanwhile, not only what gets used to it: every other effect that keeps something from picture to picture, such as a trail, also begins with what these drawings have left,
    /// and one that gives off particles by ELAPSEDTIME is 8 seconds further. In a scene where nothing adapts they begin with nothing, as before. ASSUMED that this is good enough: how MMD begins
    /// with a trail beside an eye that adapts was not recorded.
    /// </para>
    /// </summary>
    internal const float Adaptation = 8, AdaptationStep = 0.1f;

    private const int LongestName = 255;

    /// <summary>So many other names are tried for a film whose own is taken.</summary>
    private const int MostTakenNames = 99;

    /// <summary>For tests: bytes that are free in a folder; null when nobody knows.</summary>
    internal Func<string, long?> FreeSpace { get; init; } = FreeSpaceOf;

    /// <summary>For tests: called before each picture is drawn, with its number. What it throws is as if the drawing did.</summary>
    internal Action<int, FrameState>? Drawing { get; init; }

    /// <summary>For tests: called before each drawing that only lets effects adapt, see <see cref="Adaptation"/>.</summary>
    internal Action<int>? Settling { get; init; }

    /// <summary>For tests and tools\film: called with each picture as it has come back from the graphics card, before it goes to the thread that writes.</summary>
    internal Action<byte[]>? Taken { get; init; }

    /// <summary>Keeps the PC from sleeping until it is disposed, on the thread of <see cref="Run"/>. Tests have another one.</summary>
    internal Func<IDisposable> KeepsAwake { get; init; } = static () => new KeepAwake();

    /// <summary>For tests, see <see cref="BackdropFilms.Reading"/>.</summary>
    internal Action<int>? ReadingBackdrop { get; init; }

    /// <summary>For tests: where converted effects are kept; null for the usual place.</summary>
    internal ShaderCache? Shaders { get; init; }

    /// <summary>About so many bytes an AVI without compression has.</summary>
    public static long SizeOf(Project project, FilmPlan plan)
    {
        var sound = plan.HasSound && project.Sound is { } all
            ? (long)(Math.Clamp(all.Seconds - plan.StartsAt, 0, plan.Count / (double)plan.PerSecond) * all.SampleRate * all.BlockSize) : 0;
        return (plan.Count * (plan.PictureSize + BesidePicture)) + sound;
    }

    /// <summary>Quick, and uses no graphics card.</summary>
    /// <param name="file">As for <see cref="Run"/>.</param>
    /// <param name="isCompressed">Then nobody can say how large it will be.</param>
    public FilmCheck Check(Project project, FilmPlan plan, string file, bool isCompressed)
    {
        file = Path.GetFullPath(file);
        if (Refuse(project, plan, file) is { } refusal)
        {
            return new FilmCheck(refusal, [], []);
        }

        var isPictures = Directory.Exists(file);
        var questions = ImmutableArray.CreateBuilder<string>();
        var notes = ImmutableArray.CreateBuilder<string>();
        if (isPictures && NumberedIn(file, plan, project) is { Count: > 0 } there)
        {
            questions.Add(Texts.PicturesAreThere(there[0], there.Count));
        }

        if (FreeSpace(isPictures ? file : Path.GetDirectoryName(file)!) is { } free)
        {
            var needs = SizeOf(project, plan);
            if (!isCompressed && !isPictures && needs + LeastSpace > free)
            {
                questions.Add(Texts.FilmNeedsSpace(needs, free));
            }
            else if ((isCompressed || isPictures) && free < LittleSpace)
            {
                notes.Add(Texts.FilmLittleSpace);
            }
        }

        return new FilmCheck(null, questions.ToImmutable(), notes.ToImmutable());
    }

    /// <summary>
    /// Writes the film. Nobody else may use <paramref name="gpu"/> meanwhile, nor pose the models of <paramref name="project"/>: they are left as the last picture shows them. Errors that a user can do something about are
    /// in the result; others are thrown, after the file was closed.
    /// </summary>
    /// <exception cref="FilmBrokenException">An error that nobody expects, and a part of the film is there. Without one the error itself is thrown.</exception>
    /// <param name="open">
    /// Makes the file at the path that it gets, see <see cref="FilmPlan.OpenAvi"/>. It is called on a thread of its own, on which the writer also is used and disposed. Nothing is drawn before it is done, so what a codec
    /// does not take is known at once.
    /// </param>
    /// <param name="file">What is there stays until the film is complete. Or a folder, for numbered pictures.</param>
    /// <param name="progress">Called on this thread, often.</param>
    /// <param name="replaces">
    /// Whether a film that is at the place may go. If not, or if it was not there when that was asked, the new one gets another name, which the error says. Null: what is there now may go. Not for pictures.
    /// </param>
    public FilmResult Run(Gpu gpu, Project project, PlayOptions options, FilmPlan plan, Func<string, IFilmWriter> open, string file, Action<FilmProgress> progress, CancellationToken cancel, bool? replaces = null)
    {
        file = Path.GetFullPath(file);
        if (Refuse(project, plan, file) is { } refusal)
        {
            return new FilmResult(FilmEnd.Failed, 0, null, refusal) { Warnings = [.. project.Warnings] };
        }

        var isPictures = Directory.Exists(file);
        var place = isPictures ? file : Beside(file);
        var mayReplace = replaces ?? File.Exists(file);
        var warnings = new List<string>(project.Warnings);
        using var awake = KeepsAwake();
        FilmQueue? queue = null;
        Exception? error = null;
        try
        {
            var player = new ProjectPlayer(project) { Size = (plan.Width, plan.Height), Options = options, PerSecond = plan.PerSecond, ShowsAxes = true };

            // Its own as well, and it waits for each picture.
            using var films = new BackdropFilms(cancel) { Reading = ReadingBackdrop };
            using var renderer = new FrameRenderer(gpu, Shaders ?? ShaderCache.Default, cancel: cancel) { KeepsLog = false, BackdropFilms = films };
            try
            {
                var first = player.Evaluate(plan.FrameOf(0), playing: true);
                if (UsedBy(renderer.FilesOf(first), file, plan, project) is { } used)
                {
                    return new FilmResult(FilmEnd.Failed, 0, null, Texts.FilmOverProject(used));
                }

                queue = new FilmQueue(open, place, plan, FreeSpace);
                queue.WaitForFile();
                Draw(player, renderer, first);
            }
            finally
            {
                warnings.AddRange(player.Physics.Warnings.Concat(renderer.Warnings));
            }
        }
        catch (Exception thrown)
        {
            error = thrown;
        }

        // Whatever has happened: what is there becomes a whole file. That can fail as well, but hides no other error; only to have been stopped is none.
        queue?.End();
        error = error is null or OperationCanceledException ? queue?.Error ?? error : error;
        var written = queue?.Written ?? 0;
        var isCancelled = error is OperationCanceledException && cancel.IsCancellationRequested;
        if (error is null)
        {
            // Only now, as whoever is told may fail: the film has its name then.
            var result = Finish();
            Tell();
            return result;
        }

        var kept = written > 0 ? place : null;
        if (kept is null && queue is not null && !isPictures)
        {
            Discard(place);
        }

        // Each of the numbered pictures is a file of its own.
        var isReadable = kept is null || isPictures || queue!.IsWhole;
        if (!isCancelled && !IsExpected(error))
        {
            if (kept is not null)
            {
                throw new FilmBrokenException(kept, isReadable, error);
            }

            ExceptionDispatchInfo.Throw(error);
        }

        return new FilmResult(isCancelled ? FilmEnd.Cancelled : FilmEnd.Failed, written, kept, isCancelled ? null : TextOf(error, plan)) { Warnings = [.. warnings], IsReadable = isReadable };

        void Draw(ProjectPlayer player, FrameRenderer renderer, FrameState first)
        {
            using var reader = new PictureReader(gpu, plan.Width, plan.Height, Reading);
            for (var i = 0; i < plan.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var state = i == 0 ? first : player.Evaluate(plan.FrameOf(i), playing: true);
                Drawing?.Invoke(i, state);
                if (reader.IsFull)
                {
                    Deliver(reader);
                }

                var picture = renderer.Render(state);
                if (i == 0 && renderer.Adapts)
                {
                    Adapt(renderer, state);
                    picture = renderer.Render(state);
                }

                reader.Begin(picture);
            }

            while (reader.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                Deliver(reader);
            }
        }

        // As if MMD stood there: the time of the project does not go on, nor does what asks for SyncInEditMode.
        void Adapt(FrameRenderer renderer, FrameState state)
        {
            var standing = state.With(state.Camera, state.Width, state.Height, state.Time, 0, new ClockTime(state.Time, AdaptationStep));
            var count = (int)MathF.Round(Adaptation / AdaptationStep);
            for (var i = 0; i < count; i++)
            {
                progress(new FilmProgress(0, plan.Count, i * 100 / count));
                Settling?.Invoke(i);
                cancel.ThrowIfCancellationRequested();
                renderer.Render(standing);
            }

            progress(new FilmProgress(0, plan.Count, 100));
        }

        void Deliver(PictureReader reader)
        {
            var picture = queue!.Rent();
            reader.Take(picture);
            Taken?.Invoke(picture);
            queue.Add(picture);
            Tell();
        }

        void Tell() => progress(new FilmProgress(queue!.Written, plan.Count));

        FilmResult Finish()
        {
            var result = new FilmResult(FilmEnd.Done, written, file, null) { Warnings = [.. warnings] };
            if (isPictures)
            {
                return result;
            }

            try
            {
                if (mayReplace)
                {
                    OutputFiles.Exchange(place, file);
                    return result;
                }

                if (OutputFiles.PutNew(place, file))
                {
                    return result;
                }

                var kept = Enumerable.Range(2, MostTakenNames).Select(number => Named(file, $" ({number})")).FirstOrDefault(name => OutputFiles.PutNew(place, name)) ?? place;
                return result with { End = FilmEnd.Failed, File = kept, Error = Texts.FilmNotInPlace(Texts.NameIsTaken(Path.GetFileName(file)), kept) };
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                return result with { End = FilmEnd.Failed, File = place, Error = Texts.FilmNotInPlace(ErrorText.Of(problem), place) };
            }
        }
    }

    /// <summary>What can be said without the effects.</summary>
    /// <param name="file">A full path.</param>
    private static string? Refuse(Project project, FilmPlan plan, string file)
    {
        if (plan.Problem is { } problem)
        {
            return problem;
        }

        if (UsedBy(ProjectFile.FilesOf(project), file, plan, project) is { } used)
        {
            return Texts.FilmOverProject(used);
        }

        if (Directory.Exists(file))
        {
            return null;
        }

        try
        {
            OutputFiles.CheckPlace(file);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Speech.Details(ErrorText.Of(error));
        }
    }

    /// <summary>Which of these files the film would write over.</summary>
    internal static string? UsedBy(IEnumerable<string> files, string file, FilmPlan plan, Project project)
    {
        if (!Directory.Exists(file))
        {
            return OutputFiles.FindSame(file, files);
        }

        // Most of the files share a few folders.
        var folders = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        return files.FirstOrDefault(used => IsWithin(Path.GetDirectoryName(used) ?? "") && (IsWritten(Path.GetFileName(used)) || IsWritten(FileIdentity.NameOf(used) ?? "")));

        bool IsWithin(string folder) => folders.TryGetValue(folder, out var isWithin) ? isWithin : folders[folder] = OutputFiles.IsSame(file, folder);

        bool IsWritten(string name) => NumberOf(name, FilmPlan.NameOf(project)) is { } number && number <= plan.Count;
    }

    /// <summary>The names of pictures that would be written over.</summary>
    internal static List<string> NumberedIn(string folder, FilmPlan plan, Project project)
    {
        var name = FilmPlan.NameOf(project);
        return [.. Directory.EnumerateFiles(folder, "*.png").Select(path => Path.GetFileName(path)).Where(file => NumberOf(file, name) is { } number && number <= plan.Count).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Which picture of a film with this name has such a file; null for none.</summary>
    private static int? NumberOf(string file, string name)
    {
        const string ending = ".png";
        var digits = file.Length > name.Length + 1 + ending.Length ? file[(name.Length + 1)..^ending.Length] : "";
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && file.Equals(PngFilm.FileName(name, number), StringComparison.OrdinalIgnoreCase) ? number : null;
    }

    /// <summary>A name that nobody has, with the same ending, so that any program opens what is left there.</summary>
    private static string Beside(string file) => Named(file, $".{Texts.Unfinished}-{Path.GetRandomFileName()[..6]}");

    /// <summary>Its name with something more before the ending, and shorter where that is too long.</summary>
    private static string Named(string file, string more)
    {
        var ending = more + Path.GetExtension(file);
        var name = Path.GetFileNameWithoutExtension(file);
        return Path.Combine(Path.GetDirectoryName(file)!, name[..Math.Clamp(LongestName - ending.Length, 0, name.Length)] + ending);
    }

    private static void Discard(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It is empty, and something holds it.
        }
    }

    private static bool IsExpected(Exception error) => error is CodecException or OutOfMemoryException || Program.IsExpected(error);

    private static string TextOf(Exception error, FilmPlan plan) => error switch
    {
        GpuException { Problem: GpuProblem.DeviceLost } => Texts.FilmGpuLost,
        OutOfMemoryException or GpuException { Problem: GpuProblem.OutOfMemory } => Texts.FilmWithoutMemory(plan.Width, plan.Height),
        CodecException => Speech.Details(error.Message),
        _ => Speech.Details(ErrorText.InWindow(error, null)),
    };

    private static long? FreeSpaceOf(string folder) => GetDiskFreeSpaceExW(folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar, out var free, 0, 0) ? free : null;

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceExW(string folder, out long free, nint total, nint allFree);

    /// <summary>Compresses and writes on a thread of its own, as a codec belongs to one thread. The first error ends it; the rest of the pictures is dropped then.</summary>
    private sealed class FilmQueue
    {
        private readonly BlockingCollection<byte[]> _pictures = new(Waiting);
        private readonly ConcurrentBag<byte[]> _unused = [];
        private readonly ManualResetEventSlim _isOpen = new();
        private readonly Thread _thread;
        private readonly Func<string, IFilmWriter> _open;
        private readonly string _place;
        private readonly FilmPlan _plan;
        private readonly Func<string, long?> _freeSpace;
        private volatile Exception? _error;
        private volatile bool _isWhole;
        private int _written;

        public FilmQueue(Func<string, IFilmWriter> open, string place, FilmPlan plan, Func<string, long?> freeSpace)
        {
            (_open, _place, _plan, _freeSpace) = (open, place, plan, freeSpace);
            _thread = new Thread(Write) { Name = "Film", IsBackground = true };
            _thread.Start();
        }

        public Exception? Error => _error;

        /// <summary>After <see cref="End"/>: the last step has succeeded, and the file is closed.</summary>
        public bool IsWhole => _isWhole;

        public int Written => Volatile.Read(ref _written);

        public void WaitForFile()
        {
            _isOpen.Wait();
            ThrowIfFailed();
        }

        /// <summary>For the next picture. There are never more than wait, and one at each end.</summary>
        public byte[] Rent() => _unused.TryTake(out var picture) ? picture : new byte[_plan.PictureSize];

        /// <summary>Waits while too many do.</summary>
        public void Add(byte[] picture)
        {
            ThrowIfFailed();
            _pictures.Add(picture);
        }

        /// <summary>Waits until everything is written and the file is closed.</summary>
        public void End()
        {
            _pictures.CompleteAdding();
            _thread.Join();
            _pictures.Dispose();
            _isOpen.Dispose();
        }

        private void ThrowIfFailed()
        {
            if (_error is { } error)
            {
                ExceptionDispatchInfo.Throw(error);
            }
        }

        private void Write()
        {
            try
            {
                using (var film = _open(_place))
                {
                    _isOpen.Set();
                    try
                    {
                        foreach (var picture in _pictures.GetConsumingEnumerable())
                        {
                            Write(film, picture);
                            _unused.Add(picture);
                        }
                    }
                    catch (Exception error)
                    {
                        _error = error;
                    }

                    film.Finish();
                }

                _isWhole = true;
            }
            catch (Exception error)
            {
                _error ??= error;
            }

            _isOpen.Set();

            // Whoever draws may wait for room.
            foreach (var _ in _pictures.GetConsumingEnumerable())
            {
            }
        }

        private void Write(IFilmWriter film, byte[] picture)
        {
            if (!_plan.HasAlpha)
            {
                foreach (ref var pixel in MemoryMarshal.Cast<byte, uint>(picture.AsSpan()))
                {
                    pixel |= 0xFF000000;
                }
            }

            film.Add(picture);
            var written = Interlocked.Increment(ref _written);
            if (written % SpaceInterval == 0 && written < _plan.Count && _freeSpace(Directory.Exists(_place) ? _place : Path.GetDirectoryName(_place)!) < LeastSpace)
            {
                throw new IOException(Texts.FilmDiskNearlyFull);
            }
        }
    }
}
