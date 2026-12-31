using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice.Direct3D;

namespace FacetStage.Render;

/// <summary>
/// Draws MMD's 剛体表示 over a finished picture, by the recording "bodies": only lines, one pixel thick from near and from afar, which nothing in the scene hides. What follows its bone is green, what physics moves
/// is red; the groups have no colours. A ball is eight half circles and seven rings, both of eight straight pieces; a box its twelve edges; a capsule stands along Y and has eight straight lines
/// between two halves of such a ball.
/// </summary>
internal sealed class BodyMarks
{
    /// <summary>Straight pieces around a ring, and from pole to pole.</summary>
    private const int Around = 8, Down = 8;

    private static readonly Vector4 Following = new(155 / 255f, 1, 0, 1), Moved = new(1, 0, 0, 1);

    /// <summary>A line of the scene becomes a rectangle, two pixels thick in the way of <see cref="AxisLines"/>: along the other axis than it goes. How much of a line of one pixel is in a pixel, says how far it is.</summary>
    private const string Source = """
        cbuffer Body : register(b0) { row_major float4x4 ToPicture; float4 Color; float4 Size; float2 Half; };
        struct Pixel { float4 Position : SV_Position; noperspective float Beside : TEXCOORD0; };

        float4 Placed(float4 at) { return mul(float4(at.xyz * Size.xyz + float3(0, at.w * Size.w, 0), 1), ToPicture); }

        // What lies behind the eye has no place in the picture.
        float4 Cut(float4 end, float4 other)
        {
            const float least = 0.001;
            return end.w >= least || other.w < least ? end : lerp(end, other, (least - end.w) / (other.w - end.w));
        }

        Pixel vs(float4 from : POSITION, float4 to : TEXCOORD0, float2 corner : TEXCOORD1)
        {
            float4 a = Placed(from), b = Placed(to);
            float4 first = Cut(a, b), last = Cut(b, a);
            Pixel pixel;
            if (first.w < 0.001 || last.w < 0.001)
            {
                pixel.Position = float4(0, 0, -1, 1);
                pixel.Beside = 0;
                return pixel;
            }

            float2 way = abs(last.xy / last.w - first.xy / first.w) * Half;
            pixel.Position = corner.x < 0.5 ? first : last;
            pixel.Position.xy += (way.x >= way.y ? float2(0, 1) : float2(1, 0)) * corner.y / Half * pixel.Position.w;
            pixel.Beside = corner.y;
            return pixel;
        }

        float4 ps(Pixel pixel) : SV_Target
        {
            float share = saturate(1 - abs(pixel.Beside));
            return float4(Color.rgb * share, share);
        }
        """;

    /// <summary>A corner of such a rectangle.</summary>
    /// <param name="From">On the shape of size 1; the last number says for a capsule to which of its two halves it belongs, from -1/2 to 1/2.</param>
    /// <param name="Corner">Which end it is, 0 or 1, and how many pixels beside.</param>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct LineCorner(Vector4 From, Vector4 To, Vector2 Corner);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Constants(Matrix4x4 ToPicture, Vector4 Color, Vector4 Size, Vector2 Half, Vector2 Unused);

    private static readonly VertexLayout Layout = new(Marshal.SizeOf<LineCorner>(),
        new VertexElement("POSITION", 0, VertexType.Float4, 0), new VertexElement("TEXCOORD", 0, VertexType.Float4, 16), new VertexElement("TEXCOORD", 1, VertexType.Float2, 32));

    private static readonly LineCorner[] Ball = Corners(BallLines()), Box = Corners(BoxLines()), Capsule = Corners(CapsuleLines());

    private ShaderPair? _shaders;

    /// <param name="viewProjection">From the scene to the picture.</param>
    /// <param name="size">Of the picture.</param>
    /// <param name="states">Those of all marks over a picture.</param>
    public void Draw(CommandContext context, ImmutableArray<BodyMark> bodies, Matrix4x4 viewProjection, Vector2 size, RenderStates states)
    {
        _shaders ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn(Source, "ps", "ps_5_0"));
        context.SetPipeline(_shaders, states, Layout);
        ReadOnlySpan<LineCorner[]> shapes = [Ball, Box, Capsule];
        for (var kind = 0; kind < shapes.Length; kind++)
        {
            var isSet = false;
            foreach (ref readonly var body in bodies.AsSpan())
            {
                // As in the engine, what is no known shape is a ball.
                if ((body.Shape is 1 or 2 ? body.Shape : 0) != kind)
                {
                    continue;
                }

                var toPicture = body.World * viewProjection;
                var scale = kind == 1 ? new Vector4(body.Size, 0) : new Vector4(body.Size.X, body.Size.X, body.Size.X, kind == 2 ? body.Size.Y : 0);
                if (!IsSound(toPicture) || !float.IsFinite(scale.LengthSquared()))
                {
                    continue;
                }

                if (!isSet)
                {
                    context.SetVertices<LineCorner>(shapes[kind]);
                    isSet = true;
                }

                var constants = new Constants(toPicture, body.IsMoved ? Moved : Following, scale, size / 2, default);
                var bytes = MemoryMarshal.AsBytes(new ReadOnlySpan<Constants>(in constants));
                context.SetConstants(ShaderStage.Vertex, 0, bytes);
                context.SetConstants(ShaderStage.Pixel, 0, bytes);
                context.Draw(PrimitiveTopology.TriangleList, shapes[kind].Length);
            }
        }
    }

    private static bool IsSound(in Matrix4x4 matrix)
    {
        foreach (var number in MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in matrix.M11), 16))
        {
            if (!float.IsFinite(number))
            {
                return false;
            }
        }

        return true;
    }

    private static LineCorner[] Corners(IEnumerable<(Vector4 From, Vector4 To)> lines) =>
        [.. lines.SelectMany(line => new Vector2[] { new(0, -1), new(0, 1), new(1, -1), new(1, -1), new(0, 1), new(1, 1) }, (line, corner) => new LineCorner(line.From, line.To, corner))];

    /// <summary>A place on the ball of radius 1. Both are counted in their pieces, from the pole above and from X on.</summary>
    private static Vector4 OnBall(int down, int around, float half = 0)
    {
        var (sin, cos) = MathF.SinCos(MathF.PI * down / Down);
        var (side, front) = (MathF.Cos(MathF.Tau * around / Around), MathF.Sin(MathF.Tau * around / Around));
        return new Vector4(sin * side, cos, sin * front, half);
    }

    private static IEnumerable<(Vector4 From, Vector4 To)> BallLines()
    {
        for (var around = 0; around < Around; around++)
        {
            for (var down = 0; down < Down; down++)
            {
                yield return (OnBall(down, around), OnBall(down + 1, around));
                if (down > 0)
                {
                    yield return (OnBall(down, around), OnBall(down, around + 1));
                }
            }
        }
    }

    private static IEnumerable<(Vector4 From, Vector4 To)> CapsuleLines()
    {
        const int middle = Down / 2;
        for (var around = 0; around < Around; around++)
        {
            yield return (OnBall(middle, around, 0.5f), OnBall(middle, around, -0.5f));
            for (var down = 0; down < Down; down++)
            {
                var half = down < middle ? 0.5f : -0.5f;
                yield return (OnBall(down, around, half), OnBall(down + 1, around, half));
                if (down > 0)
                {
                    yield return (OnBall(down, around, half), OnBall(down, around + 1, half));
                }
            }

            yield return (OnBall(middle, around, 0.5f), OnBall(middle, around + 1, 0.5f));
        }
    }

    private static IEnumerable<(Vector4 From, Vector4 To)> BoxLines()
    {
        for (var corner = 0; corner < 8; corner++)
        {
            for (var axis = 1; axis < 8; axis *= 2)
            {
                if ((corner & axis) == 0)
                {
                    yield return (At(corner), At(corner | axis));
                }
            }
        }

        static Vector4 At(int corner) => new((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1, 0);
    }
}
