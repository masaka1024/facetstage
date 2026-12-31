using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// The picture last drawn, for accessories that name screen.bmp. See <see cref="ScreenCapture"/>.
/// <para>
/// Measured in the pictures of the three bundled samples, at frames 100 to 500. The picture is the one before: with that of the same frame the difference on the screen is four to
/// seventeen times as large. Of the sizes that were tried from 512 to 2048, 1024x1024 fits best, without smaller levels. And MMD's is sharper than the finished, averaged picture stretched to that size
/// (worst block 12.8). How its Direct3D reads the samples of the antialiased picture there is not known; between the samples as they lie comes nearest of what was tried (11.1).
/// </para>
/// </summary>
internal sealed class ScreenPicture(Gpu gpu) : IDisposable
{
    private const int Size = 1024;

    private const string Source = """
        cbuffer Part : register(b0) { float2 Start; float2 Step; };
        #if SAMPLES
        Texture2DMS<float4> Picture : register(t0);
        #else
        Texture2D<float4> Picture : register(t0);
        #endif

        float4 vs(uint id : SV_VertexID) : SV_Position
        {
            return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
        }

        float4 ps(float4 position : SV_Position) : SV_Target
        {
            // In pixels of the picture. What lies as far away as Reach does not count any more.
            float2 place = Start + position.xy * Step;
            float3 color = 0;
            float weights = 0;
            for (int y = -1; y <= 1; y++)
            {
                for (int x = -1; x <= 1; x++)
                {
                    int2 pixel = int2(floor(place)) + int2(x, y);
        #if SAMPLES
                    const float Reach = 0.5;
                    uint width, height, samples;
                    Picture.GetDimensions(width, height, samples);
                    int2 inside = clamp(pixel, 0, int2(width, height) - 1);
                    for (uint i = 0; i < samples; i++)
                    {
                        float2 at = pixel + 0.5 + Picture.GetSamplePosition(i);
                        float3 found = Picture.Load(inside, i).rgb;
        #else
                    const float Reach = 1;
                    uint width, height;
                    Picture.GetDimensions(width, height);
                    int2 inside = clamp(pixel, 0, int2(width, height) - 1);
                    {
                        float2 at = pixel + 0.5;
                        float3 found = Picture.Load(int3(inside, 0)).rgb;
        #endif
                        float2 near = saturate(1 - abs(at - place) / Reach);
                        color += found * near.x * near.y;
                        weights += near.x * near.y;
                    }
                }
            }
            return float4(color / weights, 1);
        }
        """;

    private static readonly RenderStates States = new() { CullMode = D3D9Cull.None, ZEnable = false };

    /// <summary>For a picture without antialiasing, and for one with it.</summary>
    private readonly ShaderPair?[] _shaders = new ShaderPair?[2];

    public GpuTexture Texture { get; } = gpu.CreateTarget(Size, Size, D3D9Format.A8R8G8B8);

    /// <summary>Records what puts a picture into <see cref="Texture"/>.</summary>
    public void Take(CommandContext context, GpuTexture picture, ScreenCapture capture)
    {
        var hasSamples = picture.Samples > 1 ? 1 : 0;
        var shaders = _shaders[hasSamples] ??= new ShaderPair(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn($"#define SAMPLES {hasSamples}\n{Source}", "ps", "ps_5_0"));
        var list = context.List;
        context.Transition(picture, ResourceStates.AllShaderResource);
        context.Transition(Texture, ResourceStates.RenderTarget);
        list.SetPipelineState(gpu.Pipelines.Get(shaders, States, new TargetFormats(Texture.Format)));
        list.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        list.OMSetRenderTargets(Texture.TargetView(0, false).Handle);
        list.RSSetViewport(0, 0, Size, Size);
        list.RSSetScissorRect(new RawRect(0, 0, Size, Size));

        // All recorded pictures are wider than 4:3. ASSUMED: of a narrower one all of the width is taken.
        var width = capture == ScreenCapture.Middle ? Math.Min(picture.Width, picture.Height * 4f / 3) : picture.Width;
        ReadOnlySpan<float> part = [(picture.Width - width) / 2, 0, width / Size, (float)picture.Height / Size];
        var constants = context.Upload(part.Length * sizeof(float), 256);
        MemoryMarshal.AsBytes(part).CopyTo(constants.Bytes);
        list.SetGraphicsRootConstantBufferView(RootLayout.ConstantParameter(ShaderStage.Pixel, 0), constants.GpuAddress);
        context.SetSingleView(picture.ShaderView(false));
        list.DrawInstanced(3, 1, 0, 0);
        context.StatesWereChanged();
    }

    public void Dispose() => Texture.Dispose();
}
