using System.Globalization;
using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>What is being drawn: everything the value of a parameter can depend on.</summary>
internal sealed class DrawState
{
    /// <summary>MMD puts the ground shadow slightly above the ground (from a recorded matrix).</summary>
    private const float ShadowHeight = 0.1f;

    /// <summary>
    /// The colour of the light with a fixed opacity, measured in pictures with two lights, as MMD draws the ground shadow
    /// without a shader. For accessories the opacity is another one: look_shadow and look_ground_half have exactly 0.7 on the whole floor. The strength was recorded for accessories; for
    /// models it is ASSUMED to do the same. ASSUMED too: that it multiplies, as only 0.5 was recorded, and that a shadow that is not transparent covers fully below models
    /// as it does below accessories (look_ground_solid).
    /// </summary>
    public Vector4 GroundShadowColor =>
        new(Frame.Light.Color * Frame.GroundShadowStrength, !Frame.IsGroundShadowTransparent ? 1 : State.Model.IsAccessory ? 0.7f : 0.65f);

    /// <summary>All PMDs take that of the scene, whatever the effect.</summary>
    public Vector4 EdgeColor => new(State.Model.Format == ModelFormat.Pmd ? Frame.PmdEdgeColor : MaterialState.EdgeColor.AsVector3(), MaterialState.EdgeColor.W * ModelOpacity);

    /// <summary>What the user has switched for all models; 1 for an accessory.</summary>
    public float ModelOpacity => State.Model.IsAccessory ? 1 : Frame.ModelOpacity;

    public DrawState()
    {
    }

    public DrawState(FrameState frame, int item, int material, MmdPass pass, int owner, Vector2 screenSize, TextureFiles textures) =>
        Set(frame, item, material, pass, owner, screenSize, textures);

    public FrameState Frame { get; private set; } = null!;

    /// <summary>Is told when somebody asks for the two below; null when nobody wants to know.</summary>
    public PictureWishes? Wishes { get; set; }

    /// <summary>See <see cref="FrameState.Clock"/>.</summary>
    public ClockTime? Clock
    {
        get
        {
            if (Wishes is not null)
            {
                Wishes.Clock |= Frame.Clock is not null;
            }

            return Frame.Clock;
        }
    }

    /// <summary>What ELAPSEDTIME gives without SyncInEditMode.</summary>
    public float ElapsedOfClock
    {
        get
        {
            AskedForElapsed = true;
            return Clock?.Elapsed ?? Frame.Elapsed;
        }
    }

    /// <summary>Whether somebody has asked for that since this was last set to false.</summary>
    public bool AskedForElapsed { get; set; }

    public MouseState Mouse
    {
        get
        {
            if (Wishes is not null)
            {
                Wishes.Mouse = true;
            }

            return Frame.Mouse;
        }
    }

    /// <summary>Index in <see cref="FrameState.Objects"/>.</summary>
    public int Object { get; private set; }

    public int Material { get; private set; }

    public MmdPass Pass { get; private set; }

    /// <summary>The object with the offscreen target that is being drawn, or -1.</summary>
    public int Owner { get; private set; }

    /// <summary>Of the screen or offscreen target.</summary>
    public Vector2 ScreenSize { get; private set; }

    public TextureFiles Textures { get; private set; } = null!;

    private static readonly Material NoMaterial = new();
    private static readonly MaterialState NoMaterialState = new();

    /// <summary>Makes it the state of another draw.</summary>
    public void Set(FrameState frame, int item, int material, MmdPass pass, int owner, Vector2 screenSize, TextureFiles textures)
    {
        (Frame, Object, Material, Pass, Owner, ScreenSize, Textures) = (frame, item, material, pass, owner, screenSize, textures);
        _loopIndices.Clear();
    }

    /// <summary>
    /// What LoopGetIndex has put into parameters, by their exact names. UNDECIDED: how long that counts; here until the technique is done.
    /// </summary>
    public List<(string Name, int Index)> LoopIndices => _loopIndices;

    private readonly List<(string Name, int Index)> _loopIndices = [];

    public void SetLoopIndex(string name, int index)
    {
        for (var i = 0; i < _loopIndices.Count; i++)
        {
            if (_loopIndices[i].Name == name)
            {
                _loopIndices[i] = (name, index);
                return;
            }
        }

        _loopIndices.Add((name, index));
    }

    /// <summary>Null when it keeps its usual value.</summary>
    public int? LoopIndexOf(string name)
    {
        foreach (var (known, index) in _loopIndices)
        {
            if (known == name)
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>For one that waits to be used again: it must not keep the models of the scene.</summary>
    public void Clear() => Set(null!, 0, 0, default, -1, default, null!);

    public ObjectState State => Frame.Objects[Object];

    /// <summary>An empty one while an effect draws the screen for an object without materials.</summary>
    public Material ModelMaterial => Material < State.Model.Materials.Length ? State.Model.Materials[Material] : NoMaterial;

    public MaterialState MaterialState => Material < State.Materials.Length ? State.Materials[Material] : NoMaterialState;

    /// <summary>For the ground shadow it also flattens the object along the light.</summary>
    public Matrix4x4 World
    {
        get
        {
            var direction = Frame.Light.Direction;
            return Pass != MmdPass.Shadow || direction.Y == 0 ? State.World : State.World * new Matrix4x4(
                1, 0, 0, 0,
                -direction.X / direction.Y, 0, -direction.Z / direction.Y, 0,
                0, 0, 1, 0,
                0, ShadowHeight, 0, 1);
        }
    }

    /// <summary>The opacity of an accessory counts together with that of its materials.</summary>
    public Vector4 Diffuse => MaterialState.Diffuse with { W = MaterialState.Diffuse.W * (State.Panel?.Opacity ?? 1) * ModelOpacity };

    public bool UsesToon => !State.Model.IsAccessory;

    /// <summary>As an effect is told, as the next one.</summary>
    public bool HasTexture => Textures.HasTexture(State, ModelMaterial, isStandard: false);

    public bool HasSphere => Textures.HasSphere(State, ModelMaterial, isStandard: false);
}

/// <summary>Writes the value of a parameter for a draw, as many numbers as it returns.</summary>
internal delegate int ValueSource(DrawState draw, Span<float> numbers);

/// <summary>Finds out from semantic, annotations and name where the value of a parameter comes from.</summary>
internal static class SemanticBinder
{
    /// <summary>The most numbers a source writes: a matrix.</summary>
    public const int MaxNumbers = 16;

    /// <summary>The scale of an accessory that is not there; also what MMD multiplies the size on its panel with.</summary>
    private const float AccessoryScale = 10;

    /// <summary>
    /// MMD's light has no place; its position is said to be infinitely far, which nothing can calculate with. CHOSEN, not
    /// measured: no recorded shader reads it.
    /// </summary>
    private const float LightDistance = 1e5f;

    /// <summary>Null when the parameter keeps the value of the effect file, and for a TEXTUREVALUE, which <see cref="EffectValues"/> looks after.</summary>
    /// <param name="warn">Hears about annotations that cannot be read.</param>
    public static ValueSource? Find(FxParam parameter, Action<string> warn)
    {
        if (parameter.Rows == 0)
        {
            return null;
        }

        var semantic = parameter.Semantic.ToUpperInvariant();
        if (semantic.Length == 0)
        {
            return ByName(parameter.Name);
        }

        var isLight = "Light".Equals(parameter.Annotations.Find("Object") as string, StringComparison.OrdinalIgnoreCase);
        return FindMatrix(semantic, isLight) is { } matrix ? Matrix(parameter, matrix) : semantic switch
        {
            "DIFFUSE" when isLight => Vector(draw => new Vector4(HasFixedLight(draw) ? Vector3.One : Vector3.Zero, 1)),
            "AMBIENT" when isLight => Vector(draw => new Vector4(AmbientLight(draw), 1)),
            "SPECULAR" when isLight => Vector(draw => new Vector4(draw.Frame.Light.Color, 1)),
            "DIFFUSE" => Vector(draw => IsGroundShadow(draw) ? new Vector4(0, 0, 0, ShadowAlpha(draw)) : draw.Pass == MmdPass.ObjectSs && draw.State.Model.IsAccessory ? draw.MaterialState.Diffuse : draw.Diffuse), // With a shadow, only EgColor has the Tr of an accessory (tr_dea, tr_egs, tro_dea, tro_egs).
            "AMBIENT" => Vector(draw => IsGroundShadow(draw) ? Vector4.One : AmbientColor(draw)), // MMD gives Direct3D the diffuse colour as ambient and the ambient one as emissive.
            "EMISSIVE" => Vector(draw => IsGroundShadow(draw) ? default : new Vector4(draw.MaterialState.Ambient, Alpha(draw))),
            "SPECULAR" => Vector(draw => IsGroundShadow(draw) ? new Vector4(0, 0, 0, 1) : new Vector4(SpecularColor(draw), Alpha(draw))),
            "SPECULARPOWER" => Scalar(Power),
            "TOONCOLOR" => Vector(draw => new Vector4(draw.Textures.ToonColor(draw.State.Model, draw.ModelMaterial), 1)),
            "EDGECOLOR" => Vector(draw => draw.EdgeColor),
            "GROUNDSHADOWCOLOR" => Vector(draw => draw.GroundShadowColor),
            "POSITION" when isLight => Vector(draw => new Vector4(draw.Frame.Light.Direction * -LightDistance, 1)),
            "POSITION" => Vector(draw => new Vector4(draw.Frame.Camera.Position, 1)),
            "DIRECTION" when isLight => Vector(draw => new Vector4(draw.Frame.Light.Direction, 0)),
            "DIRECTION" => Vector(draw => new Vector4(CameraDirection(draw.Frame.Camera), 0)),
            "ADDINGTEXTURE" => Vector(draw => draw.MaterialState.TextureAdd),
            "MULTIPLYINGTEXTURE" => Vector(draw => draw.MaterialState.TextureMultiply),
            "ADDINGSPHERETEXTURE" => Vector(draw => draw.MaterialState.SphereAdd),
            "MULTIPLYINGSPHERETEXTURE" => Vector(draw => draw.MaterialState.SphereMultiply),
            "VIEWPORTPIXELSIZE" => Vector(draw => new Vector4(draw.ScreenSize, 0, 0)),
            "TIME" => IsSynchronous(parameter, warn) ? Scalar(draw => draw.Frame.Time) : Scalar(draw => draw.Clock?.Time ?? draw.Frame.Time),
            "ELAPSEDTIME" => IsSynchronous(parameter, warn) ? Scalar(draw => draw.Frame.Elapsed) : Scalar(draw => draw.ElapsedOfClock),
            "MOUSEPOSITION" => Vector(draw => new Vector4(draw.Mouse.Place, 0, 0)),
            "LEFTMOUSEDOWN" => Button(mouse => mouse.Left),
            "MIDDLEMOUSEDOWN" => Button(mouse => mouse.Middle),
            "RIGHTMOUSEDOWN" => Button(mouse => mouse.Right),
            "CONTROLOBJECT" => ControlObject(parameter),

            // Not from MME: for standard.fx, which draws some things differently without self shadow.
            "FACETSTAGE_GROUNDSHADOWSTRENGTH" => Vector(draw => new Vector4(draw.Frame.GroundShadowStrength)),
            "FACETSTAGE_DIFFUSE" => Vector(draw => draw.Diffuse), // With the Tr of an accessory.
            "FACETSTAGE_MODELOPACITY" => Scalar(draw => draw.ModelOpacity),
            "FACETSTAGE_VERTEXKIND" => Vector(draw => new Vector4(
                draw.Textures.HasTexture(draw.State, draw.ModelMaterial, isStandard: true) ? 1 : 0, draw.Textures.HasSphere(draw.State, draw.ModelMaterial, isStandard: true) ? 1 : 0,
                draw.State.Model.IsAccessory ? 1 : 0, draw.Pass == MmdPass.ObjectSs ? 1 : draw.Frame.ShadowMode != ShadowMode.Off ? 0 : -1)), // For StandardVertex.
            "FACETSTAGE_HASSELFSHADOW" => Flag(draw => draw.Frame.ShadowMode != ShadowMode.Off),
            _ => null,
        };
    }

    /// <summary>
    /// A value from the effect file as at least <paramref name="count"/> numbers: a single one stands for all components,
    /// what a vector lacks is 0, and so is text, which D3DX does not give as a number either.
    /// </summary>
    public static float[] Numbers(object? value, int count)
    {
        float[] numbers = value switch
        {
            Array array => [.. array.Cast<object>().Select(ToFloat)],
            _ => [ToFloat(value)],
        };
        return numbers.Length == 1 ? [.. Enumerable.Repeat(numbers[0], count)] : [.. numbers, .. new float[Math.Max(count - numbers.Length, 0)]];
    }

    /// <summary>
    /// An annotation as at least <paramref name="count"/> numbers, or null if there is none. Text counts as none, with a
    /// warning: D3DX refuses to read it as a number and leaves the caller with what it had.
    /// </summary>
    public static float[]? Numbers(Annotation[] annotations, string name, int count, Action<string> warn)
    {
        var value = annotations.Find(name);
        if (value is string or string[])
        {
            warn($"注釈「{name}」には数が必要です。書かれていないものとして扱います。");
            return null;
        }

        return value is null ? null : Numbers(value, count);
    }

    /// <summary>Whether a time follows the frame also while the project is stopped.</summary>
    private static bool IsSynchronous(FxParam parameter, Action<string> warn) => Numbers(parameter.Annotations, "SyncInEditMode", 1, warn)?[0] is not (null or 0);

    private static float ToFloat(object? value) => value is null or string ? 0 : Convert.ToSingle(value, CultureInfo.InvariantCulture);

    /// <summary>Recorded: 0 arrives as 0.1.</summary>
    private static float Power(DrawState draw) => MathF.Max(IsGroundShadow(draw) ? 0 : draw.MaterialState.SpecularPower, 0.1f);

    /// <summary>
    /// MMD draws the ground shadow with a D3DMATERIAL9 of its own, the same for every material: see the recorded frames. That effects get it too shows in es_ssao among the
    /// recordings of effects, where ambient and emissive colour give the usual shadow. The same for accessories, but for the alpha of the diffuse colour (sh_md, sh_ma, sh_me, sh_ms, sh_w).
    /// </summary>
    private static bool IsGroundShadow(DrawState draw) => draw.Pass == MmdPass.Shadow;

    private static float ShadowAlpha(DrawState draw) => draw.State.Model.IsAccessory ? 0.7f : 0.5f;

    /// <summary>What a recorded D3DMATERIAL9 has as alpha of its specular and emissive colour.</summary>
    private static float Alpha(DrawState draw) => draw.State.Model.IsAccessory ? 1 : 0;

    /// <summary>
    /// The parameters that are set for their name alone: by MME, and the two colours by MMD, which gives them to its own shader. They are not in the manual of MME.
    /// Recorded for a model and three accessories under a coloured light (probe_eg, probe_spc, probe_pow) and, black, for the ground shadow of a model (es_pmx).
    /// </summary>
    private static ValueSource? ByName(string name) => name switch
    {
        "parthf" => Flag(draw => draw.Frame.ShadowMode == ShadowMode.Mode2),
        "spadd" => Flag(draw => draw.ModelMaterial.SphereMode == SphereMode.Add),
        // ASSUMED, as nothing was recorded: that the manual means 表示 > 半透明化, so true for models and false for accessories, which it does not reach (see DrawState.ModelOpacity)
        "transp" => Flag(draw => draw.ModelOpacity is > 0 and < 1),
        "opadd" => Flag(draw => draw.State.IsAdditive),
        "use_texture" => Flag(draw => draw.HasTexture),
        "use_spheremap" => Flag(draw => draw.HasSphere),
        "use_subtexture" => Flag(draw => draw.HasSphere && draw.ModelMaterial.SphereMode == SphereMode.SubTexture),
        "use_toon" => Flag(draw => draw.UsesToon),
        "EgColor" => Vector(draw => IsGroundShadow(draw) ? new Vector4(0, 0, 0, ShadowAlpha(draw)) : new Vector4(Glow(draw), draw.Diffuse.W)),
        "SpcColor" => Vector(draw => new Vector4(IsGroundShadow(draw) ? Vector3.Zero : Shine(draw), Power(draw))),
        "VertexCount" => Scalar(draw => draw.State.Model.Vertices.Length),
        "SubsetCount" => Scalar(draw => draw.State.Model.Materials.Length),
        _ => null,
    };

    /// <summary>
    /// MMD draws accessories without a shader, with a light and a material for that: recorded (probe_ld, probe_la, probe_ls, probe_lw, probe_ms, probe_mw). The directed light is
    /// white, the ambient one has 0.3 less than the light (also below 0), and the specular colour is a tenth. A model has no directed light: its toon image does that. The ground shadow
    /// of an accessory has the light of a model (sh_ld, sh_la).
    /// </summary>
    private static bool HasFixedLight(DrawState draw) => draw.State.Model.IsAccessory && !IsGroundShadow(draw);

    private static Vector3 AmbientLight(DrawState draw) => draw.Frame.Light.Color - new Vector3(HasFixedLight(draw) ? 0.3f : 0);

    private static Vector3 SpecularColor(DrawState draw) => draw.MaterialState.Specular * (draw.State.Model.IsAccessory ? 0.1f : 1);

    /// <summary>The opacity of the panel is not in it: recorded. ASSUMED, as the recorded material had 1: that the alpha of the file is.</summary>
    private static Vector4 AmbientColor(DrawState draw) => draw.State.Model.IsAccessory ? draw.MaterialState.Diffuse : draw.Diffuse;

    /// <summary>What the light leaves everywhere, and the highlight.</summary>
    private static Vector3 Glow(DrawState draw) => Vector3.Clamp(
        (draw.Diffuse.AsVector3() * AmbientLight(draw)) + draw.MaterialState.Ambient, Vector3.Zero, Vector3.One);

    private static Vector3 Shine(DrawState draw) => SpecularColor(draw) * draw.Frame.Light.Color;

    /// <summary>Where it was pressed last, whether it is down, and when it was pressed.</summary>
    private static ValueSource Button(Func<MouseState, MouseButton> which) => Vector(draw => which(draw.Mouse) is var button ? new Vector4(button.Place, button.IsDown ? 1 : 0, button.Time) : default);

    private static ValueSource Flag(Func<DrawState, bool> value) => Scalar(draw => value(draw) ? 1 : 0);

    private static ValueSource Scalar(Func<DrawState, float> value) => (draw, numbers) =>
    {
        numbers[0] = value(draw);
        return 1;
    };

    private static ValueSource Vector(Func<DrawState, Vector4> value) => (draw, numbers) =>
    {
        value(draw).CopyTo(numbers);
        return 4;
    };

    /// <summary>Row by row, only the rows and columns the parameter has.</summary>
    private static ValueSource Matrix(FxParam parameter, Func<DrawState, Matrix4x4> value) => (draw, numbers) =>
    {
        var matrix = value(draw);
        var count = 0;
        for (var row = 0; row < parameter.Rows; row++)
        {
            for (var column = 0; column < parameter.Columns; column++)
            {
                numbers[count++] = matrix[row, column];
            }
        }

        return count;
    };

    private static Func<DrawState, Matrix4x4>? FindMatrix(string semantic, bool isLight)
    {
        var (name, isTransposed) = Without(semantic, "TRANSPOSE");
        (name, var isInverse) = Without(name, "INVERSE");
        if (Combination(name, isLight) is not { } matrix)
        {
            return null;
        }

        return draw =>
        {
            var result = matrix(draw);
            result = isInverse ? Matrix4x4.Invert(result, out var inverse) ? inverse : Matrix4x4.Identity : result;
            return isTransposed ? Matrix4x4.Transpose(result) : result;
        };

        static (string Name, bool Had) Without(string text, string ending) => text.EndsWith(ending, StringComparison.Ordinal) ? (text[..^ending.Length], true) : (text, false);
    }

    private static Func<DrawState, Matrix4x4>? Combination(string name, bool isLight)
    {
        Func<FrameState, Matrix4x4> view = isLight ? frame => LightMatrices.View(frame.Light, frame.Camera) : frame => frame.Camera.View;
        Func<FrameState, Matrix4x4> projection = isLight ? frame => LightMatrices.Projection(frame.ShadowMode, frame.ShadowDistance) : frame => frame.Camera.Projection;
        return name switch
        {
            "WORLD" => draw => draw.World,
            "VIEW" => draw => view(draw.Frame),
            "PROJECTION" => draw => projection(draw.Frame),
            "WORLDVIEW" => draw => draw.World * view(draw.Frame),
            "VIEWPROJECTION" => draw => view(draw.Frame) * projection(draw.Frame),
            "WORLDVIEWPROJECTION" => draw => draw.World * view(draw.Frame) * projection(draw.Frame),
            _ => null,
        };
    }

    /// <summary>The third column of the view, the axis that becomes depth.</summary>
    private static Vector3 CameraDirection(Camera camera) => new(camera.View.M13, camera.View.M23, camera.View.M33);

    private static ValueSource ControlObject(FxParam parameter)
    {
        var name = parameter.Annotations.Find("name") as string ?? "";
        var item = parameter.Annotations.Find("item") as string ?? "";
        if (parameter.Type.StartsWith("bool", StringComparison.Ordinal))
        {
            return Flag(draw => FindObject(draw, name) is { Visible: true });
        }

        // What the panel of an accessory shows, in capitals.
        var number = item.ToUpperInvariant();
        var isAccessory = Path.GetExtension(name).Equals(".x", StringComparison.OrdinalIgnoreCase);
        if (parameter.Rows > 1)
        {
            return Matrix(parameter, draw => FindPlace(draw, name, item) ?? (isAccessory ? Matrix4x4.CreateScale(AccessoryScale) : Matrix4x4.Identity));
        }

        if (parameter.Columns > 1)
        {
            return Vector(draw => FindObject(draw, name) is { Model.IsAccessory: true } accessory && PanelVector(accessory, number) is { } panel ? panel
                : new Vector4((FindPlace(draw, name, item) ?? Matrix4x4.Identity).Translation, 1));
        }

        return Scalar(draw => FindObject(draw, name) switch
        {
            null when item.Length > 0 => 0,
            null => isAccessory ? AccessoryScale : 1,
            var found when item.Length == 0 => Scale(found),
            { Model.IsAccessory: true } accessory => PanelNumber(accessory, number),
            var model => FindMorph(model.Model, item) is >= 0 and var index ? model.MorphWeights[index] : 0,
        });
    }

    /// <summary>
    /// Of several with the name, the nearest one drawn before the object that asks; if there is none, the last one drawn.
    /// </summary>
    private static ObjectState? FindObject(DrawState draw, string name)
    {
        var objects = draw.Frame.Objects;
        if (name.Equals("(self)", StringComparison.OrdinalIgnoreCase))
        {
            return draw.State;
        }

        if (name.Equals("(OffscreenOwner)", StringComparison.OrdinalIgnoreCase))
        {
            return draw.Owner >= 0 ? objects[draw.Owner] : null;
        }

        return FindBefore(draw.Object) ?? FindBefore(objects.Length);

        ObjectState? FindBefore(int end)
        {
            for (var i = end - 1; i >= 0; i--)
            {
                if (Path.GetFileName(objects[i].File.AsSpan()).Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return objects[i];
                }
            }

            return null;
        }
    }

    /// <summary>The matrix of an object, or of a bone of it. Null when there is none; MME also knows no place of an object without vertices.</summary>
    private static Matrix4x4? FindPlace(DrawState draw, string name, string item)
    {
        if (FindObject(draw, name) is not { Model.Vertices.Length: > 0 } found)
        {
            return null;
        }

        if (item.Length == 0)
        {
            return found.World;
        }

        return FindBone(found.Model, item) is >= 0 and var index ? found.BoneWorlds[index] : null;
    }

    // Loops, because Array.FindIndex would need a new object for the name in each draw.
    private static int FindBone(ModelData model, string name)
    {
        for (var i = 0; i < model.Bones.Length; i++)
        {
            if (model.Bones[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindMorph(ModelData model, string name)
    {
        for (var i = 0; i < model.Morphs.Length; i++)
        {
            if (model.Morphs[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>As MME: the length of the first row of the world matrix.</summary>
    private static float Scale(ObjectState state) => new Vector3(state.World.M11, state.World.M12, state.World.M13).Length();

    /// <summary>
    /// The numbers of the accessory panel, by their names in capitals: the turn in radians, the size as MME gives it, ten times the number on the panel. An accessory
    /// that no project moves has only a place and a size.
    /// </summary>
    private static float PanelNumber(ObjectState accessory, string item)
    {
        var place = accessory.Panel?.Position ?? accessory.World.Translation;
        var turn = accessory.Panel?.Turn ?? Vector3.Zero;
        return item switch
        {
            "X" => place.X,
            "Y" => place.Y,
            "Z" => place.Z,
            "RX" => turn.X,
            "RY" => turn.Y,
            "RZ" => turn.Z,
            "SI" => accessory.Panel is { } panel ? panel.Size * AccessoryScale : Scale(accessory),
            "TR" => accessory.Panel?.Opacity ?? 1,
            _ => 0,
        };
    }

    private static Vector4? PanelVector(ObjectState accessory, string item) => item switch
    {
        "XYZ" => new Vector4(accessory.Panel?.Position ?? accessory.World.Translation, 1),
        "RXYZ" => new Vector4(accessory.Panel?.Turn ?? Vector3.Zero, 1),
        _ => null,
    };
}
