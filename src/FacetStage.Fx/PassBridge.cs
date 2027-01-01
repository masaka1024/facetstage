using System.Runtime.InteropServices;
using System.Text;
using FacetStage.FxHost;
using Vortice.D3DCompiler;

namespace FacetStage.Fx;

/// <summary>
/// Turns the shaders of a pass, written for Direct3D 9, into a pair DX12 can use. The compiler for Direct3D 9
/// effects makes the same bytecode as in MMD; that is written again as HLSL, instruction by instruction, and compiled
/// for shader model 5. So every calculation is the one that ran in Direct3D 9.
/// </summary>
public static class PassBridge
{
    /// <summary>The constant buffer of the pixel shader that holds <see cref="AlphaTestConstants"/>.</summary>
    public const int AlphaTestRegister = 2;

    /// <summary>The constant buffer of each stage with the parameters.</summary>
    internal const int ConstantRegister = 0;

    internal const int TextureRegisters = 16;

    internal const string AlphaTestFunction = "PassesAlphaTest";

    /// <summary>
    /// The compiler may not assume that NaN never occurs. The level of optimisation is the default: on ray-mmd the
    /// others changed neither the pictures nor, measurably, the speed.
    /// </summary>
    internal const ShaderFlags Flags = ShaderFlags.IeeeStrictness;

    /// <summary>Goes into the cache key of the first step. Raise it whenever the text around the shaders changes; the second step has its text in the key.</summary>
    private const int Version = 3;

    /// <summary>x is the D3DCMPFUNC number, y the reference from 0 to 1. NaN passes the test for less, greater and not equal, as measured on Direct3D 9.</summary>
    private const string AlphaTest = """
        cbuffer AlphaTest : register(b2) { float4 alphaTest; };
        bool PassesAlphaTest(float a)
        {
          int f = (int)alphaTest.x;
          float r = alphaTest.y;
          return f == 8 || (f == 2 && !(a >= r)) || (f == 3 && a == r) || (f == 4 && a <= r)
            || (f == 5 && !(a <= r)) || (f == 6 && a != r) || (f == 7 && a >= r);
        }

        """;

    /// <summary>
    /// Compiles both shaders, or takes them from <paramref name="cache"/> (by default the one of the user). Safe for
    /// several threads. Failures are <see cref="FxException"/>.
    /// </summary>
    public static ShaderPair Compile(FxEffect effect, FxPass pass, ShaderCache? cache = null) =>
        Compile(effect, pass, cache ?? ShaderCache.Default, EffectCompiler.Default);

    /// <param name="cancel">Then an <see cref="OperationCanceledException"/> comes, unless everything is in the cache.</param>
    internal static ShaderPair Compile(FxEffect effect, FxPass pass, ShaderCache cache, EffectCompiler compiler, CancellationToken cancel = default)
    {
        var vertexCall = Require(pass.VertexShader, "頂点シェーダー", "vs_", pass);
        var pixelCall = Require(pass.PixelShader, "ピクセルシェーダー", "ps_", pass);
        try
        {
            var compiled = CompileEffect(effect, vertexCall, pixelCall, cache, compiler, cancel);
            return Translate(compiled, effect.Samplers, IsBeforeModel3(vertexCall) || IsBeforeModel3(pixelCall), NeedsAlphaTest(pass), cache, compiler.Hosts, cancel);
        }
        catch (FormatException error)
        {
            throw new FxException(pass.File, pass.Line, error.Message, error);
        }
        catch (ShaderHostException error)
        {
            throw new FxException(effect.Dependencies[0], 0, $"シェーダー「{vertexCall.Entry}」「{pixelCall.Entry}」を変換できません（{error.Message}）。", error);
        }
    }

    /// <summary>
    /// The 16 bytes for <see cref="AlphaTestRegister"/>. As in D3D9, the test compares with ALPHAREF / 255, and
    /// everything passes while it is off.
    /// </summary>
    public static ReadOnlySpan<byte> AlphaTestConstants(RenderStates states) => KnownAlphaTests.GetOrAdd(
        (states.AlphaTestEnable ? states.AlphaFunc : D3D9Compare.Always, states.AlphaRef & 0xFF),
        static key => MemoryMarshal.AsBytes<float>([(float)key.Function, key.Reference / 255f, 0, 0]).ToArray());

    /// <summary>There are only a few.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(D3D9Compare Function, uint Reference), byte[]> KnownAlphaTests = [];

    /// <param name="compiled">An effect in the format of Direct3D 9 with one pass.</param>
    /// <param name="clampColors">See <see cref="ShaderLink.ClampsColors"/>.</param>
    /// <param name="hosts">Where the compiler runs; by default the hosts of the program.</param>
    /// <exception cref="FormatException">The shaders use something that is not supported.</exception>
    internal static ShaderPair Translate(byte[] compiled, FxSampler[] samplers, bool clampColors, bool alphaTest, ShaderCache cache, ShaderHostClient? hosts = null, CancellationToken cancel = default)
    {
        var effect = new CompiledEffect(compiled);
        var vertex = new Sm3Shader(effect.VertexShader);
        var pixel = new Sm3Shader(effect.PixelShader);
        if (vertex.IsPixel || !pixel.IsPixel)
        {
            throw new FormatException("頂点シェーダーとピクセルシェーダーが入れ替わっています。");
        }

        var link = new ShaderLink(pixel, clampColors);
        var (vs, vsConstants, vsTextures, wild) = Translate(vertex, ShaderStage.Vertex, link, [], effect, samplers, null, cache, hosts, cancel);
        var (ps, psConstants, psTextures, _) = Translate(pixel, ShaderStage.Pixel, link, wild, effect, samplers, alphaTest ? AlphaTest : null, cache, hosts, cancel);
        return new ShaderPair(vs, ps)
        {
            VsConstants = vsConstants,
            PsConstants = psConstants,
            Textures = [.. vsTextures, .. psTextures],
            HasAlphaTest = alphaTest,
            Varyings = link.Varyings,
        };
    }

    private static (byte[] Code, ConstantLayout Constants, TextureSlot[] Textures, HashSet<(Semantic Semantic, int Component)> WildOutputs) Translate(
        Sm3Shader shader, ShaderStage stage, ShaderLink link, HashSet<(Semantic Semantic, int Component)> wildInputs, CompiledEffect effect, FxSampler[] samplers, string? alphaTest, ShaderCache cache, ShaderHostClient? hosts, CancellationToken cancel)
    {
        // Registers the code never names still have to exist where a parameter or the CPU part writes them.
        var floats = shader.Preshader?.FloatRegisters ?? 0;
        var bools = shader.Preshader?.BoolRegisters ?? 0;
        var writer = new Sm3Writer(shader, link, wildInputs, floats, bools);
        var source = writer.Source(alphaTest);
        var profile = stage == ShaderStage.Vertex ? "vs_5_0" : "ps_5_0";
        var code = cache.Get(ShaderCache.Key(source, profile, ShaderCompiler.Version, $"{(int)Flags}"), () =>
        {
            var output = Compile(source);
            return output.Code ?? Compile(writer.Source(alphaTest, hidesStart: true)).Code ?? throw new FormatException($"DirectX 12用のシェーダーに変換できません（{output.Messages}）。");
        });
        return (code, ConstantLayout.Create(shader, writer, effect.Defaults), Textures(shader, writer, stage, samplers), writer.WildOutputs);

        CompilerOutput Compile(string text) => ShaderCompiler.Compile(Encoding.UTF8.GetBytes(text), "translated", Sm3Writer.EntryPoint, profile, Flags, hosts, cancel);
    }

    private static TextureSlot[] Textures(Sm3Shader shader, Sm3Writer writer, ShaderStage stage, FxSampler[] samplers)
    {
        var names = new Dictionary<int, string>();
        foreach (var entry in shader.Table.Where(entry => entry.Set == RegisterSet.Sampler))
        {
            for (var i = 0; i < entry.Count; i++)
            {
                names[entry.Register + i] = entry.Type.Elements > 1 ? $"{entry.Name}[{i}]" : entry.Name;
            }
        }

        return
        [
            .. writer.Samplers.Select(pair =>
            {
                var (register, kind) = pair;
                if (register >= TextureRegisters)
                {
                    throw new FormatException($"テクスチャが{TextureRegisters}個を超えています。");
                }

                var name = names.GetValueOrDefault(register, $"s{register}");
                var sampler = Array.Find(samplers, sampler => sampler.Name == name);
                return new TextureSlot(
                    stage, register, register, name, sampler?.Texture, sampler?.States ?? SamplerStates.Default, kind,
                    sampler?.Texture is null ? sampler?.Register ?? -1 : -1, sampler?.Said ?? SamplerParts.None);
            }),
        ];
    }

    /// <summary>
    /// "discard" costs the early depth test, so it is left out where the pass itself switches the alpha test off.
    /// Where the pass says nothing, the state comes from outside.
    /// </summary>
    private static bool NeedsAlphaTest(FxPass pass) => pass.RenderStates.Find("ALPHATESTENABLE") is not { Value: 0, Parameter: null };

    private static bool IsBeforeModel3(ShaderCall call) => call.Profile is [_, _, _, < '3', ..];

    private static ShaderCall Require(ShaderCall? call, string what, string profile, FxPass pass)
    {
        if (call is null)
        {
            throw new FxException(pass.File, pass.Line, $"{what}がありません。固定機能の描画には対応していません。");
        }

        if (call.Problem is not null || !call.Profile.StartsWith(profile, StringComparison.OrdinalIgnoreCase))
        {
            throw new FxException(pass.File, call.Line, call.Problem ?? $"{what}に「{call.Profile}」は使えません。");
        }

        return call;
    }

    /// <summary>
    /// Everything is compiled as shader model 3, also what is written for an older one: the numbers are the same, only
    /// the limits are wider.
    /// </summary>
    internal static byte[] CompileEffect(FxEffect effect, ShaderCall vertex, ShaderCall pixel, ShaderCache cache, EffectCompiler compiler, CancellationToken cancel = default)
    {
        var (vs, ps) = ($"VertexShader = compile vs_3_0 {Call(vertex)};", $"PixelShader = compile ps_3_0 {Call(pixel)};");
        return cache.Get(ShaderCache.Key(effect.ShaderText, vs, ps, compiler.Version, $"{Version}"), () =>
        {
            var source = $"{effect.ShaderSource}\ntechnique Translated {{ pass Pass0 {{\n{Place(vertex)}{vs}\n{Place(pixel)}{ps}\n}} }}\n";
            var output = compiler.Compile(Encoding.UTF8.GetBytes(source), cancel);
            return output.Code ?? throw FxPreprocessor.Error(
                effect.Dependencies, output.Messages, effect.Dependencies[pixel.File], pixel.Line, $"シェーダー「{vertex.Entry}」「{pixel.Entry}」を変換できません");
        });

        static string Call(ShaderCall call) => $"{call.Entry}({string.Join(", ", call.Arguments)})";

        static string Place(ShaderCall call) => $"#line {call.Line} \"{FxPreprocessor.FilePrefix}{call.File}\"\n";
    }
}
