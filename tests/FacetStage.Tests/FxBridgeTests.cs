using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

namespace FacetStage.Tests;

/// <summary>Draws with small effects and looks at the colours: compiled for DX12, they must act as in D3D9.</summary>
[Collection(GpuCollection.Name)]
public class FxBridgeTests(GpuFixture gpu)
{
    private const string Quad = """
        void QuadVS(float4 p : POSITION, float2 uv : TEXCOORD0, out float2 t : TEXCOORD0, out float4 o : POSITION) { o = p; t = uv; }

        """;

    private const D3D9Format Float = D3D9Format.A32B32G32R32F;

    private static string Technique(string vs, string ps, string states = "", string model = "3_0") =>
        $"\ntechnique T {{ pass P {{ {states} VertexShader = compile vs_{model} {vs}; PixelShader = compile ps_{model} {ps}; }} }}\n";

    /// <summary>
    /// Draws the first pass over a target and returns target 0 as numbers, pixel by pixel. <paramref name="set"/>
    /// gets the values of both stages; textures are found by the name of their parameter.
    /// </summary>
    private Vector4[] Draw(
        string text, int size = 1, Action<ShaderPair, ConstantValues, ConstantValues>? set = null, Dictionary<string, GpuTexture>? textures = null,
        RenderStates? states = null, Vector4 clear = default, GpuTexture? second = null, bool backwards = false)
    {
        using var files = new FxFiles();
        var effect = files.Load(text);
        var pass = effect.Techniques[0].Passes[0];
        var shaders = PassBridge.Compile(effect, pass, files.Cache);
        var all = pass.RenderStates.Apply(states ?? new RenderStates { ZEnable = false, CullMode = D3D9Cull.None });
        var (vs, ps) = (shaders.VsConstants.CreateValues(), shaders.PsConstants.CreateValues());
        set?.Invoke(shaders, vs, ps);

        using var target = gpu.Gpu.CreateTarget(size, size, Float);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(null, second is null ? [target] : [target, second]);
            context.Clear(ClearParts.Target, clear);
            context.SetPipeline(shaders, all);
            foreach (var (stage, bytes) in new[] { (ShaderStage.Vertex, vs.Finish()), (ShaderStage.Pixel, ps.Finish()) })
            {
                if (bytes.Length > 0)
                {
                    context.SetConstants(stage, 0, bytes);
                }
            }

            if (shaders.HasAlphaTest)
            {
                context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(all));
            }

            foreach (var slot in shaders.Textures)
            {
                context.SetTexture(slot.Stage, slot.TextureRegister, slot.Texture is null ? null : textures?.GetValueOrDefault(slot.Texture), slot.States.SrgbTexture);
                context.SetSampler(slot.Stage, slot.SamplerRegister, slot.States);
            }

            context.SetVertices<float>(backwards
                ? [-1, 1, 0, 0, 0, -1, -1, 0, 0, 1, 1, 1, 0, 1, 0, 1, -1, 0, 1, 1]
                : [-1, 1, 0, 0, 0, 1, 1, 0, 1, 0, -1, -1, 0, 0, 1, 1, -1, 0, 1, 1]);
            context.Draw(PrimitiveTopology.TriangleStrip, 4);
        });
        var pixels = MemoryMarshal.Cast<byte, Vector4>(gpu.Gpu.ReadBack(target)).ToArray();
        gpu.CheckDebugLayer();
        return pixels;
    }

    private GpuTexture Color(byte red, byte green, byte blue) =>
        gpu.Gpu.Upload(new FacetStage.Formats.Image(1, 1, [red, green, blue, 255]));

    private static Vector4 V(float x, float y, float z, float w) => new(x, y, z, w);

    [Fact]
    public void Bridge_UniformSamplerArgument()
    {
        using var red = Color(255, 0, 0);
        using var green = Color(0, 255, 0);
        const string text = Quad + """
            texture RedMap; texture GreenMap;
            sampler2D RedSamp = sampler_state { texture = <RedMap>; MinFilter = LINEAR; };
            sampler GreenSamp = sampler_state { texture = <GreenMap>; AddressU = CLAMP; };
            float4 Read(sampler2D s, float2 uv) { return tex2D(s, uv); }
            float4 PS(float2 uv : TEXCOORD0, uniform sampler2D source, uniform float2 scale) : COLOR { return Read(source, uv) * scale.xyyx; }
            float2 Size = float2(0.5, 1);
            """;
        var textures = new Dictionary<string, GpuTexture> { ["RedMap"] = red, ["GreenMap"] = green };
        Assert.Equal(V(0.5f, 0, 0, 0.5f), Draw(text + Technique("QuadVS()", "PS(RedSamp, Size)"), textures: textures)[0]);
        Assert.Equal(V(0, 1, 0, 0.5f), Draw(text + Technique("QuadVS()", "PS(GreenSamp, float2(Size.x, 1))"), textures: textures)[0]);

        using var files = new FxFiles();
        var slot = Assert.Single(files.Compile(text + Technique("QuadVS()", "PS(GreenSamp, Size)")).Textures);
        Assert.Equal((ShaderStage.Pixel, "GreenSamp", "GreenMap", D3D9Address.Clamp), (slot.Stage, slot.Sampler, slot.Texture, slot.States.AddressU));
    }

    [Theory]
    [InlineData("3 == 3", 1)]
    [InlineData("3==4", 0)]
    [InlineData("3 != 4", 1)]
    [InlineData("4 >= 3", 1)]
    [InlineData("4 <= 3", 0)]
    [InlineData("4 < 3", 0)]
    [InlineData("4 > 3", 1)]
    [InlineData("1 && 0", 0)]
    [InlineData("1 || 0", 1)]
    [InlineData("3 << 2", 12)]
    [InlineData("12 >> 2", 3)]
    [InlineData("(1 == 1) ? 5 : 6", 5)]
    [InlineData("!0", 1)]
    [InlineData("- -2", 2)]
    [InlineData("Two.x == 2 && Two.y >= 3", 1)]
    public void Bridge_OperatorsInArgumentsAndDefaults(string expression, float expected)
    {
        var text = Quad + "static const float2 Two = float2(2, 3);\n"
            + $"float4 PS(uniform float given, uniform float left = {expression}) : COLOR {{ return float4(given, left, 0, 1); }}"
            + Technique("QuadVS()", $"PS({expression})");
        Assert.Equal(V(expected, expected, 0, 1), Draw(text)[0]);
    }

    [Fact]
    public void Bridge_CubeAndVolumeSamplers()
    {
        // The renderer has no such textures yet, so this looks at what it will be told.
        const string text = Quad + """
            texture CubeMap; texture VolumeMap;
            samplerCUBE Cube = sampler_state { texture = <CubeMap>; };
            sampler3D Volume = sampler_state { texture = <VolumeMap>; };
            float4 Read(samplerCUBE s, float3 d) { return texCUBE(s, d) + texCUBElod(s, float4(d, 0)); }
            float4 PS(float2 uv : TEXCOORD0, uniform samplerCUBE c) : COLOR
            { return Read(c, float3(0, -1, 0)) + tex3D(Volume, float3(uv, 0.75)) + tex3Dlod(Volume, float4(uv, 0.75, 0)); }
            """;
        using var files = new FxFiles();
        var slots = files.Compile(text + Technique("QuadVS()", "PS(Cube)")).Textures;
        Assert.Equal([("CubeMap", TextureKind.Cube), ("VolumeMap", TextureKind.Volume)], slots.Select(slot => (slot.Texture!, slot.Kind)).Order());
        Assert.All(slots, slot => Assert.Equal(ShaderStage.Pixel, slot.Stage));

        // In a vertex shader, and the volume of an array through its general type.
        var vertex = files.Compile("""
            texture VolumeMap;
            sampler Volumes[2] = { sampler_state { texture = <VolumeMap>; AddressW = CLAMP; }, sampler_state { texture = <VolumeMap>; } };
            float4 VS(float4 p : POSITION) : POSITION { return p + tex3Dlod(Volumes[0], p); }
            float4 PS() : COLOR { return 1; }
            """ + Technique("VS()", "PS()")).Textures;
        var slot = Assert.Single(vertex);
        Assert.Equal((ShaderStage.Vertex, TextureKind.Volume, "Volumes[0]", D3D9Address.Clamp), (slot.Stage, slot.Kind, slot.Sampler, slot.States.AddressW));
    }

    [Fact]
    public void Bridge_AllTextureReads()
    {
        using var red = Color(255, 0, 0);
        using var green = Color(0, 255, 0);
        using var blue = Color(0, 0, 255);
        var pixel = Draw("""
            texture A; texture B; texture C;
            sampler SB : register(s3) = sampler_state { texture = <B>; };
            sampler SA : register(s1) = sampler_state { texture = <A>; };
            sampler SC[2] = { sampler_state { texture = <A>; }, sampler_state { texture = <C>; } };
            sampler SV = sampler_state { texture = <C>; };
            void VS(float4 p : POSITION, float2 uv : TEXCOORD0, out float4 t : TEXCOORD0, out float4 v : TEXCOORD1, out float4 o : POSITION)
            { o = p; t = float4(uv, 0, 1); v = tex2Dlod(SV, float4(uv, 0, 0)); }
            float4 PS(float4 t : TEXCOORD0, float4 v : TEXCOORD1) : COLOR
            {
                float r = (tex2D(SA, t.xy) + tex2Dlod(SA, t.xyzz) + tex2Dbias(SA, t.xyzz) + tex2Dproj(SA, t)).r;
                return float4(r, tex2Dgrad(SB, t.xy, ddx(t.xy), ddy(t.xy)).g, tex2D(SC[1], t.xy).b, v.b);
            }
            """ + Technique("VS()", "PS()"), textures: new() { ["A"] = red, ["B"] = green, ["C"] = blue })[0];
        Assert.Equal(V(4, 1, 1, 1), pixel);
    }

    [Fact]
    public void Bridge_ApplicationTextures()
    {
        using var files = new FxFiles();
        var slot = Assert.Single(files.Compile(Quad + "sampler Base : register(s2);\nfloat4 PS(float2 t : TEXCOORD0) : COLOR { return tex2D(Base, t); }" + Technique("QuadVS()", "PS()")).Textures);
        Assert.Equal(("Base", null, 2), (slot.Sampler, slot.Texture, slot.ApplicationRegister));
    }

    [Fact]
    public void Bridge_ReordersVaryings()
    {
        // The sides use other orders, types, structs and arrays, and semantics that are not on the fixed list.
        var pixel = Draw("""
            struct Inner { half2 a : TEXCOORD3; float b[2] : TEXCOORD5; };
            struct Out { float4 c : COLOR0; Inner inner; float3 n : NORMAL; float4 p : POSITION; float size : PSIZE; float2 q : POSITION1; float2x2 m : TEXCOORD8; };
            Out VS(float4 p : POSITION, uniform float four)
            {
                Out o; o.p = p; o.c = float4(1, 2, 3, four); o.inner.a = float2(5, 6); o.inner.b[0] = 7; o.inner.b[1] = 8;
                o.n = float3(9, 10, 11); o.size = 1; o.q = float2(0, 20); o.m = float2x2(12, 13, 14, 15); return o;
            }
            float4 PS(float b1 : TEXCOORD6, float3 n : NORMAL0, float2 last : TEXCOORD9, float4 none : TEXCOORD15, struct Inner i, float4 c : COLOR, float2 q : POSITION1) : COLOR0
            {
                return float4(b1 + n.x * 100 + last.y * 10000, i.a.y + i.b[0] * 100, c.w + none.w, n.z + q.y);
            }
            """ + Technique("VS(4)", "PS()"))[0];
        Assert.Equal(V(8 + 900 + 150000, 706, 4, 31), pixel);
    }

    [Fact]
    public void Bridge_Vpos()
    {
        const string text = Quad + "float4 PS(float2 p : VPOS, float2 t : TEXCOORD0) : COLOR { return float4(p, t * 4); }";
        var pixels = Draw(text + Technique("QuadVS()", "PS()"), size: 4);
        Assert.All(Enumerable.Range(0, 16), i => Assert.Equal(V(i % 4, i / 4, i % 4, i / 4), pixels[i]));
    }

    [Fact]
    public void Bridge_Vface()
    {
        // Clockwise on the screen is the front in Direct3D 9, whatever is culled.
        const string text = Quad + "float4 PS(float face : VFACE) : COLOR { return float4(face, face > 0 ? 1 : 0, 0, 1); }";
        Assert.Equal(V(1, 1, 0, 1), Draw(text + Technique("QuadVS()", "PS()"))[0]);
        Assert.Equal(V(-1, 0, 0, 1), Draw(text + Technique("QuadVS()", "PS()"), backwards: true)[0]);
    }

    [Theory]
    [InlineData(D3D9Compare.Never, false, false, false)]
    [InlineData(D3D9Compare.Less, true, false, false)]
    [InlineData(D3D9Compare.Equal, false, true, false)]
    [InlineData(D3D9Compare.LessEqual, true, true, false)]
    [InlineData(D3D9Compare.Greater, false, false, true)]
    [InlineData(D3D9Compare.NotEqual, true, false, true)]
    [InlineData(D3D9Compare.GreaterEqual, false, true, true)]
    [InlineData(D3D9Compare.Always, true, true, true)]
    public void Bridge_AlphaTest(D3D9Compare function, bool below, bool same, bool above)
    {
        const string text = Quad + "float A;\nfloat4 PS() : COLOR { return float4(1, 1, 1, A); }";
        bool Visible(int alpha, string own, bool enabled = true) => Draw(
            text + Technique("QuadVS()", "PS()", own),
            set: (shaders, _, ps) => shaders.PsConstants.Find("A")!.Write(ps, [alpha / 255f]),
            states: new RenderStates { ZEnable = false, AlphaTestEnable = enabled, AlphaFunc = function, AlphaRef = 128 })[0].X == 1;

        Assert.Equal((below, same, above), (Visible(127, ""), Visible(128, ""), Visible(129, "")));
        Assert.True(Visible(127, "", enabled: false));
        Assert.True(Visible(127, "AlphaTestEnable = FALSE;"));
        Assert.Equal(function == D3D9Compare.Always || below, Visible(127, "AlphaTestEnable = TRUE;", enabled: false));
    }

    [Fact]
    public void AlphaTest_IsLeftOutWhereThePassSwitchesItOff()
    {
        using var files = new FxFiles();
        const string text = Quad + "bool On = false;\nfloat4 PS() : COLOR { return 1; }";
        Assert.True(files.Compile(text + Technique("QuadVS()", "PS()")).HasAlphaTest);
        Assert.False(files.Compile(text + Technique("QuadVS()", "PS()", "AlphaTestEnable = false;")).HasAlphaTest);
        Assert.True(files.Compile(text + Technique("QuadVS()", "PS()", "AlphaTestEnable = <On>;")).HasAlphaTest);
    }

    /// <summary>As in Direct3D 9 the target keeps it. Where 0 times infinity is 0 and where it is not: see the rules.</summary>
    [Fact]
    public void NaN_StaysInTheTarget()
    {
        var pixel = Draw(
            Quad + "float Zero, Other;\nfloat4 PS() : COLOR { float n = Zero * (1 / Other); return float4(n, 1, 1 / Other, -n); }" + Technique("QuadVS()", "PS()"),
            clear: Vector4.One * 7)[0];
        Assert.Equal(V(float.NaN, 1, float.PositiveInfinity, float.NaN), pixel);
    }

    [Fact]
    public void Bridge_FunctionsThatDifferOnlyInTheSampler()
    {
        using var files = new FxFiles();
        const string text = Quad + """
            sampler2D Flat; samplerCUBE Round;
            float4 Read(sampler2D s, float3 p) { return tex2D(s, p.xy); }
            float4 Read(samplerCUBE s, float3 p) { return texCUBE(s, p); }
            float4 PS(float2 uv : TEXCOORD0) : COLOR { return Read(Flat, uv.xyy) + Read(Round, uv.xyy); }
            """;
        var slots = files.Compile(text + Technique("QuadVS()", "PS()")).Textures;
        Assert.Equal([("Flat", TextureKind.Texture2D), ("Round", TextureKind.Cube)], slots.Select(slot => (slot.Sampler, slot.Kind)).Order());
    }

    [Fact]
    public void Bridge_SeveralTargetsAndDepth()
    {
        using var second = gpu.Gpu.CreateTarget(1, 1, Float);
        const string text = Quad + """
            float Zero, Other;
            struct Out { float4 b : COLOR1; float4 a : COLOR0; };
            Out PS(out float d : DEPTH0) { Out o; o.a = float4(1, 2, 3, 4); o.b = float4(5, 6, Other - Zero, 8); d = 0.25; return o; }
            """;
        Assert.Equal(V(1, 2, 3, 4), Draw(text + Technique("QuadVS()", "PS()"), second: second)[0]);
        Assert.Equal(V(5, 6, 0, 8), MemoryMarshal.Cast<byte, Vector4>(gpu.Gpu.ReadBack(second))[0]);

        using var files = new FxFiles();
        var shaders = files.Compile(text + Technique("QuadVS()", "PS()"));
        using var target = gpu.Gpu.CreateTarget(1, 1, Float);
        using var depth = gpu.Gpu.CreateDepth(1, 1);
        gpu.Gpu.Submit(context =>
        {
            context.SetTargets(depth, target);
            context.Clear(ClearParts.All, default);
            context.SetPipeline(shaders, new RenderStates { ZFunc = D3D9Compare.Always });
            context.SetConstants(ShaderStage.Pixel, 0, shaders.PsConstants.CreateValues().Finish());
            context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(RenderStates.Default));
            context.SetVertices<float>([-1, 1, 0, 0, 0, 1, 1, 0, 0, 0, -1, -1, 0, 0, 0, 1, -1, 0, 0, 0]);
            context.Draw(PrimitiveTopology.TriangleStrip, 4);
        });
        Assert.Equal(0.25, (BitConverter.ToUInt32(gpu.Gpu.ReadBack(depth)) >> 8) / (double)0xFFFFFF, 6);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("3_0", 2f, -1f)]
    [InlineData("2_0", 1f, 0f)]
    public void Bridge_ColorsAreClampedBeforeShaderModel3(string model, float high, float low)
    {
        const string text = """
            void VS(float4 p : POSITION, out float4 o : POSITION, out float4 c : COLOR0, out float4 t : TEXCOORD0) { o = p; c = float4(2, -1, 0.5, 1); t = c; }
            float4 PS(float4 c : COLOR0, float4 t : TEXCOORD0) : COLOR { return float4(c.xyz, t.x); }
            """;
        Assert.Equal(V(high, low, 0.5f, 2), Draw(text + Technique("VS()", "PS()", model: model))[0]);
    }

    [Fact]
    public void Constants_FollowD3D9Effects()
    {
        const string text = """
            float4x4 World = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            row_major float4x4 Rows;
            float4x3 Bones[2];
            float2 List[2] = { 1, 2, 3, 4 };
            int Whole = 3; bool Flag = true; float Other = 1;
            struct S { float a; float3 b[2]; } Record = { 100, 1, 2, 3, 4, 5, 6 };
            void VS(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = mul(float4(1, 0, 0, 1), World); }
            float4 PS(float4 t : TEXCOORD0) : COLOR
            {
                return float4(t.y, mul(float4(0, 1, 0, 0), Rows).z, mul(float4(0, 0, 0, 1), Bones[1]).x, List[1].y * 1000 + Whole * 100 + (Flag ? 10 : 0) + Record.b[1].z);
            }
            """;
        var rows = Enumerable.Range(1, 16).Select(i => (float)i).ToArray();
        var bones = Enumerable.Range(1, 24).Select(i => (float)i).ToArray();
        ShaderPair? used = null;
        var pixel = Draw(text + Technique("VS()", "PS()"), set: (shaders, _, ps) =>
        {
            used = shaders;
            shaders.PsConstants.Find("Rows")!.Write(ps, rows);
            shaders.PsConstants.Find("Bones")!.Write(ps, bones);
        })[0];

        // v * M with the matrix as rows 1 2 3 4 / 5 6 7 8 / ...; row 3 of the second 4x3 matrix starts with 22.
        Assert.Equal(V(2 + 14, 7, 22, 4316), pixel);

        var layout = used!.PsConstants;
        Assert.Equal((4, 3, 2, 24), (layout.Find("Bones")!.Rows, layout.Find("Bones")!.Columns, layout.Find("Bones")!.Elements, layout.Find("Bones")!.Count));
        Assert.Equal(ConstantType.Int, layout.Find("Whole")!.Type);
        Assert.Null(layout.Find("Other"));
        var record = layout.Find("Record")!;
        Assert.Equal((ConstantType.Struct, 7), (record.Type, record.Count));
        Assert.Null(used.VsConstants.Find("rows"));
    }

    /// <summary>The value the compiler stores for a matrix is in another order; every kind must come out as written.</summary>
    [Fact]
    public void Constants_MatrixDefaults()
    {
        const string text = Quad + """
            float3x2 A = { 1, 2, 3, 4, 5, 6 };
            row_major float2x3 B = { 1, 2, 3, 4, 5, 6 };
            float2x3 C[2] = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };
            float1x4 D = { 1, 2, 3, 4 };
            float2x2 E = mul(float2x2(1, 2, 3, 4), float2x2(1, 1, 0, 1));
            struct Inner { float2x3 m; float after; };
            struct Outer { float before; Inner inner[2]; row_major float3x2 r; } F = { 50, 1, 2, 3, 4, 5, 6, 60, 7, 8, 9, 10, 11, 12, 70, 1, 2, 3, 4, 5, 6 };
            float4 PS(uniform int which) : COLOR
            {
                float4 r = 0;
                if (which == 0) r = float4(A[0][1], A[1][0], A[2][1], B[0][2]);
                if (which == 1) r = float4(B[1][0], C[1][0][1], C[1][1][0], C[0][1][2]);
                if (which == 2) r = float4(D[0][1], D[0][3], E[0][1], E[1][0]);
                if (which == 3) r = float4(F.inner[0].m[0][1], F.inner[1].m[1][0], F.inner[1].after, F.before);
                if (which == 4) r = float4(F.r[0][1], F.r[1][0], F.r[2][1], F.inner[0].after);
                return r;
            }
            """;
        Vector4[] expected = [V(2, 3, 6, 3), V(4, 8, 10, 6), V(2, 4, 3, 3), V(2, 10, 70, 50), V(2, 3, 6, 60)];
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], Draw(text + Technique("QuadVS()", $"PS({i})"))[0]);
        }
    }

    [Fact]
    public void Constants_OneRowMatrixIsWritten()
    {
        const string text = Quad + "float1x4 M; row_major float1x4 R; float4x1 T;\nfloat4 PS() : COLOR { return float4(M[0][1], M[0][3], R[0][2], T[3][0]); }";
        var pixel = Draw(text + Technique("QuadVS()", "PS()"), set: (shaders, _, ps) =>
        {
            foreach (var name in new[] { "M", "R", "T" })
            {
                shaders.PsConstants.Find(name)!.Write(ps, [1, 2, 3, 4]);
            }
        })[0];
        Assert.Equal(V(2, 4, 3, 4), pixel);
    }

    /// <summary>What a parameter with infinity or NaN does can differ from Direct3D 9, so the application has to be able to tell.</summary>
    [Fact]
    public void Constants_SayWhenAParameterIsNotFinite()
    {
        const string text = Quad + """
            float Direct = 1; float Divisor = 2; float Idle = 3; float4x4 Turn; int Whole = 1;
            float4 PS() : COLOR { return float4(Direct, 1 / Divisor, Turn[3][1], Whole); }
            """;
        using var files = new FxFiles();
        var effect = files.Load(text + Technique("QuadVS()", "PS()"));
        var layout = PassBridge.Compile(effect, effect.Techniques[0].Passes[0], files.Cache).PsConstants;
        Assert.NotNull(layout.Preshader);
        Assert.Null(layout.Find("Idle"));
        Assert.False(HasNonFinite("Direct", 1e38f));
        Assert.True(HasNonFinite("Direct", float.PositiveInfinity));
        Assert.True(HasNonFinite("Direct", float.NaN));
        Assert.True(HasNonFinite("Divisor", float.NegativeInfinity));
        Assert.False(HasNonFinite("Whole", 5));

        // 1 / 0 comes from the calculation, not from the caller, and the shader is made for it.
        Assert.False(HasNonFinite("Divisor", 0));

        // The registers hold columns, up to the last one that is read.
        Assert.True(HasNonFinite("Turn", 0, float.NaN));
        Assert.False(HasNonFinite("Turn", 0, 0, float.NaN, float.NaN));

        // Back to what it was as soon as the parameter is.
        var values = layout.CreateValues();
        layout.Find("Direct")!.Write(values, [float.NaN]);
        values.Finish();
        layout.Find("Direct")!.Write(values, [1]);
        Assert.True(values.HasNonFinite);
        values.Finish();
        Assert.False(values.HasNonFinite);

        bool HasNonFinite(string name, params float[] numbers)
        {
            var values = layout.CreateValues();
            layout.Find(name)!.Write(values, numbers);
            values.Finish();
            return values.HasNonFinite;
        }
    }

    /// <summary>Used again for another draw, nothing of the last one is left. One of the two parameters goes to the shader, the other into the calculation before it.</summary>
    [Theory]
    [InlineData("Direct")]
    [InlineData("Divisor")]
    public void Constants_CanBeReset(string name)
    {
        const string text = Quad + "float Direct = 1; float Divisor = 2;\nfloat4 PS(float2 t : TEXCOORD0) : COLOR { return t.x * Direct + t.y * (1 / Divisor); }";
        using var files = new FxFiles();
        var effect = files.Load(text + Technique("QuadVS()", "PS()"));
        var layout = PassBridge.Compile(effect, effect.Techniques[0].Passes[0], files.Cache).PsConstants;
        Assert.NotNull(layout.Preshader);
        var fresh = layout.CreateValues().Finish();
        var values = layout.CreateValues();
        layout.Find(name)!.Write(values, [5]);
        Assert.False(fresh.SequenceEqual(values.Finish()));
        values.Reset();
        Assert.Equal(fresh, values.Finish());
    }

    /// <summary>Of a damaged table in the cache: refused before the numbers are listed, which would not fit into the memory.</summary>
    [Fact]
    public void Constants_ThatAreTooLarge()
    {
        var number = new TableType(ConstantType.Float, 1, 4, false, false, 65535, []);
        var nothing = new TableType(ConstantType.Struct, 0, 0, false, false, 65535, []);
        foreach (var type in new[] { number, nothing }.SelectMany(type => new[] { Around(type), Around(Around(Around(Around(type)))) }))
        {
            Assert.Contains("大きすぎます", Assert.Throws<FormatException>(() => ConstantPlace.CheckSize(new TableEntry("Big", RegisterSet.Float, 0, 1, type))).Message);
        }

        ConstantPlace.CheckSize(new TableEntry("Small", RegisterSet.Float, 0, 1, number with { Elements = 1024 }));

        static TableType Around(TableType type) => new(ConstantType.Struct, 0, 0, false, false, 65535, [type]);
    }

    [Fact]
    public void Constants_AllTypesAreWritten()
    {
        const string text = Quad + "int3 I; bool B; float3x2 M; row_major float2x3 R;\nfloat4 PS() : COLOR { return float4(I.z, B ? 1 : 0, M[2][1], R[1][2]); }";
        var pixel = Draw(text + Technique("QuadVS()", "PS()"), set: (shaders, _, ps) =>
        {
            shaders.PsConstants.Find("I")!.Write(ps, [1, 2, -3, 99]);
            shaders.PsConstants.Find("B")!.Write(ps, [0.5f]);
            shaders.PsConstants.Find("M")!.Write(ps, [1, 2, 3, 4, 5, 6]);
            shaders.PsConstants.Find("R")!.Write(ps, [1, 2, 3, 4, 5, 7]);
        })[0];
        Assert.Equal(V(-3, 1, 6, 7), pixel);
    }

    [Theory]
    [InlineData("float4 PS(out float d : DEPTH) { d = 0; }", "X3507")]
    [InlineData("void PS(out float d : DEPTH) { d = 0; }", "COLOR0")]
    [InlineData("void PS(out float4 a : COLOR0, out float4 c : COLOR2) { a = c = 0; }", "COLOR0")]
    [InlineData("void PS(out float4 a : COLOR4) { a = 0; }", "COLOR4")]
    [InlineData("float4 PS(float a) : COLOR { return a; }", "X3502")]
    [InlineData("struct I { float4 x : TEXCOORD0; float y; }; float4 PS(I a) : COLOR { return 0; }", "X3502")]
    [InlineData("float4 PS(uniform float a) : COLOR { return a; }", "X3013")]
    [InlineData("float4 PS(float a[Many] : TEXCOORD0) : COLOR { return 0; }", "X3004")]
    [InlineData("sampler S[17]; float4 PS(float2 t : TEXCOORD0) : COLOR { float4 c = 0; for (int i = 0; i < 17; i++) c += tex2D(S[i], t); return c; }", "X4510")]
    public void Impossible_PixelShaders(string ps, string reason)
    {
        using var files = new FxFiles();
        var error = Assert.Throws<FxException>(() => files.Compile(Quad + ps + Technique("QuadVS()", "PS()")));
        Assert.Contains(reason, error.Reason);
        Assert.True(error.Line > 0);
    }

    [Theory]
    [InlineData("VertexShader = compile vs_3_0 QuadVS();", "ピクセルシェーダー")]
    [InlineData("PixelShader = compile ps_3_0 PS();", "頂点シェーダー")]
    [InlineData("VertexShader = NULL; PixelShader = compile ps_3_0 PS();", "頂点シェーダー")]
    [InlineData("VertexShader = asm { vs_3_0 mov r0, v0 }; PixelShader = compile ps_3_0 PS();", "アセンブリ")]
    [InlineData("VertexShader = compile ps_3_0 QuadVS(); PixelShader = compile ps_3_0 PS();", "ps_3_0")]
    [InlineData("VertexShader = compile vs_3_0 QuadVS(1); PixelShader = compile ps_3_0 PS();", "X3013")]
    [InlineData("VertexShader = compile vs_3_0 PS(); PixelShader = compile ps_3_0 PS();", "POSITION")]
    public void Impossible_Passes(string states, string reason)
    {
        using var files = new FxFiles();
        var error = Assert.Throws<FxException>(() => files.Compile($"{Quad}float4 PS() : COLOR {{ return 1; }}\ntechnique T {{ pass P {{ {states} }} }}"));
        Assert.Contains(reason, error.Reason);
        Assert.True(error.Line > 0);
    }

    [Fact]
    public void Entries_OverloadsDefaultsAndVariables()
    {
        const string text = Quad + """
            float4 PS(uniform float a, uniform float b = 5) : COLOR { return float4(a, b, 0, 1); }
            float4 PS() : COLOR { return 9; }
            """;
        Assert.Equal(V(2, 5, 0, 1), Draw(text + Technique("QuadVS()", "PS(2)"))[0]);
        Assert.Equal(V(2, 3, 0, 1), Draw(text + Technique("QuadVS()", "PS(2, 3)"))[0]);
        Assert.Equal(V(9, 9, 9, 9), Draw(text + Technique("QuadVS()", "PS()"))[0]);
        Assert.Equal(V(2, 5, 0, 1), Draw(text + "PixelShader Kept = compile ps_3_0 PS(2);\ntechnique T { pass P { VertexShader = compile vs_3_0 QuadVS(); PixelShader = <Kept>; } }")[0]);
    }

    [Fact]
    public void ArgumentsMeanTheGlobals()
    {
        // The names are those of the arguments of the function, and of nothing in the bridge.
        const string text = Quad + "float a = 3; float4 i = float4(1, 2, 3, 4);\nfloat4 PS(float2 t : TEXCOORD0, uniform float4 a, uniform float i) : COLOR { return a * i; }";
        Assert.Equal(V(3, 6, 9, 12), Draw(text + Technique("QuadVS()", "PS(i, a)"))[0]);
    }
}
