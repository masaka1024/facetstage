using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice.Direct3D;

namespace FacetStage.Render;

/// <summary>Draws an <see cref="OverlayState"/> over a copy of a finished picture. The picture itself never has it.</summary>
internal sealed class Overlay(Gpu gpu) : IDisposable
{
    /// <summary>So much around a shape can still have something of it: the dark edge, and pixels that are covered in part.</summary>
    private const float Beside = 3;

    /// <summary>One corner of the rectangle around a shape. The shape itself is the same in all of them.</summary>
    /// <param name="Kind">See <see cref="OverlayKind"/>.</param>
    /// <param name="HasEdge">1 or 0.</param>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Corner(Vector2 Place, float Kind, float Width, Vector2 A, Vector2 B, Vector2 C, float Radius, float HasEdge, Vector4 Color);

    private static readonly VertexLayout Layout = new(Marshal.SizeOf<Corner>(),
        new VertexElement("POSITION", 0, VertexType.Float4, 0), new VertexElement("TEXCOORD", 0, VertexType.Float4, 16),
        new VertexElement("TEXCOORD", 1, VertexType.Float4, 32), new VertexElement("TEXCOORD", 2, VertexType.Float4, 48));

    /// <summary>The colours come multiplied by how much there is of them. What is in alpha stays.</summary>
    private static readonly RenderStates States = new()
    {
        CullMode = D3D9Cull.None, ZEnable = false, AlphaBlendEnable = true, SrcBlend = D3D9Blend.One, DestBlend = D3D9Blend.InvSrcAlpha, ColorWriteEnable = 7,
    };

    private readonly BodyMarks _bodies = new();
    private ShaderPair? _shaders;
    private GpuTexture? _copy;

    /// <param name="onto">Has the picture already; null for a texture of this object.</param>
    /// <param name="camera">Of the picture, for what stands in the scene.</param>
    /// <returns>What it was drawn to.</returns>
    public GpuTexture Draw(CommandContext context, GpuTexture picture, GpuTexture? onto, OverlayState overlay, Camera camera)
    {
        if (onto is null)
        {
            onto = Fit(picture);
            context.Copy(picture, onto);
        }

        var size = new Vector2(onto.Width, onto.Height);
        context.SetTargets(null, onto);
        if (!overlay.Bodies.IsEmpty)
        {
            _bodies.Draw(context, overlay.Bodies, camera.View * camera.Projection, size, States);
        }

        if (overlay.Shapes.IsEmpty)
        {
            return onto;
        }

        if (_shaders is null)
        {
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "overlay.hlsl"));
            _shaders = new ShaderPair(ShaderCompiler.CompileOwn(source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(source, "ps", "ps_5_0"));
        }

        var corners = Corners(overlay, size);
        context.SetPipeline(_shaders, States, Layout);
        context.SetVertices<Corner>(corners);
        context.Draw(PrimitiveTopology.TriangleList, corners.Length);
        return onto;
    }

    public void Dispose() => _copy?.Dispose();

    private static Corner[] Corners(OverlayState overlay, Vector2 size)
    {
        var corners = new Corner[overlay.Shapes.Length * 6];
        for (var i = 0; i < overlay.Shapes.Length; i++)
        {
            var it = overlay.Shapes[i];
            var (from, to) = it.Kind switch
            {
                OverlayKind.Ring or OverlayKind.Disc => (it.A - new Vector2(it.Radius), it.A + new Vector2(it.Radius)),
                OverlayKind.Triangle => (Vector2.Min(Vector2.Min(it.A, it.B), it.C), Vector2.Max(Vector2.Max(it.A, it.B), it.C)),
                _ => (Vector2.Min(it.A, it.B), Vector2.Max(it.A, it.B)),
            };
            var beside = new Vector2((it.Width / 2) + Beside);
            (from, to) = (from - beside, to + beside);
            Span<Vector2> places = [from, new(to.X, from.Y), new(from.X, to.Y), new(from.X, to.Y), new(to.X, from.Y), to];
            for (var j = 0; j < places.Length; j++)
            {
                var place = new Vector2((places[j].X / size.X * 2) - 1, 1 - (places[j].Y / size.Y * 2));
                corners[(i * places.Length) + j] = new Corner(place, (float)it.Kind, it.Width, it.A, it.B, it.C, it.Radius, it.IsPlain ? 0 : 1, it.Color);
            }
        }

        return corners;
    }

    private GpuTexture Fit(GpuTexture like)
    {
        if (_copy is null || (_copy.Width, _copy.Height, _copy.Format) != (like.Width, like.Height, like.Format))
        {
            _copy?.Dispose();
            _copy = gpu.CreateTarget(like.Width, like.Height, like.Format);
        }

        return _copy;
    }
}
