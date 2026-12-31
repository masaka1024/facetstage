using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

static class Dx12
{
    public static readonly VertexLayout Layout = new(32, new VertexElement("POSITION", 0, VertexType.Float3, 0), new VertexElement("NORMAL", 0, VertexType.Float3, 12), new VertexElement("TEXCOORD", 0, VertexType.Float2, 24));
    public static D3D9Format Format(int f) => f switch { 21 => D3D9Format.A8R8G8B8, 22 => D3D9Format.X8R8G8B8, 32 => D3D9Format.A8B8G8R8, 28 => D3D9Format.A8, 50 => D3D9Format.L8, 51 => D3D9Format.A8L8, 111 => D3D9Format.R16F, 112 => D3D9Format.G16R16F, 113 => D3D9Format.A16B16G16R16F, 114 => D3D9Format.R32F, 115 => D3D9Format.G32R32F, 116 => D3D9Format.A32B32G32R32F, _ => throw new Exception("format " + f) };
    public static GpuTexture Texture(Gpu gpu, Tex t)
    {
        var levels = new List<DdsMip>(); var at = 0;
        for (var l = 0; l < t.Levels; l++) { int w = Math.Max(1, t.Width >> l), h = Math.Max(1, t.Height >> l), row = w * Tex.Bytes(t.Format); levels.Add(new DdsMip(w, h, row, t.Data[at..(at + row * h)])); at += row * h; }
        return gpu.Upload(t.Width, t.Height, Format(t.Format), levels, false);
    }
    public static Vector4 Color(uint c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, (c >> 24) / 255f);
}
