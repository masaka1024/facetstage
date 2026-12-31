using System.Text.Json;
using FacetStage.Render;

namespace FacetStage.Viewer;

/// <summary>One picture of a measurement. All but the first two in milliseconds.</summary>
/// <param name="Second">Since the start of the measurement.</param>
/// <param name="Frame">Of the film.</param>
/// <param name="Whole">Since the picture before was handed over.</param>
/// <param name="IsJump">The film began anew here: everything that moves has to come to rest first.</param>
/// <param name="AheadOfSound">How much later in the film the picture is than what is heard; no number without a sound.</param>
internal readonly record struct PlayedPicture(
    float Second, float Frame, float Whole, float Motion, float Physics, float Drawing, float Display, float Limit, float Other, bool IsJump, float AheadOfSound);

/// <summary>Once a second.</summary>
/// <param name="Pictures">So far.</param>
/// <param name="Hidden">How much of the picture was hidden by other windows, 0 to 1.</param>
internal sealed record PlaySample(MemorySample Memory, int Pictures, double Hidden, bool IsMinimised);

/// <summary>For each picture the time of each part, which together make the whole time.</summary>
internal sealed record PartTimes(Spread Motion, Spread Physics, Spread Drawing, Spread Display, Spread Limit, Spread Other);

/// <param name="Mean">Milliseconds; more than 0 when the picture is ahead of the sound.</param>
internal sealed record SoundDifference(int Pictures, double Mean, double Lowest, double Highest);

/// <summary>What a <see cref="PlayMeasure"/> has found. Times in milliseconds where nothing else is said.</summary>
/// <param name="Pictures">Handed to Windows for the screen, which is not told by how many of them were really seen there. The same goes for all that is counted from them.</param>
/// <param name="Picture">From one picture to the next.</param>
/// <param name="PictureWithoutTurns">The same without those with which the film began anew.</param>
/// <param name="Gpu">To draw a picture; at the same time as all the rest.</param>
/// <param name="ExpectedPerSecond">As often as the screen shows a picture, or less when the project wants less. 0 when nothing was waited for.</param>
/// <param name="Dropped">So many pictures are missing against <paramref name="ExpectedPerSecond"/>.</param>
/// <param name="Late">Pictures that came more than half a picture too late, also when there were enough of them in all.</param>
/// <param name="Turns">How often the film began anew.</param>
internal sealed record PlayResult(
    double Seconds, double WarmUpSeconds, int Pictures, double PicturesPerSecond, Spread Picture, Spread PictureWithoutTurns, PartTimes Parts, Spread Gpu,
    double ExpectedPerSecond, int Dropped, int Late, int Turns, SoundDifference? Sound, PlayedPicture[] Slowest)
{
    private const int SlowestCount = 10;

    /// <summary>Of a picture. Less can be the edge of another window or something small that comes up for a moment.</summary>
    private const double MostHidden = 0.1;

    /// <summary>The player then rests while nobody can see the window.</summary>
    public bool WaitsForDisplay { get; init; }

    /// <summary>Of the screen, in a second; 0 when nobody knows.</summary>
    public double DisplayRate { get; init; }

    /// <summary>Counted by the screen, and not only the setting of Windows.</summary>
    public bool DisplayRateIsMeasured { get; init; }

    public int PhysicsSteps { get; init; }

    /// <summary>By generation.</summary>
    public int[] Collections { get; init; } = [];

    /// <summary>For how long .NET held the program to collect, in all and at most between two pictures.</summary>
    public double PauseMilliseconds { get; init; }

    public double LongestPauseMilliseconds { get; init; }

    /// <summary>Managed bytes, by the thread that draws.</summary>
    public long AllocatedPerPicture { get; init; }

    public long AllocatedPerPictureByAllThreads { get; init; }

    /// <summary>Managed bytes in use after a complete collection just before the measurement, and after it.</summary>
    public long HeapBefore { get; init; }

    public long HeapAfter { get; init; }

    /// <summary>Windows said of so many pictures that nobody can see the window.</summary>
    public int PicturesNobodySaw { get; init; }

    /// <summary>Why the numbers are worth nothing; null when they can be used.</summary>
    public string? Problem => WasMinimised ? "窓が最小化されたため、この結果は使えません。窓を開いたままにして、"
        : WaitsForDisplay && PicturesNobodySaw > 0 ? "窓が見えない間は絵を出すのを休むため、この結果は使えません。窓がほかの窓に隠れず、画面が消えない状態で、" : null;

    /// <summary>Somebody has stopped the film.</summary>
    public int PicturesWhileStopped { get; init; }

    public PlaySample[] Samples { get; init; } = [];

    public bool WasMinimised => Array.Exists(Samples, sample => sample.IsMinimised);

    public bool WasHidden => PicturesNobodySaw > 0 || Array.Exists(Samples, sample => sample.Hidden > MostHidden);

    /// <inheritdoc cref="MeasureResult.Growing"/>
    public string[]? Growing => MeasureResult.FindGrowth([.. Samples.Select(sample => sample.Memory)], HeapAfter - HeapBefore);

    /// <param name="displayRate">0 when it was not waited for, or is not known.</param>
    /// <param name="limit">The most pictures a second that were wanted; 0 for no limit.</param>
    public static PlayResult Of(ReadOnlySpan<PlayedPicture> pictures, IReadOnlyCollection<float> gpu, double seconds, double warmUp, double displayRate, double limit)
    {
        var all = pictures.ToArray();
        var expected = displayRate > 0 && limit >= 1 ? Math.Min(displayRate, limit) : 0;
        expected = displayRate > 0 && expected == 0 ? displayRate : expected;
        float[] sound = [.. all.Select(picture => picture.AheadOfSound).Where(float.IsFinite)];
        return new PlayResult(
            seconds, warmUp, all.Length, all.Length / seconds, Of(picture => picture.Whole), Spread.Of([.. all.Where(picture => !picture.IsJump).Select(picture => (double)picture.Whole)]),
            new PartTimes(
                Of(picture => picture.Motion), Of(picture => picture.Physics), Of(picture => picture.Drawing), Of(picture => picture.Display), Of(picture => picture.Limit),
                Of(picture => picture.Other)),
            Spread.Of([.. gpu.Select(time => (double)time)]), expected, Math.Max((int)Math.Round(seconds * expected) - all.Length, 0),
            expected > 0 ? all.Count(picture => picture.Whole > 1500 / expected) : 0, all.Count(picture => picture.IsJump),
            sound.Length == 0 ? null : new SoundDifference(sound.Length, sound.Average(), sound.Min(), sound.Max()),
            [.. all.OrderByDescending(picture => picture.Whole).Take(SlowestCount)]);

        Spread Of(Func<PlayedPicture, float> time) => Spread.Of([.. all.Select(picture => (double)time(picture))]);
    }

    /// <param name="limit">The most pictures a second that the project wants.</param>
    public string ToJson(string project, string build, string adapter, Size size, bool waitsForDisplay, float limit, IReadOnlyList<string> warnings) => JsonSerializer.Serialize(
        new { problem = Problem, project, build, adapter, width = size.Width, height = size.Height, waitsForDisplay, limit, counted = "handed to Windows, not seen on the screen", warnings, measured = this },
        new JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,

            // The sound of a picture without one.
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        });
}
