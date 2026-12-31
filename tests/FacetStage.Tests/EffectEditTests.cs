using System.Collections.Immutable;
using System.Numerics;
using System.Text;
using FacetStage.Compare;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>Which effects a project uses: how it is edited, what the objects get by themselves, and that drawing, saving and the window say the same.</summary>
[Collection(GpuCollection.Name)]
public sealed class EffectEditTests(GpuFixture gpu)
{
    private const string Main = EmmTab.MainName;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>One colour on the whole screen, whatever the model looks like.</summary>
    internal static string Fills(string color, string head = "") => head + FxScene.Vs + FxScene.ScreenVs + $$"""
        float4 ps() : COLOR0 { return float4({{color}}, 1); }
        technique T < string MMDPass = "object"; string Script = "Pass=P;"; > {
          pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); }
        }
        technique Ss < string MMDPass = "object_ss"; string Script = "Pass=P;"; > {
          pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); }
        }
        """;

    /// <summary>The red of the screen grows by 10 with each picture.</summary>
    private const string Counts = FxScene.Vs + FxScene.ScreenVs + """
        texture2D Sum : RENDERCOLORTARGET < string Format = "A8R8G8B8"; >;
        sampler S = sampler_state { texture = <Sum>; };
        float4 add() : COLOR0 { return float4(10 / 255.0, 0, 0, 1); }
        float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r, 0, 0, 1); }
        technique T < string MMDPass = "object_ss"; string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
          pass Add < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 add(); }
          pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 show(); }
        }
        """;

    private static string Write(TempFolder folder, string name, string text) => folder.Write(name, Encoding.UTF8.GetBytes(text));

    /// <summary>At the edges the screen of an effect, which lies half a pixel off, is mixed with the background.</summary>
    private static int Middle(int width, int height) => ((height / 2 * width) + (width / 2)) * 4;

    private static byte[] Written(EmmData list)
    {
        var stream = new MemoryStream();
        EmmWriter.Write(stream, list);
        return stream.ToArray();
    }

    private static string[] Lines(EmmData list) => Cp932.Encoding.GetString(Written(list)).Split("\r\n");

    private static string[] LinesOf(EmmTab tab, string id) => [.. Lines(new EmmData { Version = 3, Objects = [], Warnings = [], Tabs = [tab with { Name = Main, Owner = "", Default = null, Entries = [.. tab.Entries.Where(e => e.Id == id)] }] }).Where(l => l.StartsWith(id, StringComparison.Ordinal))];

    internal const string MapOfMain = "texture Map : OFFSCREENRENDERTARGET < string Description = \"m\"; string DefaultEffect = \"self=hide; *=main_default;\"; >;\n";

    private static void Save(TempFolder folder, string file, ProjectContent content) =>
        Assert.True(new ProjectSaver(folder.Path).Save(file, content.Document, content.Effects, new FoundFiles(new Dictionary<string, string>())).Done);

    private byte[] Picture(Project project)
    {
        Shown(project, out var picture);
        return picture;
    }

    /// <summary>A project as the window has it.</summary>
    private static async Task<(Editor Editor, EditSession Edit)> Editing(PlayerSession session, LoadFilesTests.Screen screen, TempFolder folder, string file)
    {
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken));
        screen.WaitForPictures(2, session);
        var project = session.Project!;
        var edit = new EditSession(project.Document, project.Effects);
        var editor = new Editor(session, null, () => [], () => (0, 0, 0), (document, _) => document.CameraNow);
        editor.Take(new OpenProject(project, edit, new ProjectSaver(folder.Path), session.Playback!) { File = file, Mmd = folder.Path, View = new SavedView(project.Document, null, null) });
        return (editor, edit);
    }

    private static Project Open(TempFolder folder, string file) => Project.Load(file, new AssetLocator(folder.Path, file));

    private static ProjectContent ContentOf(Project project) => new(project.Document, project.Effects);

    private static Project After(Project project, ProjectContent content) => project.For(content.Document, content.Effects);

    /// <summary>Two pictures of its own, and what the window hears of the effects then.</summary>
    private EffectsInUse Shown(Project project) => Shown(project, out _);

    private EffectsInUse Shown(Project project, out byte[] picture)
    {
        using var renderer = new FrameRenderer(gpu.Gpu);
        var player = new ProjectPlayer(project) { Size = (96, 54) };
        renderer.Render(player.Evaluate(0, playing: true));
        picture = gpu.Gpu.ReadBack(renderer.Render(player.Evaluate(0, playing: true)));
        return new EffectsInUse(project, renderer.EffectsByThemselves!);
    }

    /// <summary>A model that is written as "a.pmm", with the effect beside it.</summary>
    private static string OneModel(TempFolder folder, string? effect = null)
    {
        var file = folder.Write("a.pmd", SmallPmd.WritePendulum());
        if (effect is not null)
        {
            Write(folder, "a.fx", effect);
        }

        return folder.Write("a.pmm", PmmWriter.Write(new Motions.Project { Models = { new ProjectModel(ModelInfo.Load(file), file) } }));
    }

    /// <summary>Two equal models that are written as "a.pmm", the first with the effect beside it.</summary>
    private static Project TwoModels(TempFolder folder, string? effect = null, string? second = null)
    {
        var project = Open(folder, OneModel(folder, effect));
        var file = folder.Write("b.pmd", SmallPmd.WritePendulum());
        if (second is not null)
        {
            Write(folder, "b.fx", second);
        }

        return project.For(ModelEdits.AddModel(project.Document, file, ModelLoader.Load(file)), null);
    }

    /// <summary>Each step of the recording, made on the list that MME wrote before it, gives byte for byte the list that MME wrote after it.</summary>
    [Fact]
    public void Assign_IsWhatMmeSaves()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Assign);
        var project = ProjectFiles.Open(recording.PathOf("after.pmm"));
        var automatic = Shown(project).Automatic;
        var parts = Path.GetDirectoryName(recording.Assignments("after").Objects[0].File)!;
        var content = new ProjectContent(project.Document, recording.Assignments("after"));
        Assert.Same(content.Effects, EffectEdits.Complete(content, automatic));
        string Part(string name) => Path.Combine(parts, name + ".fx");

        Is("after_2", c => EffectEdits.Assign(c, Main, "Pmd2", null, Part("red"), automatic));
        Is("after_3", c => EffectEdits.Assign(c, Main, "Pmd2", 2, Part("green"), automatic));
        Is("after_4", c => EffectEdits.Hide(c, Main, "Pmd2", 4, false, automatic));
        Is("after_5", c => EffectEdits.Hide(c, Main, "Pmd2", null, false, automatic));
        Is("after_6", c => EffectEdits.Hide(c, Main, "Pmd2", null, true, automatic));
        Is("after_7", c => EffectEdits.Remove(c, Main, "Pmd2", null, automatic));
        Is("after_8", c => EffectEdits.Reset(c, Main, "Pmd2", automatic));
        Is("after_9", c => EffectEdits.SetDefault(c, Main, EmmEffect.File, Part("blue"), automatic));
        Is("after_10", c => EffectEdits.Reset(c, Main, "Pmd3", automatic));
        Is("after_11", c => EffectEdits.Assign(c, "MapA(1)", "Pmd2", null, Part("yellow"), automatic));
        Is("after_12", c => EffectEdits.Hide(EffectEdits.Reset(c, "MapA(1)", "Pmd2", automatic), "mapz", "Pmd2", null, false, automatic));
        Assert.Equal(File.ReadAllBytes(recording.PathOf("assign_saved.emm")), Written(EffectEdits.Complete(content, automatic)));

        // And loaded as the settings of a project that has others.
        var replaced = EffectEdits.ReplaceAll(new ProjectContent(project.Document, recording.Assignments("after")), recording.Assignments("after_12"), automatic);
        Assert.Equal(File.ReadAllBytes(recording.PathOf("after_12.emm")), Written(replaced.Effects!));

        void Is(string file, Func<ProjectContent, ProjectContent> edit)
        {
            content = edit(content);
            Assert.Equal(Cp932.Encoding.GetString(File.ReadAllBytes(recording.PathOf(file + ".emm"))), Cp932.Encoding.GetString(Written(content.Effects!)));
        }
    }

    /// <summary>The first that MME saved after it had opened a list that says less and has other numbers. The target within a target is not drawn by FacetStage alone, so nothing speaks of it.</summary>
    [Fact]
    public void Complete_IsWhatMmeSaves()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Assign);
        var (project, expected) = (ProjectFiles.Open(recording.PathOf("before.pmm")), recording.Assignments("after"));
        var shown = Shown(project, out var before);

        var list = EffectEdits.Complete(ContentOf(project), shown.Automatic);

        Assert.Equal(expected.Objects, list.Objects);
        Assert.Equal(expected.Tabs[0].Default, list.Tabs[0].Default);
        Assert.Equal(expected.Tabs[0].Entries, list.Tabs[0].Entries);
        Assert.Equal([("MapM", "Acs1"), ("MapZ", "Acs1"), ("MapA", "Acs5")], list.Tabs.Skip(1).Select(t => (t.Name, t.Owner)));
        Assert.All(list.Tabs.Skip(1), tab => Assert.Equal(expected.Tabs.Single(t => t.Owner == tab.Owner && t.Name.StartsWith(tab.Name, StringComparison.Ordinal)).Entries, tab.Entries));
        Assert.Equal(["MapZ", "MapM", "MapA"], shown.Targets.Select(t => t.Name));

        // Drawing does not see it. And with the list of MME the tab of the main screen has the number.
        Shown(After(project, new ProjectContent(project.Document, list)), out var after);
        Assert.Equal(before, after);
        Assert.Equal([("MapZ", "Acs1"), ("MapM", "Acs1"), ("MapA(1)", "Acs5")], Shown(ProjectFiles.Open(recording.PathOf("after.pmm"))).Targets.Select(t => (t.Name, t.Owner)));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Assign_OneMaterial()
    {
        using var folder = new TempFolder();
        var project = ProjectFiles.Open(OutputRecordings.Get(OutputRecipes.Assign).PathOf("after.pmm"));
        var fx = Write(folder, "x.fx", FxScene.Solid("0, 1, 0, 1"));
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd2", 3, fx);
        Assert.Equal(["Pmd2 = none", $"Pmd2[3] = {fx}"], LinesOf(content.Effects!.Tabs[0], "Pmd2"));

        var shown = Shown(After(project, content));
        Assert.Equal(new EffectInUse(EmmEffect.File, fx, true, false, null), shown.Of(Main, "Pmd2", 3));
        Assert.Equal(new EffectInUse(EmmEffect.None, null, true, true, null), shown.Of("Main", "Pmd2", 2));
        Assert.Equal(new EffectInUse(EmmEffect.None, null, true, true, null), shown.Of(Main, "Pmd2", null));
        Assert.Equal((null, null, null), (shown.Of(Main, "Pmd2", 999), shown.Of(Main, "Pmd9", null), shown.Of("nothing", "Pmd2", null)));

        // What cannot be is refused, with a reason.
        void Refused(string says, Func<ProjectContent, ProjectContent> edit) => Assert.Contains(says, Assert.Throws<EditException>(() => edit(content)).Message);
        Refused("材質の番号 99", c => EffectEdits.Assign(c, Main, "Pmd2", 99, fx));
        Refused("材質の番号 -1", c => EffectEdits.Hide(c, Main, "Pmd2", -1, false));
        Refused("作品にありません", c => EffectEdits.Assign(c, Main, "Acs2", null, fx));
        Refused("タブ", c => EffectEdits.Assign(c, "MapB", "Pmd2", null, fx));
        Refused("DirectX 9専用", c => EffectEdits.Assign(c, Main, "Pmd2", null, @"C:\a\b.FXO"));
        Refused("ではありません", c => EffectEdits.Assign(c, Main, "Pmd2", null, @"C:\a\b.txt"));
        Refused("ネットワーク", c => EffectEdits.Assign(c, Main, "Pmd2", null, @"\\server\b.fx"));
        Refused("(default)", c => EffectEdits.SetDefault(c, "MapZ", EmmEffect.None, null));
        var empty = project.Document with { Models = project.Document.Models.SetItem(0, project.Document.Models[0] with { Data = new ModelData() }) };
        Refused("頂点がない", c => EffectEdits.Assign(c with { Document = empty }, Main, "Pmd2", null, fx));
        foreach (var ending in new[] { ".fxsub", ".FXM" })
        {
            Assert.EndsWith(ending, EffectEdits.Assign(content, Main, "Pmd2", null, @"C:\a" + ending).Effects!.Tabs[0].Find("Pmd2")!.File);
        }

        // Below MMD's folder from there on, which only one with that folder can know.
        var inside = Path.Combine(project.MmdFolder, "UserFile", "x.fx");
        Assert.Equal(@"UserFile\x.fx", EffectEdits.Assign(content, Main, "Pmd2", null, inside, new AutomaticEffects([], [new EmmTab(Main, "", null, [])], project.MmdFolder)).Effects!.Tabs[0].Find("Pmd2")!.File);
    }

    [Fact]
    public void Hide_ThenShow_KeepsTheEffect()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("1, 0, 0"));
        var first = Shown(project, out var picture);
        var content = ContentOf(project);

        var hidden = EffectEdits.Hide(content, Main, "Pmd1", null, false, first.Automatic);
        var shown = Shown(After(project, hidden), out var without);
        Assert.NotEqual(picture, without);
        Assert.Equal(first.Of(Main, "Pmd1", 0)! with { IsShown = false, IsAutomatic = false }, shown.Of(Main, "Pmd1", 0));

        var again = EffectEdits.Hide(hidden, Main, "Pmd1", null, true, shown.Automatic);
        Assert.Equal(first.Of(Main, "Pmd1", 0), Shown(After(project, again), out var back).Of(Main, "Pmd1", 0));
        Assert.Equal(picture, back);
        gpu.CheckDebugLayer();
    }

    /// <summary>MMD opened the models without a list, then all had magenta, and three were reset (after and after_3).</summary>
    [Fact]
    public void Reset_TakesEmdBeforeFx()
    {
        var recording = OutputRecordings.Get(OutputRecipes.EmdBeside);
        var opened = ProjectFiles.Open(recording.PathOf("before.pmm"));
        Assert.Null(opened.Effects);
        Assert.Equal(Written(recording.Assignments("after")), Written(EffectEdits.Complete(ContentOf(opened), Shown(opened).Automatic)));

        var project = ProjectFiles.Open(recording.PathOf("before_3.pmm"));
        var automatic = Shown(project).Automatic;
        var content = ContentOf(project);
        foreach (var id in new[] { "Pmd1", "Pmd2", "Pmd3" })
        {
            content = EffectEdits.Reset(content, Main, id, automatic);
        }

        Assert.Equal(Written(recording.Assignments("after_3")), Written(content.Effects!));

        // The material of the .emd is as in the file again, another one stays.
        content = EffectEdits.Assign(EffectEdits.Assign(content, Main, "Pmd2", 5, @"C:\x.fx", automatic), Main, "Pmd2", 1, @"C:\x.fx", automatic);
        content = EffectEdits.Reset(content, Main, "Pmd2", automatic);
        Assert.Equal((@"C:\x.fx", "yellow.fx"), (content.Effects!.Tabs[0].Find("Pmd2", 1)!.File, Path.GetFileName(content.Effects.Tabs[0].Find("Pmd2", 5)!.File)));

        // Who has neither gets the "Default" (after_2).
        var two = ProjectFiles.Open(recording.PathOf("after_2.pmm"));
        two = two.For(two.Document, recording.Assignments("before_2"));
        Assert.Equal(Written(recording.Assignments("after_2")), Written(EffectEdits.Complete(ContentOf(two), Shown(two).Automatic)));
    }

    /// <summary>The picture of MMD in which the .emm says magenta for the whole model and the .emd yellow for one material.</summary>
    [Fact]
    public void Load_ModelWithEmd()
    {
        var recording = OutputRecordings.Get(OutputRecipes.EmdBeside);
        foreach (var (file, picture) in new[] { ("before", "pic_named.bmp"), ("before_3", "pic_named_emm.bmp") })
        {
            var project = ProjectFiles.Open(recording.PathOf(file + ".pmm"));
            var expected = recording.Picture(picture);
            using var renderer = new FrameRenderer(gpu.Gpu);
            var actual = gpu.Gpu.ReadImage(renderer.Render(new ProjectPlayer(project) { Size = (expected.Width, expected.Height) }.Evaluate(0, playing: true)));
            var result = ImageCompare.Compare(expected, actual, ProjectPictureTests.Mask(expected, actual));
            TestContext.Current.TestOutputHelper!.WriteLine($"{picture}: {result}");
            Assert.True(result is { MaskedMean: <= 2, WorstBlock: <= 12, MaskPixels: > 0 }, $"{picture}: {result}");

            // The one with only an .emd, and the one with an .fx too.
            var shown = new EffectsInUse(project, renderer.EffectsByThemselves!);
            foreach (var id in new[] { "Pmd2", "Pmd3" })
            {
                Assert.Equal(("yellow.fx", file == "before" ? "green.fx" : "magenta.fx"), (Path.GetFileName(shown.Of(Main, id, 5)!.File), Path.GetFileName(shown.Of(Main, id, 4)!.File)));
                Assert.Equal((true, file == "before"), (shown.Of(Main, id, 5)!.IsAutomatic, shown.Of(Main, id, null)!.IsAutomatic));
            }
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>Where an effect says main_default, the .emd counts as on the main screen, also for single materials and what is hidden, and the lines of that tab lie over it.</summary>
    [Fact]
    public void Emd_CountsForMainDefault()
    {
        const string owner = "texture Map : OFFSCREENRENDERTARGET < string Description = \"a map\"; string DefaultEffect = \"self=hide; *=main_default;\"; >;\n";
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("0, 0, 1", owner), Fills("1, 0, 0"));
        var own = Write(folder, "own.fx", Fills("0, 1, 0"));
        folder.Write("b.emd", PmmWriter.Bytes("[Info]\r\nVersion = 3\r\n\r\n[Effect]\r\nObj = own.fx\r\nObj[0].show = false\r\nObj[999] = own.fx\r\nObj[1] = none\r\n\r\n"));
        project = After(project, ContentOf(project));
        Assert.Contains(project.Warnings, w => w.Contains("b.emd", StringComparison.Ordinal) && w.Contains("材質", StringComparison.Ordinal));

        var shown = Shown(project);
        Assert.Equal(new OffscreenTab("Map", "a map", "Pmd1") { DefaultEffect = "self=hide; *=main_default; " }, Assert.Single(shown.Targets));
        foreach (var tab in new[] { Main, "Map" })
        {
            Assert.Equal((EmmEffect.File, own, true), shown.Of(tab, "Pmd2", null) is { } whole ? (whole.Effect, whole.File, whole.IsShown) : default);
            Assert.False(shown.Of(tab, "Pmd2", 0)!.IsShown);
        }

        Assert.False(shown.Of("Map", "Pmd1", null)!.IsShown);
        var content = EffectEdits.Assign(ContentOf(project), "Map", "Pmd2", null, Path.Combine(folder.Path, "b.fx"), shown.Automatic);
        var after = Shown(After(project, content));
        Assert.Equal((Path.Combine(folder.Path, "b.fx"), false), (after.Of("Map", "Pmd2", null)!.File, after.Of("Map", "Pmd2", 0)!.IsShown));
        Assert.Equal(own, after.Of(Main, "Pmd2", null)!.File);
        gpu.CheckDebugLayer();
    }

    /// <summary>ASSUMED: with an .emd the effect of the same name does not count, also when the .emd says nothing of the whole model.</summary>
    [Fact]
    public void Emd_OfMaterialsOnly_LeavesTheDefault()
    {
        using var folder = new TempFolder();
        folder.Write("a.emd", "[Effect]\r\nObj[0].show = true\r\n"u8.ToArray());
        var project = TwoModels(folder, Fills("1, 0, 0"));
        Shown(project, out var picture);
        File.Delete(Path.Combine(folder.Path, "a.fx"));
        Shown(After(project, ContentOf(project)), out var without);
        Assert.Equal(without, picture);
        File.Delete(Path.Combine(folder.Path, "a.emd"));
        Write(folder, "a.fx", Fills("1, 0, 0"));
        Shown(After(project, ContentOf(project)), out var with);
        Assert.NotEqual(with, picture);
        gpu.CheckDebugLayer();
    }

    /// <summary>What is drawn in the target itself, and not only what is said about it.</summary>
    [Fact]
    public void Emd_IsDrawnInMainDefault()
    {
        const string owner = "texture2D Map : OFFSCREENRENDERTARGET < string DefaultEffect = \"self=hide; *=main_default;\"; string Format = \"A8R8G8B8\"; float4 ClearColor = {0, 0, 0, 1}; >;\n";
        using var folder = new TempFolder();
        var shows = owner + "sampler M = sampler_state { texture = <Map>; };\n" + FxScene.Vs + FxScene.ScreenVs + """
            float4 ps() : COLOR0 { return tex2D(M, 0.5); }
            technique T < string MMDPass = "object_ss"; string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
            """;
        var project = TwoModels(folder, shows, Fills("1, 0, 0"));

        // The model with the map is drawn last.
        project = After(project, new ProjectContent(ModelEdits.SetDrawOrder(project.Document, [1, 0]), null));
        Assert.Equal((255, 0, 0), Color(project));
        Write(folder, "own.fx", Fills("0, 1, 0"));
        folder.Write("b.emd", "[Effect]\r\nObj = own.fx\r\n"u8.ToArray());
        project = After(project, ContentOf(project));
        Assert.Equal((0, 255, 0), Color(project));

        // The hand's effect on the main screen does not count there, and one of the tab does.
        var blue = Write(folder, "blue.fx", Fills("0, 0, 1"));
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd1", null, blue);
        Assert.Equal((0, 255, 0), Color(After(project, content)));
        content = EffectEdits.Assign(ContentOf(project), "Map", "Pmd1", null, blue, Shown(project).Automatic);
        Assert.Equal((0, 0, 255), Color(After(project, content)));
        content = EffectEdits.Hide(content, "Map", "Pmd1", null, false);
        Assert.Equal((0, 0, 0), Color(After(project, content)));
        gpu.CheckDebugLayer();

        (int, int, int) Color(Project project)
        {
            Shown(project, out var picture);
            var at = Middle(96, 54);
            return (picture[at + 2], picture[at + 1], picture[at]);
        }
    }

    [Fact]
    public void Emd_ToAnotherModel_SkipsMissingMaterials()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Emd);
        var project = ProjectFiles.Open(recording.PathOf("after.pmm"));
        var automatic = Shown(project).Automatic;
        var content = ContentOf(project);
        foreach (var file in Directory.GetFiles(recording.Folder, "*.emd", SearchOption.AllDirectories))
        {
            using var stream = File.OpenRead(file);
            var (emd, folder) = (EmdReader.Read(stream), Path.GetDirectoryName(file)!);

            // What is saved again in the same folder is the same file, byte for byte.
            foreach (var tab in new[] { Main, "MapZ" })
            {
                var after = EffectEdits.ApplyEmd(content, tab, "Pmd2", emd, folder, automatic);
                var written = new MemoryStream();
                EmdWriter.Write(written, EffectEdits.EmdOf(after, tab, "Pmd2", folder, automatic));
                Assert.Equal(Cp932.Encoding.GetString(File.ReadAllBytes(file)), Cp932.Encoding.GetString(written.ToArray()));
                Assert.Equal(LinesOf(content.Effects!.Tabs[0], "Acs1"), LinesOf(after.Effects!.Tabs[0], "Acs1"));
            }
        }

        // The same effects in two folders differ only by how the places are written (emd_paths and beside_paths).
        var beside = Path.Combine(recording.Folder, "モデル");
        var paths = EffectEdits.ApplyEmd(content, Main, "Pmd2", Emd(Path.Combine(beside, "beside_paths.emd")), beside, automatic);
        Assert.Equal(Emd(recording.PathOf("emd_paths.emd")).Tab.Entries, EffectEdits.EmdOf(paths, Main, "Pmd2", recording.Folder, automatic).Tab.Entries);

        var few = EffectEdits.ApplyEmd(content, Main, "Pmd2", Of((null, "a.fx"), (1, "b.fx"), (999, "c.fx"), (int.MaxValue, @"..\..\..\..\..\..\..\..\..\..\..\..\d.fx")), @"C:\m\n", automatic);
        Assert.Equal([@"Pmd2 = C:\m\n\a.fx", @"Pmd2[1] = C:\m\n\b.fx"], LinesOf(few.Effects!.Tabs[0], "Pmd2"));
        Assert.Equal(@"C:\d.fx", EffectEdits.ApplyEmd(content, Main, "Pmd2", Of((null, @"..\..\..\..\..\..\..\..\d.fx")), @"C:\m\n", automatic).Effects!.Tabs[0].Find("Pmd2")!.File);
        Assert.Contains("ネットワーク", Assert.Throws<EditException>(() => EffectEdits.ApplyEmd(content, Main, "Pmd2", Of((null, @"\\server\a.fx")), @"C:\m", automatic)).Message);
        Assert.Throws<EditException>(() => EffectEdits.ApplyEmd(content, Main, "Pmd2", Of((999, "a.fx")), @"C:\m", automatic));

        static EmdData Emd(string file)
        {
            using var stream = File.OpenRead(file);
            return EmdReader.Read(stream);
        }

        static EmdData Of(params (int? Material, string File)[] lines) =>
            new(new EmmTab(Main, "", null, [.. lines.Select(l => new EmmEntry(EmdData.Id, l.Material, EmmEffect.File, l.File, null))]), []);
    }

    /// <summary>Whatever stands in an .emd that came with a model, the project opens.</summary>
    [Fact]
    public void Emd_Damaged_ProjectOpens()
    {
        using var folder = new TempFolder();
        var file = OneModel(folder, Fills("1, 0, 0"));
        var up = string.Concat(Enumerable.Repeat(@"..\", 500));
        foreach (var (emd, says) in new (byte[], string)[]
        {
            (new byte[EmdReader.MaxSize + 1], "a.emd"), ([0xFF, 0x81, 0, 1, 2, 3], ""), ([.. "[Effect]\nObj = \x01\x02?*.fx"u8], "使えない文字"), ([.. "[Effect]\nObj = \\\\server\\x.fx"u8], "ほかのPC"),
            (Encoding.ASCII.GetBytes($"[Effect]\nObj = {up}gone.fx"), "gone.fx"), ([.. "[Effect]\nObj[4000000000] = a.fx\nObj[70000] = a.fx\nObj ="u8], ""),
        })
        {
            folder.Write("a.emd", emd);
            var project = Open(folder, file);
            Assert.Contains(project.Warnings, w => w.Contains(says, StringComparison.Ordinal));
            var shown = Shown(project);
            Assert.NotNull(shown.Of(Main, "Pmd1", 0));

            // An effect that is not there is said beside the object too.
            Assert.Equal(says is "使えない文字" or "ほかのPC" or "gone.fx", shown.Of(Main, "Pmd1", null)!.Error is not null);
            Assert.NotEmpty(Lines(EffectEdits.Complete(ContentOf(project), shown.Automatic)));
        }

        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Assign_UndoIsExact()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("1, 0, 0"));
        var automatic = Shown(project, out var first).Automatic;
        var fx = Write(folder, "x.fx", Fills("0, 1, 0"));
        var session = new EditSession(project.Document, project.Effects);
        session.Do("割り当て", c => EffectEdits.Assign(EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic), Main, "Pmd2", null, fx, automatic));
        var after = session.Effects;
        Assert.True(session.IsChanged);
        Assert.Equal(["x.fx", "x.fx"], after!.Tabs[0].Entries.Select(e => e.File));
        session.Do("同じ", c => EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic));
        Assert.Same(after, session.Effects);

        // Both were one step.
        Assert.True(session.Undo());
        Assert.Null(session.Effects);
        Assert.Same(project.Document, session.Document);
        Assert.False(session.IsChanged);
        Shown(After(project, new ProjectContent(session.Document, session.Effects)), out var back);
        Assert.Equal(first, back);
        Assert.True(session.Redo());
        Assert.Same(after, session.Effects);
        Assert.Throws<EditException>(() => session.Do("だめ", c => EffectEdits.Assign(c, Main, "Pmd1", null, "x.fxo", automatic)));
        Assert.Same(after, session.Effects);
    }

    /// <summary>Another effect for one model, back again and once more: the other goes on with what it has, and no physics begins anew.</summary>
    [Fact]
    public void Assign_KeepsWhatOthersGathered()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, null, Counts);
        var fx = Write(folder, "x.fx", Fills("0, 1, 0"));
        using var renderer = new FrameRenderer(gpu.Gpu);
        var player = new ProjectPlayer(project) { Size = (32, 18) };
        Assert.Equal(10, Red());
        Assert.Equal(20, Red());
        var physics = player.Physics;
        var automatic = new EffectsInUse(project, renderer.EffectsByThemselves!).Automatic;
        var after = After(project, EffectEdits.Assign(ContentOf(project), Main, "Pmd1", null, fx, automatic));
        player.Use(after);
        Assert.Equal(30, Red());
        Assert.Contains(player.Evaluate(0, playing: true).Objects[0].Effects, e => e.File == fx);
        player.Use(After(after, ContentOf(project)));
        Assert.DoesNotContain(player.Evaluate(0, playing: true).Objects[0].Effects, e => e.File == fx);
        Assert.Equal(40, Red());
        player.Use(After(after, ContentOf(after)));
        Assert.Equal(50, Red());
        Assert.Same(physics, player.Physics);
        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();

        int Red() => gpu.Gpu.ReadBack(renderer.Render(player.Evaluate(0, playing: true)))[Middle(32, 18) + 2];
    }

    [Fact]
    public void Assign_BrokenEffect_DrawsStandard()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var automatic = Shown(project, out var standard).Automatic;
        var broken = Write(folder, "こわれた.fx", FxScene.Vs + "\nfloat4 ps() : COLOR0 { return nothing; }\ntechnique T < string MMDPass = \"object_ss\"; > { pass P { VertexShader = compile vs_3_0 vs(); PixelShader = compile ps_3_0 ps(); } }");
        var shown = Shown(After(project, EffectEdits.Assign(ContentOf(project), Main, "Pmd2", null, broken, automatic)), out var picture);
        Assert.Equal(standard, picture);
        var use = shown.Of(Main, "Pmd2", null)!;
        Assert.Equal((EmmEffect.File, broken, true, false), (use.Effect, use.File, use.IsShown, use.IsAutomatic));
        Assert.Contains("こわれた.fx", use.Error);
        Assert.Contains("行目", use.Error);
        Assert.Contains("nothing", use.Error);
        Assert.Null(shown.Of(Main, "Pmd1", null)!.Error);

        // One that is not there says so too.
        var gone = Path.Combine(folder.Path, "無い.fx");
        shown = Shown(After(project, EffectEdits.Assign(ContentOf(project), Main, "Pmd2", 0, gone, automatic)), out picture);
        Assert.Equal(standard, picture);
        Assert.Contains("見つかりません", shown.Of(Main, "Pmd2", 0)!.Error);
        Assert.Null(shown.Of(Main, "Pmd2", null)!.Error);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void NoEmm_BecomesOne_SamePicture()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, FxScene.Solid("1, 0, 0, 1"), Fills("0, 0, 0.5"));
        var shown = Shown(project, out var before);
        Assert.Null(project.Effects);

        var list = EffectEdits.Complete(ContentOf(project), shown.Automatic);
        Assert.Equal(["Default = none", "Pmd1 = a.fx", "Pmd2 = b.fx"], Lines(list).SkipWhile(l => l != "[Effect]").Skip(1).Where(l => l.Length > 0));
        var after = Shown(After(project, new ProjectContent(project.Document, list)), out var picture);
        Assert.Equal(before, picture);
        Assert.Equal(shown.Of(Main, "Pmd1", 0), after.Of(Main, "Pmd1", 0));

        // Also without knowing what is beside the files.
        var alone = EffectEdits.Hide(ContentOf(project), Main, "Pmd1", null, true);
        Shown(After(project, alone), out picture);
        Assert.Equal(before, picture);

        // Who has nothing beside it gets the default and follows it only as long as nothing is said.
        File.Delete(Path.Combine(folder.Path, "b.fx"));
        var bare = After(project, ContentOf(project));
        var content = EffectEdits.SetDefault(ContentOf(bare), Main, EmmEffect.File, Path.Combine(folder.Path, "a.fx"));
        Assert.EndsWith("a.fx", Shown(After(bare, content)).Of(Main, "Pmd2", null)!.File);
        content = EffectEdits.SetDefault(ContentOf(bare), Main, EmmEffect.File, Path.Combine(folder.Path, "a.fx"), Shown(bare).Automatic);
        var pinned = Shown(After(bare, content));
        Assert.Null(pinned.Of(Main, "Pmd2", null)!.File);
        Assert.EndsWith("a.fx", pinned.Of(Main, EmmTab.DefaultId, null)!.File);
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Path_NotInCp932_IsRefused()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var content = ContentOf(project);
        var error = Assert.Throws<EditException>(() => EffectEdits.Assign(content, Main, "Pmd1", null, @"C:\♥の部屋\a.fx"));
        Assert.Contains("♥", error.Message);
        Assert.Contains(@"C:\♥の部屋\a.fx", error.Message);
        Assert.Contains("♥", Assert.Throws<EditException>(() => EffectEdits.SetDefault(content, Main, EmmEffect.File, @"C:\♥.fx")).Message);

        // One that an object gets by itself does not stop the edits of others: it stays out of the list, and the object has it all the same.
        var automatic = new AutomaticEffects(Shown(project).Automatic.Objects, [new EmmTab(Main, "", null, [new EmmEntry("Pmd1", null, EmmEffect.File, @"C:\♥.fx", null)])], folder.Path);
        var after = EffectEdits.Remove(content, Main, "Pmd2", null, automatic);
        Assert.Empty(LinesOf(after.Effects!.Tabs[0], "Pmd1"));
        Assert.Contains("♥", Assert.Throws<EditException>(() => EffectEdits.EmdOf(EffectEdits.Assign(content, Main, "Pmd1", null, @"C:\a.fx") is var c
            ? c with { Effects = c.Effects! with { Tabs = [c.Effects.Tabs[0] with { Entries = [new EmmEntry("Pmd1", null, EmmEffect.File, @"C:\♥.fx", null)] }] } } : c, Main, "Pmd1", folder.Path)).Message);
    }

    [Fact]
    public void Targets_OfRay()
    {
        var ray = TestPaths.Require("rayfull:ray.x");
        using var folder = new TempFolder();
        var opened = Open(folder, OneModel(folder));
        var document = ModelEdits.AddAccessory(opened.Document, ray, ModelLoader.Load(ray));
        var shown = Shown(opened.For(document, null));

        Assert.All(shown.Targets, t => Assert.Equal(EffectEdits.IdOf(document, new ProjectObject(true, 0)), t.Owner));
        var all = shown.Targets.ToDictionary(t => t.Name, t => t.Description);
        Assert.Equal(shown.Targets.Length, all.Count);
        Assert.Equal("Material cache map for ray", all["MaterialMap"]);
        Assert.Equal(["PSSM1", "PSSM2", "PSSM3", "PSSM4"], shown.Targets.Select(t => t.Name).Where(n => n.StartsWith("PSSM", StringComparison.Ordinal)));
        Assert.All(all, t => Assert.Contains("for ray", t.Value));

        // The lines are those of a list that MME has written for ray-mmd.
        var written = EmmReader.Read(File.OpenRead(Path.Combine(PmmFiles.Recording, "UserFile", "scene3.emm")));
        Assert.Subset(all.Keys.ToHashSet(), written.Tabs.Skip(1).Select(t => t.Name).ToHashSet());
        gpu.CheckDebugLayer();
    }

    /// <summary>The way that the window goes: one step for two lines, undo, and what the session says of it.</summary>
    [Fact]
    public async Task Editor_EditsAndUndoes()
    {
        using var folder = new TempFolder();
        var (screen, file) = (new LoadFilesTests.Screen(), OneModel(folder, Fills("1, 0, 0")));
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        var changes = 0;
        session.TargetsChanged += () => Interlocked.Increment(ref changes);
        Assert.Null(session.AutomaticEffects);
        var (editor, edit) = await Editing(session, screen, folder, file);
        Assert.Equal(1, changes);
        var refused = new List<string>();
        editor.Refused += refused.Add;
        var fx = Write(folder, "map.fx", Fills("0, 1, 0", "texture Map : OFFSCREENRENDERTARGET < string Description = \"m\"; string DefaultEffect = \"*=none;\"; >;\n"));

        Assert.True(await editor.EditEffects("割り当て", (c, automatic) => EffectEdits.Assign(EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic), Main, "Pmd1", 0, fx, automatic)));
        Assert.Equal(fx, session.EffectOf(Main, "Pmd1", null)!.File);
        WaitForWord(() => Volatile.Read(ref changes), 2, screen, session);
        Assert.Equal(2, changes);
        Assert.Equal((fx, false), (session.EffectOf(Main, "Pmd1", 0)!.File, session.EffectOf(Main, "Pmd1", 0)!.IsAutomatic));
        Assert.Equal(["Map"], session.Targets.Select(t => t.Name));
        Assert.True(session.Has(edit.Document, edit.Effects));

        editor.Undo();
        Assert.True(await editor.Loading);
        Assert.Null(edit.Effects);
        Assert.Equal((Path.Combine(folder.Path, "a.fx"), true, 0), (session.EffectOf(Main, "Pmd1", 0)!.File, session.EffectOf(Main, "Pmd1", 0)!.IsAutomatic, session.Targets.Length));

        // An .emd that somebody has put there since.
        folder.Write("a.emd", "[Effect]\r\nObj = map.fx\r\n"u8.ToArray());
        Assert.True(await editor.EditEffects("リセット", (c, automatic) => EffectEdits.Reset(c, Main, "Pmd1", automatic), readsAgain: true));
        Assert.Equal(fx, session.EffectOf(Main, "Pmd1", null)!.File);
        Assert.Equal("map.fx", edit.Effects!.Tabs[0].Find("Pmd1")!.File);
        Assert.Empty(refused);
        Assert.False(await editor.EditEffects("だめ", (c, _) => EffectEdits.Assign(c, Main, "Pmd1", null, "a.fxo")));
        Assert.Single(refused);
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>A model that is not there now can have effects beside it. Nothing is written about it, so that it has them when it is there again.</summary>
    [Fact]
    public void Missing_GetsNoLines()
    {
        using var folder = new TempFolder();
        var whole = TwoModels(folder, null, Fills("1, 0, 0", "texture Map : OFFSCREENRENDERTARGET < string DefaultEffect = \"*=none;\"; >;\n"));
        var file = Path.Combine(folder.Path, "two.pmm");
        Save(folder, file, ContentOf(whole));
        Shown(Open(folder, file), out var red);
        var model = Path.Combine(folder.Path, "b.pmd");
        File.Move(model, model + ".away");

        var project = Open(folder, file);
        Assert.Single(project.Models);
        var automatic = Shown(project).Automatic;
        var fx = Write(folder, "x.fx", FxScene.Solid("0, 1, 0, 1"));
        foreach (var edit in new Func<ProjectContent, ProjectContent>[]
        {
            c => EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic), c => EffectEdits.SetDefault(c, Main, EmmEffect.File, fx, automatic), c => EffectEdits.Reset(c, Main, "Pmd2", automatic),
        })
        {
            Assert.Empty(LinesOf(edit(ContentOf(project)).Effects!.Tabs[0], "Pmd2"));
        }

        Save(folder, file, EffectEdits.Hide(ContentOf(project), Main, "Pmd1", null, true, automatic));
        File.Move(model + ".away", model);
        var shown = Shown(Open(folder, file), out var again);
        Assert.Equal(red, again);
        Assert.EndsWith("b.fx", shown.Of(Main, "Pmd2", null)!.File);
        gpu.CheckDebugLayer();
    }

    /// <summary>An .fx that comes or goes beside a model that has another effect: a reset takes what is there then.</summary>
    [Fact]
    public async Task Reset_TakesFxAsItIsNow()
    {
        using var folder = new TempFolder();
        var (screen, file) = (new LoadFilesTests.Screen(), OneModel(folder));
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        var (editor, edit) = await Editing(session, screen, folder, file);
        var fx = Write(folder, "x.fx", Fills("0, 1, 0"));
        Assert.True(await editor.EditEffects("割り当て", (c, automatic) => EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic)));

        var own = Write(folder, "a.fx", Fills("1, 0, 0"));
        screen.WaitForPictures(100, session);
        Assert.True(await editor.EditEffects("リセット", (c, automatic) => EffectEdits.Reset(c, Main, "Pmd1", automatic), readsAgain: true));
        Assert.Equal(["Pmd1 = a.fx"], LinesOf(edit.Effects!.Tabs[0], "Pmd1"));
        Assert.Equal((own, true), (session.EffectOf(Main, "Pmd1", null)!.File, session.EffectOf(Main, "Pmd1", null)!.IsAutomatic));

        Assert.True(await editor.EditEffects("割り当て", (c, automatic) => EffectEdits.Assign(c, Main, "Pmd1", null, fx, automatic)));
        File.Delete(own);
        Assert.True(await editor.EditEffects("リセット", (c, automatic) => EffectEdits.Reset(c, Main, "Pmd1", automatic), readsAgain: true));
        Assert.Equal(["Pmd1 = none"], LinesOf(edit.Effects!.Tabs[0], "Pmd1"));
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>What was assigned is there again after it was saved and opened, on the screen and for the window.</summary>
    [Fact]
    public void Saved_OpensTheSame()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("0, 0, 1", MapOfMain), Fills("1, 0, 0"));
        folder.Write("b.emd", "[Effect]\r\nObj = b.fx\r\nObj[0].show = true\r\n"u8.ToArray());
        project = After(project, ContentOf(project));
        var automatic = Shown(project).Automatic;
        var green = Write(folder, "green.fx", Fills("0, 1, 0"));
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd2", null, green, automatic);
        content = EffectEdits.Assign(content, "Map", "Pmd2", 0, green, automatic);
        content = EffectEdits.Hide(content, "Map", "Pmd2", null, false, automatic);
        content = EffectEdits.SetDefault(content, Main, EmmEffect.File, Path.Combine(folder.Path, "gone.fx"), automatic);
        var before = Shown(After(project, content), out var picture);
        Assert.NotEqual(Picture(project), picture);

        var file = Path.Combine(folder.Path, "saved.pmm");
        Save(folder, file, content);
        var after = Shown(Open(folder, file), out var again);
        Assert.Equal(picture, again);
        Assert.Equal(before.Targets, after.Targets);
        foreach (var (tab, id, material) in new[] { Main, "Map" }.SelectMany(t => new[] { "Pmd1", "Pmd2", EmmTab.DefaultId }.SelectMany(i => new int?[] { null, 0 }.Select(m => (t, i, m)))))
        {
            Assert.Equal(before.Of(tab, id, material), after.Of(tab, id, material));
        }

        Assert.NotNull(after.Of(Main, EmmTab.DefaultId, null)!.Error);
        gpu.CheckDebugLayer();
    }

    /// <summary>Two objects with a target of one name: each keeps its own lines when the other goes, or when they are drawn in another order.</summary>
    [Fact]
    public void TargetsOfOneName_KeepTheirLines()
    {
        const string map = "texture2D Map : OFFSCREENRENDERTARGET < string DefaultEffect = \"*=hide;\"; string Format = \"A8R8G8B8\"; float4 ClearColor = {0, 0, 0, 1}; >;\n";
        using var folder = new TempFolder();
        var document = TwoModels(folder, ShowsMap(map, "0", "0.5"), ShowsMap(map, "0.5", "1")).Document;
        var model = folder.Write("c.pmd", SmallPmd.WritePendulum());
        document = ModelEdits.AddModel(document, model, ModelLoader.Load(model));
        var project = Open(folder, Path.Combine(folder.Path, "a.pmm")).For(document, null);
        var shown = Shown(project);
        Assert.Equal([("Map", "Pmd1"), ("Map(1)", "Pmd2")], shown.Targets.Select(t => (t.Name, t.Owner)));
        var content = ContentOf(project);
        foreach (var (tab, color) in new[] { ("Map", "1, 0, 0"), ("Map(1)", "0, 1, 0") })
        {
            content = EffectEdits.Assign(content, tab, "Pmd3", null, Write(folder, color[0] + "" + color[3] + ".fx", Fills(color)), shown.Automatic);
        }

        Assert.Equal(((255, 0, 0), (0, 255, 0)), Halves(After(project, content)));
        var turned = ModelEdits.Do(content, d => ModelEdits.SetDrawOrder(d, [1, 0, 2]));
        Assert.Equal(((255, 0, 0), (0, 255, 0)), Halves(After(project, turned)));
        Assert.Equal(["Pmd2", "Pmd1"], new[] { "Map", "Map(1)" }.Select(n => turned.Effects!.Tabs.Single(t => t.Name == n).Owner));
        var alone = After(project, ModelEdits.Do(content, d => ModelEdits.RemoveModel(d, 0)));
        Assert.Equal((0, 255, 0), Halves(alone).Right);
        Assert.Equal([("Map(1)", "Pmd1")], Shown(alone).Targets.Select(t => (t.Name, t.Owner)));
        gpu.CheckDebugLayer();

        // Each shows its map on one half.
        static string ShowsMap(string map, string from, string to) => map + "sampler M = sampler_state { texture = <Map>; };\n" + FxScene.Vs + FxScene.ScreenVs + $$"""
            float4 ps(float2 t : TEXCOORD0) : COLOR0 { clip(t.x - {{from}}); clip({{to}} - t.x); return tex2D(M, 0.5); }
            technique T < string MMDPass = "object_ss"; string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
            """;

        ((int, int, int) Left, (int, int, int) Right) Halves(Project project)
        {
            var picture = Picture(project);
            return (At(24), At(72));

            (int, int, int) At(int x) => (picture[(((27 * 96) + x) * 4) + 2], picture[(((27 * 96) + x) * 4) + 1], picture[((27 * 96) + x) * 4]);
        }
    }

    /// <summary>MME writes neither, but a hand can: the window says what the picture shows, and an edit of something else changes nothing.</summary>
    [Theory]
    [InlineData("Default = none\r\nDefault.show = false", "")]
    [InlineData("Default = none", "Default = blue.fx")]
    [InlineData("Default = none", "Default = blue.fx\r\nDefault.show = false")]
    [InlineData("Default = none", "Default.show = true")]
    [InlineData("Default = blue.fx\r\nDefault.show = false\r\nPmd3[0].show = true", "Default = none\r\nPmd3[0].show = false")]
    public void HandwrittenDefault_WindowSaysWhatIsDrawn(string main, string map)
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, null, Fills("1, 0, 0"));
        var model = folder.Write("c.pmd", SmallPmd.WritePendulum());
        var owner = folder.Write("d.pmd", SmallPmd.WritePendulum());
        Write(folder, "blue.fx", Fills("0, 0, 1"));
        Write(folder, "own.fx", Fills("0, 1, 0"));
        Write(folder, "d.fx", Fills("1, 1, 0", MapOfMain));
        folder.Write("a.emd", "[Effect]\r\nObj = own.fx\r\n"u8.ToArray());
        var document = ModelEdits.AddModel(ModelEdits.AddModel(project.Document, model, ModelLoader.Load(model)), owner, ModelLoader.Load(owner));
        var text = "[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmd\r\nPmd2 = b.pmd\r\nPmd3 = c.pmd\r\nPmd4 = d.pmd\r\n\r\n[Effect]\r\n" + main + "\r\n\r\n[Effect@Map]\r\nOwner = Pmd4\r\n" + map + "\r\n\r\n";
        project = project.For(document, EmmReader.Read(new MemoryStream(PmmWriter.Bytes(text))));

        using var renderer = new FrameRenderer(gpu.Gpu);
        var state = new ProjectPlayer(project) { Size = (96, 54) }.Evaluate(0, playing: true);
        renderer.Render(state);
        var shown = new EffectsInUse(project, renderer.EffectsByThemselves!);
        Assert.Equal(["Map"], shown.Targets.Select(t => t.Name));
        var content = EffectEdits.Hide(ContentOf(project), Main, "Pmd4", 0, true, shown.Automatic);
        var after = Shown(After(project, content));
        foreach (var tab in new[] { Main, "Map" })
        {
            for (var i = 0; i < 4; i++)
            {
                var (use, drawn) = (shown.Of(tab, $"Pmd{i + 1}", 0)!, renderer.Effects.DrawnWith(i, 0, tab));
                Assert.Equal((tab, i, drawn.IsShown, drawn.File), (tab, i, use.IsShown, use.IsShown ? use.File : null));
                Assert.Equal((tab, i, use.IsShown, use.File), (tab, i, after.Of(tab, $"Pmd{i + 1}", 0)!.IsShown, after.Of(tab, $"Pmd{i + 1}", 0)!.File));
            }
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>A line of which nobody can say to which of two equal models it belongs is not drawn, and does not begin to count by an edit of something else.</summary>
    [Fact]
    public void Ambiguous_StaysWithoutEffect()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var file = Path.Combine(folder.Path, "b.pmd");
        var document = ModelEdits.AddModel(project.Document, file, ModelLoader.Load(file));
        Write(folder, "blue.fx", Fills("0, 0, 1"));
        project = project.For(document, EmmReader.Read(new MemoryStream(PmmWriter.Bytes("[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmd\r\nPmd7 = b.pmd\r\n\r\n[Effect]\r\nPmd7 = blue.fx\r\n\r\n"))));
        Assert.Contains(project.Warnings, w => w.Contains("Pmd7", StringComparison.Ordinal));
        var shown = Shown(project, out var before);
        Assert.Null(shown.Of(Main, "Pmd2", null)!.File);
        var content = EffectEdits.Hide(ContentOf(project), Main, "Pmd1", null, true, shown.Automatic);
        Assert.Null(Shown(After(project, content), out var after).Of(Main, "Pmd2", null)!.File);
        Assert.Equal(before, after);
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The tab of an owner that nobody can find is used for the target of its name all the same, so its lines count in the picture. No edit of something else takes them away, nor does saving.
    /// </summary>
    [Theory]
    [InlineData("d.pmd")]
    [InlineData("gone.pmd")]
    public void TabWithoutOwner_KeepsItsLines(string owner)
    {
        using var folder = new TempFolder();
        var document = TwoModels(folder).Document;
        var map = folder.Write("d.pmd", SmallPmd.WritePendulum());
        Write(folder, "blue.fx", Fills("0, 0, 1"));
        Write(folder, "d.fx", ShowsBlueOf("texture2D"));
        document = ModelEdits.AddModel(ModelEdits.AddModel(document, map, ModelLoader.Load(map)), map, ModelLoader.Load(map));
        var file = Path.Combine(folder.Path, "lost.pmm");
        Save(folder, file, new ProjectContent(document, null));
        folder.Write("lost.emm", PmmWriter.Bytes(
            $"[Info]\r\nVersion = 3\r\n\r\n[Object]\r\nPmd1 = a.pmd\r\nPmd7 = {owner}\r\n\r\n[Effect]\r\n\r\n[Effect@Map]\r\nOwner = Pmd7\r\nPmd1 = blue.fx\r\nPmd1.show = true\r\n\r\n"));
        var project = Open(folder, file);
        var shown = Shown(project, out var before);
        Assert.Equal((0, 0, 255), Color(before));
        Assert.Equal([("Map", "Pmd3"), ("Map(1)", "Pmd4")], shown.Targets.Select(t => (t.Name, t.Owner)));

        // With what the picture knows the tab gets its owner, so that it goes with that one from then on.
        var known = Same(EffectEdits.Hide(ContentOf(project), Main, "Pmd2", null, true, shown.Automatic));
        Assert.Equal(["Pmd3", "Pmd4"], known.Effects!.Tabs.Skip(1).Select(t => t.Owner));
        Same(EffectEdits.Hide(ContentOf(project), Main, "Pmd2", null, true));
        Same(ModelEdits.Do(ContentOf(project), d => ModelEdits.RemoveModel(d, 1)));
        file = Path.Combine(folder.Path, "saved.pmm");
        Save(folder, file, ContentOf(project));
        Assert.Equal((0, 0, 255), Color(Picture(Open(folder, file))));

        // Only with the object itself it goes.
        Assert.DoesNotContain(ModelEdits.Do(known, d => ModelEdits.RemoveModel(d, 2)).Effects!.Tabs, t => t.Name == "Map");
        gpu.CheckDebugLayer();

        ProjectContent Same(ProjectContent content)
        {
            Assert.Equal((0, 0, 255), Color(Picture(After(project, content))));
            return content;
        }
    }

    private static (int, int, int) Color(byte[] picture) => (picture[Middle(96, 54) + 2], picture[Middle(96, 54) + 1], picture[Middle(96, 54)]);

    /// <summary>An effect with a target that is empty at first, and shows what is in it when that is blue.</summary>
    private static string ShowsBlueOf(string texture) => texture + " Map : OFFSCREENRENDERTARGET < string DefaultEffect = \"*=hide;\"; string Format = \"A8R8G8B8\"; float4 ClearColor = {0, 0, 0, 1}; >;\nsampler M = sampler_state { texture = <Map>; };\n"
        + FxScene.Vs + FxScene.ScreenVs + """
            float4 ps() : COLOR0 { float4 c = tex2D(M, 0.5); clip(c.b - 0.5); return c; }
            technique T < string MMDPass = "object_ss"; string Script = "Pass=P;"; > { pass P < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 ps(); } }
            """;

    /// <summary>
    /// The same when another object has the number of the owner that nobody can find: the tab of a shared target counts in the picture whoever has it, and that of any other when the file of that
    /// object is not there.
    /// </summary>
    [Theory]
    [InlineData("shared texture2D", "Pmd1 = a.pmd\r\nPmd3 = D:\\old\\d.pmd", "Pmd3", "Pmd1")]
    [InlineData("shared texture2D", "Pmd1 = D:\\old\\d.pmd\r\nPmd7 = a.pmd", "Pmd1", "Pmd7")]
    [InlineData("shared texture2D", "Pmd1 = a.pmd\r\nPmd2 = D:\\old\\d.pmd", "Pmd2", "Pmd1")]
    [InlineData("texture2D", "Pmd1 = a.pmd\r\nPmd2 = D:\\old\\d.pmd", "Pmd2", "Pmd1")]
    public void TabOfAnother_KeepsItsLines(string texture, string objects, string owner, string shown)
    {
        using var folder = new TempFolder();
        var document = TwoModels(folder).Document;
        var map = folder.Write("d.pmd", SmallPmd.WritePendulum());
        Write(folder, "blue.fx", Fills("0, 0, 1"));
        Write(folder, "d.fx", ShowsBlueOf(texture));
        document = ModelEdits.AddModel(document, map, ModelLoader.Load(map));
        var file = Path.Combine(folder.Path, "lost.pmm");
        Save(folder, file, new ProjectContent(document, null));
        if (!texture.StartsWith("shared", StringComparison.Ordinal))
        {
            File.Delete(Path.Combine(folder.Path, "b.pmd"));
        }

        folder.Write("lost.emm", PmmWriter.Bytes(
            $"[Info]\r\nVersion = 3\r\n\r\n[Object]\r\n{objects}\r\n\r\n[Effect]\r\n\r\n[Effect@Map]\r\nOwner = {owner}\r\n{shown} = blue.fx\r\n{shown}.show = true\r\n\r\n"));
        var project = Open(folder, file);
        var use = Shown(project, out var before);
        Assert.Equal((0, 0, 255), Color(before));
        Assert.Equal([("Map", "Pmd3")], use.Targets.Select(t => (t.Name, t.Owner)));

        // With what the picture knows the tab gets the owner that it has there, and does not go with whoever had the number.
        var known = Same(EffectEdits.Hide(ContentOf(project), Main, "Pmd3", null, true, use.Automatic));
        Assert.Equal(["Pmd3"], known.Effects!.Tabs.Skip(1).Select(t => t.Owner));
        Same(ModelEdits.Do(known, d => ModelEdits.RemoveModel(d, 1)));
        Assert.DoesNotContain(ModelEdits.Do(known, d => ModelEdits.RemoveModel(d, 2)).Effects!.Tabs, t => t.Name == "Map");

        // Without it, too, nothing goes, whatever the edit is.
        Same(EffectEdits.Hide(ContentOf(project), Main, "Pmd3", null, true));
        Same(ModelEdits.Do(ContentOf(project), d => ModelEdits.RemoveModel(d, 1)));
        Same(ModelEdits.Do(ContentOf(project), d => ModelEdits.AddModel(d, map, ModelLoader.Load(map))));
        file = Path.Combine(folder.Path, "saved.pmm");
        Save(folder, file, ContentOf(project));
        Assert.Equal((0, 0, 255), Color(Picture(Open(folder, file))));

        // A list that is read in place of this one says it.
        var notes = new List<string>();
        var read = EmmReader.Read(new MemoryStream(PmmWriter.Bytes($"[Info]\r\nVersion = 3\r\n\r\n[Object]\r\n{objects}\r\n\r\n[Effect]\r\n\r\n[Effect@Map]\r\nOwner = {owner}\r\n{shown} = blue.fx\r\n\r\n")));
        Assert.DoesNotContain(EffectEdits.ReplaceAll(ContentOf(project), read, use.Automatic, notes).Effects!.Tabs, t => t.Name == "Map");
        Assert.Contains(notes, n => n.Contains("d.pmd", StringComparison.Ordinal));
        gpu.CheckDebugLayer();

        ProjectContent Same(ProjectContent content)
        {
            Assert.Equal((0, 0, 255), Color(Picture(After(project, content))));
            return content;
        }
    }

    /// <summary>An effect of a target that must not be opened is no "none": the window says why.</summary>
    [Fact]
    public void Refused_IsSaid()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("1, 0, 0", """texture Map : OFFSCREENRENDERTARGET < string DefaultEffect = "self=hide; *=\\\\server\\x.fx;"; >;""" + "\n"));
        var shown = Shown(project);
        var use = shown.Of("Map", "Pmd2", null)!;
        Assert.Equal((EmmEffect.File, true, true), (use.Effect, use.IsShown, use.IsAutomatic));
        Assert.Contains("ほかのPC", use.Error);

        // It is not written into the list, and stays as it is.
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd2", null, @"C:\x.fx", shown.Automatic);
        Assert.DoesNotContain(Lines(content.Effects!), l => l.Contains("server", StringComparison.Ordinal));
        Assert.Equal(use, Shown(After(project, content)).Of("Map", "Pmd2", null));
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void ApplyEmd_SaysWhatItLeavesOut()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var notes = new List<string>();
        var emd = EmdReader.Read(new MemoryStream(PmmWriter.Bytes("[Effect]\r\nObj = a.fx\r\nObj[0] = b.fxo\r\nObj[7] = c.fx\r\nObj[x] = d.fx\r\n")));
        var content = EffectEdits.ApplyEmd(ContentOf(project), Main, "Pmd1", emd, @"C:\m", notes: notes);
        Assert.Equal([@"Pmd1 = C:\m\a.fx"], LinesOf(content.Effects!.Tabs[0], "Pmd1"));
        Assert.Contains(notes, n => n.Contains("材質", StringComparison.Ordinal) && n.Contains('7'));
        Assert.Contains(notes, n => n.Contains("b.fxo", StringComparison.Ordinal));
        Assert.Equal(emd.Warnings, notes.Intersect(emd.Warnings));
        Assert.NotEmpty(emd.Warnings);
    }

    [Fact]
    public void Paths_AtTheRootAndOnAServer()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd1", null, @"C:\m\a.fx");
        Assert.Equal(@"m\a.fx", EffectEdits.EmdOf(content, Main, "Pmd1", @"C:\").Tab.Entries[0].File);
        Assert.Equal(@"..\m\a.fx", EffectEdits.EmdOf(content, Main, "Pmd1", @"C:\x\").Tab.Entries[0].File);
        Assert.Equal(@"a.fx", EffectEdits.EmdOf(content, Main, "Pmd1", @"C:\m").Tab.Entries[0].File);
        Assert.Equal(@"m\a.fx", Assigned(@"C:\m\a.fx", @"C:\"));

        // The user has chosen MMD's folder himself, and what is in there is named from there.
        Assert.Equal(@"e\a.fx", Assigned(@"\\server\mmd\e\a.fx", @"\\server\mmd"));
        Assert.Throws<EditException>(() => Assigned(@"\\server\other\a.fx", @"\\server\mmd"));

        string? Assigned(string file, string mmd) =>
            EffectEdits.Assign(ContentOf(project), Main, "Pmd1", null, file, new AutomaticEffects([], [new EmmTab(Main, "", null, [])], mmd)).Effects!.Tabs[0].Find("Pmd1")!.File;
    }

    /// <summary>When it comes, and that it does not come for nothing.</summary>
    [Fact]
    public async Task TargetsChanged_ComesWhenSomethingIsAnother()
    {
        using var folder = new TempFolder();
        var (screen, file) = (new LoadFilesTests.Screen(), OneModel(folder, Fills("1, 0, 0", MapOfMain)));
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new ProjectPlayTests.Mute());
        var told = new System.Collections.Concurrent.ConcurrentQueue<int>();
        session.TargetsChanged += () => told.Enqueue(session.Targets.Length);
        var (editor, _) = await Editing(session, screen, folder, file);
        Told(1);

        session.UpdateEffects();
        screen.WaitForPictures(20, session);
        Told(1);

        Assert.True(await editor.EditEffects("非表示", (c, automatic) => EffectEdits.Hide(c, Main, "Pmd1", null, false, automatic)));
        Assert.Empty(session.Targets);
        Told(1, 0);
        editor.Undo();
        Assert.True(await editor.Loading);
        Assert.Single(session.Targets);
        Told(1, 0, 1);

        session.Options = session.Options with { UsesEffects = false };
        Told(1, 0, 1, 0);
        session.Options = session.Options with { UsesEffects = true };
        Told(1, 0, 1, 0, 1);

        // The project is let go of: the word that its effects are gone comes first.
        var toldAtTheEnd = -1;
        session.ProjectFailed += (_, _) => Volatile.Write(ref toldAtTheEnd, told.Count);
        screen.Drawn = (_, _) =>
        {
            screen.Drawn = null;
            throw new InvalidOperationException("テスト");
        };
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref toldAtTheEnd) >= 0, Patience));
        Assert.Equal((6, 0, null), (toldAtTheEnd, told.Last(), session.AutomaticEffects));
        session.Dispose();
        gpu.CheckDebugLayer();

        void Told(params int[] targets)
        {
            WaitForWord(() => told.Count, targets.Length, screen, session);
            Assert.Equal(targets, told);
        }
    }

    /// <summary>
    /// <see cref="PlayerSession.TargetsChanged"/> can come a little after the edit has ended. Waits until it has come so often, and then for more pictures, in which one too many would come.
    /// </summary>
    private static void WaitForWord(Func<int> count, int expected, LoadFilesTests.Screen screen, PlayerSession session)
    {
        Assert.True(SpinWait.SpinUntil(() => count() >= expected, Patience), $"It came {count()} times and not {expected}.");
        screen.WaitForPictures(20, session);
    }

    /// <summary>A film shows what was assigned, in the main screen and in a target, also from an .emd.</summary>
    [Fact]
    public void Film_ShowsTheAssignments()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder, Fills("1, 0, 0"));
        folder.Write("b.emd", "[Effect]\r\nObj = blue.fx\r\n"u8.ToArray());
        Write(folder, "blue.fx", Fills("0, 0, 1"));
        Assert.Equal((255, 0, 0), First("1.avi", project));
        project = After(project, ContentOf(project));
        Assert.Equal((0, 0, 255), First("2.avi", project));
        var content = EffectEdits.Assign(ContentOf(project), Main, "Pmd2", null, Write(folder, "green.fx", Fills("0, 1, 0")));
        Assert.Equal((0, 255, 0), First("3.avi", After(project, content)));
        Assert.Equal((255, 0, 0), First("4.avi", After(project, EffectEdits.Hide(content, Main, "Pmd2", null, false))));
        gpu.CheckDebugLayer();

        (int, int, int) First(string name, Project project)
        {
            var (plan, file) = (new FilmPlan(0, 0, 30, 32, 32, HasSound: false, HasAlpha: false), Path.Combine(folder.Path, name));
            Assert.Equal(FilmEnd.Done, new FilmExporter().Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), file, _ => { }, TestContext.Current.CancellationToken).End);
            using var film = new OutputFilm(file);
            var (rgba, at) = (film.Picture(0).Rgba, Middle(32, 32));
            return (rgba[at], rgba[at + 1], rgba[at + 2]);
        }
    }

    /// <summary>A target within a target belongs to an object too: it gets its new number, and goes with it.</summary>
    [Fact]
    public void Nested_FollowsItsObject()
    {
        var recording = OutputRecordings.Get(OutputRecipes.Assign);
        var project = ProjectFiles.Open(recording.PathOf("after.pmm"));
        var after = ModelEdits.Do(ContentOf(project), d => ModelEdits.RemoveModel(d, 0));
        Assert.Equal(["", "Acs1", "Acs4@MapM", "Acs1", "Acs4"], after.Effects!.Tabs.Select(t => t.Owner));
        after = ModelEdits.Do(ContentOf(project), d => ModelEdits.RemoveAccessory(d, d.Accessories.Index().Single(a => a.Item.File.Text.EndsWith("tabs_first.x", StringComparison.Ordinal)).Index));
        Assert.Equal(["main", "MapA(1)"], after.Effects!.Tabs.Select(t => t.Name));
    }

    /// <summary>All are chosen, and one of them has nothing that could be drawn: the others get it, and the user hears of that one. Alone it is a refusal.</summary>
    [Fact]
    public void ManyPlaces_OneWithoutVertices_IsLeftOut()
    {
        using var folder = new TempFolder();
        var project = TwoModels(folder);
        var fx = Write(folder, "x.fx", Fills("1, 0, 0"));
        var document = project.Document;
        var content = new ProjectContent(document with { Models = document.Models.SetItem(1, document.Models[1] with { Data = new ModelData { Materials = [new Material()] } }) }, null);
        EffectPlace[] all = [new("Pmd1", null), new("Pmd2", null), new("Pmd2", 0)];
        var notes = new List<string>();
        var after = EffectEdits.Assign(content, Main, all, fx, null, notes);
        Assert.Equal(["Pmd1"], after.Effects!.Tabs[0].Entries.Where(e => e.File is not null).Select(e => e.Id));
        Assert.Contains("b.pmd", Assert.Single(notes));
        Assert.DoesNotContain("割り当ては変えていません", notes[0]);
        after = EffectEdits.Hide(content, Main, all, false, null, notes);
        Assert.Equal(["Pmd1"], after.Effects!.Tabs[0].Entries.Where(e => e.IsShown == false).Select(e => e.Id));
        Assert.Throws<EditException>(() => EffectEdits.Hide(content, Main, all[1..], false, null, notes));
        Assert.Throws<EditException>(() => EffectEdits.Assign(content, Main, all, fx));
    }

    /// <summary>
    /// The window asks for each line whenever something changes. Counted is the work, as the time depends on what else the PC does: the lines of an object are gone through once for all its
    /// materials, and twice the objects make about twice the work and not four times.
    /// </summary>
    [Fact]
    public void ManyObjects_AreQuick()
    {
        using var folder = new TempFolder();
        var project = Open(folder, OneModel(folder));
        var one = project.Document.Models[0] with { Data = new ModelData { Vertices = [new Vertex()], Materials = [.. Enumerable.Range(0, 50).Select(_ => new Material())] } };
        string[] targets = [.. Enumerable.Range(0, 8).Select(i => $"Map{i}")];
        _ = Ask(10);
        var (half, whole) = (Ask(50), Ask(100));
        Assert.InRange(whole.Asking, 1, half.Asking * 2.5);
        Assert.InRange(whole.Editing, 1, half.Editing * 2.5);

        (long Asking, long Editing) Ask(int count)
        {
            var document = project.Document with { Models = [.. Enumerable.Range(0, count).Select(i => one with { Number = (byte)i, DrawOrder = i + 1 })] };
            string[] ids = [.. Enumerable.Range(1, count).Select(i => $"Pmd{i}")];
            var lines = ids.SelectMany((id, i) => Enumerable.Range(0, 5).Select(m => new EmmEntry(id, (m * 10) + (i % 10), EmmEffect.File, @"C:\x.fx", null))).ToImmutableArray();
            var after = After(project, new ProjectContent(document, EffectEdits.Complete(new ProjectContent(document, null), null) with
            {
                Tabs = [new EmmTab(Main, "", new EmmEntry(EmmTab.DefaultId, null, EmmEffect.None, null, null), lines), .. targets.Select(t => new EmmTab(t, "Pmd1", null, lines))],
            }));
            var scene = new SceneEffects([], [new EmmTab(Main, "", null, []), .. targets.Select(t => new EmmTab(t, "Pmd1", null, [.. ids.Select(id => new EmmEntry(id, null, EmmEffect.None, null, null))]))],
                ImmutableDictionary<(string, string), string>.Empty);

            var (time, start) = (System.Diagnostics.Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
            var shown = new EffectsInUse(after, scene);
            foreach (var tab in targets.Prepend(Main))
            {
                Assert.Equal(count * 5, ids.Sum(id => Enumerable.Range(0, 50).Count(m => shown.Of(tab, id, m)!.File is not null)));
            }

            var asking = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(count * 9, shown.Layered);
            TestContext.Current.TestOutputHelper!.WriteLine($"{count} objects: asked in {time.ElapsedMilliseconds} ms, {asking} bytes");
            time.Restart();
            start = GC.GetAllocatedBytesForCurrentThread();
            _ = EffectEdits.Assign(ContentOf(after), "Map7", "Pmd9", 9, @"C:\y.fx", shown.Automatic);
            var editing = GC.GetAllocatedBytesForCurrentThread() - start;
            TestContext.Current.TestOutputHelper!.WriteLine($"{count} objects: edited in {time.ElapsedMilliseconds} ms, {editing} bytes");
            return (asking, editing);
        }
    }
}
