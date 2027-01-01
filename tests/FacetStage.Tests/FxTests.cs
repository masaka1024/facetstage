using System.Text;
using FacetStage.Fx;

namespace FacetStage.Tests;

/// <summary>Reading effect files.</summary>
public class FxTests
{
    private const string Shaders = """
        float4 VS(float4 p : POSITION) : POSITION { return p; }
        float4 PS() : COLOR { return 1; }

        """;

    private static int WithSemantic(FxEffect effect, string semantic) =>
        effect.Params.Count(parameter => parameter.Semantic.Equals(semantic, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Parse_RayFx()
    {
        var effect = FxEffect.Load(TestPaths.Require("ray:ray.fx"));
        var technique = Assert.Single(effect.Techniques);
        Assert.Equal("DeferredLighting", technique.Name);
        Assert.Equal(31, technique.Passes.Length);
        Assert.Equal(40, effect.Samplers.Count(sampler => sampler.HasStates));
        Assert.Equal(29, WithSemantic(effect, "RENDERCOLORTARGET"));
        Assert.Equal(9, WithSemantic(effect, "OFFSCREENRENDERTARGET"));
        Assert.Equal(52, WithSemantic(effect, "CONTROLOBJECT"));
        Assert.Empty(effect.Warnings);

        var script = Assert.IsType<string>(technique.Annotations.Find("script"));
        Assert.StartsWith("RenderColorTarget=ScnMap;RenderDepthStencilTarget=DepthBuffer;", script);
        Assert.All(effect.Samplers, sampler => Assert.NotNull(effect.FindParam(sampler.Texture!)));
        Assert.Contains(effect.Dependencies, path => path.EndsWith("ray.conf", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_MainFx()
    {
        var effect = FxEffect.Load(TestPaths.Require(@"ray:Main\main.fx"));
        Assert.Equal(5, effect.Techniques.Length);
        Assert.Equal(2, effect.Techniques.Sum(technique => technique.Passes.Length));
        Assert.Equal(3, effect.Techniques.Count(technique => technique.Passes.Length == 0));
        Assert.All(effect.Techniques, technique => Assert.IsType<string>(technique.Annotations.Find("MMDPass")));
        Assert.Empty(effect.Warnings);
    }

    [Fact]
    public void Parse_SharedWithoutAnnotations()
    {
        using var files = new FxFiles();
        var parameter = Assert.Single(files.Load("shared texture MaterialMap: OFFSCREENRENDERTARGET;").Params);
        Assert.True(parameter.Shared);
        Assert.Equal(("texture", "MaterialMap", "OFFSCREENRENDERTARGET"), (parameter.Type, parameter.Name, parameter.Semantic));
        Assert.Empty(parameter.Annotations);
        Assert.Null(parameter.Default);
    }

    [Fact]
    public void Parse_ParametersAndDefaults()
    {
        using var files = new FxFiles();
        var effect = files.Load("""
            #define COUNT 3
            static const float Two = 2;
            static const float2 Pair = float2(5, 7);
            float Plain = (1 + Two * 3) / 2;
            int Whole = 7 / 2;
            bool Switch = true;
            float4 Filled = 1;
            float3 Vector : diffuse < string Object = "Light"; > = float3(Pair.yx, -.5e1f);
            float List[COUNT] = { 1, 2, Two };
            float2 Open[] = { {1, 2}, {3, 4} };
            float4x4 World : WORLD, View : VIEW;
            float2x3 M = { 1, 2, 3, 4, 5, 6 };
            row_major half3x4 R;
            vector<int, 2> V = int2(0x10, 010);
            struct S { float A; float2 B; } Record = { 1, { 2, 3 } };
            float Unknown = sin(1);
            string Text = "a" "b\\c";
            shared uniform extern const float Many = 4, Second = 5;
            """);
        object? Default(string name) => effect.FindParam(name)!.Default;

        Assert.Equal(3.5f, Default("Plain"));
        Assert.Equal(3, Default("Whole"));
        Assert.Equal(true, Default("Switch"));
        Assert.Equal(new float[] { 1, 1, 1, 1 }, Default("Filled"));
        Assert.Equal(new float[] { 7, 5, -5 }, Default("Vector"));
        Assert.Equal(new float[] { 1, 2, 2 }, Default("List"));
        Assert.Equal(new float[] { 1, 2, 3, 4 }, Default("Open"));
        Assert.Equal(2, effect.FindParam("Open")!.Elements);
        Assert.Equal(new float[] { 1, 2, 3, 4, 5, 6 }, Default("M"));
        Assert.Equal(new[] { 16, 8 }, Default("V"));
        Assert.Equal(new float[] { 1, 2, 3 }, Default("Record"));
        Assert.Null(Default("Unknown"));
        Assert.Equal(@"ab\c", Default("Text"));
        Assert.True(effect.FindParam("Second")!.Shared);
        Assert.Null(effect.FindParam("Two"));
        Assert.Equal("diffuse", effect.FindParam("Vector")!.Semantic);
        Assert.Equal((4, 4, "VIEW"), (effect.FindParam("View")!.Rows, effect.FindParam("View")!.Columns, effect.FindParam("View")!.Semantic));
        Assert.Equal((3, 4), (effect.FindParam("R")!.Rows, effect.FindParam("R")!.Columns));
    }

    [Fact]
    public void Parse_Annotations()
    {
        using var files = new FxFiles();
        var annotations = files.Load("""
            texture T : RENDERCOLORTARGET <
              float2 ViewPortRatio = {1.0, 0.5};
              int Miplevels = (1 + 2) * 2;
              string Format = "A16B16" "G16R16F";
              bool AntiAlias = false;
              float4 ClearColor = float4(0, 0, 0, 1);
              string DefaultEffect = "self = hide;"
                #if MME_MIPMAP == 1
                "*.pmx = x.fx;"
                #endif
                ;
            >;
            """).Params[0].Annotations;
        Assert.Equal(new[] { 1f, 0.5f }, annotations.Find("VIEWPORTRATIO"));
        Assert.Equal(6, annotations.Find("miplevels"));
        Assert.Equal("A16B16G16R16F", annotations.Find("Format"));
        Assert.Equal(false, annotations.Find("AntiAlias"));
        Assert.Equal(new[] { 0f, 0, 0, 1 }, annotations.Find("ClearColor"));
        Assert.Equal("self = hide;*.pmx = x.fx;", annotations.Find("DefaultEffect"));
        Assert.Null(annotations.Find("Other"));
    }

    [Fact]
    public void Parse_Samplers()
    {
        using var files = new FxFiles();
        var effect = files.Load("""
            texture2D T;
            sampler2D A = sampler_state { TEXTURE = <T>; minfilter = LINEAR; MipFilter = 1; AddressU = Clamp; AddressV = MIRROR;
                BorderColor = 0x80FF0000; SRGBTexture = TRUE; MaxAnisotropy = 0; MipMapLodBias = -1.5; };
            sampler B = sampler_state { Texture = (T); BorderColor = float4(1, 0, 0, 0.5); MinFilter = NONE; Unknown = 3; };
            sampler C[2] = { sampler_state { Texture = T; }, sampler_state { MagFilter = POINT; } };
            sampler D : register(s2);
            """);
        Assert.Equal(["A", "B", "C[0]", "C[1]", "D"], effect.Samplers.Select(sampler => sampler.Name));
        Assert.Equal(
            new SamplerStates
            {
                MinFilter = D3D9Filter.Linear, MipFilter = D3D9Filter.Point, AddressU = D3D9Address.Clamp, AddressV = D3D9Address.Mirror,
                BorderColor = 0x80FF0000, SrgbTexture = true, MaxAnisotropy = 0, MipMapLodBias = -1.5f,
            },
            effect.Samplers[0].States);
        Assert.Equal(0x80FF0000, effect.Samplers[1].States.BorderColor);
        Assert.Equal(["T", "T", "T", null, null], effect.Samplers.Select(sampler => sampler.Texture));
        Assert.Equal((2, false), (effect.Samplers[4].Register, effect.Samplers[4].HasStates));
        Assert.Contains("Unknown", Assert.Single(effect.Warnings));
    }

    /// <summary>The effect compiler makes three states of it, in the order in which they are written.</summary>
    [Fact]
    public void Parse_Filter_SetsAllThree()
    {
        using var files = new FxFiles();
        var effect = files.Load("""
            sampler A = sampler_state { Filter = LINEAR; };
            sampler B = sampler_state { MinFilter = POINT; FILTER = ANISOTROPIC; MipFilter = NONE; };
            sampler C = sampler_state { filter = Nonsense; };
            """);
        const SamplerParts all = SamplerParts.MinFilter | SamplerParts.MagFilter | SamplerParts.MipFilter;
        Assert.Equal(new SamplerStates { MinFilter = D3D9Filter.Linear, MagFilter = D3D9Filter.Linear, MipFilter = D3D9Filter.Linear }, effect.Samplers[0].States);
        Assert.Equal(new SamplerStates { MinFilter = D3D9Filter.Anisotropic, MagFilter = D3D9Filter.Anisotropic, MipFilter = D3D9Filter.None }, effect.Samplers[1].States);
        Assert.Equal([all, all, SamplerParts.None], effect.Samplers.Select(sampler => sampler.Said));
        Assert.Contains("Nonsense", Assert.Single(effect.Warnings));
    }

    /// <summary>Other names for samplers, as sdPBR has them. The compiler finds the sampler behind the name.</summary>
    [Theory]
    [InlineData("static sampler X = B;", "tex2D(X, t)", "U")]
    [InlineData("shared static sampler2D X = B;", "tex2D(X, t)", "U")]
    [InlineData("static sampler Y = B; static sampler X = Y;", "tex2D(X, t)", "U")]
    [InlineData("static sampler X[2] = { A, B };", "tex2D(X[1], t)", "U")]
    [InlineData("static sampler X[] = { A, B, };", "tex2D(X[0], t) + tex2D(X[1], t)", "T U")]
    [InlineData("static sampler X[2] = { A, B }; static sampler Y = X[1];", "tex2D(Y, t)", "U")]
    public void OtherName_OfSampler(string declaration, string read, string textures)
    {
        using var files = new FxFiles();
        var pair = files.Compile($$"""
            texture2D T; texture2D U;
            sampler A = sampler_state { texture = <T>; MinFilter = LINEAR; };
            sampler B = sampler_state { texture = <U>; MinFilter = LINEAR; };
            {{declaration}}
            float4 vs(float4 p : POSITION, inout float2 t : TEXCOORD0) : POSITION { return p; }
            float4 ps(float2 t : TEXCOORD0) : COLOR { return {{read}}; }
            technique Q { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }
            """);
        Assert.Equal(textures, string.Join(' ', pair.Textures.Select(slot => slot.Texture).Order()));
        Assert.All(pair.Textures, slot => Assert.Equal(D3D9Filter.Linear, slot.States.MinFilter));
    }

    [Theory]
    [InlineData("static sampler X = Nothing;", "Nothing")]
    [InlineData("static sampler X[2] = { A, X };", "「X」")]
    [InlineData("sampler C[2]; static sampler X = C[2];", "C[2]")]
    [InlineData("static sampler X = A[0];", "A[0]")]
    public void OtherName_OfNoSampler_IsRefused(string declaration, string name)
    {
        using var files = new FxFiles();
        Assert.Contains(name, Assert.Throws<FxException>(() => files.Load("sampler A;\n" + declaration)).Message);
    }

    [Fact]
    public void Parse_RenderStates()
    {
        using var files = new FxFiles();
        var effect = files.Load(Shaders + """
            static float Bias = 0.25;
            float Reference = 5;
            technique {
              pass {
                AlphaBlendEnable = true; SRCBLEND = SrcAlpha; DestBlend = 6; cullmode = NONE; ZFunc = LESSEQUAL;
                DepthBias = Bias * 2; SlopeScaleDepthBias = -Bias; AlphaRef = <Reference>;
                ColorWriteEnable = RED | GREEN; ColorWriteEnable1 = false; ColorWriteEnable2 = 0xF; ColorWriteEnable3 = ALPHA;
                StencilEnable = true; StencilFunc = EQUAL; StencilPass = REPLACE; StencilWriteMask = -1; StencilRef = 1;
                Lighting = false; Frobnicate = 3; CullMode[2] = CW; SrcBlend = Nonsense; ZFunc = 77;
                ZEnable = false; ZEnable = true;
                VertexShader = (compile vs_3_0 VS()); PixelShader = compile ps_3_0 PS();
              }
            }
            """);
        var pass = effect.Techniques[0].Passes[0];
        var start = new RenderStates { BlendOp = D3D9BlendOp.Max, AlphaTestEnable = true, ZEnable = false };
        var expected = start with
        {
            AlphaBlendEnable = true, SrcBlend = D3D9Blend.SrcAlpha, DestBlend = D3D9Blend.InvSrcAlpha, CullMode = D3D9Cull.None,
            ZFunc = D3D9Compare.LessEqual, DepthBias = 0.5f, SlopeScaleDepthBias = -0.25f, AlphaRef = 5, ColorWriteEnable = 3,
            ColorWriteEnable1 = 0, ColorWriteEnable2 = 15, ColorWriteEnable3 = 8, StencilEnable = true, StencilFunc = D3D9Compare.Equal,
            StencilPass = D3D9StencilOp.Replace, StencilWriteMask = 0xFFFFFFFF, StencilRef = 1, ZEnable = true,
        };
        Assert.Equal(expected, pass.RenderStates.Apply(start));
        Assert.Equal(expected with { AlphaRef = 9 }, pass.RenderStates.Apply(start, name => name == "Reference" ? 9 : null));
        Assert.True(pass.RenderStates.IsSet("CullMode"));
        Assert.False(pass.RenderStates.IsSet("AlphaTestEnable"));
        Assert.False(pass.RenderStates.IsSet("BlendOp"));
        Assert.Equal(("VS", "PS"), (pass.VsEntry, pass.PsEntry));
        Assert.Equal(4, effect.Warnings.Length);
        Assert.Contains("Frobnicate", effect.Warnings[0]);
    }

    [Fact]
    public void Parse_CompileArguments()
    {
        using var files = new FxFiles();
        var pass = files.Load("""
            Technique T < string MMDPass = "object"; > { Pass P < string Script = "x"; > {
              VertexShader = compile vs_3_0 VS(-1, float2(Size.x, 0));
              PixelShader = NULL; } }
            technique Empty { }
            """).Techniques[0].Passes[0];
        Assert.Equal(["- 1", "float2 ( Size . x , 0 )"], pass.VsArgs);
        Assert.Null(pass.PsEntry);
        Assert.Equal("x", pass.Annotations.Find("Script"));
    }

    /// <summary>Between the other settings, in the order they are written: the last one counts.</summary>
    [Fact]
    public void StateBlock_StandsForWhatIsInIt()
    {
        using var files = new FxFiles();
        var effect = files.Load("""
            float4 VS(float4 p : POSITION, uniform bool a) : POSITION { return a ? p : 0; }
            float4 PS() : COLOR0 { return 1; }
            stateblock Inner = stateblock_state { ZEnable = false; CullMode = NONE; };
            StateBlock Outer = stateblock_state
            {
              StateBlock = <Inner>;
              CullMode = CW; AlphaBlendEnable = false;
              VertexShader = compile vs_3_0 VS(true);
              PixelShader = compile ps_3_0 PS();
            };
            technique T
            {
              pass A { StateBlock = (Outer); }
              pass B { ZEnable = true; PixelShader = NULL; StateBlock = Outer; AlphaBlendEnable = true; VertexShader = compile vs_3_0 VS(false); }
              pass C { StateBlock = (Inner); PixelShader = compile ps_3_0 PS(); }
              pass D { StateBlock = (Outer); PixelShader = NULL; }
            }
            """);
        Assert.Empty(effect.Warnings);
        Assert.All(effect.Params, param => Assert.StartsWith("FacetStage_", param.Name)); // Those of the vertex shader that C lacks.
        var passes = effect.Techniques[0].Passes;
        string[] expected =
        [
            "VS(true) PS CullMode=2 AlphaBlendEnable=0 ZEnable=0", "VS(false) PS CullMode=2 AlphaBlendEnable=1 ZEnable=0",
            "FacetStage_VS() PS CullMode=1 ZEnable=0", "VS(true)  CullMode=2 AlphaBlendEnable=0 ZEnable=0",
        ];
        string[] states = ["CullMode", "AlphaBlendEnable", "ZEnable"];
        Assert.Equal(expected, passes.Select(pass => $"{pass.VsEntry}({string.Join(',', pass.VsArgs)}) {pass.PsEntry}"
            + string.Concat(states.Select(pass.RenderStates.Find).OfType<RenderStateSetting>().Select(setting => $" {states.First(name => name.Equals(setting.Name, StringComparison.OrdinalIgnoreCase))}={setting.Value}"))));
        Assert.NotEmpty(PassBridge.Compile(effect, passes[0], files.Cache, EffectCompiler.Default, TestContext.Current.CancellationToken).Identity);
    }

    /// <summary>The one further down is not known yet, as for D3DX.</summary>
    [Theory]
    [InlineData("StateBlock = (Missing);")]
    [InlineData("StateBlock = 5;")]
    [InlineData("StateBlock = (Later);")]
    public void StateBlock_Unknown_IsLeftOutWithAWarning(string state)
    {
        using var files = new FxFiles();
        var effect = files.Load($"technique T {{ pass A {{ {state} ZEnable = false; }} }}\nstateblock Later = stateblock_state {{ CullMode = NONE; }};");
        Assert.Contains("StateBlock", Assert.Single(effect.Warnings));
        Assert.Equal("ZENABLE", Assert.Single(effect.Techniques[0].Passes[0].RenderStates.Settings).Name);
    }

    [Theory]
    [InlineData("shift_jis", false)]
    [InlineData("utf-8", false)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", true)]
    public void Encodings_AreRecognised(string name, bool mark)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(name);
        using var files = new FxFiles();

        // In Shift_JIS the second byte of ソ and 表 is a backslash.
        var text = (mark ? "\uFEFF" : "") + "// 表ソ\nfloat A = 1; // ソ\nfloat B = 2;\ntexture T < string ResourceName = \"ソ表\\\\夜.png\"; >;\n#include \"部品\\表.fxsub\"\n";
        files.Write(@"部品\表.fxsub", (mark ? "\uFEFF" : "") + "float C = 3; /* 終わり */", encoding);
        var effect = FxEffect.Load(files.Write("試験ソ.fx", text, encoding));
        Assert.Equal(["A", "B", "T", "C"], effect.Params.Select(parameter => parameter.Name));
        Assert.Equal(@"ソ表\夜.png", effect.Params[2].Annotations.Find("ResourceName"));
        Assert.Equal([Path.Combine(files.Folder, "試験ソ.fx"), Path.Combine(files.Folder, "部品", "表.fxsub")], effect.Dependencies);
        Assert.Equal((effect.Dependencies[1], 1), (effect.Params[3].File, effect.Params[3].Line));
    }

    [Fact]
    public void Includes_AreRelativeToTheIncludingFile()
    {
        using var files = new FxFiles();
        files.Write(@"A\one.fxsub", "#include \"..\\B/TWO.FXSUB\"\n#include <three.fxsub>\nfloat One;\n");
        files.Write(@"B\two.fxsub", "float Two;\n#include \"three.fxsub\"\n");
        files.Write(@"A\three.fxsub", "float ThreeA;\n");
        files.Write(@"B\three.fxsub", "float ThreeB;\n");
        var effect = files.Load("#define FILE\n  #  include \"A/one.fxsub\"\nfloat Zero;\n");
        Assert.Equal(["Two", "ThreeB", "ThreeA", "One", "Zero"], effect.Params.Select(parameter => parameter.Name));
        Assert.Equal((3, 3), (effect.Params[3].Line, effect.Params[4].Line));
        Assert.Equal(5, effect.Dependencies.Length);
    }

    [Fact]
    public void Macros_CanBeGiven()
    {
        using var files = new FxFiles();
        var path = files.Write("m.fx", "#if MME_MIPMAP\nfloat A;\n#endif\n#ifdef EXTRA\nfloat B = EXTRA;\n#endif\n");
        Assert.Equal(["A"], FxEffect.Load(path).Params.Select(parameter => parameter.Name));
        var effect = FxEffect.Load(path, new Dictionary<string, string> { ["MME_MIPMAP"] = "0", ["EXTRA"] = "4" });
        Assert.Equal(4f, Assert.Single(effect.Params).Default);
    }

    private static FxException Fails(Action action) => Assert.Throws<FxException>(action);

    [Fact]
    public void Error_PointsToOriginalLine()
    {
        using var files = new FxFiles();
        var part = files.Write("部品.fxsub", "float A;\nfloat4 Broken() {\n  return Missing;\n}\n");
        const string pass = "technique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }\n";

        // Found by the shader compiler.
        var error = Fails(() => files.Compile("#include \"部品.fxsub\"\nfloat4 VS(float4 p : POSITION) : POSITION { return p; }\nfloat4 PS() : COLOR { return Broken(); }\n" + pass));
        Assert.Equal((part, 3), (error.File, error.Line));
        Assert.Contains("Missing", error.Reason);
        Assert.Contains("部品.fxsub", error.Message);

        // Found by the parser.
        part = files.Write("部品.fxsub", "float A;\n\nfloat = 3;\n");
        error = Fails(() => files.Load("#include \"部品.fxsub\"\n"));
        Assert.Equal((part, 3), (error.File, error.Line));

        // Found by the preprocessor.
        part = files.Write("部品.fxsub", "float A;\n\n#error stop\n");
        error = Fails(() => files.Load("#include \"部品.fxsub\"\n"));
        Assert.Equal((part, 3), (error.File, error.Line));

        // In the main file behind an include and a multi-line macro.
        files.Write("部品.fxsub", "float A;\n\n\n\n");
        error = Fails(() => files.Load("#include \"部品.fxsub\"\n#define F(a, b) a = b\nfloat F(X,\n 1);\n\nfloat = 3;\n"));
        Assert.Equal((Path.Combine(files.Folder, "test.fx"), 6), (error.File, error.Line));

        // About the pass itself.
        error = Fails(() => files.Compile("float4 PS() : COLOR { return 1; }\n\ntechnique T {\n pass P {\n VertexShader = compile vs_3_0 Nowhere();\n PixelShader = compile ps_3_0 PS(); } }"));
        Assert.Equal(5, error.Line);
        Assert.Contains("Nowhere", error.Reason);
    }

    [Fact]
    public void Broken_MissingFiles()
    {
        using var files = new FxFiles();
        var error = Fails(() => files.Load("float A;\n\n#include \"無い.fxsub\"\n"));
        Assert.Equal((Path.Combine(files.Folder, "test.fx"), 3), (error.File, error.Line));
        Assert.Contains("無い.fxsub", error.Reason);
        Assert.Contains("ありません", error.Reason);
        Fails(() => FxEffect.Load(Path.Combine(files.Folder, "無い.fx")));
        Fails(() => FxEffect.Load(files.Write("x.fx", "\u0001\u0009\0\0\0")));
    }

    [Fact]
    public void Broken_RecursiveInclude()
    {
        using var files = new FxFiles();
        files.Write("b.fxsub", "#include \"test.fx\"\n");
        Assert.Contains("深すぎる", Fails(() => files.Load("float A;\n#include \"b.fxsub\"\n")).Reason);

        // Each file includes the next one twice: 2^40 in the end.
        for (var i = 0; i < 40; i++)
        {
            files.Write($"n{i}.fxsub", $"#include \"n{i + 1}.fxsub\"\n#include \"n{i + 1}.fxsub\"\n");
        }

        files.Write("n40.fxsub", "float A;\n");
        Assert.Contains("多すぎ", Fails(() => files.Load("#include \"n0.fxsub\"\n")).Reason);
    }

    public static TheoryData<string> BrokenSources => new(
        "float A <",
        "string A = \"open;\n",
        "string A = \"open",
        "/* open",
        "technique T { pass P { CullMode = NONE; }",
        "technique T { pass P { CullMode = NONE } }",
        "technique T { pass P { CullMode; } }",
        "technique T { CullMode = NONE; }",
        "float A = 1; }",
        "float A[2 = 1;",
        "float A = (1]);",
        "float4 F( { }",
        "struct S { float A }",
        "struct",
        "float",
        "float A : ",
        "texture T < string X = \"a\"",
        "texture T < string X; >;",
        "texture T < string X = Nothing; >;",
        "texture T < int X = 99999999999999999999; >;",
        "texture T < float X = 1e999; >;",
        "texture T < int X = 0xFFFFFFFFFFFFFFFFFFFF; >;",
        "technique T { pass P { AlphaRef = 99999999999999; } }",
        "float A[99999999999999999999];",
        "float A[Unknown];",
        "sampler S[1000000];",
        "sampler S = sampler_state { Texture = <1>; };",
        "cbuffer B { float A; };",
        "$ % ^",
        "日本語",
        "#line 5 \"facetstage_f-1\"\nfloat A =",
        "#line 5 \"facetstage_f99\"\nfloat A =",
        "#if 1\nfloat A;\n",
        "float A = 0x;;; technique { pass { VertexShader = compile; ");

    [Theory]
    [MemberData(nameof(BrokenSources))]
    public void Broken_IsAnFxException(string text)
    {
        using var files = new FxFiles();
        Assert.NotEmpty(Fails(() => files.Load(text)).Reason);
    }

    [Theory]
    [InlineData("float A = ", "(", "1", ")", ";")]
    [InlineData("float4 F() ", "{", "", "}", "")]
    [InlineData("#if ", "(", "1", ")", "\n#endif\n")]
    [InlineData("#define F(x) x\nfloat A = ", "F(", "1", ")", ";")]
    [InlineData("#define O ((((((((((\n#define C ))))))))))\nfloat A = ", "O ", "1", "C ", ";")]
    public void Broken_DeepNesting(string before, string open, string middle, string close, string after)
    {
        using var files = new FxFiles();
        string Nested(int depth) => before + string.Concat(Enumerable.Repeat(open, depth)) + middle + string.Concat(Enumerable.Repeat(close, depth)) + after;
        files.Load(Nested(15));
        Assert.Contains("深すぎ", Fails(() => files.Load(Nested(open == "O " ? 900 : 100_000))).Reason);
    }

    [Theory]
    [InlineData("float Ref[2] = { 1, 2 };")]
    [InlineData("float Ref = \"text\";")]
    [InlineData("float2 Ref = 1;")]
    public void State_FromAParameterThatIsNotANumber_IsIgnored(string parameter)
    {
        using var files = new FxFiles();
        var effect = files.Load(parameter + " technique T { pass P { AlphaRef = <Ref>; ZEnable = TRUE; } }");
        Assert.False(effect.Techniques[0].Passes[0].RenderStates.IsSet("ALPHAREF"));
        Assert.Contains("ALPHAREF", Assert.Single(effect.Warnings));
    }

    /// <summary>The compiler of Microsoft would take gigabytes for these, which ends the whole program.</summary>
    [Theory]
    [InlineData("struct S { float4 a[2000]; }; S s[2000];")]
    [InlineData("typedef float4 T[2000]; struct S { T a; }; S s[2000];")]
    [InlineData("struct S { float4 a[2000]; }; typedef S T[2000]; T s;")]
    [InlineData("struct S { float4 a[200]; }; struct U { S b[100]; }; U s[200];")]
    [InlineData("struct S { float4x4 a[2000]; float b; }; static S s[2000];")]
    [InlineData("struct S { float4 a[2000]; } s[2000];")]
    public void GlobalStructs_ThatAreTooLarge(string text)
    {
        using var files = new FxFiles();
        Assert.Matches("1行目.*「s」までの合計で大きすぎます", Assert.Throws<FxException>(() => files.Load(text)).Message);
        files.Load(text.Replace("2000", "20").Replace("200]", "2]"));
    }

    /// <summary>What the reader cannot compute could be of any size.</summary>
    [Theory]
    [InlineData("struct S { float4 a[max(2000, 1)]; }; S s[2000];")]
    [InlineData("struct S { float4 a[max(2000, 1)]; }; struct U { S b; }; static U s;")]
    [InlineData("struct S { float4 a; }; S s[max(2000, 1)];")]
    [InlineData("struct S { float4 a[2000000]; }; S s[2];")]
    [InlineData("typedef float4 T[max(2000, 1)]; struct S { T a; }; S s;")]
    public void GlobalStructs_OfUnknownSize(string text)
    {
        using var files = new FxFiles();
        Assert.Matches("1行目.*「s」の大きさ", Assert.Throws<FxException>(() => files.Load(text)).Message);
    }

    [Fact]
    public void GlobalStructs_ThatAreTooLargeTogether()
    {
        using var files = new FxFiles();
        var text = "struct S { float4 a[256]; }; " + string.Concat(Enumerable.Range(0, 30).Select(i => $"{(i % 2 == 0 ? "" : "static ")}S s{i}[64];\n"));
        Assert.Matches("5行目.*「s4」まで.*大きすぎます", Assert.Throws<FxException>(() => files.Load(text)).Message);

        // Neither a list of values without a size nor a type nobody uses is refused.
        files.Load("struct S { float2 a; }; static S s[] = { { 1, 2 }, { 3, 4 } }; struct U { float4 a[max(2000, 1)]; }; " + text.Replace("[64]", "[2]"));
    }

    [Fact]
    public void Names_IgnoreCaseWhenThatIsClear()
    {
        using var files = new FxFiles();
        var effect = files.Load("""
            texture ColorMap; texture Twin; texture TWIN;
            sampler A = sampler_state { texture = <ColorMap>; };
            sampler B = sampler_state { texture = <colormap>; };
            sampler C = sampler_state { texture = <twin>; };
            sampler D = sampler_state { texture = <Nothing>; };
            """);
        Assert.Equal(["ColorMap", "ColorMap", "twin", "Nothing"], effect.Samplers.Select(sampler => sampler.Texture));
        Assert.Collection(
            effect.Warnings,
            warning => Assert.Matches("3行目.*colormap.*ColorMap", warning),
            warning => Assert.Matches("4行目.*twin", warning),
            warning => Assert.Matches("5行目.*Nothing", warning));

        var said = new List<string>();
        Assert.Equal("Twin", effect.FindParam("Twin", said.Add)!.Name);
        Assert.Equal("TWIN", effect.FindParam("TWIN", said.Add)!.Name);
        Assert.Null(effect.FindParam("Nothing", said.Add));
        Assert.Empty(said);
        Assert.Equal("ColorMap", effect.FindParam("COLORMAP", said.Add)!.Name);
        Assert.Contains("ColorMap", Assert.Single(said));
        Assert.Null(effect.FindParam("twin", said.Add));
        Assert.Equal(2, said.Count);
    }

    [Fact]
    public void Broken_DeepStructs()
    {
        using var files = new FxFiles();
        static string Structs(int depth) => "struct S0 { float4 a : POSITION; };\n"
            + string.Concat(Enumerable.Range(1, depth).Select(i => $"struct S{i} {{ S{i - 1} a; }};\n"))
            + $"S{depth} VS(S{depth} s) {{ return s; }}\nfloat4 PS() : COLOR {{ return 1; }}\ntechnique T {{ pass P {{ VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); }} }}";
        Assert.NotEmpty(files.Compile(Structs(60)).Vs);
        Assert.Contains("深すぎ", Fails(() => files.Compile(Structs(20_000))).Reason);

        // Also where no shader takes it as an argument.
        var global = Structs(200) + "\nS200 Global;";
        Assert.Contains("構造体の入れ子", Fails(() => files.Load(global)).Reason);

        var array = "float4 VS(float4 p" + string.Concat(Enumerable.Repeat("[1]", 10_000)) + " : POSITION) : POSITION { return 0; }\nfloat4 PS() : COLOR { return 1; }\ntechnique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }";
        Assert.NotEmpty(files.Compile(array).Vs);
    }

    /// <summary>
    /// Repeated pieces that the compiler handles by calling itself; most have no limit there. The older compiler
    /// has a small one for some, and so has the D3DX of MME, which refuses the same files.
    /// </summary>
    [Theory]
    [InlineData("return 1", " + k", ";", 16_000, false)]
    [InlineData("return (k", ", k", ");", 16_000, false)]
    [InlineData("return k", ".x", ";", 16_000, false)]
    [InlineData("return ", "- ", "k;", 9_000, true)]
    [InlineData("return ", "k ? k : ", "k;", 2_400, true)]
    [InlineData("", "if (k) ", "return 1; return 2;", 2_400, true)]
    [InlineData("if (k) return 1;", "else if (k) return 1;", " return 2;", 1_600, true)]
    public void LongStatements_CompileUpToTheLimit(string before, string piece, string after, int count, bool tooLongForOlder)
    {
        using var files = new FxFiles();
        string Text(int count) => "float k;\nfloat4 PS() : COLOR { " + before + string.Concat(Enumerable.Repeat(piece, count)) + after + " }\n"
            + "float4 VS(float4 p : POSITION) : POSITION { return p; }\ntechnique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }";
        Assert.NotEmpty(files.Compile(Text(count), EffectCompiler.Find("d3dcompiler_47.dll")!).Ps);
        if (EffectCompiler.Find("D3DCompiler_43.dll") is { } older)
        {
            if (tooLongForOlder)
            {
                Assert.Contains("memory exhausted", Fails(() => files.Compile(Text(count), older)).Reason);
            }
            else
            {
                Assert.NotEmpty(files.Compile(Text(count), older).Ps);
            }
        }

        // Too long for the reader, or for the compiler, which has a limit of its own for some.
        Assert.NotEmpty(Fails(() => files.Compile(Text(20_000))).Reason);
    }

    /// <summary>Each doubles with every level; the last ones are a little too big, none is dangerous.</summary>
    [Theory]
    [InlineData("#define A0 x\n", "#define A{1} A{0} A{0}\n", "A{0}")]
    [InlineData("#define A0(v) v\n", "#define A{1}(v) A{0}(v) A{0}(v)\n", "A{0}(x)")]
    [InlineData("#define A0(v) v v\n", "#define A{1}(v) A{0}(A{0}(v))\n", "A{0}(x)")]
    [InlineData("#define A0(v) v\n", "#define A{1}(v) A{0}(A{0}(v))\n", "A{0}(x)")]
    public void Broken_MultiplyingMacros(string first, string next, string use)
    {
        using var files = new FxFiles();
        string Text(int levels) => first + string.Concat(Enumerable.Range(1, levels).Select(i => string.Format(next, i - 1, i))) + "float4 A;\n#if 0\n" + string.Format(use, levels) + "\n#endif\n";
        files.Load(Text(3));

        // Behind "#if 0", where only the estimate looks: a missing check cannot hurt.
        Assert.Matches("マクロ|入れ子", Fails(() => files.Load(Text(24))).Reason);
    }

    [Fact]
    public void Broken_MacrosThatMultiplyTheirArguments()
    {
        using var files = new FxFiles();
        static string Nested(string open, string close, int count) => string.Concat(Enumerable.Repeat(open, count)) + "x" + string.Concat(Enumerable.Repeat(close, count));
        const string start = "#define F(v) v v\n#define O F(\n#define C )\n#define Alias F\n#if 0\n";
        foreach (var (open, close) in new[] { ("F(", ")"), ("O ", "C "), ("Alias (", ")") })
        {
            files.Load(start + Nested(open, close, 10) + "\n#endif\n");
            Assert.Contains("マクロ", Fails(() => files.Load(start + Nested(open, close, 24) + "\n#endif\n")).Reason);
        }

        // Spread over files, and in a file that is read before the macro exists but expands later ones.
        files.Write("macros.fxsub", "#define G(v) v v v v\n");
        Assert.Contains("マクロ", Fails(() => files.Load("#include \"macros.fxsub\"\n#if 0\n" + Nested("G(", ")", 13) + "\n#endif\n")).Reason);
    }

    /// <summary>The compiler never comes to an end with these; behind "#if 0" it does not see them.</summary>
    [Theory]
    [InlineData("#define A(p) p (p p)\n", "A(A)")]
    [InlineData("#define A(p) p (p p)\n#define B(p) A(p)\n", "B(B)")]
    [InlineData("#define A(p) p (p p)\n#define Id(p) p\n", "Id(A) (A)")]
    [InlineData("#define A(p) p (p p)\n#define Other A\n", "A(Other)")]
    public void Broken_MacrosThatCallEachOtherThroughParameters(string macros, string use)
    {
        using var files = new FxFiles();
        Assert.Contains("引数には使えません", Fails(() => files.Load($"{macros}#if 0\n{use}\n#endif\n")).Reason);
    }

    /// <summary>
    /// Each file has macros of its own, and the later ones use all earlier. It once took 18 seconds, because each file read
    /// made all others be gone through again. The work is counted, because the time depends on what else the PC does.
    /// </summary>
    [Fact]
    public void ManyFilesWithMacros_AreReadQuickly()
    {
        const int count = 1000;
        using var files = new FxFiles();
        var body = string.Concat(Enumerable.Range(0, 40).Select(i => $"static float F{{0}}_{i} = M{{0}}(1) + M0(2);\n"));
        var texts = Enumerable.Range(0, count).Select(i => $"#define M{i}(v) (v{(i == 0 ? "" : " + M0(v)")})\n#if 0\n{string.Format(body, i)}#endif\n").ToArray();
        for (var i = 0; i < count; i++)
        {
            files.Write($"{i}.fxsub", texts[i]);
        }

        files.Load(Main(count));
        var (half, whole) = (Steps(count / 2), Steps(count));
        TestContext.Current.TestOutputHelper!.WriteLine($"{half} and {whole} steps");
        Assert.InRange(whole, half, half * 2.5);

        static string Main(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"#include \"{i}.fxsub\"\n")) + "float A;\n";

        long Steps(int count)
        {
            var estimate = new MacroEstimate();
            estimate.Read("main.fx", Main(count));
            estimate.Open(0);
            for (var i = 0; i < count; i++)
            {
                estimate.Read($"{i}.fxsub", texts[i]);
                estimate.Open(i + 1);
                estimate.Close();
            }

            return estimate.Steps;
        }
    }

    [Fact]
    public void Broken_FilesThatBecomeTooMuchTogether()
    {
        using var files = new FxFiles();
        files.Write("part.fxsub", "#if 0\nUSE\n#endif\n");
        string Text(string size, int count) => $"#include \"part.fxsub\"\n#define USE {size}\n" + string.Concat(Enumerable.Repeat("#include \"part.fxsub\"\n", count));
        var large = string.Concat(Enumerable.Repeat("x ", 500_000));
        files.Load(Text(large, 2));
        Assert.Contains("マクロ", Fails(() => files.Load(Text(large, 10))).Reason);
    }

    [Fact]
    public void Macros_CanBeGivenToOthers()
    {
        using var files = new FxFiles();
        const string list = "#define LIST(X) X(A) X(B) X(C)\n#define DECLARE(name) float name;\n";
        Assert.Equal(["A", "B", "C"], files.Load(list + "LIST(DECLARE)").Params.Select(parameter => parameter.Name));
        var large = string.Concat(Enumerable.Repeat(" name", 1_500_000));
        Assert.Contains("マクロ", Fails(() => files.Load($"{list}#define LARGE(name) {large}\n#if 0\nLIST(LARGE)\n#endif\n")).Reason);
    }

    [Fact]
    public void Macros_ThatOnlyLookDangerousAreRead()
    {
        using var files = new FxFiles();
        var branches = string.Concat(Enumerable.Range(0, 200).Select(i => $"static float V{i} = \n#if {i % 2}\n F({i}\n#else\n F({i} + 0\n#endif\n, 1);\n"));
        var effect = files.Load("#define F(a, b) (a + a + b)\n#define Self Self\n#define Ping Pong\n#define Pong Ping\n" + branches + "float Self, Ping;\nfloat Last = F(F(F(1, 1), 1), 1);");
        Assert.Equal(["Self", "Ping", "Last"], effect.Params.Select(parameter => parameter.Name));
        Assert.Equal(15f, effect.FindParam("Last")!.Default);
    }

    [Fact]
    public void NestingJustBelowTheLimitIsRead()
    {
        // On a thread as small as those of the thread pool, and through the shader compiler as well.
        using var files = new FxFiles();
        string Nested(string open, string middle, string close, int depth) => string.Concat(Enumerable.Repeat(open, depth)) + middle + string.Concat(Enumerable.Repeat(close, depth));
        var text = "#define F(x) x\n#if " + Nested("(", "1", ")", 1000) + "\n#endif\nfloat A = " + Nested("F(", "2", ")", 1000) + ";\nfloat B = " + Nested("(", "3", ")", 256) + ";\n"
            + "float4 VS(float4 p : POSITION) : POSITION { return p; }\nfloat4 PS() : COLOR " + Nested("{", "return 1;", "}", 256)
            + "\ntechnique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }";
        var effect = files.Load(text);
        Assert.Equal((2f, 3f), (effect.FindParam("A")!.Default, effect.FindParam("B")!.Default));

        // The older compiler has a smaller limit of its own.
        Assert.NotEmpty(PassBridge.Compile(effect, effect.Techniques[0].Passes[0], files.Cache, EffectCompiler.Find("d3dcompiler_47.dll")!, TestContext.Current.CancellationToken).Ps);
        if (EffectCompiler.Find("D3DCompiler_43.dll") is { } older)
        {
            Assert.Contains("memory exhausted", Fails(() => PassBridge.Compile(effect, effect.Techniques[0].Passes[0], files.Cache, older)).Reason);
        }
    }

    [Fact]
    public void Broken_RandomDamage_GivesOnlyFxExceptions()
    {
        const string text = """
            #define MACRO(a, b) a * b
            #if MME_MIPMAP
            static const float Scale = MACRO(2, 3);
            #endif
            float4x4 World : WORLD; // 行列
            float3 Light[2] : DIRECTION < string Object = "Light"; int N = 2; > = { 1, 2, 3, 4, 5, 6 };
            shared texture2D Map : RENDERCOLORTARGET < float2 ViewPortRatio = {1.0, 0.5}; string Format = "A8" "R8G8B8"; >;
            sampler Samp[2] = { sampler_state { texture = <Map>; MinFilter = LINEAR; }, sampler_state { texture = (Map); } };
            struct V { float4 p : POSITION; float2 t[2] : TEXCOORD0; float3x3 m : NORMAL; };
            V VS(float4 p : POSITION, float2 t : TEXCOORD0, uniform bool flag) { V v = (V)0; v.p = mul(p, World); v.t[1] = flag ? t : 0; return v; }
            float4 PS(V v, float f : VFACE, uniform sampler s, uniform float k = 2) : COLOR { return tex2D(s, v.t[1]) * k * Scale + Light[1].xyzz + f; }
            technique Main < string Script = "Pass=P;"; > { pass P { ZEnable = FALSE; AlphaRef = 1 + 2; SrcBlend = ONE;
              VertexShader = compile vs_3_0 VS(true); PixelShader = compile ps_3_0 PS(Samp[1]); } }
            #line 5 "facetstage_f-1"
            float Refs[2] = { 1, 2 }; float Ref = 3; string Word = "w";
            technique Empty { pass Q { VertexShader = compile vs_3_0 VS(1 == 2); PixelShader = compile ps_3_0 PS(Samp[0]); AlphaRef = <Refs>; StencilRef = <Ref>; ZFunc = (Word); } }
            """;
        using var files = new FxFiles();
        Assert.NotEmpty(files.Compile(text).Ps);

        const string symbols = "{}()[]<>;:,=\"#/*.\\0";
        var random = new Random(6);
        var failed = 0;
        for (var i = 0; i < 1000; i++)
        {
            var start = random.Next(text.Length);
            var length = random.Next(1, 12);
            var damaged = random.Next(4) switch
            {
                0 => text[..start],
                1 => text.Remove(start, Math.Min(length, text.Length - start)),
                2 => text.Insert(start, text.Substring(random.Next(text.Length - length), length)),
                _ => text.Insert(start, symbols[random.Next(symbols.Length)].ToString()),
            };
            try
            {
                var effect = files.Load(damaged);
                foreach (var pass in effect.Techniques.SelectMany(technique => technique.Passes))
                {
                    PassBridge.Compile(effect, pass, files.Cache);
                }
            }
            catch (FxException)
            {
                failed++;
            }
        }

        Assert.InRange(failed, 300, 950);
    }

    [Fact]
    public void Broken_LongChainsAreRead()
    {
        using var files = new FxFiles();
        Assert.Equal(15_001f, files.Load("float A = 1" + string.Concat(Enumerable.Repeat(" + 1", 15_000)) + ";").Params[0].Default);
        Assert.Equal(1f, files.Load("float A = " + string.Concat(Enumerable.Repeat("- ", 30_000)) + "1;").Params[0].Default);
        Assert.Contains("長すぎ", Fails(() => files.Load("float A = 1" + string.Concat(Enumerable.Repeat(" + 1", 20_000)) + ";")).Reason);

        // Doubles with every line; must neither fill the memory nor take forever.
        var doubling = "static float A0[1] = {1};\n" + string.Concat(Enumerable.Range(1, 60).Select(i => $"static float A{i}[2] = {{A{i - 1}, A{i - 1}}};\n"));
        files.Load(doubling);

        // Structs that double without holding anything.
        var structs = "struct S0 { };\n" + string.Concat(Enumerable.Range(1, 60).Select(i => $"struct S{i} {{ S{i - 1} a; S{i - 1} b; }};\n"));
        Fails(() => files.Compile(structs + "float4 VS(S60 s) : POSITION { return 0; }\nfloat4 PS() : COLOR { return 1; }\ntechnique T { pass P { VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS(); } }"));
    }
}
