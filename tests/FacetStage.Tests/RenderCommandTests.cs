using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>The command "FacetStage.Viewer render", run as a program of its own, as the user does.</summary>
[Collection(GpuCollection.Name)]
public sealed class RenderCommandTests : IDisposable
{
    private const int Done = 0;
    private const int CannotRender = 1;
    private const int WrongArguments = 2;

    private readonly TempFolder _folder = new();
    private readonly string _scene;

    public RenderCommandTests()
    {
        // A triangle that fills the picture: a PMX would need a builder for materials, an accessory is only text.
        _folder.Write("板.x", Encoding.ASCII.GetBytes("""
            xof 0303txt 0032
            Mesh {
              3;
              -100;-100;0;, 0;200;0;, 100;-100;0;;
              1;
              3;0,1,2;;
              MeshMaterialList {
                1; 1; 0;;
                Material { 0;0;0;1;; 0;0;0;0;; 1;0;0;; }
              }
            }
            """));
        _scene = _folder.Write("場面.json", Encoding.UTF8.GetBytes("""
            {
              "width": 24, "height": 16, "selfShadow": 1, "background": [0, 0, 255],
              "camera": { "target": [0, 0, 0], "distance": 45, "rotation": [0, 0, 0], "fov": 30 },
              "light": { "direction": [-0.5, -1, 0.5], "color": [0.602, 0.602, 0.602] },
              "objects": [ { "file": "板.x" } ]
            }
            """));
    }

    public void Dispose() => _folder.Dispose();

    private string Out(string name) => Path.Combine(_folder.Path, name);

    private static (int Code, string Text) Run(params string[] args) => ViewerProgram.Run(args);

    [Fact]
    public void Render_WritesPicture()
    {
        var (code, text) = Run("render", _scene, "--out", Out("絵.png"));

        Assert.True(code == Done, text);
        Assert.Contains("絵.png", text);
        Assert.DoesNotContain("警告", text);
        var image = ImageLoader.Load(Out("絵.png"));
        Assert.Equal((24, 16), (image.Width, image.Height));
        Assert.Equal<byte>([255, 0, 0, 255], image.Rgba[..4]);
    }

    [Fact]
    public void Render_WritesLogAndTargets()
    {
        // The folder of the targets is made if it is not there.
        var (code, text) = Run("render", _scene, "--dump-rt", Out("描画先"), "--log", Out("記録.json"), "--frames", "2", "--out", Out("絵.png"));

        Assert.True(code == Done, text);
        var log = JsonNode.Parse(File.ReadAllText(Out("記録.json")))!;

        // One frame, the last one: two clears, and the triangle as itself. As an accessory it has no shadows.
        Assert.Equal(["Clear", "Clear", "Draw"], log["events"]!.AsArray().Select(entry => entry!["kind"]!.GetValue<string>()));
        var dumps = log["dumps"]!.AsArray();
        Assert.Equal([("rt_0.bin", 1, 114), ("rt_1.bin", 3, 21)], dumps.Select(dump =>
            (dump!["file"]!.GetValue<string>(), dump["beforeEvent"]!.GetValue<int>(), dump["target"]!["format"]!.GetValue<int>())));
        Assert.Equal(2, Directory.GetFiles(Out("描画先")).Length);

        // The form of tools/recorder: "MRT1", format, width, height, bytes of a row.
        var screen = File.ReadAllBytes(Path.Combine(Out("描画先"), "rt_1.bin"));
        Assert.Equal("MRT1", Encoding.ASCII.GetString(screen, 0, 4));
        Assert.Equal([21, 24, 16, 96], Enumerable.Range(1, 4).Select(i => BinaryPrimitives.ReadInt32LittleEndian(screen.AsSpan(i * 4))));
        Assert.Equal(20 + (96 * 16), screen.Length);
        Assert.Equal<byte>([0, 0, 255, 255], screen[20..24]);
    }

    [Fact]
    public void Targets_WithoutLog_AndAFolderThatExists()
    {
        Directory.CreateDirectory(Out("t"));
        Assert.Equal(Done, Run("render", _scene, "--out", Out("a.png"), "--dump-rt", Out("t")).Code);
        Assert.True(File.Exists(Path.Combine(Out("t"), "rt_1.bin")));
    }

    [Fact]
    public void Warnings_AreShownOnce()
    {
        var scene = _folder.Write("警告.json", Encoding.UTF8.GetBytes(File.ReadAllText(_scene).Replace("\"file\": \"板.x\"", "\"file\": \"板.x\", \"morphs\": { \"無い\": 1 }")));
        var (code, text) = Run("render", scene, "--out", Out("a.png"));
        Assert.Equal(Done, code);
        Assert.Equal(1, text.Split("警告").Length - 1);
        Assert.Contains("無い", text);
    }

    /// <summary>A "16K" sky for an effect: the program goes on without it.</summary>
    [Fact]
    public void PictureOfTwoGigabytes_IsAWarning()
    {
        _folder.Write("空.hdr", TestImageFiles.HdrOfOneColour(16384, 8192));
        _folder.Write("空.fx", Encoding.UTF8.GetBytes($"texture N < string ResourceName = \"空.hdr\"; >; sampler S = sampler_state {{ texture = <N>; }};\n{FxScene.Vs}float4 ps() : COLOR0 {{ return float4(tex2D(S, 0.5).r, 1, 0, 1); }}\ntechnique T {{ pass P {{ {FxScene.Pass("ps()")} }} }}"));
        var scene = _folder.Write("場面2.json", Encoding.UTF8.GetBytes(File.ReadAllText(_scene).Replace("\"file\": \"板.x\"", "\"file\": \"板.x\", \"effects\": { \"main\": \"空.fx\" }")));
        var (code, text) = Run("render", scene, "--out", Out("a.png"));
        Assert.True(code == Done, text);
        Assert.Contains("空.hdr", text);
        Assert.Contains("16384x8192", text);
        Assert.Equal<byte>([0, 255, 0, 255], ImageLoader.Load(Out("a.png")).Rgba[..4]);
    }

    /// <summary>
    /// The memory ends while the file is read, or later while the model is made ready. With the last amount all goes well, so
    /// the others are not simply too little for any scene.
    /// </summary>
    [Theory]
    [InlineData("render", 32, CannotRender)]
    [InlineData("render", 64, CannotRender)]
    [InlineData("render", 1024, Done)]
    [InlineData("show", 32, CannotRender)]
    [InlineData("show", 64, CannotRender)]
    public void ModelThatDoesNotFitIntoMemory_IsSaid(string command, int megabytes, int expected)
    {
        const int count = 300_000;
        var points = string.Join(",", Enumerable.Range(0, count).Select(i => $"{i % 7};{i % 5};0;"));
        var faces = string.Join(",", Enumerable.Range(0, count / 3).Select(i => $"3;{i * 3},{(i * 3) + 1},{(i * 3) + 2};"));
        _folder.Write("大きい.x", Encoding.ASCII.GetBytes($"xof 0303txt 0032\nMesh {{ {count}; {points}; {count / 3}; {faces}; }}"));
        var scene = _folder.Write("場面2.json", Encoding.UTF8.GetBytes(File.ReadAllText(_scene).Replace("板.x", "大きい.x")));

        var (code, text) = ViewerProgram.Run((long)megabytes << 20, command == "render" ? ["render", scene, "--out", Out("a.png")] : ["show", scene, "--measure", "1"]);
        Assert.True(code == expected, text);
        if (expected != Done)
        {
            Assert.Contains("大きい.x", text);
            Assert.Contains("メモリー", text);
            Assert.DoesNotContain("   at ", text);
        }
    }

    public static TheoryData<string[]> Wrong => new()
    {
        Array.Empty<string>(),
        new[] { "show" },
        new[] { "render" },
        new[] { "render", "a.json" },
        new[] { "render", "--out", "a.png" },
        new[] { "render", "a.json", "--out" },
        new[] { "render", "a.json", "b.json", "--out", "a.png" },
        new[] { "render", "a.json", "--out", "a.png", "--unknown", "1" },
        new[] { "render", "a.json", "--out", "a.png", "--log" },
        new[] { "render", "a.json", "--out", "a.png", "--frames", "0" },
        new[] { "render", "a.json", "--out", "a.png", "--frames", "-1" },
        new[] { "render", "a.json", "--out", "a.png", "--frames", "x" },
        new[] { "render", "a.json", "--out", "a.png", "--out", "b.png" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void WrongArguments_ShowUsage(string[] args)
    {
        var (code, text) = Run(args);
        Assert.Equal(WrongArguments, code);
        Assert.Contains("使い方", text);
    }

    [Fact]
    public void MissingScene_IsSaid()
    {
        var (code, text) = Run("render", Out("無い場面.json"), "--out", Out("a.png"));
        Assert.Equal(CannotRender, code);
        Assert.Contains("無い場面.json", text);
        Assert.DoesNotContain("   at ", text);
        Assert.False(File.Exists(Out("a.png")));
    }

    [Theory]
    [InlineData("{", "壊れた場面.json")]
    [InlineData("missing model", "無いモデル.pmx")]
    public void UnusableScene_IsSaid(string content, string expected)
    {
        var text = content == "{" ? content : File.ReadAllText(_scene).Replace("板.x", "無いモデル.pmx");
        var scene = _folder.Write("壊れた場面.json", Encoding.UTF8.GetBytes(text));
        var (code, message) = Run("render", scene, "--out", Out("a.png"));
        Assert.Equal(CannotRender, code);
        Assert.Contains(expected, message);
        Assert.DoesNotContain("   at ", message);
    }

    /// <summary>A file that the scene reads is not written over, however its name is written, and nothing else is written either.</summary>
    [Theory]
    [InlineData("--out", "場面2.json")]
    [InlineData("--log", "場面2.json")]
    [InlineData("--out", "MODEL.X")]
    [InlineData("--log", "model.x")]
    [InlineData("--out", "絵/texture.png")]
    [InlineData("--out", "効果/main.fx")]
    [InlineData("--log", "効果/part.fxsub")]
    [InlineData("--out", "効果/noise.png")]
    public void OutputThatTheSceneUses_IsRefused(string option, string name)
    {
        _folder.Write("model.x", Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(File.ReadAllBytes(Out("板.x"))).Replace("1;0;0;; }", "1;0;0;; TextureFilename { \"texture.png\"; } }")));
        Directory.CreateDirectory(Out("絵"));
        File.Move(Out("model.x"), Out("絵/model.x"));
        PngWriter.Save(Out("絵/texture.png"), TestImages.Solid(1, 1, 255, 255, 255));
        _folder.Write("効果/noise.png", File.ReadAllBytes(Out("絵/texture.png")));
        _folder.Write("効果/part.fxsub", Encoding.ASCII.GetBytes("texture N < string ResourceName = \"noise.png\"; >; sampler S = sampler_state { texture = <N>; };\n"));
        _folder.Write("効果/main.fx", Encoding.ASCII.GetBytes($"#include \"part.fxsub\"\n{FxScene.Vs}float4 ps() : COLOR0 {{ return tex2D(S, 0.5); }}\ntechnique T {{ pass P {{ {FxScene.Pass("ps()")} }} }}"));
        var scene = _folder.Write("場面2.json", Encoding.UTF8.GetBytes(File.ReadAllText(_scene).Replace("\"file\": \"板.x\"", "\"file\": \"絵/model.x\", \"effects\": { \"main\": \"効果/main.fx\" }")));
        var target = name.EndsWith(".x", StringComparison.OrdinalIgnoreCase) ? Path.Combine(_folder.Path, "絵", "..", "絵", name) : Out(name);
        var before = Contents();

        var (code, text) = Run(option == "--out"
            ? ["render", scene, "--out", target, "--log", Out("a.json"), "--dump-rt", Out("描画先")]
            : ["render", scene, "--out", Out("a.png"), "--log", target, "--dump-rt", Out("描画先")]);

        Assert.True(code == WrongArguments, text);
        Assert.Contains(option, text);
        Assert.Equal(before, Contents());
        Assert.False(Directory.Exists(Out("描画先")));

        // The same scene is fine with other names.
        Assert.Equal(Done, Run("render", scene, "--out", Out("a.png")).Code);

        string[] Contents() => [.. Directory.GetFiles(_folder.Path, "*", SearchOption.AllDirectories).Order().Select(file => $"{file} {Convert.ToHexString(File.ReadAllBytes(file))}")];
    }

    [Fact]
    public void SameNameForPictureAndLog_IsRefused()
    {
        var (code, text) = Run("render", _scene, "--out", Out("a.png"), "--log", Out("A.PNG"));
        Assert.Equal(WrongArguments, code);
        Assert.Contains("--log", text);
        Assert.False(File.Exists(Out("a.png")));
    }

    [Theory]
    [InlineData("--out")]
    [InlineData("--log")]
    [InlineData("--dump-rt")]
    public void UnwritableOutput_IsSaid(string option)
    {
        // For the pictures a folder that is not there; for the folder of the targets a name that a file has.
        var bad = option == "--dump-rt" ? _scene : Path.Combine(Out("無い所"), "a.out");
        var (code, text) = Run(option == "--out" ? ["render", _scene, "--out", bad] : ["render", _scene, "--out", Out("a.png"), option, bad]);
        Assert.Equal(CannotRender, code);
        Assert.Contains(option == "--dump-rt" ? "場面.json" : "無い所", text);
        Assert.DoesNotContain("   at ", text);
    }
}
