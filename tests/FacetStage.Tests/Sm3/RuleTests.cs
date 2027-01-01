using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

namespace FacetStage.Tests.Sm3;

/// <summary>
/// Each technique of Rules.fx and RulesAsm.fx, and each operation and change of <see cref="RuleInputs"/>, is one rule of Direct3D 9. The expected colours are what Microsoft's
/// Direct3D 9 gave (Rules*.txt, written by "tools\parity rules"), not what documents say.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed partial class RuleTests(GpuFixture gpu)
{
    /// <summary>Both run on the same GPU here; another one may round the last bits of roots and logarithms differently.</summary>
    private const float Tolerance = 1e-5f;

    private const string Old = "D3DCompiler_43.dll";
    private const string New = "d3dcompiler_47.dll";

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Sm3");
    private static readonly Lazy<FxEffect> Effect = new(() => FxEffect.Load(Path.Combine(Folder, "Rules.fx")));
    private static readonly VertexLayout Layout = new(32,
        new VertexElement("POSITION", 0, VertexType.Float3, 0), new VertexElement("NORMAL", 0, VertexType.Float3, 12), new VertexElement("TEXCOORD", 0, VertexType.Float2, 24));

    public static TheoryData<string, string> Rules => Names("Rules.txt");

    public static TheoryData<string, string> AssemblyRules => Names("RulesAsm.txt");

    public static TheoryData<string, string> CpuRules => Names("RulesCpu.txt");

    [Theory]
    [MemberData(nameof(Rules))]
    public void Sm3_Rules(string name, string library)
    {
        using var files = new FxFiles();
        var technique = Effect.Value.Techniques.Single(technique => technique.Name == name);
        var states = new RenderStates { ZEnable = false, CullMode = D3D9Cull.None };
        Check(library == Old ? "Rules.txt" : "Rules47.txt", name, [.. technique.Passes.Select(pass => (PassBridge.Compile(Effect.Value, pass, files.Cache, Library(library)), pass.RenderStates.Apply(states)))]);
    }

    /// <summary>The operations D3DX computes before the draw, each by itself, and what HLSL does not write.</summary>
    [Theory]
    [MemberData(nameof(CpuRules))]
    public void Sm3_CpuRules(string name, string library)
    {
        using var files = new FxFiles();
        var effect = RuleInputs.CpuRule(name, source => Library(library).Compile(System.Text.Encoding.UTF8.GetBytes(source)).Code!);
        var pair = PassBridge.Translate(effect, [], clampColors: false, alphaTest: false, files.Cache, cancel: TestContext.Current.CancellationToken);
        Check("RulesCpu.txt", name, [(pair, new RenderStates { ZEnable = false, CullMode = D3D9Cull.None })]);
    }

    /// <summary>Instructions the compiler for HLSL hardly ever writes.</summary>
    [Theory]
    [MemberData(nameof(AssemblyRules))]
    public void Sm3_AssemblyRules(string name, string library)
    {
        using var files = new FxFiles();
        var text = File.ReadAllText(Path.Combine(Folder, "RulesAsm.fx")).ReplaceLineEndings("\n");
        var shaders = Shader().Matches(text).ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        var (vertex, pixel) = name.StartsWith("Relative", StringComparison.Ordinal)
            ? (shaders.GetValueOrDefault(name + "_vs", shaders["Relative_vs"]), shaders["Relative_ps"])
            : (shaders.GetValueOrDefault(name + "_vs", shaders[name.StartsWith("Handed", StringComparison.Ordinal) ? "Handed_vs" : "Plain"]), shaders.GetValueOrDefault(name + "_ps", shaders["Pass_ps"]));
        var output = Library(library).Compile(System.Text.Encoding.UTF8.GetBytes($"technique T {{ pass P {{ VertexShader = {vertex}; PixelShader = {pixel}; }} }}"), TestContext.Current.CancellationToken);
        Assert.True(output.Code is not null, output.Messages);
        var pair = PassBridge.Translate(output.Code!, [], clampColors: false, alphaTest: false, files.Cache, cancel: TestContext.Current.CancellationToken);
        Check("RulesAsm.txt", name, [(pair, new RenderStates { ZEnable = false, CullMode = D3D9Cull.None })]);
    }

    [GeneratedRegex(@"^(?:Pixel|Vertex)Shader (\w+) = (asm \{[^}]*\});", RegexOptions.Multiline)]
    private static partial Regex Shader();

    private static EffectCompiler Library(string name)
    {
        var compiler = EffectCompiler.Find(name);
        Assert.SkipWhen(compiler is null, $"{name} がWindowsにありません。");
        return compiler!;
    }

    private static TheoryData<string, string> Names(string file)
    {
        var data = new TheoryData<string, string>();
        foreach (var name in Expected(file).Keys)
        {
            data.Add(name, Old);
            data.Add(name, New);
        }

        return data;
    }

    private static Dictionary<string, float[][]> Expected(string file) =>
        File.ReadLines(Path.Combine(Folder, file)).Where(line => !line.StartsWith('#')).Select(line => line.Split(": ")).ToDictionary(
            parts => parts[0], parts => parts[1].Split(" | ").Select(pixel => pixel.Split(' ').Select(Number).ToArray()).ToArray());

    private static float Number(string text) => text switch
    {
        "nan" => float.NaN,
        "inf" => float.PositiveInfinity,
        "-inf" => float.NegativeInfinity,
        _ => float.Parse(text, CultureInfo.InvariantCulture),
    };

    private void Check(string file, string name, (ShaderPair Shaders, RenderStates States)[] passes)
    {
        var expected = Expected(file)[name];
        var pixels = Draw(passes);
        var wrong = Enumerable.Range(0, expected.Length).Where(i => !expected[i].Zip(pixels[i]).All(pair => Same(pair.First, pair.Second)))
            .Select(i => $"\n{i} ({Show(RuleInputs.Values[i])}): {Show(expected[i])}, not {Show(pixels[i])}").ToArray();
        Assert.True(wrong.Length == 0, $"{name}, {wrong.Length} of {expected.Length}:{string.Concat(wrong)}");
        gpu.CheckDebugLayer();
    }

    private static string Show(float[] numbers) => string.Join(' ', numbers.Select(number => number.ToString("R", CultureInfo.InvariantCulture)));

    private static bool Same(float expected, float actual) =>
        expected.Equals(actual) || (float.IsFinite(expected) && Math.Abs(expected - actual) <= Math.Abs(expected) * Tolerance);

    private float[][] Draw((ShaderPair Shaders, RenderStates States)[] passes)
    {
        var count = RuleInputs.Values.Length;
        using var input = gpu.Gpu.Upload(count, 1, D3D9Format.A32B32G32R32F, [new FacetStage.Formats.DdsMip(count, 1, count * 16, RuleInputs.Texture)], mips: false);
        using var target = gpu.Gpu.CreateTarget(count, 1, D3D9Format.A32B32G32R32F);

        // These were measured with Direct3D 9 by itself, where a sampler without a texture reads an alpha of 0. In MMD it is 1, see Gpu.
        using var nothing = gpu.Gpu.Upload(1, 1, D3D9Format.A32B32G32R32F, [new FacetStage.Formats.DdsMip(1, 1, 16, new byte[16])], mips: false);
        using var depth = gpu.Gpu.CreateDepth(count, 1);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, default);
            for (var i = 0; i < count; i++)
            {
                context.SetViewport(i, 0, 1, 1);
                foreach (var (shaders, states) in passes)
                {
                    context.SetPipeline(shaders, states, Layout);
                    Bind(context, ShaderStage.Vertex, shaders.VsConstants, i);
                    Bind(context, ShaderStage.Pixel, shaders.PsConstants, i);
                    if (shaders.HasAlphaTest)
                    {
                        context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(states));
                    }

                    foreach (var slot in shaders.Textures)
                    {
                        context.SetTexture(slot.Stage, slot.TextureRegister, slot.Texture == "In" || slot.Sampler == "s0" ? input : nothing);
                        context.SetSampler(slot.Stage, slot.SamplerRegister, slot.States);
                    }

                    context.SetVertices<float>(RuleInputs.Quad);
                    context.Draw(PrimitiveTopology.TriangleStrip, 4);
                }
            }
        });
        return [.. MemoryMarshal.Cast<byte, float>(gpu.Gpu.ReadBack(target)).ToArray().Chunk(4)];
    }

    private static void Bind(CommandContext context, ShaderStage stage, ConstantLayout layout, int index)
    {
        if (layout.Size == 0)
        {
            return;
        }

        var values = layout.CreateValues();
        foreach (var (name, numbers) in RuleInputs.Parameters(index))
        {
            layout.Find(name)?.Write(values, numbers);
        }

        if (layout.Entries.Count == 0)
        {
            // The assembler knows no names: P is c0 there, Place c7.
            var parameters = RuleInputs.Parameters(index);
            foreach (var (name, register) in new[] { ("P", 0), ("Place", 7) })
            {
                MemoryMarshal.Cast<float, uint>(parameters[name].AsSpan(0, Math.Clamp(values.Registers.Length - (register * 4), 0, 4))).CopyTo(values.Registers.AsSpan(register * 4 < values.Registers.Length ? register * 4 : 0));
            }
        }

        context.SetConstants(stage, layout.Register, values.Finish());
    }
}
