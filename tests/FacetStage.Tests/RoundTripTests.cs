using System.Numerics;
using System.Reflection;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>
/// More than ten thousand edits by chance over all kinds that there are, see <see cref="RoundTrip"/>: undone is as before, saved and read again is the same, and nothing leads nowhere. Each part can run beside the
/// others. When one fails it says its seed and the last steps; the same seed does the same again.
/// </summary>
public sealed class RoundTripTests
{
    private const int Steps = 3500;

    /// <summary>As few bones as can have it all: left and right, an IK with its leg, one that physics moves, one that is hidden, groups, and several expressions in one part of the panel.</summary>
    private static ModelData Dancer { get; } = new()
    {
        Name = "踊り手",
        Bones =
        [
            new Bone { Name = "センター", Flags = Seen | BoneFlags.Movable }, new Bone { Name = "上半身", Parent = 0, Position = new Vector3(0, 10, 0), Flags = Seen },
            new Bone { Name = "左腕", Parent = 1, Position = new Vector3(1, 15, 0), Flags = Seen }, new Bone { Name = "右腕", Parent = 1, Position = new Vector3(-1, 15, 0), Flags = Seen },
            new Bone { Name = "左足", Parent = 0, Position = new Vector3(1, 9, 0), Flags = Seen }, new Bone { Name = "左足先", Parent = 4, Position = new Vector3(1, 1, 0) },
            new Bone { Name = "左足ＩＫ", Position = new Vector3(1, 1, 0), Flags = Seen | BoneFlags.Movable | BoneFlags.Ik, Ik = new IkData { Target = 5, LoopCount = 10, LimitAngle = 1, Links = [new IkLink(4, false, default, default)] } },
            new Bone { Name = "髪", Parent = 1, Position = new Vector3(0, 18, 1), Flags = Seen },
        ],
        IkOrder = [6],
        Morphs = [new Morph { Name = "真面目", Panel = 1 }, new Morph { Name = "怒り", Panel = 1 }, new Morph { Name = "まばたき", Panel = 2 }, new Morph { Name = "あ", Panel = 3 }, new Morph { Name = "い", Panel = 3 }],
        DisplayFrames =
        [
            new DisplayFrame("Root", "", true, [new DisplayElement(false, 0)]), new DisplayFrame("表情", "", true, [.. Enumerable.Range(0, 5).Select(i => new DisplayElement(true, i))]),
            new DisplayFrame("体", "", false, [.. Enumerable.Range(1, 6).Select(i => new DisplayElement(false, i))]),
        ],
        Materials = [new Material { SharedToon = true, ToonIndex = 2 }, new Material { SharedToon = true, ToonIndex = 4 }],
        RigidBodies = [new RigidBody("髪", "", 7, 0, 0, 0, Vector3.One, default, default, 1, 0, 0, 0, 0, Mode: 1)],
    };

    private const BoneFlags Seen = BoneFlags.Rotatable | BoneFlags.Visible | BoneFlags.Operable;

    /// <summary>With small models, so that much happens to each of them.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(17)]
    public void SmallModels_AnyEdits_ComeBack(int seed)
    {
        TestPaths.Require("check:"); // Some of the edits look for files beside it. Within the edits it would be too late to skip the test.
        const string file = @"C:\三.pmx";
        var files = new Dictionary<string, ModelData> { [@"C:\0.pmx"] = EditProjects.Doll, [@"C:\5.pmx"] = EditProjects.Doll, [file] = Dancer };

        // Two of one file are what lists by files have to tell apart.
        var document = ModelEdits.AddModel(ModelEdits.AddModel(EditProjects.Small(), file, Dancer), file, Dancer);
        using var run = new RoundTrip(seed, document, files);
        run.Run(Steps);
    }

    /// <summary>Every edit there is has to be among them, also one that comes later.</summary>
    [Fact]
    public void Operations_AreAllThereAre()
    {
        var all = typeof(EditSession).Assembly.GetExportedTypes().SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => GivesProject(m.ReturnType) && m.GetParameters() is [{ ParameterType: var first }, ..] && (first == typeof(PmmDocument) || (first == typeof(ProjectContent) && m.DeclaringType == typeof(ModelDraftEdits))))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.True(all.Length > 40);
        Assert.Equal(all, RoundTrip.Operations.SelectMany(o => o.Covers).Distinct().Order(StringComparer.Ordinal));

        // Alone, or with something to tell: in a pair or a record.
        static bool GivesProject(Type type) => type == typeof(PmmDocument) || (type.IsGenericType && type.GetGenericArguments()[0] == typeof(PmmDocument))
            || type == typeof(ProjectContent) || type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Any(p => p.PropertyType == typeof(PmmDocument));
    }
}

/// <summary>The same with models from files: 初音ミク of MMD and one with all kinds of bones.</summary>
public sealed class RoundTripFileTests
{
    [Theory]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(103)]
    [InlineData(104)]
    public void RealModels_AnyEdits_ComeBack(int seed)
    {
        using var folder = new TempFolder();
        string miku = PmmFiles.UserFile(@"Model\初音ミク.pmd"), rig = folder.Write("骨.pmx", RigModel.Write());
        var files = new Dictionary<string, ModelData> { [miku] = ModelLoader.Load(miku), [rig] = ModelLoader.Load(rig) };
        var document = ModelEdits.NewProject();
        foreach (var file in new[] { miku, rig, miku })
        {
            document = ModelEdits.AddModel(document, file, files[file]);
        }

        document = ModelEdits.AddAccessory(document, PmmFiles.UserFile(@"Accessory\negi.x"));
        using var run = new RoundTrip(seed, document, files);
        run.Run(2500);
    }
}
