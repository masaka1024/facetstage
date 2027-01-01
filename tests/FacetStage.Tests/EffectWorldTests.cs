using System.Numerics;
using System.Text;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using SharpGen.Runtime;
using static FacetStage.Tests.FxScene;

namespace FacetStage.Tests;

/// <summary>
/// The life of effects while a scene changes: only what is touched is made anew. Most effects here count their frames in a texture, in steps of 10 of 255, so
/// that a texture that was made anew shows itself.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class EffectWorldTests(GpuFixture gpu)
{
    private const string Red = "255 0 0";
    private const string Green = "0 255 0";

    /// <summary>What the standard drawing gives here.</summary>
    private const string Blue = "0 0 255";

    /// <param name="size">Annotations of the texture that counts.</param>
    /// <param name="shown">Green and blue of the picture; the red is the count.</param>
    private static string Counter(string size = "", string shown = "0, 0", string head = "") => $$"""
        {{head}}
        {{Vs}}
        {{ScreenVs}}
        texture2D Sum : RENDERCOLORTARGET < string Format = "A8R8G8B8"; {{size}} >;
        sampler S = sampler_state { texture = <Sum>; };
        float4 add() : COLOR0 { return float4(10 / 255.0, 0, 0, 1); }
        float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r, {{shown}}, 1); }
        technique T < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
          pass Add < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; {{Pass("add()", "screen()")}} }
          pass Show { ZEnable = false; AlphaBlendEnable = false; CullMode = NONE; {{Pass("show()")}} }
        }
        """;

    /// <summary>What a frame shows in the middle of the left and of the right half.</summary>
    private string[] Halves(FrameRenderer renderer, FrameState state)
    {
        var image = gpu.Gpu.ReadImage(renderer.Render(state));
        return [At(image.Width / 4), At(image.Width * 3 / 4)];

        string At(int x) => string.Join(' ', image.Rgba.Skip(((image.Height / 2 * image.Width) + x) * 4).Take(3));
    }

    /// <summary>Objects come and go in front of and behind the one that counts, with and without effects; one is there twice.</summary>
    [Fact]
    public void AddModel_KeepsOtherTargets()
    {
        using var scene = new FxScene(gpu);
        var counting = scene.Add("a.pmx", Counter(), right: 0);
        Assert.Equal("10 0 0", scene.Render(0.25f)[0]);
        Assert.Equal("20 0 0", scene.Render(0.25f)[0]);

        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal(["30 0 0", Green], scene.Render(0.25f, 0.75f));

        scene.Objects.Reverse();
        Assert.Equal(["40 0 0", Green], scene.Render(0.25f, 0.75f));

        scene.Objects.RemoveAt(0);
        Assert.Equal("50 0 0", scene.Render(0.25f)[0]);

        counting.Visible = false;
        scene.Render();
        counting.Visible = true;
        Assert.Equal("60 0 0", scene.Render(0.25f)[0]);

        // Gone and back again is another life.
        scene.Objects.Clear();
        scene.Render();
        scene.Objects.Add(counting);
        Assert.Equal("10 0 0", scene.Render(0.25f)[0]);
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>Another effect for one of the objects does not touch the others either; the object itself gets the new one.</summary>
    [Fact]
    public void OtherAssignment_KeepsOtherTargets()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Counter(), right: 0);
        var other = scene.Add("b.pmx", Counter(), left: 0);
        scene.Render();
        Assert.Equal(["20 0 0", "20 0 0"], scene.Render(0.25f, 0.75f));
        other.Effects = [];
        scene.Assign(other, "main", "green.fx", Solid("0, 1, 0, 1"));
        Assert.Equal(["30 0 0", Green], scene.Render(0.25f, 0.75f));
        other.Effects = [new EffectAssignment("main", null, null)];
        Assert.Equal(["40 0 0", Blue], scene.Render(0.25f, 0.75f));
        other.Effects = [new EffectAssignment("main", null, null, IsHidden: true)];
        Assert.Equal(["50 0 0", "0 0 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// An object that comes into sight in the middle of a film: for each object the disk is asked once, and not again for each material in each pass. In sample 3 that took 10 ms
    /// each time, longer than all the rest of the picture.
    /// </summary>
    [Fact]
    public void ObjectThatAppears_AsksTheDiskOnce()
    {
        using var scene = new FxScene(gpu) { Shadow = ShadowMode.Mode1, GroundShadow = true };
        scene.Add("a.pmx", materials: 4);
        var other = scene.Add("b.pmx", materials: 4);
        other.Visible = false;
        scene.Render();
        var before = scene.Renderer.Effects.Lookups;
        scene.Render();
        Assert.Equal(before, scene.Renderer.Effects.Lookups);
        other.Visible = true;
        scene.Render();
        Assert.Equal(before + 2, scene.Renderer.Effects.Lookups);
        gpu.CheckDebugLayer();
    }

    /// <summary>The one on the left has a size of its own, the one on the right that of the window.</summary>
    [Fact]
    public void Resize_KeepsFixedSizeTargets()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Counter("int Width = 4; int Height = 4;"), right: 0);
        scene.Add("b.pmx", Counter("float2 ViewportRatio = {1, 1};"), left: 0);
        var state = scene.Frame();
        Halves(scene.Renderer, state);
        Assert.Equal(["20 0 0", "20 0 0"], Halves(scene.Renderer, state));
        var larger = state.With(state.Camera, 64, 40, 0, 0);
        Assert.Equal(["30 0 0", "10 0 0"], Halves(scene.Renderer, larger));
        Assert.Equal(["40 0 0", "20 0 0"], Halves(scene.Renderer, larger));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>A new state of an included file is used at once, and what the effect has drawn stays; the other effect is not even read.</summary>
    [Fact]
    public void ChangedInclude_Reloads()
    {
        using var scene = new FxScene(gpu);
        scene.Files.Write("color.fxh", "#define COLOR 0, 0");
        scene.Add("a.pmx", Counter(shown: "COLOR", head: "#include \"color.fxh\""), right: 0);
        scene.Add("b.pmx", Counter(), left: 0);
        Assert.Equal(["10 0 0", "10 0 0"], scene.Render(0.25f, 0.75f));

        scene.Files.Write("color.fxh", "#define COLOR 1, 0");
        Assert.Equal(["20 0 0", "20 0 0"], scene.Render(0.25f, 0.75f));
        scene.Renderer.LookForChanges();
        Assert.Equal(["30 255 0", "30 0 0"], scene.Render(0.25f, 0.75f));

        // Also the file itself, now with a texture of another size: that one starts anew.
        scene.Files.Write("0.fx", Counter("int Width = 8; int Height = 8;", "0, 1"));
        scene.Renderer.LookForChanges();
        Assert.Equal(["10 0 255", "40 0 0"], scene.Render(0.25f, 0.75f));
        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>As in the program itself, where a timer looks for changes.</summary>
    [Fact]
    public void ChangedFile_IsNoticedByItself()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        using var renderer = new FrameRenderer(gpu.Gpu, scene.Files.Cache, null, TimeSpan.FromMilliseconds(20));
        Assert.Equal(Red, Halves(renderer, scene.Frame())[0]);
        scene.Files.Write("0.fx", Solid("0, 1, 0, 1"));
        Assert.True(SpinWait.SpinUntil(() => Halves(renderer, scene.Frame())[0] == Green, TimeSpan.FromSeconds(20)));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Pictures that are written to files must not depend on the time: this renderer keeps to the files as it has read them, however long it takes.
    /// </summary>
    [Fact]
    public void FileSavedWhilePicturesAreWritten_DoesNotCount()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("1, 0, 0, 1"));
        using var renderer = new FrameRenderer(gpu.Gpu);
        Assert.Equal(Red, Halves(renderer, scene.Frame())[0]);
        scene.Files.Write("0.fx", Solid("0, 1, 0, 1"));
        for (var i = 0; i < 3; i++)
        {
            // Longer than the window waits between two looks.
            Thread.Sleep(600);
            Assert.Equal(Red, Halves(renderer, scene.Frame())[0]);
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The look falls into the moment in which somebody holds the file, who then lets go without writing again: its time does not change any more.
    /// </summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("first")]
    [InlineData("include")]
    [InlineData("picture")]
    public void HeldFile_IsReadWhenItIsFree(string what)
    {
        using var scene = new FxScene(gpu);
        var good = what == "picture"
            ? $$"""
                {{Vs}}
                texture2D N < string ResourceName = "held.png"; >; sampler S = sampler_state { texture = <N>; };
                float4 ps() : COLOR0 { return float4(0, tex2D(S, 0.5).g, 0, 1); }
                technique T { pass P { {{Pass("ps()")}} } }
                """
            : what == "include" ? "#include \"held.fxh\"\n" + Solid("0, 1, 0, 1") : Solid("0, 1, 0, 1");
        scene.Add("a.pmx", what == "refused" ? "technique T {" : good);
        var name = what switch { "picture" => "held.png", "include" => "held.fxh", _ => "0.fx" };
        var path = Path.Combine(scene.Files.Folder, name);
        if (what == "refused")
        {
            Assert.Equal([Blue], scene.Render());
        }

        PngWriter.Save(Path.Combine(scene.Files.Folder, "good.png"), TestImages.Solid(2, 2, 0, 255, 0));
        var bytes = what switch
        {
            "picture" => File.ReadAllBytes(Path.Combine(scene.Files.Folder, "good.png")), "include" => "float Unused;\n"u8.ToArray(), _ => Encoding.UTF8.GetBytes(good),
        };
        var without = what == "picture" ? "0 0 0" : Blue;
        using (var writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            writer.Write(bytes);
            writer.Flush(flushToDisk: true);
            for (var i = 0; i < 3; i++)
            {
                scene.Renderer.LookForChanges();
                Assert.Equal([without], scene.Render());
            }
        }

        var said = Assert.Single(scene.Renderer.Warnings, text => text.Contains("別のプログラムが使用中です。"));
        Assert.Contains(name, said);
        Assert.DoesNotMatch("[A-Za-z]+ [a-z]+ [a-z]+", said);
        scene.Renderer.LookForChanges();
        Assert.Equal([Green], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>全て更新 does not need the watch: files that were changed are read again, a broken one goes on as it was. What the others have drawn stays.</summary>
    [Fact]
    public void UpdateEffects_ReadsAllAgain()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Counter(), right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal(["10 0 0", Green], scene.Render(0.25f, 0.75f));
        var file = Path.Combine(scene.Files.Folder, "1.fx");
        File.WriteAllText(file, Solid("1, 0, 0, 1"));
        Assert.Equal(["20 0 0", Green], scene.Render(0.25f, 0.75f));
        scene.Renderer.UpdateEffects();
        Assert.Equal(["30 0 0", Red], scene.Render(0.25f, 0.75f));
        File.WriteAllText(file, "technique T {");
        scene.Renderer.UpdateEffects();
        Assert.Equal(["40 0 0", Red], scene.Render(0.25f, 0.75f));
        Assert.Contains(scene.Renderer.Warnings, text => text.Contains("1.fx"));
        gpu.CheckDebugLayer();
    }

    /// <summary>A disk that takes long to answer, such as one that has to start first, holds up neither the thread that draws nor the timer.</summary>
    [Fact]
    public async Task SlowDisk_HoldsNobodyUp()
    {
        var patience = TimeSpan.FromSeconds(10);
        var cancel = TestContext.Current.CancellationToken;
        using var asked = new ManualResetEventSlim();
        using var answers = new ManualResetEventSlim(true);
        var time = 1L;
        using var watch = new FileWatch(null, _ =>
        {
            asked.Set();
            Assert.True(answers.Wait(TimeSpan.FromSeconds(60), cancel));
            return Volatile.Read(ref time);
        });
        watch.Set([@"C:\a.fx", @"C:\b.fx"], DateTime.MaxValue);
        asked.Reset();
        answers.Reset();
        Volatile.Write(ref time, 2);
        var look = Task.Run(watch.Look, cancel);
        Assert.True(asked.Wait(patience, cancel));

        await Task.Run(() =>
        {
            // What the thread that draws does, and the timer again and again.
            Assert.False(watch.HasChanges);
            Assert.Empty(watch.Take());
            watch.Set([@"C:\a.fx"], DateTime.MaxValue);
            watch.TryAgain(@"C:\a.fx");
            watch.Look();
            watch.Look();
        }, cancel).WaitAsync(patience, cancel);
        answers.Set();
        await look.WaitAsync(patience, cancel);

        // One was let go, the other touched during the look: nothing gets lost.
        Assert.Empty(watch.Take());
        watch.Look();
        Assert.Equal([@"C:\a.fx"], watch.Take());
    }

    /// <summary>A picture that is being written is no news before it rests, and is one then, once.</summary>
    [Fact]
    public void Picture_IsReadWhenItRests()
    {
        var time = 1L;
        using var watch = new FileWatch(null, _ => time);
        using var folder = new TempFolder();
        var file = folder.Write("a.png", [1]);
        watch.AddSlow(file, DateTime.MaxValue);
        watch.Set([], DateTime.MaxValue, [file]);
        for (time = 2; time < 5; time++)
        {
            watch.Look();
            Assert.Empty(watch.Take());
        }

        time = 4;
        using (new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            watch.Look();
            Assert.Empty(watch.Take());
        }

        watch.Look();
        Assert.Equal([file], watch.Take());
        watch.Look();
        Assert.Empty(watch.Take());

        // It goes, and nobody wants it any more.
        time = 0;
        watch.Look();
        Assert.Empty(watch.Take());
        watch.Look();
        Assert.Equal([file], watch.Take());
        watch.Set([], DateTime.MaxValue);
        time = 7;
        watch.Look();
        watch.Look();
        Assert.Empty(watch.Take());
    }

    /// <summary>One file for a model and for an effect: only the effect gets the new picture, as MMD does not read those of models again.</summary>
    [Fact]
    public void PictureOfAModel_StaysAsItWas()
    {
        using var folder = new TempFolder();
        List<string> warnings = [];
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add);
        var file = Path.Combine(folder.Path, "a.png");
        PngWriter.Save(file, TestImages.Solid(2, 2, 255, 0, 0));
        var (toon, picture, own) = (textures.Load(file, SmallerLevels.None), textures.Load(file, SmallerLevels.Gpu), textures.Load(file, SmallerLevels.None, isOfEffect: true));
        PngWriter.Save(file, TestImages.Solid(4, 4, 0, 255, 0));
        textures.TryAgain(new HashSet<string> { file });
        Assert.Same(toon, textures.Load(file, SmallerLevels.None));
        Assert.Same(picture, textures.Load(file, SmallerLevels.Gpu));
        var next = textures.Load(file, SmallerLevels.None, isOfEffect: true)!;
        Assert.NotSame(own, next);

        File.WriteAllText(file, "no picture");
        textures.TryAgain(new HashSet<string> { file });
        Assert.Same(next, textures.Load(file, SmallerLevels.None, isOfEffect: true));
        Assert.Contains("前の絵", Assert.Single(warnings));
        Assert.Equal(3, textures.Count);
        gpu.CheckDebugLayer();
    }

    /// <summary>With every save there are other shaders. Those that no effect has any more must not stay for days; what two effects share stays for the other.</summary>
    [Fact]
    public void ReplacedEffect_LetsGoOfItsPipelines()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Solid("0.25, 0, 0, 1"), right: 0);
        scene.Add("b.pmx", Solid("0.25, 0, 0, 1"), left: 0);
        scene.Render();
        var count = gpu.Gpu.Pipelines.Count;
        for (var i = 1; i <= 10; i++)
        {
            scene.Files.Write("0.fx", Solid($"0, {i} / 255.0, 0, 1"));
            scene.Renderer.LookForChanges();
            Assert.Equal($"0 {i} 0", scene.Render(0.25f)[0]);
            Assert.Equal(count + 1, gpu.Gpu.Pipelines.Count);
        }

        scene.Objects.RemoveAt(0);
        scene.Render();
        Assert.Equal(count, gpu.Gpu.Pipelines.Count);
        gpu.CheckDebugLayer();
    }

    /// <summary>What a file can be while it is saved: the old effect goes on, with its textures, until the new one is whole.</summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("half")]
    [InlineData("gone")]
    [InlineData("locked")]
    [InlineData("shader")]
    [InlineData("include")]
    [InlineData("format")]
    [InlineData("state")]
    public void BrokenWhileSaving_KeepsOldEffect(string how)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Counter());
        Assert.Equal(["10 0 0"], scene.Render());
        var next = Counter(shown: "1, 0");
        var path = Path.Combine(scene.Files.Folder, "0.fx");
        FileStream? writer = null;
        switch (how)
        {
            case "empty":
                scene.Files.Write("0.fx", "");
                break;
            case "half":
                scene.Files.Write("0.fx", next[..(next.Length / 2)]);
                break;
            case "gone":
                File.Delete(path);
                break;
            case "locked":
                writer = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
                writer.Write(Encoding.UTF8.GetBytes(next));
                writer.Flush();
                break;
            case "format":
                scene.Files.Write("0.fx", next.Replace("A8R8G8B8", "NOTHING"));
                break;
            case "state":
                scene.Files.Write("0.fx", next.Replace("pass Show {", "pass Show { DestBlend = BOTHSRCALPHA;"));
                break;
            case "shader":
                scene.Files.Write("0.fx", next.Replace("tex2D(S", "tex2D(T"));
                break;
            default:
                scene.Files.Write("0.fx", "#include \"late.fxh\"\n" + next);
                break;
        }

        scene.Renderer.LookForChanges();
        Assert.Equal(["20 0 0"], scene.Render());
        scene.Renderer.LookForChanges();
        Assert.Equal(["30 0 0"], scene.Render());
        Assert.Contains("前のもの", Assert.Single(scene.Renderer.Warnings));

        if (writer is not null)
        {
            writer.Dispose();
        }
        else if (how == "include")
        {
            scene.Files.Write("late.fxh", "");
        }
        else
        {
            scene.Files.Write("0.fx", next);
        }

        scene.Renderer.LookForChanges();
        Assert.Equal(["40 255 0"], scene.Render());
        Assert.Single(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>An object that was refused its effect gets it again when the files are right, whatever was wrong.</summary>
    [Theory]
    [InlineData("text", "technique T { pass P {")]
    [InlineData("shader", "float4 vs(float4 p : POSITION) : POSITION { return q; } float4 ps() : COLOR0 { return 1; } technique T { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }")]
    [InlineData("target", "texture2D A : RENDERCOLORTARGET < string Format = \"NOTHING\"; >;")]
    [InlineData("state", "float4 vs(float4 p : POSITION) : POSITION { return p; } float4 ps() : COLOR0 { return 1; } technique T { pass P { DestBlend = BOTHSRCALPHA; VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }")]
    [InlineData("missing", null)]
    public void RefusedEffect_ComesBack(string what, string? wrong)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", wrong ?? "", right: 0);
        scene.Add("b.pmx", Counter(), left: 0);
        if (wrong is null)
        {
            File.Delete(Path.Combine(scene.Files.Folder, "0.fx"));
        }

        Assert.Equal([Blue, "10 0 0"], scene.Render(0.25f, 0.75f));
        Assert.Equal([Blue, "20 0 0"], scene.Render(0.25f, 0.75f));
        Assert.True(scene.Renderer.Warnings.Count == 1, $"{what}: {string.Join('\n', scene.Renderer.Warnings)}");
        scene.Files.Write("0.fx", Solid("0, 1, 0, 1"));
        scene.Renderer.LookForChanges();
        Assert.Equal([Green, "30 0 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>An effect with the name of the model, or in its name, and a picture count from the moment they are there.</summary>
    [Theory]
    [InlineData("a.pmx")]
    [InlineData("model[a.fx].pmx")]
    public void FilesThatComeLater_AreUsed(string model)
    {
        using var scene = new FxScene(gpu);
        scene.Add(model, right: 0);
        scene.Add("b.pmx", $$"""
            {{Vs}}
            texture2D N < string ResourceName = "late.png"; >; sampler S = sampler_state { texture = <N>; };
            float4 ps() : COLOR0 { return float4(1, tex2D(S, 0.5).gb, 1); }
            technique T { pass P { {{Pass("ps()")}} } }
            """, left: 0);
        Assert.Equal([Blue, Red], scene.Render(0.25f, 0.75f));
        Assert.Single(scene.Renderer.Warnings);
        scene.Files.Write("a.fx", Solid("0, 1, 0, 1"));
        PngWriter.Save(Path.Combine(scene.Files.Folder, "late.png"), TestImages.Solid(2, 2, 0, 255, 0));
        scene.Renderer.LookForChanges();
        Assert.Equal([Green, "255 255 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>A toon that was missing: models go by the path, which stays the same.</summary>
    [Fact]
    public void MissingToon_IsLookedForAgain()
    {
        using var folder = new TempFolder();
        List<string> warnings = [];
        using var watch = new FileWatch(null);
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add, watch);
        var file = Path.Combine(folder.Path, "toon.png");
        var model = new ModelData { TexturePaths = [file] };
        var material = new Material { ToonIndex = 0 };
        Assert.Equal(Vector3.One, textures.ToonColor(model, material));
        PngWriter.Save(file, TestImages.Solid(32, 32, 0, 128, 0));
        Assert.Equal(Vector3.One, textures.ToonColor(model, material));
        watch.Look();
        textures.TryAgain(watch.Take());
        Assert.Equal(0.5f, textures.ToonColor(model, material).Y);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The technique for the outline cannot be compiled. Whether that is found out at once or only when an outline is wanted, the whole effect is out, for both objects and
    /// with the techniques that were good.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BrokenTechnique_PutsOutTheWholeEffect(bool isAskedLater)
    {
        using var scene = new FxScene(gpu);
        var a = scene.Add("a.pmx", Solid("1, 0, 0, 1") + $$"""
            technique Outline < string MMDPass = "edge"; > { pass P { {{Pass("missing()")}} } }
            """, right: 0);
        var b = scene.Add("b.pmx", left: 0, change: model => model.Materials[0].Flags |= MaterialFlags.Edge);
        b.Effects = a.Effects;
        b.Visible = !isAskedLater;
        if (isAskedLater)
        {
            Assert.Equal(Red, scene.Render(0.25f)[0]);
            b.Visible = true;
        }

        Assert.Equal([Blue, Blue], scene.Render(0.25f, 0.75f));
        Assert.Equal(["a.pmx", "b.pmx"], scene.Renderer.Warnings.Select(warning => warning.Split(':')[0]).Order());
        gpu.CheckDebugLayer();
    }

    /// <summary>The first test is that of the plan: the same picture as without an effect. Then the states of the pass, which stay its own.</summary>
    [Theory]
    [InlineData("", Blue, null)]
    [InlineData("AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE;", "255 0 255", null)]
    [InlineData("VertexShader = NULL; PixelShader = NULL;", Blue, null)]
    [InlineData("PixelShader = compile ps_3_0 ps();", "0 255 0", null)]
    [InlineData("VertexShader = compile vs_3_0 vs();", Blue, "vs")]
    public void PassWithoutShaders_UsesStandard(string pass, string expected, string? warning)
    {
        const string shaders = Vs + "float4 ps() : COLOR0 { return float4(0, 1, 0, 1); }\n";
        foreach (var shadow in new[] { ShadowMode.Off, ShadowMode.Mode1 })
        {
            using var scene = new FxScene(gpu) { Background = new Vector3(1, 0, 0), Shadow = shadow };
            scene.Add("a.pmx", shaders + $$"""technique T { pass P { {{pass}} } } technique S < string MMDPass = "object_ss"; > { pass P { {{pass}} } }""");
            Assert.Equal([expected], scene.Render());
            Assert.Equal(warning is null ? 0 : 1, scene.Renderer.Warnings.Count);
            Assert.All(scene.Renderer.Warnings, text => Assert.Contains($"「{warning}」", text));
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>With textures, spheres, toons and a light: every pixel as the standard drawing gives it.</summary>
    [Fact]
    public void PassWithoutShaders_LooksLikeStandard()
    {
        var state = RaySceneChecks.Load("scene1");
        using var files = new FxFiles();
        using var renderer = new FrameRenderer(gpu.Gpu);
        var expected = gpu.Gpu.ReadImage(renderer.Render(state));
        var effect = files.Write("empty.fx", string.Concat(new[] { "object", "object_ss" }.Select(pass => $$"""technique {{pass}} < string MMDPass = "{{pass}}"; > { pass P { } }""")));
        foreach (var item in state.Objects)
        {
            item.Effects = [new EffectAssignment("main", effect, null)];
        }

        Assert.Equal(expected.Rgba, gpu.Gpu.ReadImage(renderer.Render(state)).Rgba);
        Assert.Contains(renderer.Log.Draws, draw => draw.Effect == "empty.fx");
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void BufferWithoutShaders_DrawsNothing()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", "technique T { pass P < string Script = \"Draw=Buffer;\"; > { } }", right: 0);
        scene.Add("b.pmx", Solid("0, 1, 0, 1"), left: 0);
        Assert.Equal(["0 0 0", Green], scene.Render(0.25f, 0.75f));
        Assert.Contains("Draw=Buffer", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Pass=P adds a step of 1, Pass=I the number in Index: how often a script comes by. The sum is shown in steps of 1/2048.
    /// </summary>
    [Theory]
    [InlineData("LoopByCount=Three; Pass=P; LoopEnd=;", 3, null)]
    [InlineData("LoopByCount=Zero; Pass=P; LoopEnd=;", 0, null)]
    [InlineData("LoopByCount=Zero; LoopByCount=Three; Pass=P; LoopEnd=; Pass=P; LoopEnd=; Pass=P;", 1, null)]
    [InlineData("LoopByCount=Yes; Pass=P; LoopEnd=; LoopByCount=No; Pass=P; LoopEnd=;", 1, null)]
    [InlineData("LoopByCount=Fraction; Pass=P; LoopEnd=;", 2, null)]
    [InlineData("LoopByCount=Negative; Pass=P; LoopEnd=;", 0, null)]
    [InlineData("LoopByCount=Three; LoopByCount=Two; Pass=P; LoopEnd=; Pass=P; LoopEnd=;", 9, null)]
    [InlineData("LoopByCount=Three; LoopGetIndex=Index; Pass=I; LoopEnd=;", 3, null)]
    [InlineData("LoopByCount=Three; LoopGetIndex=Index; LoopByCount=Two; Pass=I; LoopEnd=; LoopEnd=;", 6, null)]
    [InlineData("LoopByCount=Three; LoopGetIndex=Index; LoopByCount=Index; Pass=P; LoopEnd=; LoopEnd=;", 3, null)]
    [InlineData("LoopByCount=Counts[0]; Pass=P; LoopEnd=; LoopByCount=Counts[2]; Pass=P; LoopEnd=;", 9, null)]
    [InlineData("LoopByCount=Counts[3]; Pass=P; LoopEnd=;", 0, "Counts[3]")]
    [InlineData("LoopByCount=Three[0]; Pass=P; LoopEnd=;", 0, "Three[0]")]
    [InlineData("LoopByCount=Most; Pass=P; LoopEnd=;", 1024, null)]
    [InlineData("LoopByCount=TooMany; Pass=P; LoopEnd=;", 1024, "1024")]
    [InlineData("LoopByCount=Three; RenderColorTarget0=Sum; Pass=P;", 3, null)]
    [InlineData("LoopByCount=Three; LoopByCount=Two; RenderColorTarget0=Sum; Pass=P;", 6, null)]
    [InlineData("LoopEnd=; Pass=P;", 1, "LoopEnd")]
    [InlineData("LoopGetIndex=Index; Pass=P;", 1, "LoopGetIndex")]
    public void LoopByCount_Runs(string script, int expected, string? warning)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}
            int Counts[] = { 2, 4, 7 }; int Three = 3; int Two = 2; int Zero = 0; int Negative = -3; int Most = 1024; int TooMany = 1025; float Fraction = 2.9; bool Yes = true; bool No = false;
            float Index = 100;
            float4 Black = 0;
            texture2D Sum : RENDERCOLORTARGET < string Format = "A32B32G32R32F"; int Width = 1; int Height = 1; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 one() : COLOR0 { return 1; }
            float4 index() : COLOR0 { return Index; }
            float4 show() : COLOR0 { float sum = tex2D(S, 0.5).r; return float4(floor(sum / 256) / 255, (sum % 256) / 255, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Sum; ClearSetColor=Black; Clear=Color; {{script}} RenderColorTarget0=; Pass=Show;"; > {
              pass P { ZEnable = false; AlphaTestEnable = false; SrcBlend = ONE; DestBlend = ONE; {{Pass("one()")}} }
              pass I { ZEnable = false; AlphaTestEnable = false; SrcBlend = ONE; DestBlend = ONE; {{Pass("index()")}} }
              pass Show { ZEnable = false; AlphaBlendEnable = false; {{Pass("show()")}} }
            }
            """);
        Assert.Equal([$"{expected / 256} {expected % 256} 0"], scene.Render());
        Assert.Equal(warning is null ? 0 : 1, scene.Renderer.Warnings.Count);
        Assert.All(scene.Renderer.Warnings, text => Assert.Contains(warning!, text));
        gpu.CheckDebugLayer();
    }

    /// <summary>Loops in loops could go on for days. What comes behind them is still drawn.</summary>
    [Fact]
    public void LoopsInLoops_End()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}
            int N = 1024;
            float4 ps() : COLOR0 { return float4(0, 1, 0, 1); }
            technique T < string Script = "LoopByCount=N; LoopByCount=N; LoopByCount=N; LoopEnd=; LoopEnd=; LoopEnd=; Pass=P;"; > { pass P { {{Pass("ps()")}} } }
            """);
        Assert.Equal([Green], scene.Render());
        Assert.Contains("16384", Assert.Single(scene.Renderer.Warnings));
        gpu.CheckDebugLayer();
    }

    [Theory]
    [InlineData("RENDERCOLORTARGET", "int Width = 20000; int Height = 4;", 16384, 4)]
    [InlineData("RENDERCOLORTARGET", "int2 Dimensions = {4, 0};", 4, 1)]
    [InlineData("RENDERCOLORTARGET", "int Width = 3; int Height = -7;", 3, 1)]
    [InlineData("OFFSCREENRENDERTARGET", "float2 ViewportRatio = {1000, 0.25};", 16384, 4)]
    public void HugeTarget_IsClamped(string semantic, string size, int width, int height)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}
            texture2D A : {{semantic}} < {{size}} >;
            float4 One = {1, 0, 0, 1};
            float4 ps() : COLOR0 { return float4(1, 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=A; ClearSetColor=One; Clear=Color; RenderColorTarget0=; Pass=P;"; > { pass P { {{Pass("ps()")}} } }
            """);
        Assert.Equal([Red], scene.Render());
        Assert.Contains($"{width}x{height}", Assert.Single(scene.Renderer.Warnings));
        Assert.Contains(scene.Renderer.Log.Events.OfType<LogClear>(), clear => clear.Targets[0] is { } target && (target.Width, target.Height) == (width, height));
        gpu.CheckDebugLayer();
    }

    /// <summary>Simulated: DX12 answers as if its memory were full. The effect keeps its place, and the next frame has it.</summary>
    [Fact]
    public void OutOfVideoMemory_SaysSo()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", Counter(), right: 0);
        scene.Render();
        scene.Add("b.pmx", Counter("int Width = 77; int Height = 4;"), left: 0);
        gpu.Gpu.Creating = (width, _) => throw (width == 77 ? new SharpGenException(new Result(unchecked((int)Gpu.OutOfMemory))) : new InvalidOperationException());
        try
        {
            for (var i = 0; i < 2; i++)
            {
                var error = Assert.Throws<GpuException>(() => scene.Render());
                Assert.Equal(GpuProblem.OutOfMemory, error.Problem);
                Assert.Contains("メモリー不足", error.Message);
            }
        }
        finally
        {
            gpu.Gpu.Creating = null;
        }

        Assert.Empty(scene.Renderer.Warnings);
        Assert.Equal(["20 0 0", "10 0 0"], scene.Render(0.25f, 0.75f));
        gpu.CheckDebugLayer();
    }

    /// <summary>A single picture that does not fit any more can be done without.</summary>
    [Fact]
    public void PictureWithoutMemory_SaysSo()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.png");
        PngWriter.Save(file, TestImages.Solid(2, 2, 0, 128, 0));
        List<string> warnings = [];
        using var textures = new TextureFiles(gpu.Gpu, warnings.Add);
        gpu.Gpu.Creating = (_, _) => throw new SharpGenException(new Result(unchecked((int)Gpu.OutOfMemory)));
        try
        {
            Assert.Null(textures.Load(file, SmallerLevels.None));
        }
        finally
        {
            gpu.Gpu.Creating = null;
        }

        var warning = Assert.Single(warnings);
        Assert.True(warning.Contains("メモリー不足") && warning.Contains("a.png"), warning);
        gpu.CheckDebugLayer();
    }

    /// <summary>The near strip is drawn first, the far one over it, into a texture without antialiasing. Shows what is near its right lower corner.</summary>
    private static string TwoDepths(int size, string clear) => $$"""
        float4 at(float4 p : POSITION, uniform float z) : POSITION { return float4(p.xy, z, 1); }
        texture2D A : RENDERCOLORTARGET < {{(size > 0 ? $"int Width = {size}; int Height = {size};" : "")}} >;
        sampler S = sampler_state { texture = <A>; };
        float4 color(uniform float r, uniform float g) : COLOR0 { return float4(r, g, 0, 1); }
        float4 show() : COLOR0 { return tex2D(S, 0.9); }
        technique T < string Script = "RenderColorTarget0=A; Clear=Color; {{clear}} Pass=Near; Pass=Far; RenderColorTarget0=; Clear=Depth; Pass=Show;"; > {
          pass Near { {{Pass("color(1, 0)", "at(0.3)")}} }
          pass Far { {{Pass("color(0, 1)", "at(0.6)")}} }
          pass Show { {{Pass("show()", "at(0.1)")}} }
        }
        """;

    /// <summary>An effect with a larger texture comes while everything else stays: its depth buffer has to grow with it.</summary>
    [Fact]
    public void Antialias_LargerSingleSampleTarget_ComesLater()
    {
        using var scene = new FxScene(gpu) { Antialias = true };
        scene.Add("a.pmx", TwoDepths(0, "Clear=Depth;"));
        Assert.Equal([Red], scene.Render());
        scene.Add("b.pmx", TwoDepths(1000, "Clear=Depth;"));

        // What a graphics card does outside of a depth buffer that is too small is its own affair, so the picture alone would not tell.
        List<(int, int)> made = [];
        gpu.Gpu.Creating = (width, height) => made.Add((width, height));
        try
        {
            Assert.Equal([Red], scene.Render());
        }
        finally
        {
            gpu.Gpu.Creating = null;
        }

        Assert.Equal([(1000, 1000), (1000, 1000)], made);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The depth buffer that is set has eight samples, the texture has one. The far strip must stay behind the near one, also in a texture larger than the window and when the script leaves the clearing to MMD.
    /// </summary>
    [Theory]
    [InlineData(false, 0, "Clear=Depth;")]
    [InlineData(true, 0, "Clear=Depth;")]
    [InlineData(true, 0, "")]
    [InlineData(true, 1000, "Clear=Depth;")]
    public void Antialias_SingleSampleTarget_HasDepth(bool isAntialiased, int size, string clear)
    {
        using var scene = new FxScene(gpu) { Antialias = isAntialiased };
        scene.Add("a.pmx", TwoDepths(size, clear));
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.Equal([Red], scene.Render());
        }

        Assert.Empty(scene.Renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    /// <summary>While a project is stopped, the clock counts for what does not ask for SyncInEditMode.</summary>
    [Theory]
    [InlineData("TIME", "", 0.2f, 0.4f)]
    [InlineData("TIME", "< bool SyncInEditMode = true; >", 0.2f, 0.2f)]
    [InlineData("ELAPSEDTIME", "< bool SyncInEditMode = false; >", 0.6f, 0.8f)]
    [InlineData("ELAPSEDTIME", "< bool SyncInEditMode = true; >", 0.6f, 0.6f)]
    public void Time_FollowsTheClock_WhileStopped(string semantic, string notes, float playing, float stopped)
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", $$"""
            {{Vs}}
            float T : {{semantic}} {{notes}};
            float4 ps() : COLOR0 { return float4(T, 0, 0, 1); }
            technique Main { pass P { {{Pass("ps()")}} } }
            """);
        var state = scene.Frame();
        Assert.Equal($"{playing * 255} 0 0", Halves(scene.Renderer, State(null))[0]);
        Assert.Equal($"{stopped * 255} 0 0", Halves(scene.Renderer, State(new ClockTime(0.4f, 0.8f)))[0]);
        gpu.CheckDebugLayer();

        FrameState State(ClockTime? clock) => new()
        {
            Camera = state.Camera, Light = state.Light, Objects = state.Objects, Width = state.Width, Height = state.Height, Time = 0.2f, Elapsed = 0.6f, Clock = clock,
        };
    }
}
