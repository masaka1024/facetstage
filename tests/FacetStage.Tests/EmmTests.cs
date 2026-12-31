using System.Text.RegularExpressions;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Render;
using FacetStage.Scene;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Motions.Project;
using ProjectAccessory = FacetStage.Motions.ProjectAccessory;

namespace FacetStage.Tests;

public sealed class EmmTests
{
    private static EmmData Read(string text) => EmmReader.Read(new MemoryStream(PmmWriter.Bytes(text)));

    private static EmmData Open(string name) => EmmReader.Read(new MemoryStream(File.ReadAllBytes(PmmFiles.UserFile(name))));

    [Fact]
    public void Emm_Scene3()
    {
        var emm = Open("scene3.emm");

        Assert.Empty(emm.Warnings);
        Assert.Equal(3, emm.Version);
        Assert.Equal(["Acs1", "Pmd2", "Pmd3", "Pmd4", "Pmd5"], emm.Objects.Select(o => o.Id));
        Assert.Equal(new EmmObject("Acs1", true, 1, @"ray-mmd\ray.x"), emm.Objects[0]);
        var main = emm.Tabs[0];
        Assert.Equal((EmmTab.MainName, "", 4), (main.Name, main.Owner, main.Entries.Length));
        Assert.Equal([@"ray-mmd\Main\main.fx", @"ray-mmd\Skybox\Time of day\Time of day.fx", @"ray-mmd\Main\main.fx", null], main.Entries.Select(e => e.File));
        Assert.All(main.Entries, e => Assert.Null(e.IsShown));
        Assert.All(emm.Tabs, tab => Assert.Null(tab.Default?.File));
        Assert.NotNull(main.Default);    // Default = none

        var materials = emm.FindTab("materialmap")!;
        Assert.Equal("Acs1", materials.Owner);
        Assert.Equal("material_cloth.fx", Path.GetFileName(materials.Find("Pmd2", 6)!.File));
        Assert.Equal("material_2.0.fx", Path.GetFileName(materials.Find("Pmd2", 0)!.File));
        Assert.Equal((null, false), (materials.Find("Pmd5")!.File, materials.Find("Pmd5")!.IsShown));
        Assert.Equal(false, materials.Find("Acs1")!.IsShown);
        Assert.Equal(true, emm.FindTab("EnvLightMap")!.Find("Pmd3")!.IsShown);
        Assert.Null(main.Find("Acs1"));
    }

    /// <summary>
    /// MME writes down every assignment, our scenes only those that differ from what the effects themselves ask for. Put
    /// together, both must say the same for each object, each material and each target.
    /// </summary>
    [Fact]
    public void Emm_RecordedScenes_AreThoseOfStage1()
    {
        var compared = 0;
        foreach (var path in Directory.GetFiles(TestPaths.Scenes, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var scene = SceneFile.Load(path);
            var emm = Open(name + ".emm");
            var project = PmmFiles.ReadUserFile(name + ".pmm");
            Assert.Empty(emm.Warnings);

            var warnings = new List<string>();
            var objects = EmmObjects.Match(emm, project, warnings);
            Assert.Empty(warnings);
            Assert.Equal(project.Accessories.Length + project.Models.Length, objects.Count);

            foreach (var item in emm.Objects)
            {
                var state = State(Assert.Single(scene.Objects, o => Written(o.File) == Slashes(item.File)));
                foreach (var tab in emm.Tabs)
                {
                    var isMain = tab.Name == EmmTab.MainName;
                    if (isMain && tab.Find(item.Id) is null)
                    {
                        // MME leaves out what it takes from the file with the object's name.
                        Assert.Null(EffectAssigner.FindAssigned(state, "main", -1));
                        continue;
                    }

                    var root = Slashes(emm.Objects.FirstOrDefault(o => o.Id == tab.Owner)?.File ?? "").Split('/')[0];
                    var byDefault = isMain ? default : EffectAssigner.Default(Annotation(root, tab.Name), @"C:\" + root, state, tab.Owner == item.Id);
                    for (var material = -1; material < 20; material++)
                    {
                        var actual = Said(tab, item.Id, material < 0 ? null : material);
                        var assigned = EffectAssigner.FindAssigned(state, tab.Name, material);
                        var expected = assigned?.File is { } found ? Slashes(found) : assigned is not null ? null : byDefault.File is { } file ? Slashes(file)[3..] : null;
                        Assert.True((expected, !(byDefault.IsHidden && assigned is null)) == (actual.File is null ? null : Slashes(actual.File), actual.IsShown != false),
                            $"{name} {tab.Name} {item.Id}[{material}]: {expected}, {actual}");
                        compared++;
                    }
                }
            }
        }

        Assert.True(compared > 3000, $"{compared}");
    }

    /// <summary>What the lines of a tab say, without what the object gets by itself.</summary>
    private static (EmmEffect Effect, string? File, bool? IsShown) Said(EmmTab tab, string id, int? material = null)
    {
        var lines = EffectLayers.Over(tab.Entries.Where(e => e.Id == id), EffectLayers.Unsaid(tab.Name == EmmTab.MainName, tab.Default, [], id), id);
        var (effect, isShown) = EffectLayers.Answer(lines, material);
        return (effect?.Effect ?? EmmEffect.NotMentioned, effect?.File, isShown);
    }

    private static string Slashes(string path) => path.Replace('\\', '/').ToLowerInvariant();

    /// <summary>A path of a scene as MME writes it: from the copy of MMD in which it was recorded.</summary>
    private static string Written(string path) => Slashes(path[..path.IndexOf(':')] switch
    {
        "ray" => "ray-mmd/" + path[4..],
        "rayfull" => "ray-mmd_full/" + path[8..],
        "mmd" => path[4..],
        _ => TestPaths.Require(path.Replace("直した版/", "")),    // repaired after the recording
    });

    private static ObjectState State(SceneObject item) => new()
    {
        File = @"C:\" + Path.GetFileName(item.File),
        Pose = new SceneModel(new ModelData()),
        World = default,
        Effects =
        [
            .. (item.Effects ?? []).Select(e => new EffectAssignment(e.Key, Written(e.Value), null)),
            .. (item.MaterialEffects ?? []).Select(e => new EffectAssignment(e.Target, Written(e.File), Numbers(e.Materials))),
        ],
    };

    private static int[] Numbers(string text) => [.. text.Split(',').SelectMany(part =>
    {
        var ends = part.Split('-').Select(int.Parse).ToArray();
        return Enumerable.Range(ends[0], ends[^1] - ends[0] + 1);
    })];

    /// <summary>DefaultEffect of an offscreen target of ray-mmd, whose texts stand in pieces one below the other.</summary>
    private static string Annotation(string root, string target)
    {
        var source = File.ReadAllText(Path.Combine(PmmFiles.Recording, root, "shader", "textures.fxsub"));
        var match = Regex.Match(source, $@"\b{target}\s*:\s*OFFSCREENRENDERTARGET\s*<.*?DefaultEffect\s*=\s*(?<text>(\s*""[^""]*"")+)\s*;", RegexOptions.Singleline);
        Assert.True(match.Success, target);
        return string.Concat(Regex.Matches(match.Groups["text"].Value, "\"([^\"]*)\"").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void Emm_OddText_IsReadOrNamed()
    {
        var emm = Read("""
            ; comment
            [Info]
            Version = 3
            [Object]
            Pmd1 = a=b.pmx
            Foo2 = x
            pmd3 = C:\表示\ソ.pmx
            [Effect]
            Pmd1[2].show = false
            Pmd1[2] = x.fx
            Pmd1[-1] = y.fx
            Pmd1[99999999999999] = y.fx
            Pmd1.size = 3
            Pmd9 = unnamed.fx
            no equals sign
            [Effect@Map]
            Owner = Pmd1
            Default = hide.fx
            [Other]
            a = b
            """);

        Assert.Equal(["a=b.pmx", @"C:\表示\ソ.pmx"], emm.Objects.Select(o => o.File));
        Assert.Equal(new EmmEntry("Pmd1", 2, EmmEffect.File, "x.fx", false), emm.Tabs[0].Find("Pmd1", 2));
        Assert.Null(emm.Tabs[0].Find("Pmd1", 0));
        Assert.Equal("hide.fx", emm.FindTab("Map")!.Default!.File);
        Assert.Contains(emm.Warnings, w => w.Contains("Foo2"));
        Assert.Contains(emm.Warnings, w => w.Contains("Pmd1[-1]"));
        Assert.Contains(emm.Warnings, w => w.Contains("Pmd1.size"));
        Assert.Contains(emm.Warnings, w => w.Contains("Pmd9"));
    }

    [Fact]
    public void Emm_HostileFiles_End()
    {
        Assert.Empty(Read("").Objects);
        Assert.Empty(EmmReader.Read(new MemoryStream(new byte[100000])).Objects);
        Assert.InRange(Read(string.Concat(Enumerable.Range(0, 50000).Select(i => $"[Effect@{i}]\nPmd{i} = x\nbad{i}\n"))).Warnings.Length, 1, 300);
        Assert.Throws<FormatException>(() => EmmReader.Read(new MemoryStream(new byte[20_000_000])));
    }

    private static PmmDocument Project(params string[] files)
    {
        var project = new Project();
        project.Accessories.AddRange(files.Where(f => !f.EndsWith("pmx")).Select(f => new ProjectAccessory(f)));
        project.Models.AddRange(files.Where(f => f.EndsWith("pmx")).Select(f => PmmFiles.DollAt(f)));
        return PmmFiles.Read(PmmWriter.Write(project), _ => PmmFiles.Doll);
    }

    [Fact]
    public void Match_GoesByFile_WhenTheNumbersDoNotFit()
    {
        var project = Project(@"G:\MMD\UserFile\Accessory\negi.vac", @"G:\MMD\UserFile\Model\a.pmx", @"G:\MMD\UserFile\Model\b.pmx", @"D:\c.pmx", @"D:\c.pmx");
        var warnings = new List<string>();

        var found = EmmObjects.Match(Read("""
            [Object]
            Acs1 = UserFile\Accessory\negi.x
            Pmd2 = userfile/model/B.pmx
            Pmd3 = UserFile\Model\a.pmx
            Pmd4 = D:\c.pmx
            Pmd5 = D:\c.pmx
            Pmd6 = D:\other.pmx
            """), project, warnings);

        Assert.Equal(new ProjectObject(true, 0), found["Acs1"]);
        Assert.Equal([1, 0, 2, 3], new[] { "Pmd2", "Pmd3", "Pmd4", "Pmd5" }.Select(id => found[id].Index));
        Assert.False(found.ContainsKey("Pmd6"));
        Assert.Contains("other.pmx", Assert.Single(warnings));
    }

    [Fact]
    public void Match_DoesNotGuessBetweenTwins()
    {
        var project = Project(@"D:\a.pmx", @"D:\c.pmx", @"D:\c.pmx");
        var warnings = new List<string>();

        // Number 1 is another file, and two objects would fit.
        var found = EmmObjects.Match(Read("[Object]\nPmd1 = D:\\c.pmx\n"), project, warnings);

        Assert.Empty(found);
        Assert.Contains(@"D:\c.pmx", Assert.Single(warnings));
    }

    /// <summary>Only the first two take their effect from elsewhere: from the default of the tab.</summary>
    [Fact]
    public void Emm_NothingSaid_None_AndAFile_AreDifferent()
    {
        var tab = Read("""
            [Object]
            Pmd1 = a.pmx
            Pmd2 = b.pmx
            Pmd3 = c.pmx
            Pmd4 = d.pmx
            Pmd5 = e.pmx
            [Effect]
            Default = d.fx
            Pmd1.show = true
            Pmd2.show = false
            Pmd3 = none
            Pmd4.show = false
            Pmd4 = none
            Pmd5 = x.fx
            """).Tabs[0];

        Assert.Equal(new EmmEntry("Pmd1", null, EmmEffect.NotMentioned, null, true), tab.Find("Pmd1"));
        Assert.Equal(new EmmEntry("Pmd2", null, EmmEffect.NotMentioned, null, false), tab.Find("Pmd2"));
        Assert.Equal(new EmmEntry("Pmd3", null, EmmEffect.None, null, null), tab.Find("Pmd3"));
        Assert.Equal(new EmmEntry("Pmd4", null, EmmEffect.None, null, false), tab.Find("Pmd4"));
        Assert.Equal(new EmmEntry("Pmd5", null, EmmEffect.File, "x.fx", null), tab.Find("Pmd5"));
        Assert.Equal((EmmEffect.File, "d.fx"), (tab.Default!.Effect, tab.Default.File));

        // As MME writes it.
        var materials = Open("scene3.emm").FindTab("MaterialMap")!;
        Assert.Equal(EmmEffect.NotMentioned, materials.Find("Acs1")!.Effect);
        Assert.Equal(EmmEffect.None, materials.Find("Pmd5")!.Effect);
    }

    [Fact]
    public void Emm_Lines_GoFromMaterialToObjectToDefault()
    {
        var emm = Read("""
            [Object]
            Pmd1 = a.pmx
            Pmd2 = b.pmx
            Pmd3 = c.pmx
            [Effect]
            Default = d.fx
            Default.show = false
            Pmd1 = object.fx
            Pmd1.show = true
            Pmd1[1] = one.fx
            Pmd1[2].show = false
            Pmd1[3] = none
            Pmd2[1] = one.fx
            Pmd2[1].show = true
            [Effect@Map]
            Pmd1.show = false
            Pmd1[6] = six.fx
            Pmd1[7] = seven.fx
            Pmd1[7].show = true
            [Effect@Other]
            Default = d.fx
            Default.show = false
            Pmd1 = object.fx
            """);
        var tab = emm.Tabs[0];

        Assert.Equal((EmmEffect.File, "object.fx", true), Said(tab, "Pmd1"));
        Assert.Equal((EmmEffect.File, "object.fx", true), Said(tab, "Pmd1", 0));
        Assert.Equal((EmmEffect.File, "one.fx", true), Said(tab, "Pmd1", 1));
        Assert.Equal((EmmEffect.File, "object.fx", false), Said(tab, "Pmd1", 2));
        Assert.Equal((EmmEffect.None, null, true), Said(tab, "Pmd1", 3));
        Assert.Equal((EmmEffect.File, "one.fx", true), Said(tab, "Pmd2", 1));
        Assert.Equal((EmmEffect.File, "d.fx", null), Said(tab, "Pmd2", 0));
        Assert.Equal((EmmEffect.File, "d.fx", null), Said(tab, "Pmd3"));

        // On the main screen "Default.show" says nothing, elsewhere it counts.
        var other = emm.FindTab("Other")!;
        Assert.Equal((EmmEffect.File, "object.fx", false), Said(other, "Pmd1"));
        Assert.Equal((EmmEffect.File, "d.fx", false), Said(other, "Pmd3", 1));

        // Without a default the tab may say nothing at all: then the effect that has the target decides.
        var map = emm.FindTab("Map")!;
        Assert.Equal((EmmEffect.NotMentioned, null, null), Said(map, "Pmd2", 4));
        Assert.Equal((EmmEffect.File, "six.fx", false), Said(map, "Pmd1", 6));
        Assert.Equal((EmmEffect.File, "seven.fx", true), Said(map, "Pmd1", 7));
        Assert.Null(map.Find("Pmd1", 6)!.IsShown);
        Assert.Equal(true, map.Find("Pmd1", 7)!.IsShown);
    }

    /// <summary>What the renderer is told: the main tab leaves out who uses the effect with its own name, a missing file is the standard drawing.</summary>
    [Fact]
    public void Emm_BecomesAssignments()
    {
        var emm = Read("""
            [Object]
            Pmd1 = a.pmx
            Pmd2 = b.pmx
            Acs1 = c.x
            [Effect]
            Default = none
            Pmd1 = object.fx
            Pmd1[1] = one.fx
            Pmd1[2].show = false
            Pmd1[3] = none
            Acs1 = gone.fx
            [Effect@Map]
            Owner = Acs1
            Pmd1.show = false
            Pmd1[6].show = true
            Pmd1[6] = one.fx
            """);
        var objects = new Dictionary<string, ProjectObject> { ["Pmd1"] = new(false, 0), ["Pmd2"] = new(false, 1), ["Acs1"] = new(true, 0) };
        var files = new Dictionary<string, string> { ["object.fx"] = @"C:\object.fx", ["one.fx"] = @"C:\one.fx" };
        var effects = ProjectEffects.Of(emm, objects, files);

        Assert.Empty(effects[new ProjectObject(false, 1)]);
        Assert.Equal([new EffectAssignment("main", null, null)], effects[new ProjectObject(true, 0)]);
        var state = new ObjectState { Pose = new SceneModel(new ModelData()), World = default, Effects = effects[new ProjectObject(false, 0)] };
        Assert.Equal(@"C:\object.fx", Of("main", 0));
        Assert.Equal(@"C:\one.fx", Of("main", 1));
        Assert.Equal("hidden", Of("main", 2));
        Assert.Null(Of("main", 3));
        Assert.Equal("hidden", Of("Map", 0));
        Assert.Equal(@"C:\one.fx", Of("Map", 6));
        Assert.Null(EffectAssigner.FindAssigned(state, "Other", 0));

        string? Of(string tab, int material)
        {
            var choice = EffectAssigner.FindAssigned(state, tab, material);
            Assert.NotNull(choice);
            return choice.Value.IsHidden ? "hidden" : choice.Value.File;
        }
    }
}
