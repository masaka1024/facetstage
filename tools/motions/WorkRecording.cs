using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FacetStage.Motions;

/// <summary>What tools\record.ps1 does in the real MMD to make one recording. The list is written beside the projects, in the order of worth.</summary>
/// <param name="Name">Also the folder of the recording, below the one for recordings of motions.</param>
/// <param name="Decides">For the person who reads the list: what can be answered with it.</param>
/// <param name="Project">Full path of the PMM.</param>
/// <param name="Minutes">Estimated from earlier recordings.</param>
public sealed record WorkRecording(string Name, string Decides, string Project, double Minutes)
{
    /// <summary>The first and last frames that MMD writes as a film, one after the other. Pictures near a border are not to be trusted, so a range is a little longer than needed.</summary>
    public required int[][] Ranges { get; init; }

    /// <summary>The frames of which the recorder keeps a picture.</summary>
    public int[] Images { get; init; } = [];

    /// <summary>Of the picture that MMD writes. A film may not pass 4 GB, so the long ones are small.</summary>
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;

    public bool Physics { get; init; }
    public bool Effects { get; init; }

    /// <summary>With physics MMD never does the same twice.</summary>
    public int Runs { get; init; } = 1;

    /// <summary>One of the two that are made first, to see that all works.</summary>
    public bool IsTrial { get; init; }

    /// <summary>Whether the film gets the sound of the project; then it is kept as sound.avi.</summary>
    public bool KeepsSound { get; init; }

    /// <summary>What the menu is set to. A PMM does not have it. All earlier recordings of motions had it on, as the log of making them shows for each.</summary>
    public bool Antialiasing { get; init; } = true;

    /// <summary>What the menu is set to: 0 for off, 1 for the whole picture, 2 for its middle. Earlier recordings had what their PMM says, so that is given here unless it is what is tried.</summary>
    public required int ScreenCapture { get; init; }

    /// <summary>Not a motion but every call of one picture, as in stage 1, while MMD stands at frame 0.</summary>
    public bool IsFrameLog { get; init; }

    /// <summary>For each of the ranges what the menu 物理演算 is set to before its film, with the numbers of a PMM: 0 演算しない, 1 常に演算, 2 オン/オフモード, 3 トレースモード. Null for what <see cref="Physics"/> says.</summary>
    public int[]? PhysicsModes { get; init; }

    /// <summary>Full path of a VMD that MMD loads into <see cref="MotionModel"/> at frame 0, before the films; null for none.</summary>
    public string? Motion { get; init; }

    /// <summary>The model as MMD's list has it. With a VMD it has to be there.</summary>
    public string? MotionModel { get; init; }

    /// <summary>Only made when it is asked for by its name; null for no.</summary>
    public bool? IsSpare { get; init; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write(IEnumerable<WorkRecording> recordings) => JsonSerializer.Serialize(recordings, Options);

    public static WorkRecording[] Read(string json) => JsonSerializer.Deserialize<WorkRecording[]>(json, Options)!;
}
