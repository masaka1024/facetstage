using System.Text.Json;
using System.Text.Json.Serialization;

namespace FacetStage.Scene;

/// <summary>
/// A scene written as JSON: one frame's camera, light and objects. Angles are in degrees. Paths may use the
/// prefixes of <see cref="TestData"/>; other relative paths start at the scene file's folder.
/// </summary>
public sealed class SceneFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        AllowDuplicateProperties = false,

        // A misspelled key must not be silently ignored.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public required int Width { get; init; }
    public required int Height { get; init; }
    public bool Antialias { get; init; }

    /// <summary>0 = off, 1 = mode1, 2 = mode2.</summary>
    public int SelfShadow { get; init; } = 1;

    public bool GroundShadow { get; init; } = true;
    public int[] Background { get; init; } = [255, 255, 255];
    public required SceneCamera Camera { get; init; }
    public required SceneLight Light { get; init; }

    /// <summary>In draw order.</summary>
    public required SceneObject[] Objects { get; init; }

    /// <summary>The folder of the scene file.</summary>
    [JsonIgnore]
    public string Folder { get; private set; } = "";

    public static SceneFile Load(string path)
    {
        try
        {
            var json = File.ReadAllBytes(path).AsSpan();
            var scene = JsonSerializer.Deserialize<SceneFile>(json.StartsWith("\uFEFF"u8) ? json[3..] : json, Options)
                ?? throw new FormatException("中身がありません。");
            scene.Check();
            scene.Folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            return scene;
        }
        catch (Exception error) when (error is JsonException or FormatException)
        {
            throw new FormatException($"場面ファイル「{path}」を読めません。{error.Message}", error);
        }
    }

    private void Check()
    {
        Require(Width is > 0 and <= 16384, "width は1～16384にしてください。");
        Require(Height is > 0 and <= 16384, "height は1～16384にしてください。");
        Require(SelfShadow is >= 0 and <= 2, "selfShadow は0、1、2のどれかにしてください。");
        Require(
            Background is { Length: 3 } && Background.All(v => v is >= 0 and <= 255),
            "background は0～255の数値3個にしてください。");
        Require(Camera is not null, "camera がありません。");
        Three(Camera!.Target, "camera.target");
        Three(Camera.Rotation, "camera.rotation");
        Require(float.IsFinite(Camera.Distance), "camera.distance が大きすぎます。");
        Require(Camera.Fov is > 0 and < 180, "camera.fov は0より大きく180より小さくしてください。");
        Require(Light is not null, "light がありません。");
        Three(Light!.Direction, "light.direction");
        Require(Light.Direction.Any(v => v != 0), "light.direction が0です。");
        Require(
            Light.Color is { Length: 3 } && Light.Color.All(v => v is >= 0 and <= 1),
            "light.color は0～1の数値3個にしてください（MMDの画面の154は約0.602です）。");
        Require(Objects is not null && Objects.All(o => o?.File is not null), "objects の中身に file がありません。");

        foreach (var item in Objects!)
        {
            foreach (var pose in item.Bones?.Values ?? Enumerable.Empty<SceneBonePose>())
            {
                Require(pose is not null, "bones の中身がありません。");
                if (pose!.Move is not null) Three(pose.Move, "move");
                if (pose.Rotate is not null) Three(pose.Rotate, "rotate");
            }

            Require(item.Morphs?.Values.All(float.IsFinite) ?? true, "morphs の値が大きすぎます。");
            Require(item.Size is not { } size || float.IsFinite(size), "size が大きすぎます。");
            Require(item.Effects?.Values.All(f => f is not null) ?? true, "effects のファイル名がありません。");
            Require(
                item.MaterialEffects?.All(e => e is { Target: not null, Materials: not null, File: not null }) ?? true,
                "materialEffects には target、materials、file が要ります。");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new FormatException(message);
        }
    }

    private static void Three(float[]? values, string name) =>
        Require(values is { Length: 3 } && values.All(float.IsFinite), $"{name} は数値3個にしてください。");
}

public sealed class SceneCamera
{
    public required float[] Target { get; init; }
    public required float Distance { get; init; }
    public required float[] Rotation { get; init; }
    public required float Fov { get; init; }
}

public sealed class SceneLight
{
    public required float[] Direction { get; init; }

    /// <summary>
    /// 0 to 1, the value MMD computes with. Its panel shows other numbers: the default 154 is used as 0.602.
    /// </summary>
    public required float[] Color { get; init; }
}

public sealed class SceneObject
{
    public required string File { get; init; }

    /// <summary>Tab name to effect file.</summary>
    public Dictionary<string, string>? Effects { get; init; }

    public SceneMaterialEffect[]? MaterialEffects { get; init; }
    public Dictionary<string, SceneBonePose>? Bones { get; init; }
    public Dictionary<string, float>? Morphs { get; init; }

    /// <summary>The size on MMD's accessory panel; accessories only.</summary>
    public float? Size { get; init; }
}

public sealed class SceneBonePose
{
    public float[]? Move { get; init; }

    /// <summary>Degrees about X, Y and Z; <see cref="StillScene"/> says in which order.</summary>
    public float[]? Rotate { get; init; }
}

public sealed class SceneMaterialEffect
{
    public required string Target { get; init; }

    /// <summary>Material numbers and ranges, for example "0-3,5".</summary>
    public required string Materials { get; init; }

    public required string File { get; init; }
}
