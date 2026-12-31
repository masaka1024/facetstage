using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>MMD's self shadow setting.</summary>
public enum ShadowMode { Off, Mode1, Mode2 }

/// <summary>What an accessory shows that names the texture screen.bmp: the picture drawn before this one, or a part of it. The numbers are those of the projects.</summary>
public enum ScreenCapture
{
    /// <summary>
    /// Nothing. As recorded, an accessory that throws shadows (<see cref="ObjectState.HasGroundShadow"/>) then has a black texture and any other none, in the window (check_stage) as in films
    /// (dance, shadow_on, look_additive). Whether the ground shadow is shown makes no difference. ASSUMED: that the frame decides when keys turn the shadow of the accessory, and that the mode
    /// of the self shadow counts for nothing; without self shadow only an accessory that throws none was seen (check_stage_ss0).
    /// </summary>
    Off = 0,

    /// <summary>All of it.</summary>
    Whole = 1,

    /// <summary>The middle with 4:3, at full height.</summary>
    Middle = 2,

    /// <summary>
    /// No picture of the screen but the whole one of the film behind the scene, at the same moment, also when the film itself is not shown; black without a film. A still picture behind the scene
    /// never gets there. The place and the size of the film do not count: it was recorded only where it covers the output, so that is ASSUMED.
    /// </summary>
    Film = 3,
}

/// <summary>A film or a still picture behind the scene.</summary>
/// <param name="File">Full path.</param>
/// <param name="X">The place of its left edge, and <paramref name="Y"/> of the upper one, counted from the upper left corner of the output as if that were 1280 pixels wide. The height of the output does not count.</param>
/// <param name="Size">So many of those pixels are one of the picture. MMD lets it go below 0. It can be any number that a file can hold, also none.</param>
/// <param name="Seconds">The time of the project, which says what a film shows. 0 for a still picture.</param>
public sealed record BackdropState(string File, bool IsFilm, float X, float Y, float Size, double Seconds);

/// <summary>Everything a renderer needs to draw one frame.</summary>
public sealed class FrameState
{
    public required Camera Camera { get; init; }
    public required Light Light { get; init; }

    /// <summary>In draw order.</summary>
    public required ObjectState[] Objects { get; init; }

    /// <summary>Seconds from frame 0.</summary>
    public float Time { get; init; }

    /// <summary>Seconds since the previous frame.</summary>
    public float Elapsed { get; init; }

    /// <summary>
    /// What TIME and ELAPSEDTIME give to effects, unless they ask for SyncInEditMode. A clock's while a project is stopped. Null while it plays and
    /// for pictures that are written to files; then the frame alone decides, and the same frame gives the same picture. The first picture of a film has one too,
    /// which no clock has made: there the two kinds differ.
    /// </summary>
    public ClockTime? Clock { get; init; }

    /// <summary>For effects. Only who draws for a window sets it, so nothing of the mouse gets into what is written to files.</summary>
    public MouseState Mouse { get; set; }

    public int Width { get; init; }
    public int Height { get; init; }
    public bool Antialias { get; init; }

    /// <summary>
    /// How much is seen of all models, beside what their materials say; 0 for nothing but their shadows, which stay as they are. The outlines go with them. Accessories have an opacity of
    /// their own.
    /// </summary>
    public float ModelOpacity { get; init; } = 1;

    public ShadowMode ShadowMode { get; init; }

    /// <summary>MMD's 美影: the self shadow is calculated with more pixels.</summary>
    public bool HasFineShadows { get; init; }

    /// <summary>Off, all is drawn as if nothing had an effect of its own.</summary>
    public bool UsesEffects { get; init; } = true;

    /// <summary>
    /// ワイヤーフレーム表示: of the faces of models and accessories only the edges of their triangles are seen, in the colours that the faces have there. Outlines are not drawn. The shadows, on the ground and in
    /// the self shadow, what is behind the scene and what effects draw on the whole screen stay as they are.
    /// </summary>
    public bool IsWireframe { get; init; }

    /// <summary>ミップマップ(異方性フィルタ): off, the textures of models and accessories are read from their finest level alone, and effects are converted without MME_MIPMAP.</summary>
    public bool HasMipmaps { get; init; } = true;

    /// <summary>The offscreen tabs that <see cref="ObjectState.Effects"/> speaks of, to tell those of one name apart. Without them, as in scenes, the names in the effects are the tabs.</summary>
    public ImmutableArray<EffectTab>? EffectTabs { get; init; }

    /// <summary>The range of the self shadow as motions store it, 0.1 minus a hundred thousandth of the panel's number.</summary>
    public float ShadowDistance { get; init; } = 0.01125f;

    public bool GroundShadow { get; init; }

    /// <summary>
    /// MMD's brightness of the ground shadow, 1 as a rule. It multiplies the colour of the shadow and also, as recorded with 0.5, the light on accessories that has no direction.
    /// </summary>
    public float GroundShadowStrength { get; init; } = 1;

    /// <summary>Whether what lies under the ground shadow is seen through it.</summary>
    public bool IsGroundShadowTransparent { get; init; } = true;

    /// <summary>Of the outlines of PMD models. A PMX has its own for each material.</summary>
    public Vector3 PmdEdgeColor { get; init; }
    public Vector3 Background { get; init; }

    /// <summary>MMD's 座標軸表示: the axes and the lines of the floor stand in the scene. Only for what is written into files; a window draws its own marks over the picture.</summary>
    public bool HasAxes { get; init; }
    public ScreenCapture ScreenCapture { get; init; }

    /// <summary>What is seen behind the scene, from the back to the front. It covers <see cref="Background"/>, also when that is black.</summary>
    public ImmutableArray<BackdropState> Backdrops { get; init; } = [];

    /// <summary>For <see cref="ScreenCapture.Film"/>; null when there is no film or nothing shows it.</summary>
    public BackdropState? CapturedFilm { get; init; }

    /// <summary>
    /// The same object for pictures that follow each other. With another one <see cref="ScreenCapture"/> forgets what was drawn before and shows this picture itself, so that a
    /// picture does not depend on what was looked at earlier.
    /// </summary>
    public object? Film { get; init; }

    /// <summary>Messages for the user: what is missing, ignored or not supported yet.</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>The same scene, with the same objects, seen from elsewhere, at another time or in another size. Without the warnings.</summary>
    /// <param name="clock">Null for the <see cref="Clock"/> that it has.</param>
    public FrameState With(Camera camera, int width, int height, float time, float elapsed, ClockTime? clock = null) => new()
    {
        Clock = clock ?? Clock,
        Mouse = Mouse,
        Camera = camera,
        Light = Light,
        Objects = Objects,
        Time = time,
        Elapsed = elapsed,
        Width = width,
        Height = height,
        Antialias = Antialias,
        ModelOpacity = ModelOpacity,
        HasFineShadows = HasFineShadows,
        UsesEffects = UsesEffects,
        IsWireframe = IsWireframe,
        HasMipmaps = HasMipmaps,
        EffectTabs = EffectTabs,
        ShadowMode = ShadowMode,
        ShadowDistance = ShadowDistance,
        GroundShadow = GroundShadow,
        GroundShadowStrength = GroundShadowStrength,
        IsGroundShadowTransparent = IsGroundShadowTransparent,
        PmdEdgeColor = PmdEdgeColor,
        Background = Background,
        HasAxes = HasAxes,
        ScreenCapture = ScreenCapture,
        Backdrops = Backdrops,
        CapturedFilm = CapturedFilm,
        Film = Film,
    };
}

/// <summary>One model or accessory in its pose of this frame.</summary>
public sealed class ObjectState
{
    /// <summary>Full path of the model file; empty when the model was not loaded from one.</summary>
    public string File { get; set; } = "";

    /// <summary>
    /// The solved bones, the morphs and the materials. It is used for as long as the object exists: whoever draws reads what is in it at that moment.
    /// </summary>
    public required SceneModel Pose { get; init; }

    public ModelData Model => Pose.Data;

    /// <summary>
    /// The object's own placement: identity for a model, the scale (size × 10) for an accessory. It does not
    /// contain the camera target, which <see cref="Camera.View"/> holds (see <see cref="Camera"/>).
    /// </summary>
    public required Matrix4x4 World { get; set; }

    /// <inheritdoc cref="SceneModel.Worlds"/>
    public ReadOnlySpan<Matrix4x4> BoneWorlds => Pose.Worlds;

    /// <summary>The weight set for each morph, without what group morphs add to it (MMD's slider values).</summary>
    public ReadOnlySpan<float> MorphWeights => Pose.Morphs;

    /// <inheritdoc cref="SceneModel.Materials"/>
    public MaterialState[] Materials => Pose.Materials;
    public EffectAssignment[] Effects { get; set; } = [];

    /// <summary>What the object is in the .emm of its project, "Acs1" or "Pmd2"; empty in a scene.</summary>
    public string EffectId { get; set; } = "";

    /// <summary>From the .emd beside it, or null. <see cref="Effects"/> has it for the main screen already.</summary>
    public OwnEffects? OwnEffects { get; set; }

    /// <summary>Full path of the effect for an object that gets none by itself, "Default" in the .emm; null for the standard drawing.</summary>
    public string? DefaultEffect { get; set; }

    /// <summary>Full path of the effect with the name of the object beside it, when the project was read. Who draws looks for himself, as it can be put there later.</summary>
    public string? SameNameEffect { get; set; }
    public bool Visible { get; set; } = true;

    /// <summary>The numbers of an accessory's panel, when a project moves it; <see cref="World"/> contains them. Effects can ask for them.</summary>
    public AccessoryValues? Panel { get; set; }

    /// <summary>What it draws is added to the picture instead of covering it. The projects set this for lights, and it can be set for a model.</summary>
    public bool IsAdditive { get; set; }

    /// <summary>Whether it takes part in the self shadow, by throwing one and by receiving it. Of a model it is a setting, of an accessory a switch that its keys can turn.</summary>
    public bool HasSelfShadow => Model.IsAccessory ? Panel is { HasShadow: true } : HasModelSelfShadow;

    /// <summary>The setting of a model for <see cref="HasSelfShadow"/>.</summary>
    public bool HasModelSelfShadow { get; set; } = true;

    /// <summary>Whether it throws a shadow on the ground: a model always, an accessory with the same switch as for the self shadow.</summary>
    public bool HasGroundShadow => !Model.IsAccessory || Panel is { HasShadow: true };

    /// <summary>MMD's thickness of the outlines of a model, 1 as a rule; that of the materials is multiplied by it.</summary>
    public float EdgeSize { get; set; } = 1;
}

/// <summary>A material after material morphs. A texture colour is used as colour * Multiply + Add.</summary>
public sealed class MaterialState
{
    public Vector4 Diffuse { get; set; }
    public Vector3 Specular { get; set; }
    public float SpecularPower { get; set; }
    public Vector3 Ambient { get; set; }
    public Vector4 EdgeColor { get; set; }
    public float EdgeSize { get; set; }
    public Vector4 TextureMultiply { get; set; } = Vector4.One;
    public Vector4 TextureAdd { get; set; }
    public Vector4 SphereMultiply { get; set; } = Vector4.One;
    public Vector4 SphereAdd { get; set; }
    public Vector4 ToonMultiply { get; set; } = Vector4.One;
    public Vector4 ToonAdd { get; set; }
}

/// <summary>
/// An effect file set on an object in one of MME's tabs ("main", "MaterialMap", ...). Materials is null
/// for the whole object, otherwise the materials this file replaces the object's effect for.
/// </summary>
/// <param name="File">Null for the standard drawing, whatever the effect that has the target asks for.</param>
/// <param name="IsHidden">Nothing is drawn there; the file does not matter.</param>
/// <param name="IsHiddenByDefault">Nothing is drawn either where the "DefaultEffect" of the effect that has the target hides the object.</param>
/// <param name="IsAutomatic">It is shown, although the rest of the object or what "DefaultEffect" says is not, with what the object gets by itself.</param>
public sealed record EffectAssignment(string Tab, string? File, IReadOnlyList<int>? Materials, bool IsHidden = false, bool IsHiddenByDefault = false, bool IsAutomatic = false);

/// <summary>What the .emd beside a model says: all that "main_default" means for it. An effect with its name beside it does not count then.</summary>
/// <param name="Lines">As they stand there, with the files in full.</param>
/// <param name="Alone">The same for whoever draws, where the .emm says nothing.</param>
/// <param name="UnderTabs">For each tab of the .emm that says something of the object: its lines over these.</param>
public sealed record OwnEffects(ImmutableArray<EmmEntry> Lines, EffectAssignment[] Alone, EffectAssignment[] UnderTabs);

/// <summary>The time as a clock shows it, in seconds.</summary>
/// <param name="Elapsed">Since the last drawing.</param>
public readonly record struct ClockTime(float Time, float Elapsed);

/// <summary>The single directional light.</summary>
/// <param name="Direction">The way the light travels, normalised.</param>
/// <param name="Length">Of the direction as it was entered. MMD's self shadow depends on it, the light itself does not.</param>
public sealed record Light(Vector3 Direction, Vector3 Color, float Length = 1);
