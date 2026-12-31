using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>Everything the vertices of a model depend on in a frame: draws with the same key share them.</summary>
/// <param name="IsColored">For outlines and ground shadows: moved outwards by the width, and with one colour. Otherwise the object as it is.</param>
/// <param name="Color">D3DCOLOR.</param>
internal readonly record struct MeshKey(bool IsColored, uint Color, float Width);

/// <summary>The vertices of objects in the forms MMD hands them to its shaders.</summary>
internal static class ObjectMesh
{
    /// <summary>Position, normal, texture coordinate.</summary>
    private const int BodySize = 8;

    private const int ExtraUvs = 4;

    private static readonly VertexElement[] BodyElements =
        [new("POSITION", 0, VertexType.Float3, 0), new("NORMAL", 0, VertexType.Float3, 12), new("TEXCOORD", 0, VertexType.Float2, 24)];

    public static VertexLayout Body { get; } = new(BodySize * 4, BodyElements);

    /// <summary>With the additional texture coordinates of PMX as TEXCOORD1 to 4.</summary>
    public static VertexLayout BodyWithUvs { get; } = new(
        (BodySize + (ExtraUvs * 4)) * 4, [.. BodyElements, .. Enumerable.Range(0, ExtraUvs).Select(i => new VertexElement("TEXCOORD", i + 1, VertexType.Float4, (BodySize + (i * 4)) * 4))]);

    /// <summary>What outlines and ground shadows consist of.</summary>
    public static VertexLayout Colored { get; } = new(16, new VertexElement("POSITION", 0, VertexType.Float3, 0), new VertexElement("COLOR", 0, VertexType.Color, 12));

    /// <summary>A rectangle over the whole target for Draw=Buffer, as a fan.</summary>
    public static float[] Screen { get; } =
    [
        -1, 1, 0, 0, 0, -1, 0, 0,
        1, 1, 0, 0, 0, -1, 1, 0,
        1, -1, 0, 0, 0, -1, 1, 1,
        -1, -1, 0, 0, 0, -1, 0, 1,
    ];

    public static MeshKey KeyOf(DrawState draw) => draw.Pass switch
    {
        MmdPass.Edge => new MeshKey(true, Pack(draw.EdgeColor), EdgeWidth(draw)),

        // The same vertices as for outlines: without the width the shadow is a pixel too thin all around.
        MmdPass.Shadow => new MeshKey(true, Pack(draw.GroundShadowColor), EdgeWidth(draw)),
        _ => default,
    };

    /// <summary>
    /// How far an outline of the material stands out, in the model's own units: the same all over a model, and in proportion to
    /// the distance from the camera to the model's second bone. FITTED to recorded pictures: ミク and 巡音ルカ from the front,
    /// IA from nearby, IA and ミク from far away at an angle. One factor fits all of them to 0.2 %; with the first bone, the
    /// camera's distance setting or the distance of each vertex they disagree by 2 % and more, which is seen in the pictures.
    /// The field of view was 30 degrees in the first three and 35 in the others, so the exponent only is a curve through
    /// two points. NOT KNOWN is whether the height of the picture matters (always 720) and what a model with one bone gets.
    /// </summary>
    private static float EdgeWidth(DrawState draw)
    {
        const float factor = 8.55e-4f;
        const float exponent = 0.951f;
        var camera = draw.Frame.Camera;
        var bones = draw.State.BoneWorlds;
        var place = bones.Length == 0 ? Vector3.Zero : bones[Math.Min(1, bones.Length - 1)].Translation;
        var distance = Vector3.Distance(camera.Position, Vector3.Transform(place, draw.State.World));
        return factor * draw.State.EdgeSize * draw.MaterialState.EdgeSize * distance * MathF.Pow(camera.FieldOfView / (MathF.PI / 6), exponent);
    }

    /// <summary>D3DCOLOR.</summary>
    private static uint Pack(Vector4 color)
    {
        var bytes = Vector4.Clamp(color, Vector4.Zero, Vector4.One) * 255;
        return MemoryMarshal.Read<uint>([(byte)(bytes.Z + 0.5f), (byte)(bytes.Y + 0.5f), (byte)(bytes.X + 0.5f), (byte)(bytes.W + 0.5f)]);
    }
}
