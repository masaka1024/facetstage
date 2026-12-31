using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using Vortice.Direct3D;

namespace FacetStage.Render;

/// <summary>
/// MMD's 座標軸表示, as its films show it (film_axes): lines on the floor, 5 apart, and from the middle a red line to the right, a green one upwards and a blue one to the front. They
/// stand in the scene, so models hide them. The floor itself is not seen, but hides what is under it: the needle of the recording, which stands lower, has gone there.
/// </summary>
internal sealed class AxisLines
{
    /// <summary>The floor ends there at the back, as recorded. ASSUMED: that it does so on the other sides, and that the axes are as long; their ends were out of the picture.</summary>
    private const int Reach = 50;

    private const int Step = 5;

    /// <summary>So high all of them lie, as recorded. ASSUMED: that the floor is at 0; then this keeps the lines from sinking into it.</summary>
    private const float Height = 0.1f;

    /// <summary>Lines are cut there, as what lies behind the eye has no place in the picture.</summary>
    private const float SmallestW = 0.001f;

    private const string Source = """
        struct Pixel { float4 Position : SV_Position; float4 Color : COLOR; };
        Pixel vs(float4 position : POSITION, float4 color : TEXCOORD0)
        {
            Pixel pixel = { position, color };
            return pixel;
        }

        float4 ps(Pixel pixel) : SV_Target { return pixel.Color; }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Corner(Vector4 Place, Vector4 Color);

    private readonly record struct Line(Vector3 From, Vector3 To, Vector4 Color);

    private static readonly VertexLayout Layout = new(Marshal.SizeOf<Corner>(), new VertexElement("POSITION", 0, VertexType.Float4, 0), new VertexElement("TEXCOORD", 0, VertexType.Float4, 16));

    /// <summary>ASSUMED: that it hides nothing when it is seen from below.</summary>
    private static readonly RenderStates FloorStates = RenderStates.Default with { CullMode = D3D9Cull.Ccw, ColorWriteEnable = 0 };

    private static readonly RenderStates LineStates = RenderStates.Default with { CullMode = D3D9Cull.None };

    private static readonly Line[] Lines = MakeLines();

    private readonly List<Corner> _corners = [];
    private ShaderPair? _shaders;

    /// <param name="viewProjection">From the scene to the picture.</param>
    /// <param name="size">Of the picture.</param>
    public void Draw(CommandContext context, Matrix4x4 viewProjection, Vector2 size)
    {
        _shaders ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(Source, "ps", "ps_5_0"));
        ReadOnlySpan<Vector3> floor = [new(-Reach, 0, Reach), new(Reach, 0, Reach), new(-Reach, 0, -Reach), new(Reach, 0, -Reach)];
        _corners.Clear();
        foreach (var place in floor)
        {
            _corners.Add(new Corner(Vector4.Transform(new Vector4(place, 1), viewProjection), default));
        }

        context.SetPipeline(_shaders, FloorStates, Layout);
        context.SetVertices<Corner>(CollectionsMarshal.AsSpan(_corners));
        context.Draw(PrimitiveTopology.TriangleStrip, _corners.Count);

        _corners.Clear();
        foreach (var line in Lines)
        {
            Add(Vector4.Transform(new Vector4(line.From, 1), viewProjection), Vector4.Transform(new Vector4(line.To, 1), viewProjection), line.Color, size);
        }

        if (_corners.Count > 0)
        {
            context.SetPipeline(_shaders, LineStates, Layout);
            context.SetVertices<Corner>(CollectionsMarshal.AsSpan(_corners));
            context.Draw(PrimitiveTopology.TriangleList, _corners.Count);
        }
    }

    /// <summary>
    /// A line as D3D9 draws it, as recorded: one pixel thick, upwards when it goes more to the side and sideways when it goes more up. DX12 makes lines of its own 1.4 pixels thick. And one that is exactly level keeps
    /// to its row of pixels: what of it lies in the next row is not there.
    /// </summary>
    private void Add(Vector4 a, Vector4 b, Vector4 color, Vector2 size)
    {
        if (a.W < SmallestW && b.W < SmallestW)
        {
            return;
        }

        (a, b) = (Cut(a, b), Cut(b, a));
        var half = size / 2;
        var (from, to) = (PixelOf(a), PixelOf(b));
        var way = Vector2.Abs(to - from);
        var isFlat = way.X >= way.Y;
        var (low, high) = (-0.5f, 0.5f);
        const float level = 0.01f;
        if (isFlat ? way.Y < level : way.X < level)
        {
            // Pixels have their middle at whole numbers.
            var at = isFlat ? from.Y : from.X;
            var beside = at - MathF.Round(at);
            (low, high) = (Math.Max(low, -0.5f - beside), Math.Min(high, 0.5f - beside));
        }

        var (a0, a1, b0, b1) = (Moved(a, low), Moved(a, high), Moved(b, low), Moved(b, high));
        _corners.AddRange([new(a0, color), new(a1, color), new(b0, color), new(b0, color), new(a1, color), new(b1, color)]);

        Vector2 PixelOf(Vector4 place) => new(((place.X / place.W) + 1) * half.X, (1 - (place.Y / place.W)) * half.Y);

        Vector4 Moved(Vector4 place, float pixels) => isFlat ? place with { Y = place.Y - (pixels / half.Y * place.W) } : place with { X = place.X + (pixels / half.X * place.W) };

        static Vector4 Cut(Vector4 end, Vector4 other) => end.W >= SmallestW ? end : Vector4.Lerp(end, other, (SmallestW - end.W) / (other.W - end.W));
    }

    private static Line[] MakeLines()
    {
        var gray = new Vector4(180 / 255f, 180 / 255f, 180 / 255f, 1);
        var lines = new List<Line>();
        for (var at = -Reach; at <= Reach; at += Step)
        {
            // Where an axis lies there is no other line: at the same depth now one and now the other would be seen.
            lines.Add(new(new(-Reach, Height, at), new(at == 0 ? 0 : Reach, Height, at), gray));
            lines.Add(new(new(at, Height, at == 0 ? 0 : -Reach), new(at, Height, Reach), gray));
        }

        var middle = new Vector3(0, Height, 0);
        return [.. lines, new(middle, new(Reach, Height, 0), new(1, 0, 0, 1)), new(middle, new(0, Reach, 0), new(0, 1, 0, 1)), new(middle, new(0, Height, -Reach), new(0, 0, 1, 1))];
    }
}
