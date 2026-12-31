using System.IO.Pipes;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>
/// A file from a stranger must not make this PC contact a server it names: Windows would send the user's login there. The
/// paths here lead to a named pipe of the test, which notices any look at it, also the one of File.Exists.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ForeignPathTests(GpuFixture gpu)
{
    private const string Black = "0 0 0";
    private const string Green = "0 255 0";
    private const string Blue = "0 0 255";

    /// <summary>Notices whoever opens it, and hangs up at once.</summary>
    private sealed class Listener : IDisposable
    {
        private readonly NamedPipeServerStream _pipe;
        private readonly Task _call;

        public Listener()
        {
            _pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            _call = Hear();
        }

        public string Name { get; } = $"facetstage-{Guid.NewGuid():N}";

        /// <summary>Whether somebody looked. A call is noticed long before the time is over.</summary>
        public bool WasAsked => _call.Wait(TimeSpan.FromSeconds(0.1));

        public void Dispose() => _pipe.Dispose();

        private async Task Hear()
        {
            await _pipe.WaitForConnectionAsync();
            _pipe.Dispose();
        }
    }

    /// <summary>{0} is the name of the pipe.</summary>
    public static TheoryData<string> Spellings =>
    [
        @"\\127.0.0.1\pipe\{0}",
        "//127.0.0.1/pipe/{0}",
        @"\/127.0.0.1\pipe/{0}",
        @"/\127.0.0.1/pipe\{0}",
        @"\\.\pipe\{0}",
        "//./pipe/{0}",
        @"\\?\pipe\{0}",
        "//?/pipe/{0}",
        @"\\?\UNC\127.0.0.1\pipe\{0}",
        @"\??\pipe\{0}",
        @"\??\UNC\127.0.0.1\pipe\{0}",
    ];

    /// <summary>As it stands between quotes in an effect.</summary>
    private static string Escaped(string path) => path.Replace(@"\", @"\\");

    private static string Show(string declaration) => $$"""
        {{Vs}}{{declaration}} sampler S = sampler_state { texture = <N>; };
        float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    private static string Mirror(string defaults) => $$"""
        {{Vs}}texture2D Mirror : OFFSCREENRENDERTARGET < int Width = 8; int Height = 8; string DefaultEffect = "{{defaults}}"; >;
        sampler S = sampler_state { texture = <Mirror>; };
        float4 ps() : COLOR0 { return float4(tex2D(S, 0.5).rgb, 1); }
        technique T { pass P { {{Pass("ps()")}} } }
        """;

    /// <summary>The other tests mean nothing if a look can be missed.</summary>
    [Theory]
    [MemberData(nameof(Spellings))]
    public void Listener_NoticesALook(string spelling)
    {
        using var listener = new Listener();
        var path = string.Format(spelling, listener.Name);
        _ = File.Exists(path);
        Assert.True(listener.WasAsked, path);
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void ResourceName_IsRefused(string spelling)
    {
        using var listener = new Listener();
        var path = string.Format(spelling, listener.Name);
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Show($"texture2D N < string ResourceName = \"{Escaped(path)}\"; >;"));

        Assert.Equal([Black], scene.Render());
        Assert.False(listener.WasAsked);
        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.Contains("0.fx", warning);
        Assert.Contains(path, warning);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("shared texture2D")]
    [InlineData("shared texture")]
    public void ResourceName_OfASharedTexture_IsRefused(string type)
    {
        using var listener = new Listener();
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Show($"{type} N < string ResourceName = \"//./pipe/{listener.Name}\"; >;"));
        scene.Add("b.pmx", Show("shared texture2D N;"));

        Assert.Equal([Black], scene.Render());
        Assert.NotEmpty(scene.Renderer.FilesOf(scene.Frame()));
        Assert.False(listener.WasAsked);
        Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("0.fx") && warning.Contains(listener.Name));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void DefaultEffect_IsRefused(string spelling)
    {
        using var listener = new Listener();
        var path = string.Format(spelling, listener.Name);
        using var scene = new FxScene(gpu);
        scene.Add("mirror.x", Mirror($"self=hide; *={Escaped(path)};"), z: 0);
        scene.Add("a.pmx", materials: 2);

        // In the mirror the other object has the standard look.
        Assert.Equal([Blue], scene.Render());
        Assert.False(listener.WasAsked);
        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.Contains("0.fx", warning);
        Assert.Contains(path, warning);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void Include_IsRefused(string spelling)
    {
        using var listener = new Listener();
        var path = string.Format(spelling, listener.Name);
        using var files = new FxFiles();

        // The last one is not seen before the compiler asks for it.
        foreach (var include in (string[])[$"#include \"{path}\"", $"#include <{path}>", $"#include /**/ \"{path}\""])
        {
            var error = Assert.Throws<FxException>(() => files.Load($"float A;\n{include}\n"));
            Assert.False(listener.WasAsked, include);
            Assert.Contains("test.fx", error.Message);
            Assert.True(error.Message.Contains(listener.Name), error.Message);
            Assert.Contains("ほかのPC", error.Message);
        }
    }

    [Fact]
    public void Include_InTheSceneIsAWarning()
    {
        using var listener = new Listener();
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $"#include \"//./pipe/{listener.Name}\"\n{Solid("1, 0, 0, 1")}");

        Assert.Equal([Blue], scene.Render());
        Assert.False(listener.WasAsked);
        var warning = Assert.Single(scene.Renderer.Warnings);
        Assert.Contains("0.fx", warning);
        Assert.Contains(listener.Name, warning);
        gpu.CheckDebugLayer();
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public void TextureOfAModel_IsRefused(string spelling)
    {
        using var listener = new Listener();
        using var folder = new TempFolder();
        var path = string.Format(spelling, listener.Name);
        var model = ModelLoader.Load(folder.Write("model.pmx", new PmxBuilder().Textured(path).Build()));

        Assert.False(listener.WasAsked);
        Assert.Equal([null], model.TexturePaths);
        Assert.Contains(path, Assert.Single(model.Warnings));
    }

    /// <summary>
    /// Whatever is made of these pieces and not refused stays on the machine of its folder or on a drive of this PC. Two
    /// slashes after "..", for example, only lead to a folder.
    /// </summary>
    [Theory]
    [InlineData(@"C:\a\b", @"C:\")]
    [InlineData(@"\\nas\share\a", @"\\nas\share")]
    [InlineData(@"\\?\C:\a", @"\\?\C:\")]
    [InlineData(@"\\.\C:\a", @"\\.\C:\")]
    [InlineData(@"\\.\C:\ab", @"\\.\C:\")]
    [InlineData(@"\\.\UNC\nas\share\a", @"\\.\UNC\nas\share")]
    public void OtherNames_StayOnTheMachineOfTheFolder(string folder, string root)
    {
        string[] pieces = ["\\", "/", ".", "..", "?", "??", "UNC", "server", " ", "\t", "C:", "D:"];
        var names = pieces.AsEnumerable();
        var count = 0;
        for (var length = 1; length <= 4; length++)
        {
            foreach (var name in names.Where(name => !ForeignPath.Is(name)))
            {
                var path = ForeignPath.Full(name, folder);
                Assert.True(path is null || path.StartsWith(root) || (Path.IsPathRooted(name) && path[1..].StartsWith(@":\")), $"{name}: {path}");
                count++;
            }

            names = [.. names.SelectMany(_ => pieces, (name, piece) => name + piece)];
        }

        Assert.True(count > 10_000);
    }

    /// <summary>
    /// On a path that starts with \\.\ Windows lets ".." go past the drive, to pipes and to other machines. The effect or the
    /// model may lie at such a path, because the user chose it, but what it names has to stay on its drive.
    /// </summary>
    [Theory]
    [InlineData(@"\\.\")]
    [InlineData(@"\\?\")]
    public void DevicePath_StaysInside(string start)
    {
        using var listener = new Listener();
        using var files = new FxFiles();
        var up = string.Concat(Enumerable.Repeat(@"..\", 20));
        foreach (var name in (string[])[$@"{up}pipe\{listener.Name}", $@"{up}UNC\127.0.0.1\pipe\{listener.Name}", $"sub/../{up.Replace('\\', '/')}pipe/{listener.Name}"])
        {
            var effect = files.Write("test.fx", $"#include \"{name}\"\n");
            Assert.Contains("がありません", Assert.Throws<FxException>(() => FxEffect.Load(start + effect)).Message);

            files.Write("sub/x.txt", "");
            var file = Path.Combine(files.Folder, "model.pmx");
            File.WriteAllBytes(file, new PmxBuilder().Textured(name).Build());
            Assert.Equal([null], ModelLoader.Load(start + file).TexturePaths);
            Assert.False(listener.WasAsked, name);
        }

        // What stays inside is found as always.
        files.Write("sub/part.fxh", "float A;\n");
        Assert.Contains(FxEffect.Load(start + files.Write(@"sub\main.fx", "#include \"../sub/part.fxh\"\n")).Params, parameter => parameter.Name == "A");
    }

    /// <summary>The names that a project may not use either: devices, hidden parts of files and folders that depend on the program.</summary>
    [Theory]
    [InlineData("NUL")]
    [InlineData("sub/con.png")]
    [InlineData("C:/COM1")]
    [InlineData("g.png:hidden")]
    [InlineData("C:g.png")]
    [InlineData("g.png?")]
    public void DevicesAndHiddenParts_AreRefused(string name)
    {
        using var files = new FxFiles();
        Assert.NotNull(ForeignPath.Refusal(name));
        Assert.Null(ForeignPath.Full(name, files.Folder));
        Assert.Null(ForeignPath.Full(name, @"\\.\" + files.Folder));
        Assert.Throws<IOException>(() => EffectPath.Openable(EffectPath.Full(name, files.Folder)));

        // A hidden part of a file that is there.
        files.Write("g.png", "");
        File.WriteAllText(Path.Combine(files.Folder, "g.png:hidden"), "float A;");
        Assert.Contains("がありません", Assert.Throws<FxException>(() => files.Load($"#include \"{name}\"\n")).Message);
        var model = Path.Combine(files.Folder, "model.pmx");
        File.WriteAllBytes(model, new PmxBuilder().Textured(name).Build());
        Assert.Equal([null], ModelLoader.Load(model).TexturePaths);
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData(@"..\sub\a b.png")]
    [InlineData("C:/tex/絵.png")]
    [InlineData("console.png")]
    public void UsualNames_AreNotRefused(string name)
    {
        Assert.Null(ForeignPath.Refusal(name));
        Assert.NotNull(ForeignPath.Full(name, @"C:\a"));
    }

    /// <summary>"C:x" means a folder that depends on the program, so nothing is looked for.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("", "a")]
    [InlineData(@"\\.\", "")]
    [InlineData(@"\\.\", "a")]
    [InlineData(@"\\?\", "")]
    [InlineData(@"\\?\", "a")]
    public void DriveRelativeName_IsWarning(string start, string folder)
    {
        using var scene = new FxScene(gpu);
        foreach (var name in (string[])["C:", "C:nothing", "Q:nothing", "C:C:nothing", "1:nothing", ":", "NUL", "a.png:b"])
        {
            // Folders of both even and odd length, which once made a difference.
            var place = start + Path.Combine(scene.Files.Folder, folder);
            scene.Objects.Clear();

            // Without objects the effects of the name before are forgotten; their files get another text now.
            scene.Render();
            scene.Files.Write(Path.Combine(folder, "picture.fx"), Show($"texture2D N < string ResourceName = \"{name}\"; >;"));
            scene.Files.Write(Path.Combine(folder, "include.fx"), $"#include \"{name}\"\n{Solid("1, 0, 0, 1")}");
            scene.Files.Write(Path.Combine(folder, "mirror.fx"), Mirror($"self=hide; *={name};"));
            foreach (var effect in (string[])["picture.fx", "include.fx", "mirror.fx"])
            {
                scene.Add(effect + ".x").Effects = [new("main", Path.Combine(place, effect), null)];
            }

            scene.Render();
            Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("include.fx") && warning.Contains($"「{name}」がありません"));
            Assert.Contains(scene.Renderer.Warnings, warning => warning.Contains("テクスチャ"));

            var model = Path.Combine(place, "model.pmx");
            File.WriteAllBytes(model, new PmxBuilder().Textured(name).Build());
            var loaded = ModelLoader.Load(model);
            Assert.Equal([null], loaded.TexturePaths);
            Assert.Contains($"「{name}」が見つかりません", Assert.Single(loaded.Warnings));
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// An effect the user keeps on another machine finds what lies beside it. The folder is written like one there, with two
    /// slashes, but is on this PC.
    /// </summary>
    [Fact]
    public void NeighboursOfAnEffectOnAShare_AreFound()
    {
        using var scene = new FxScene(gpu);
        var folder = @"\\.\" + scene.Files.Folder;
        PngWriter.Save(Path.Combine(scene.Files.Folder, "g.png"), TestImages.Solid(2, 2, 0, 255, 0));
        scene.Files.Write("part.fxsub", "texture2D N < string ResourceName = \"..\\\\\\\\g.png\"; >;\n");
        scene.Files.Write("sub/other.fx", Show("\n#include \"../part.fxsub\"\n"));
        scene.Files.Write("sub/mirror.fx", Mirror("self=hide; *=.//other.fx;"));
        var mirror = scene.Add("mirror.x", z: 0);
        mirror.Effects = [new("main", Path.Combine(folder, "sub", "mirror.fx"), null)];
        scene.Add("a.pmx");

        Assert.Equal([Green], scene.Render());
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }
}
