using System.Collections.Immutable;
using FacetStage.Film;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What a film can be written as. A new one also needs an entry in <see cref="ExportQuestion.KindsWith"/> and a writer in <see cref="Exporting"/>.</summary>
internal enum ExportFormat
{
    /// <summary>An AVI without compression, with opacity.</summary>
    Uncompressed,

    /// <summary>An AVI with a codec of Windows.</summary>
    Codec,

    /// <summary>An MP4 with what is in Windows, see <see cref="Mp4Film"/>.</summary>
    Mp4,

    /// <summary>PNG files with numbers in a folder.</summary>
    Pictures,
}

/// <summary>An entry of the list of kinds.</summary>
/// <param name="Handler">The codec, if it is one.</param>
/// <param name="Quality">Only for <see cref="ExportFormat.Mp4"/>.</param>
internal sealed record ExportKind(string Name, ExportFormat Format, uint Handler = 0, Mp4Quality Quality = Mp4Quality.Usual)
{
    public override string ToString() => Name;
}

/// <summary>What is remembered for the next film. How much of a project was written belongs to that, and is not.</summary>
/// <param name="Codec">Its four letters; 0 when there was none. A film of a kind that knows no codecs leaves that of before.</param>
/// <param name="State">See <see cref="CodecChoice"/>.</param>
internal sealed record ExportOptions(ExportFormat Format, uint Codec, ImmutableArray<byte> State, int PerSecond)
{
    public ExportOptions() : this(ExportFormat.Uncompressed, 0, [], FilmPlan.UsualPerSecond)
    {
    }

    /// <summary>Of an MP4.</summary>
    public Mp4Quality Quality { get; init; }

    public static ExportOptions Of(ExportAnswer answer, ExportOptions before)
    {
        var knowsNone = answer.Format is ExportFormat.Mp4 or ExportFormat.Pictures;
        return new(answer.Format, answer.Codec?.Handler ?? (knowsNone ? before.Codec : 0), answer.Codec?.State ?? (knowsNone ? before.State : []), answer.Plan.PerSecond) { Quality = answer.Quality };
    }
}

/// <summary>The codecs of Windows. Tests have others.</summary>
/// <param name="HasSettings">Whether there is anything that <paramref name="Configure"/> could ask.</param>
/// <param name="Configure">See <see cref="VideoCodec.Configure"/>: null when the user has changed his mind.</param>
/// <param name="ProblemOf">For width, height and pictures in a second: why it cannot be used, for the user; null when it can.</param>
internal sealed record CodecAccess(
    Func<ImmutableArray<CodecInfo>> List, Func<CodecChoice, bool> HasSettings, Func<CodecChoice, nint, CodecChoice?> Configure, Func<CodecChoice, int, int, int, string?> ProblemOf)
{
    public static CodecAccess OfWindows { get; } = new(VideoCodec.List, VideoCodec.HasSettings, VideoCodec.Configure, Try);

    /// <summary>The same for an MP4, which has no codec to choose.</summary>
    public Func<int, int, int, Mp4Quality, string?> Mp4ProblemOf { get; init; } = Mp4Film.ProblemOf;

    /// <summary>Some refuse a size, and some take nothing at all. Only beginning with it tells.</summary>
    private static string? Try(CodecChoice choice, int width, int height, int perSecond)
    {
        try
        {
            VideoCodec.Compress(choice, width, height, perSecond).Dispose();
            return null;
        }
        catch (CodecException error)
        {
            return error.Message;
        }
    }
}

/// <summary>What the window with the settings of a film asks.</summary>
/// <param name="File">What the user has chosen.</param>
/// <param name="Plan">What it begins with. The size is not asked for, it is that of the project.</param>
/// <param name="HasSound">Whether there is any.</param>
/// <param name="Kind">The place in <paramref name="Kinds"/> of what it begins with.</param>
/// <param name="Codec">What was used the last time, also when it does not begin with that; 0 for none.</param>
/// <param name="State">The settings of <paramref name="Codec"/>.</param>
/// <param name="SizeOf">Bytes of a film without compression.</param>
/// <param name="Notice">For the user; empty for nothing.</param>
internal sealed record ExportQuestion(
    string File, FilmPlan Plan, bool HasSound, ImmutableArray<ExportKind> Kinds, int Kind, uint Codec, ImmutableArray<byte> State, CodecAccess Codecs, Func<FilmPlan, long> SizeOf, string Notice)
{
    public const string AviEnding = ".avi", Mp4Ending = ".mp4";

    /// <param name="plan">What the project asks for.</param>
    /// <param name="file">Its ending says whether it is to be an MP4; of the others it is what it was the last time.</param>
    /// <param name="options">Of the last time. Without the codec that it had, there is no compression.</param>
    public static ExportQuestion For(string file, FilmPlan plan, ExportOptions options, CodecAccess codecs, Func<FilmPlan, long> sizeOf)
    {
        var kinds = KindsWith(codecs.List());
        var format = IsMp4(file) ? ExportFormat.Mp4 : options.Format != ExportFormat.Mp4 ? options.Format : options.Codec == 0 ? ExportFormat.Uncompressed : ExportFormat.Codec;
        var kind = PlaceIn(kinds, format, format == ExportFormat.Codec ? options.Codec : 0, options.Quality);
        return new ExportQuestion(file, plan with { PerSecond = options.PerSecond }, plan.HasSound, kinds, Math.Max(kind, 0), options.Codec, options.State, codecs, sizeOf,
            kind < 0 ? Texts.CodecIsGone(AviFormat.Name(options.Codec)) : "");
    }

    /// <summary>The same once more, with what the user has chosen the last time.</summary>
    public ExportQuestion After(ExportAnswer answer) =>
        this with { Plan = answer.Plan with { HasSound = answer.Format == ExportFormat.Pictures ? HasSound : answer.Plan.HasSound }, Kind = PlaceIn(Kinds, answer.Format, answer.Codec?.Handler ?? 0, answer.Quality), Codec = answer.Codec?.Handler ?? Codec, State = answer.Codec?.State ?? State, Notice = "" };

    /// <summary>
    /// Where such a film goes. Pictures get a folder of their own, with the name of the film, so that they do not lie among other files. The kind decides the ending; that can lead to a file
    /// about which nobody was asked.
    /// </summary>
    /// <param name="file">With one of the two endings.</param>
    public static string PlaceOf(string file, ExportFormat format) => format switch
    {
        ExportFormat.Pictures => Path.Combine(Path.GetDirectoryName(file) ?? "", Path.GetFileNameWithoutExtension(file)),
        ExportFormat.Mp4 => IsMp4(file) ? file : Path.ChangeExtension(file, Mp4Ending),
        _ => IsMp4(file) ? Path.ChangeExtension(file, AviEnding) : file,
    };

    public static bool IsMp4(string file) => Path.GetExtension(file).Equals(Mp4Ending, StringComparison.OrdinalIgnoreCase);

    /// <returns>-1 when it is not there.</returns>
    private static int PlaceIn(ImmutableArray<ExportKind> kinds, ExportFormat format, uint codec, Mp4Quality quality) =>
        kinds.ToList().FindIndex(kind => kind.Format == format && kind.Handler == codec && (format != ExportFormat.Mp4 || kind.Quality == quality));

    /// <summary>Several codecs can have the same name, so the four letters stand there too.</summary>
    private static ImmutableArray<ExportKind> KindsWith(ImmutableArray<CodecInfo> codecs) =>
    [
        new(Texts.Uncompressed, ExportFormat.Uncompressed),
        .. Enum.GetValues<Mp4Quality>().Select(quality => new ExportKind(Texts.Mp4Name(quality), ExportFormat.Mp4, Quality: quality)),
        .. codecs.Select(codec => new ExportKind(Texts.CodecName(codec.Name, AviFormat.Name(codec.Handler)), ExportFormat.Codec, codec.Handler)),
        new(Texts.NumberedPictures, ExportFormat.Pictures),
    ];
}

/// <param name="Codec">Only for <see cref="ExportFormat.Codec"/>.</param>
/// <param name="Quality">Only for <see cref="ExportFormat.Mp4"/>.</param>
internal sealed record ExportAnswer(ExportFormat Format, CodecChoice? Codec, FilmPlan Plan, Mp4Quality Quality = Mp4Quality.Usual);
