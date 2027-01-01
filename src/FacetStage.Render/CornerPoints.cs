using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>
/// The corners of triangles as points, for FILLMODE = POINT. DX12 has no such mode, and a list of points knows nothing of the side a triangle shows. So this shader gets the triangles, leaves out those Direct3D 9
/// does not draw, and gives on the corners of the others. A corner that several triangles have is drawn several times, as in Direct3D 9. Recorded with PointDraw (base4).
/// </summary>
internal static class CornerPoints
{
    /// <summary>Whether a draw needs it: without culling the corners can be drawn as a list of points.</summary>
    public static bool Serves(ShaderPair shaders, RenderStates states) => states is { FillMode: D3D9Fill.Point, CullMode: not D3D9Cull.None } && shaders.Varyings is not null;

    /// <remarks>The sign of the area is taken before the division by w, so that it is right for triangles behind the camera too. Clockwise is negative, as y goes up here.</remarks>
    public static byte[] Shader(ShaderPair shaders, D3D9Cull cull) => ShaderCompiler.CompileOwn($$"""
        {{shaders.Varyings}}
        [maxvertexcount(3)]
        void gs(triangle Varyings corners[3], inout PointStream<Varyings> points)
        {
          float area = determinant(float3x3(corners[0].p.xyw, corners[1].p.xyw, corners[2].p.xyw));
          if (area {{(cull == D3D9Cull.Ccw ? '<' : '>')}} 0)
          {
            points.Append(corners[0]);
            points.Append(corners[1]);
            points.Append(corners[2]);
          }
        }
        """, "gs", "gs_5_0");
}
