using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using static FacetStage.Tests.BakeEditTests;
using static FacetStage.Tests.BoneModels;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.SwingBakeTests;
using Project = FacetStage.Scene.Project;
using VmdWriter = FacetStage.Formats.VmdWriter;

namespace FacetStage.Tests;

/// <summary>A model whose swing is in its keys, as a motion.</summary>
public sealed class BakedMotionTests
{
    private const int Last = 20;
    private const string ToProject = "作品（PMM）で渡すと、全部そのまま伝わります";

    private static byte[] Bytes(VmdData motion)
    {
        var stream = new MemoryStream();
        VmdWriter.Write(stream, motion);
        return stream.ToArray();
    }

    private static VmdData Written(VmdData motion)
    {
        var again = VmdReader.Read(new MemoryStream(Bytes(motion)));
        Assert.Empty(again.Warnings);
        return again;
    }

    /// <summary>体 with hair, a leg, two IKs and two expressions; keys of all kinds also behind the end.</summary>
    /// <param name="change">Of the file of the model.</param>
    private static Project Dance(Action<ModelData>? change = null)
    {
        var data = WithTwoIks();
        data.Morphs = [new Morph { Name = "笑い", Panel = 3 }, new Morph { Name = "怒り", Panel = 1 }];
        change?.Invoke(data);
        return Made(PhysicsNumber.One, (data, model =>
        {
            Shake(model);
            model.Bone(data.Bones[1].Name, Key(0), Key(7, turn: 30), Key(40, turn: 5));
            model.Bone(data.Bones[6].Name, Key(0), Key(12, new(1, 2, 0)) with { X = new Curve(1, 2, 3, 4) });
            model.Morph("怒り", new MorphKey(10, 0.5f), new MorphKey(50, 0.25f));
            model.Display(0);
            model.Display(10, visible: false, ikOff: [data.Bones[6].Name]);
            model.Display(30, ikOff: [data.Bones[7].Name]);
        }), (SwingBakeTests.Hair(), Shake));
    }

    private static (PmmDocument After, BakedModel Model) Baked(Project project, int last = Last)
    {
        var baked = Bake(project, last, 0);
        return (BakeEdits.Apply(project.Document, baked, last, project.Document.Settings.PhysicsMode), baked[0]);
    }

    private static string[] Names<T>(ImmutableArray<VmdTrack<T>> tracks) where T : VmdKey => [.. tracks.Select(t => t.Name.Text)];

    [Fact]
    public void Swing_OnlyItsBonesAndTheDisplay()
    {
        var project = Dance();
        var (after, model) = Baked(project);

        // What the user has selected is another thing.
        after = after.Select(new TrackRef(TrackKind.Bone, 0, 0), 8);
        var motion = Written(BakedMotions.Of(after, model, BakedPart.SwingOnly));
        Assert.Equal(["髪１", "髪２"], Names(motion.Bones));
        Assert.Equal([.. Enumerable.Range(0, Last + 1), 40], motion.Bones[0].Keys.Select(k => k.Frame));
        Assert.Equal(Enumerable.Range(0, Last + 1), motion.Bones[1].Keys.Select(k => k.Frame));
        Assert.All(motion.Bones, t => Assert.All(t.Keys, k => Assert.True(k.IsPhysicsOff)));
        Assert.Equal(model.Bones[1].Poses, motion.Bones[1].Keys.Select(k => new BakedPose(k.Move, k.Turn)));
        Assert.True(motion is { Morphs.IsEmpty: true, Camera.IsEmpty: true, Light.IsEmpty: true, SelfShadow.IsEmpty: true, ModelName: "m0" });
        Assert.Equal([0, 10, Last + 1, 30], motion.Display.Select(k => k.Frame));
    }

    [Fact]
    public void Everything_HasBodyAndFace()
    {
        var project = Dance();
        var (after, model) = Baked(project);
        var motion = Written(BakedMotions.Of(after, model, BakedPart.Everything));
        Assert.Equal(["体", "髪１", "髪２", "髪３", "足", "足先", "足ＩＫ", "髪ＩＫ"], Names(motion.Bones).Order(Comparer<string>.Create((a, b) => Place(a) - Place(b))));
        Assert.Equal(["怒り", "笑い"], Names(motion.Morphs).Order(StringComparer.Ordinal));
        Assert.Equal([(0, 0f), (10, 0.5f), (50, 0.25f)], motion.Morphs.Single(m => m.Name.Text == "怒り").Keys.Select(k => (k.Frame, k.Weight)));
        Assert.Equal([0, 8, 16, 30, 60], motion.Bones.Single(b => b.Name.Text == "体").Keys.Select(k => k.Frame));
        var foot = motion.Bones.Single(b => b.Name.Text == "足ＩＫ").Keys;
        Assert.Equal((12, new Vector3(1, 2, 0), new KeyCurve(1, 2, 3, 4)), (foot[1].Frame, foot[1].Move, KeyCurves.Of(foot[1], BoneCurve.X)));

        int Place(string name) => project.Document.Models[0].BoneNames.Index().Single(b => b.Item.Text == name).Index;
    }

    [Theory]
    [InlineData(BakedPart.SwingOnly)]
    [InlineData(BakedPart.Everything)]
    public void Display_NamesEveryIk(BakedPart part)
    {
        var (after, model) = Baked(Dance());
        var display = Written(BakedMotions.Of(after, model, part)).Display;
        Assert.All(display, k => Assert.Equal(["足ＩＫ", "髪ＩＫ"], k.Ik.Select(ik => ik.Bone.Text)));
        Assert.Equal([(0, true, false), (10, false, false), (Last + 1, false, true), (30, true, false)], display.Select(k => (k.Frame, k.Ik[0].IsOn, k.Ik[1].IsOn)));
    }

    /// <summary>In front of its first key a display counts as with it, so the file begins at 0 with it, too, and nothing comes too early.</summary>
    [Fact]
    public void Display_BeginsLater_NothingIsMoved()
    {
        var project = Dance();
        project = project.With(WithModel(project.Document, 0, m => m with { Display = [m.Display[1], m.Display[2]] }));
        var (after, model) = Baked(project);
        Assert.Equal([0, 10, Last + 1, 30], Written(BakedMotions.Of(after, model, BakedPart.SwingOnly)).Display.Select(k => k.Frame));
        SizeIsRight(project);

        // Also when no bone of the swing can be written, nor any IK is cut.
        var other = after.Models[0] with { Display = [after.Models[0].Display[1]] };
        var alone = BakedMotions.Of(after with { Models = after.Models.SetItem(0, other) }, model with { Bones = [] }, BakedPart.SwingOnly);
        Assert.Equal([10], alone.Display.Select(k => k.Frame));
    }

    [Theory]
    [InlineData("made", BakedPart.SwingOnly, 0)]
    [InlineData("made", BakedPart.SwingOnly, 2)]
    [InlineData("made", BakedPart.Everything, 0)]
    [InlineData("made", BakedPart.Everything, 2)]
    [InlineData("sample2", BakedPart.SwingOnly, 0)]
    [InlineData("sample2", BakedPart.SwingOnly, 2)]
    public void LoadedIntoTheSameModel_IsTheSame(string name, BakedPart part, int mode)
    {
        const int last = 120;
        Project Load() => name == "made" ? Dance() : SwingTests.Load(name);
        var models = name == "made" ? [0] : WithPhysics(Load());
        var baked = Bake(Load(), last, models);
        var project = Load();
        var after = BakeEdits.Apply(project.Document, baked, last, (int)SwingBake.ModeOf(project, PlayOptions.Usual));
        var document = project.Document;
        foreach (var model in baked)
        {
            Assert.Empty(BakedMotions.Lost(document, model.Model, part));
            List<string> notes = [];
            document = document with { View = document.View with { SelectedModel = model.Model, IsEditingCamera = false } };
            document = MotionFiles.LoadMotion(document, model.Model, Written(BakedMotions.Of(after, model, part)), 0, notes);
            Assert.Empty(notes);
        }

        project = project.With(document with { Settings = document.Settings with { PhysicsMode = mode } });
        var places = baked.ToDictionary(m => m.Model, m => ProjectBones.PlacesInFile(document.Models[m.Model])!.Value.Bones);
        var player = Player(project);
        var (worst, moved) = (0f, 0f);
        for (var frame = 0; frame <= last; frame++)
        {
            player.Evaluate(frame, playing: true);
            foreach (var model in baked)
            {
                var worlds = project.Models.Single(m => m.Index == model.Model).Model.Worlds;
                foreach (var track in model.Bones.Where(t => !t.Places.IsEmpty))
                {
                    worst = Math.Max(worst, Vector3.Distance(track.Places[frame], worlds[places[model.Model][track.Bone]].Translation));
                    moved = Math.Max(moved, Vector3.Distance(track.Places[frame], track.Places[0]));
                }
            }
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{worst} of {moved}");
        Assert.True(moved > 1, "Nothing moves.");
        Assert.InRange(worst, 0, 0.001f);
    }

    /// <summary>These two are alike in their first 15 bytes.</summary>
    private const string One = "左スカート前の先一", Two = "左スカート前の先二";

    [Fact]
    public void Lost_AlikeNames_AreNamed()
    {
        var project = Dance(data => (data.Bones[1].Name, data.Bones[2].Name) = (One, Two));
        var lost = BakedMotions.Lost(project.Document, 0, BakedPart.SwingOnly);
        Assert.Contains($"「{Two}」は「{One}」と同じ", lost[0]);
        Assert.Equal(2, lost.Length);
        Assert.Contains(ToProject, lost[^1]);
        var (after, model) = Baked(project);
        Assert.Single(Written(BakedMotions.Of(after, model, BakedPart.SwingOnly)).Bones);
        SizeIsRight(project);
        Assert.Empty(BakedMotions.Lost(Dance().Document, 0, BakedPart.SwingOnly));
        Assert.Empty(BakedMotions.Lost(Dance().Document, 0, BakedPart.Everything));
    }

    /// <summary>The first with this name does not swing and is not in the file. Who loads it would find just that one, and the body would get the keys of the hair.</summary>
    [Fact]
    public void Lost_AlikeToBoneOfTheBody_IsNotWritten()
    {
        // One behind the hair takes nothing from it.
        var project = Dance(data => (data.Bones[2].Name, data.Bones[4].Name) = (One, Two));
        Assert.Empty(BakedMotions.Lost(project.Document, 0, BakedPart.SwingOnly));
        Assert.Contains(Two, BakedMotions.Lost(project.Document, 0, BakedPart.Everything)[0]);
        SizeIsRight(project);

        // But one in front of it does.
        project = Made(PhysicsNumber.One, (Skirt(), model => model.Bone(One, Key(0), Key(8, new(3, 0, 1), 20), Key(16, new(-2, 1, 0), -30))));
        Assert.Contains($"「{Two}」は「{One}」と同じ", BakedMotions.Lost(project.Document, 0, BakedPart.SwingOnly)[0]);
        var (after, model) = Baked(project);
        Assert.Equal(["髪２"], Names(Written(BakedMotions.Of(after, model, BakedPart.SwingOnly)).Bones));
        SizeIsRight(project);

        static ModelData Skirt()
        {
            var data = SwingBakeTests.Hair(1, 2);
            (data.Bones[0].Name, data.Bones[1].Name) = (One, Two);
            return data;
        }
    }

    [Fact]
    public void Lost_LettersAndIk_AreNamed()
    {
        const string ik = "とても長い名前の髪ＩＫ";
        var project = Dance(data =>
        {
            data.Bones[2].Name = "髪♥";
            (data.Bones[6].Name, data.Bones[7].Name) = (ik + "一", ik + "二");
        });
        var lost = BakedMotions.Lost(project.Document, 0, BakedPart.SwingOnly);
        Assert.Equal(4, lost.Length);
        Assert.Contains("髪♥", lost[0]);
        Assert.Contains($"「{ik}二」は「{ik}一」と同じ", lost[1]);
        Assert.Contains(ToProject, lost[3]);
        SizeIsRight(project);
    }

    /// <summary>What is said, in both languages.</summary>
    private static (ImmutableArray<string> Japanese, ImmutableArray<string> English) Told(Project project, BakedPart part = BakedPart.SwingOnly) =>
        (Speech.In(Language.Japanese, () => BakedMotions.Lost(project.Document, 0, part)), Speech.In(Language.English, () => BakedMotions.Lost(project.Document, 0, part)));

    /// <summary>Who loads it gets this IK switched on, and it would change the swing. The first of the two has its state in the file.</summary>
    [Fact]
    public void Lost_CutIkIsNotInFile_SaysThatTheSwingChanges()
    {
        const string ik = "とても長い名前の髪ＩＫ", isOn = "読み込むと、次のIKがオンになり、揺れが変わります", isOnEnglish = "these IKs are on, which changes the swing";
        var (japanese, english) = Told(Dance(data => (data.Bones[6].Name, data.Bones[7].Name) = (ik + "一", ik + "二")));
        Assert.Contains(japanese, text => text.Contains(isOn) && text.Contains($"（{ik}二）"));
        Assert.Contains(english, text => text.Contains(isOnEnglish) && text.EndsWith($": {ik}二.", StringComparison.Ordinal));

        // The one that is not there is that of the leg, which is not cut.
        (japanese, english) = Told(Dance(data =>
        {
            (data.Bones[6], data.Bones[7]) = (data.Bones[7], data.Bones[6]);
            (data.Bones[6].Name, data.Bones[7].Name) = (ik + "一", ik + "二");
        }));
        Assert.Contains(japanese, text => text.Contains($"「{ik}二」は「{ik}一」と同じ"));
        Assert.DoesNotContain(japanese, text => text.Contains(isOn));
        Assert.DoesNotContain(english, text => text.Contains(isOnEnglish));
    }

    [Fact]
    public void Lost_LettersOfBoneThatIsNotWritten_AreNotTold()
    {
        const string one = "左スカート前の先♥", two = "左スカート前の先♥二";
        var data = SwingBakeTests.Hair(1, 2);
        (data.Bones[0].Name, data.Bones[1].Name) = (one, two);
        var project = Made(PhysicsNumber.One, (data, _ => { }));
        var letters = Told(project).Japanese.Single(text => text.Contains("書けない文字"));
        Assert.EndsWith($"（{two}）。", letters);
        Assert.Contains($"「{two}」は「{one}」と同じ", string.Join('\n', Told(project).Japanese));

        // With the body it is written.
        Assert.Contains($"（{one}、{two}）", string.Join('\n', Told(project, BakedPart.Everything).Japanese));
    }

    /// <summary>More than are named: how many there are in all is said.</summary>
    [Theory]
    [InlineData(12, "", "")]
    [InlineData(15, "など、全部で15個", " and others, 15 in all")]
    public void Lost_Many_SaysHowMany(int count, string japanese, string english)
    {
        var data = Model([Bone("体", new(0, 20, 0)), .. Enumerable.Range(1, count).Select(i => Bone($"髪{i}", new(i, 18, 0), 0))]);
        data.RigidBodies = [.. Enumerable.Range(1, count).Select(i => Body(i, new(i, 17, 0)))];
        foreach (var bone in data.Bones[1..])
        {
            HasOneAxis(bone);
        }

        var last = data.Bones[Math.Min(count, 12)].Name;
        var project = Made(PhysicsNumber.One, (data, _ => { }));
        Assert.EndsWith($"{last}{japanese}）。", Told(project).Japanese[0]);
        Assert.EndsWith($"{last}{english}.", Told(project).English[0]);
    }

    /// <summary>Nobody knows then which bones swing, so there is nothing to tell and nothing of the swing to write.</summary>
    [Fact]
    public void WithoutFileOfTheModel_HasNoSwing()
    {
        var project = Dance();
        var document = WithModel(project.Document, 0, m => m with { Data = null });
        Assert.Empty(BakedMotions.Lost(document, 0, BakedPart.SwingOnly));
        Assert.Empty(BakedMotions.Lost(document, 0, BakedPart.Everything));
        foreach (var part in Enum.GetValues<BakedPart>())
        {
            var motion = Written(BakedMotions.Of(document, new BakedModel(0, [], []), part));
            Assert.Equal(part == BakedPart.SwingOnly ? 0 : 8, motion.Bones.Length);
            Assert.Equal(document.Models[0].Display.Length, motion.Display.Length);
            Assert.Equal(Bytes(motion).LongLength, BakedMotions.SizeOf(document, 0, Last, part));
        }
    }

    [Fact]
    public void Lost_InEnglish_IsEnglish()
    {
        var project = Dance(data =>
        {
            (data.Bones[1].Name, data.Bones[2].Name) = (One, Two);
            HasOneAxis(data.Bones[1]);
        });
        var english = Told(project).English;
        Assert.Equal(3, english.Length);
        Assert.Contains($"\"{Two}\" is the same as \"{One}\"", english[0]);
        Assert.Contains("turn about one axis only", english[1]);
        Assert.Contains("When you hand over the project (PMM)", english[2]);
    }

    private static void HasOneAxis(Bone bone)
    {
        bone.Flags |= BoneFlags.FixedAxis;
        bone.FixedAxis = Vector3.UnitY;
    }

    [Fact]
    public void Lost_BoneWithOneAxis_IsNamed()
    {
        var project = Dance(data =>
        {
            HasOneAxis(data.Bones[2]);
            HasOneAxis(data.Bones[3]);
        });
        foreach (var part in Enum.GetValues<BakedPart>())
        {
            var lost = BakedMotions.Lost(project.Document, 0, part);
            Assert.Equal(2, lost.Length);
            Assert.Contains("髪２", lost[0]);
            Assert.DoesNotContain("髪３", lost[0]);
            Assert.Contains(ToProject, lost[1]);
        }

        // One without a direction is none, as when a motion is loaded.
        Assert.Empty(BakedMotions.Lost(Dance(data => data.Bones[2].Flags |= BoneFlags.FixedAxis).Document, 0, BakedPart.SwingOnly));

        // 体 turns about Z, which its axis does not allow: its keys change, but only when they are written.
        project = Dance(data => HasOneAxis(data.Bones[0]));
        Assert.Empty(BakedMotions.Lost(project.Document, 0, BakedPart.SwingOnly));
        Assert.Contains("体", BakedMotions.Lost(project.Document, 0, BakedPart.Everything)[0]);
    }

    /// <summary>Exactly the size of the file when physics moves all bones of the chains. Otherwise not less.</summary>
    private static void SizeIsRight(Project project, bool isExact = true)
    {
        foreach (var last in new[] { 0, Last, 45, 70 })
        {
            var (after, model) = Baked(project, last);
            foreach (var part in Enum.GetValues<BakedPart>())
            {
                var (expected, size) = (Bytes(BakedMotions.Of(after, model, part)).LongLength, BakedMotions.SizeOf(project.Document, 0, last, part));
                Assert.True(isExact ? expected == size : expected <= size, $"{part} to {last}: {size}, the file has {expected}.");
            }
        }
    }

    [Fact]
    public void Size_IsThatOfTheFile()
    {
        SizeIsRight(Dance());

        // 髪２ is moved by the IK alone. When that is off all the time it gets no keys, but nobody knows that before.
        var project = Dance(data =>
        {
            data.RigidBodies = [.. data.RigidBodies.Where(b => b.Bone != 2)];
            data.Joints = [data.Joints[0]];
        });
        project = project.With(WithModel(project.Document, 0, m => m with { Display = [.. m.Display.Select(k => k with { Ik = k.Ik.SetItem(1, false) })] }));
        SizeIsRight(project, isExact: false);
        var (after, model) = Baked(project);
        Assert.Equal(["髪１"], Names(BakedMotions.Of(after, model, BakedPart.SwingOnly).Bones));
        Assert.Equal(VmdWriter.SizeOf((2 * (Last + 1)) + 1, 0, 0, 0, 0, 4, 8), BakedMotions.SizeOf(project.Document, 0, Last, BakedPart.SwingOnly));
    }
}
