using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FacetStage.Edit;
using FacetStage.Physics;

namespace FacetStage.Viewer;

/// <summary>The switches of the menu ファイル, 自動更新 of MMEffect, and 省エネモード. ASSUMED as the others that go for all projects: MMD has them in no file that was recorded.</summary>
/// <param name="SoundsWhenStepping">ﾌﾚｰﾑ移動時WAVを鳴らす.</param>
/// <param name="SilencesSound">WAVファイルを鳴らさない, the opposite of the mark below the picture.</param>
/// <param name="KeepsLastFolder">ﾃﾞﾌｫﾙﾄﾌｫﾙﾀﾞを前回位置とする. MMD has it on when it starts.</param>
internal sealed record WindowOptions(bool SoundsWhenStepping = false, bool SilencesSound = false, bool KeepsLastFolder = true)
{
    /// <summary>自動更新, see <see cref="PlayerSession.FollowsEffectFiles"/>.</summary>
    public bool FollowsEffectFiles { get; init; } = true;

    /// <summary>省エネモード, see <see cref="PlayerSession.SavesEnergy"/>. MMD remembers it too, as recorded; but there it is off until somebody switches it on.</summary>
    public bool SavesEnergy { get; init; } = true;

    /// <summary>別窓: the picture is in a <see cref="PictureWindow"/>. As recorded, MMD remembers this and the next, and has neither in a PMM.</summary>
    public bool HasPictureWindow { get; init; }

    /// <summary>別窓最前列表示.</summary>
    public bool IsPictureWindowOnTop { get; init; }

    /// <summary>Where that window was last, in pixels of the screens; null when it never was open.</summary>
    public Rectangle? PictureWindowPlace { get; init; }
}

/// <summary>What the player remembers. Nothing about it can stop the program: a file that is damaged or cannot be read counts as none.</summary>
internal sealed class PlayerSettings
{
    private const string MmdFolderName = "mmdFolder", AntialiasingName = "antialiasing", TranslucentName = "translucentModels", HidesName = "hideModels", FineShadowName = "fineShadows";
    private const string OnOffName = "onOffWhilePlaying", FollowsName = "followCamera", SteppingName = "soundWhenStepping", SilentName = "silenceSound", LastFolderName = "keepLastFolder", FollowsEffectsName = "autoUpdateEffects", EnergyName = "saveEnergy";
    private const string ApartName = "pictureWindow", OnTopName = "pictureWindowOnTop", PlaceName = "pictureWindowPlace", LanguageName = "language";
    private const string ExportFormatName = "exportFormat", CodecName = "exportCodec", CodecStateName = "exportCodecState", PerSecondName = "exportPerSecond", Mp4QualityName = "exportMp4Quality";

    private readonly string _file;

    /// <param name="file">Need not exist. Tests have one of their own.</param>
    public PlayerSettings(string file)
    {
        _file = file;
        Errors = ErrorLog.Beside(file);
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            if (document.RootElement is not { ValueKind: JsonValueKind.Object } all)
            {
                return;
            }

            if (all.TryGetProperty(MmdFolderName, out var folder) && folder.ValueKind == JsonValueKind.String && folder.GetString() is { Length: > 0 } text)
            {
                MmdFolder = text;
            }

            var usual = PlayOptions.Usual;
            Options = new PlayOptions(Is(AntialiasingName, usual.Antialiases), Is(TranslucentName, usual.IsTranslucent), Is(HidesName, usual.HidesModels), Is(FineShadowName, usual.HasFineShadows),
                Is(OnOffName, usual.OnOffWhilePlaying));
            FollowsCamera = Is(FollowsName, false);
            Window = new WindowOptions(Is(SteppingName, Window.SoundsWhenStepping), Is(SilentName, Window.SilencesSound), Is(LastFolderName, Window.KeepsLastFolder))
            {
                FollowsEffectFiles = Is(FollowsEffectsName, Window.FollowsEffectFiles),
                SavesEnergy = Is(EnergyName, Window.SavesEnergy),
                HasPictureWindow = Is(ApartName, Window.HasPictureWindow),
                IsPictureWindowOnTop = Is(OnTopName, Window.IsPictureWindowOnTop),
                PictureWindowPlace = PlaceOf(TextOf(PlaceName)),
            };

            Language = TextOf(LanguageName) is { } language && Enum.GetNames<Language>().Contains(language) ? Enum.Parse<Language>(language) : null;
            Export = new ExportOptions(Named(ExportFormatName, Export.Format),
                NumberOf(CodecName) is >= 0 and <= uint.MaxValue and var codec ? (uint)codec : 0, StateOf(TextOf(CodecStateName)),
                NumberOf(PerSecondName) is >= 1 and <= FilmPlan.MostPerSecond and var rate ? (int)rate : Export.PerSecond) { Quality = Named(Mp4QualityName, Export.Quality) };

            // A number is no name, though .NET takes it for one.
            T Named<T>(string name, T otherwise) where T : struct, Enum => TextOf(name) is { } text && !int.TryParse(text, out _) && Enum.TryParse<T>(text, out var value) && Enum.IsDefined(value) ? value : otherwise;

            string? TextOf(string name) => all.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            long? NumberOf(string name) => all.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

            bool Is(string name, bool otherwise) => all.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : otherwise;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
        }
    }

    /// <summary>What counts already and is in no file, because the last try failed: it goes with the next.</summary>
    private readonly Dictionary<string, object> _unwritten = [];

    /// <summary>Where the details of errors go.</summary>
    public ErrorLog Errors { get; }

    /// <summary>Where the copies of what is not saved yet go; beside the settings, so that tests, which have settings of their own, never write into that of the user.</summary>
    public string AutoSaveFolder => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_file))!, "AutoSave");

    public static string UsualFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProgramName.Shown, "settings.json");

    /// <summary>The folder of MikuMikuDance.exe as the user has chosen it; null before that.</summary>
    public string? MmdFolder { get; private set; }

    /// <summary>What is switched for the picture and for playing.</summary>
    public PlayOptions Options { get; private set; } = PlayOptions.Usual;

    /// <summary>ﾓﾃﾞﾙ編集時ｶﾒﾗ･照明追従, see <see cref="EditingView.FollowsCamera"/>.</summary>
    public bool FollowsCamera { get; private set; }

    /// <summary>English Mode; null as long as nobody has chosen, see <see cref="Speech.AtStart"/>.</summary>
    public Language? Language { get; private set; }

    /// <summary>How the last film was written.</summary>
    public ExportOptions Export { get; private set; } = new();

    /// <summary>What is switched in the menu ファイル, 自動更新, and 省エネモード.</summary>
    public WindowOptions Window { get; private set; } = new();

    /// <inheritdoc cref="Keep(PlayOptions, bool)"/>
    public Wording? Keep(WindowOptions options)
    {
        var before = Values();
        Window = options;
        return Write([.. Values().Except(before)]);

        (string, object)[] Values() =>
        [
            (SteppingName, Window.SoundsWhenStepping), (SilentName, Window.SilencesSound), (LastFolderName, Window.KeepsLastFolder), (FollowsEffectsName, Window.FollowsEffectFiles),
            (EnergyName, Window.SavesEnergy), (ApartName, Window.HasPictureWindow), (OnTopName, Window.IsPictureWindowOnTop), (PlaceName, TextOf(Window.PictureWindowPlace)),
        ];
    }

    /// <inheritdoc cref="Keep(PlayOptions, bool)"/>
    public Wording? Keep(ExportOptions options)
    {
        var before = Values();
        Export = options;
        return Write([.. Values().Except(before)]);

        (string, object)[] Values() =>
        [
            (ExportFormatName, Export.Format.ToString()), (CodecName, (long)Export.Codec), (CodecStateName, Convert.ToBase64String(Export.State.AsSpan())), (PerSecondName, Export.PerSecond),
            (Mp4QualityName, Export.Quality.ToString()),
        ];
    }

    /// <summary>They count at once, as the folder. Only what is another now than before gets into the file: another window can have switched the rest.</summary>
    /// <inheritdoc cref="SetMmdFolder"/>
    public Wording? Keep(PlayOptions options, bool followsCamera)
    {
        var before = Values();
        (Options, FollowsCamera) = (options, followsCamera);
        return Write([.. Values().Except(before)]);

        (string, object)[] Values() =>
        [
            (AntialiasingName, Options.Antialiases), (TranslucentName, Options.IsTranslucent), (HidesName, Options.HidesModels), (FineShadowName, Options.HasFineShadows),
            (OnOffName, Options.OnOffWhilePlaying), (FollowsName, FollowsCamera),
        ];
    }

    /// <inheritdoc cref="Keep(PlayOptions, bool)"/>
    public Wording? Keep(Language language)
    {
        Language = language;
        return Write((LanguageName, language.ToString()));
    }

    /// <summary>The folder counts at once, also when it cannot be written down.</summary>
    /// <returns>Why it could not, for the user; null when all is well.</returns>
    public Wording? SetMmdFolder(string folder)
    {
        MmdFolder = folder;
        return Write((MmdFolderName, folder));
    }

    /// <summary>All else that is in the file stays: what another window, or a later version, has written meanwhile.</summary>
    private Wording? Write(params (string Name, object Value)[] values)
    {
        foreach (var (name, value) in values)
        {
            _unwritten[name] = value;
        }

        try
        {
            var all = ReadAll();
            foreach (var (name, value) in _unwritten)
            {
                all[name] = JsonValue.Create(value);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
            OutputFiles.Write(_file, stream => JsonSerializer.Serialize(stream, all, new JsonSerializerOptions { WriteIndented = true }));
            _unwritten.Clear();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Wording.Of(() => ErrorText.Of(error));
        }
    }

    /// <summary>Left, top, width and height.</summary>
    private static string TextOf(Rectangle? place) => place is { } p ? FormattableString.Invariant($"{p.X} {p.Y} {p.Width} {p.Height}") : "";

    /// <summary>Damaged it counts as none. Whether it is on a screen is for whoever puts a window there.</summary>
    private static Rectangle? PlaceOf(string? text)
    {
        const int far = 1 << 20;
        int?[] numbers = [.. (text ?? "").Split(' ').Select(part => int.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number is > -far and < far ? number : (int?)null)];
        return numbers is [{ } x, { } y, { } width, { } height] && width > 0 && height > 0 ? new Rectangle(x, y, width, height) : null;
    }

    /// <summary>What a codec has said. Damaged it counts as nothing.</summary>
    private static ImmutableArray<byte> StateOf(string? text)
    {
        var bytes = new byte[text?.Length ?? 0];
        return Convert.TryFromBase64String(text ?? "", bytes, out var count) ? [.. bytes.AsSpan(0, count)] : [];
    }

    /// <summary>Empty when there is no such file, or it is damaged.</summary>
    private JsonObject ReadAll()
    {
        try
        {
            if (File.Exists(_file) && JsonNode.Parse(File.ReadAllText(_file)) is JsonObject all)
            {
                // Only now it looks whether a name is there twice.
                _ = all.Count;
                return all;
            }
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
        }

        return [];
    }
}
