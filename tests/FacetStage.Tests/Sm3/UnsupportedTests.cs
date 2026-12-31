using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Fx;

namespace FacetStage.Tests.Sm3;

/// <summary>What the translation does not know must be an error that says so, never a wrong picture or a crash.</summary>
public sealed class UnsupportedTests
{
    private const string Pixel = "ps_3_0\n dcl_texcoord v0\n";
    private const string VertexShader = "asm { vs_3_0\n dcl_position v0\n dcl_position o0\n mov o0, v0 }";

    private static byte[] Compile(string source)
    {
        var output = EffectCompiler.Default.Compile(Encoding.UTF8.GetBytes(source));
        Assert.True(output.Code is not null, output.Messages);
        return output.Code!;
    }

    private static byte[] Assemble(string pixel, string vertex = VertexShader) =>
        Compile($"technique T {{ pass P {{ VertexShader = {vertex}; PixelShader = asm {{ {pixel} }}; }} }}");

    private static string Reason(byte[] effect)
    {
        using var files = new FxFiles();
        return Assert.Throws<FormatException>(() => PassBridge.Translate(effect, [], clampColors: false, alphaTest: false, files.Cache)).Message;
    }

    [Theory]
    [InlineData(Pixel + " call l0\n mov oC0, v0\n ret\n label l0\n ret", "25")]
    [InlineData(Pixel + " callnz l0, b0\n mov oC0, v0\n ret\n label l0\n ret", "26")]
    [InlineData(Pixel + " dcl_volume s0\n mov oC1, v0", "COLOR0")]
    public void Assembly(string pixel, string reason) => Assert.Contains(reason, Reason(Assemble(pixel)));

    /// <summary>The compiler never writes these, but a newer one might.</summary>
    [Fact]
    public void UnknownInstructionsModifiersAndRegisters()
    {
        var effect = Assemble(Pixel + " add oC0, v0, v0");
        var words = MemoryMarshal.Cast<byte, uint>(effect).ToArray();
        var add = Array.IndexOf(words, 0x03000002u);
        Assert.True(add > 0);
        Assert.Contains("命令 99 ", With(0, 0x03000063));
        Assert.Contains("種類 1 ", With(0, 0x03010002));
        Assert.Contains("書き込み先の修飾", With(1, words[add + 1] | 1u << 24));
        Assert.Contains("読み取りの修飾 2 ", With(2, words[add + 2] | 2u << 24));
        Assert.Contains("レジスター 18 ", With(2, words[add + 2] & ~0x70001800u | 0x20001000));
        Assert.Contains("この使い方", With(2, words[add + 2] & ~0x70001800u | 0x20000800));

        string With(int at, uint word)
        {
            var changed = words.ToArray();
            changed[add + at] = word;
            return Reason(MemoryMarshal.AsBytes(changed.AsSpan()).ToArray());
        }
    }

    [Fact]
    public void UnknownOperationOnTheCpu()
    {
        const uint code = 0x2FF;
        Assert.Contains("CPUで計算する命令 2ff ", Reason(RuleInputs.Patch(Compile(RuleInputs.OperationSource(code)), code)));
    }

    /// <summary>"Table[Order[Whole]]": the number of steps, each with a table and a place, then the array itself.</summary>
    [Theory]
    [InlineData(new uint[] { 0xFFFFFFFF, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 0x80000000, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 0x7FFFFFFF, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 1000, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 3, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 1, 2, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 3, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 4, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 0xFFFFFFFF, 20, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 6, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 7, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 1, 24, 9, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 1, 24, 7, 0 })]
    [InlineData(new uint[] { 2, 2, 0xFFFFFFFF, 1, 24, 2, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 1, 0x7FFFFFFF, 2, 0 })]
    [InlineData(new uint[] { 2, 2, 20, 1, 5000, 2, 0 })]
    [InlineData(new uint[] { 2, 7, 0xFFFF0000, 1, 24, 2, 0 })]
    public void DamagedIndexOnTheCpu(uint[] words)
    {
        var effect = Compile(RuleInputs.ChangeSource("Table[Order[Whole]]"));
        Assert.Contains("CPUで計算する部分を読めません", Reason(RuleInputs.Patch(effect, [2, 2, 20, 1, 24, 2, 0], words)));
    }

    /// <summary>An index into literals of a shader that has none.</summary>
    [Fact]
    public void IndexIntoATableThatIsNotThere() =>
        Assert.Contains("CPUで計算する部分を読めません", Reason(RuleInputs.Patch(Compile(RuleInputs.ChangeSource("Table[Whole]")), [1, 1, 2, 20, 2, 0], [1, 1, 2, 20, 1, 0])));

    /// <summary>Direct3D 9 itself puts numbers into the registers here that belong elsewhere.</summary>
    [Theory]
    [InlineData("int2 N[2];", "[loop] for (int i = 0; i < N[1].y; i++) c += tex2Dlod(S, c);")]
    [InlineData("struct A { int n; float f; }; A N;", "[loop] for (int i = 0; i < N.n; i++) c += tex2Dlod(S, c);")]
    [InlineData("bool2 N[2];", "[branch] if (N[1].y) c += tex2Dlod(S, c);")]
    public void WholeRegistersFromVectorArraysAndStructs(string parameter, string code)
    {
        using var files = new FxFiles();
        var error = Assert.Throws<FxException>(() => files.Compile($$"""
            {{parameter}} sampler S;
            float4 VS(float4 p : POSITION) : POSITION { return p; }
            float4 PS(float4 c : TEXCOORD0) : COLOR { {{code}} return c; }
            technique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }
            """));
        Assert.Contains("「N」", error.Reason);
        Assert.Equal(4, error.Line);
    }

    /// <summary>A damaged cache or another compiler: only this kind of exception, no endless loop, no crash.</summary>
    [Fact]
    public void DamagedEffects_GiveOnlyFormatExceptions()
    {
        var effects = new[]
        {
            Compile(RuleInputs.OperationSource(0x204)),
            Compile(RuleInputs.ChangeSource("Table[Order[Whole]] + Lines[Table[Whole].x]")),
            Compile("""
                float4x4 World; float4 Table[8]; int N; bool B; struct A { float2 a; int3 b[2]; } M; texture X; sampler S = sampler_state { texture = <X>; };
                void V(float4 p : POSITION, float2 t : TEXCOORD0, out float4 o : POSITION, out float4 u : TEXCOORD0, out float3 n : NORMAL) { o = mul(p, World); u = Table[t.x * 4]; n = normalize(p.xyz); }
                float4 F(float4 u : TEXCOORD0, float3 n : NORMAL, float2 p : VPOS, float f : VFACE) : COLOR
                {
                  float4 c = tex2D(S, u.xy * M.a) * dot(sin(World[1]), World[2]) + p.xyxy * f + M.b[1].x;
                  [loop] for (int i = 0; i < N; i++) { c += tex2Dlod(S, c); if (c.x > 3) break; }
                  [branch] if (B) c /= pow(n.x, u.z);
                  return c;
                }
                technique T { pass P { VertexShader = compile vs_3_0 V(); PixelShader = compile ps_3_0 F(); } }
                """),
        };
        var random = new Random(5);
        var (failed, read) = (0, 0);
        foreach (var effect in effects)
        {
            Read(effect);
            for (var i = 0; i < 3000; i++)
            {
                var damaged = i % 20 == 0 ? effect[..random.Next(effect.Length)] : effect.ToArray();
                for (var k = random.Next(1, 4); k > 0 && damaged.Length > 0; k--)
                {
                    damaged[random.Next(damaged.Length)] = random.Next(3) == 0 ? (byte)0xFF : (byte)random.Next(256);
                }

                try
                {
                    Read(damaged);
                    read++;
                }
                catch (FormatException)
                {
                    failed++;
                }
            }
        }

        Assert.InRange(failed, 1000, int.MaxValue);
        Assert.InRange(read, 1000, int.MaxValue);

        // Everything but the last step, which would take long and only gets text.
        static void Read(byte[] bytes)
        {
            var effect = new CompiledEffect(bytes);
            var link = new ShaderLink(new Sm3Shader(effect.PixelShader), false);
            foreach (var words in new[] { effect.VertexShader, effect.PixelShader })
            {
                var shader = new Sm3Shader(words);
                var writer = new Sm3Writer(shader, link, new HashSet<(Semantic, int)>(), shader.Preshader?.FloatRegisters ?? 0, shader.Preshader?.BoolRegisters ?? 0);
                Assert.NotEmpty(writer.Source(null));
                var layout = ConstantLayout.Create(shader, writer, effect.Defaults);
                var values = layout.CreateValues();
                foreach (var entry in layout.Entries)
                {
                    entry.Write(values, new float[entry.Count]);
                }

                Assert.NotNull(values.Finish());
            }
        }
    }
}
