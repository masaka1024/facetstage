using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.BakeEditTests;
using static FacetStage.Tests.BoneModels;
using static FacetStage.Tests.SwingBakeTests;
using Project = FacetStage.Scene.Project;
using SmallPmd = FacetStage.Motions.SmallPmd;

namespace FacetStage.Tests;

/// <summary>MMD does not take the moves of all bones from a motion. Whoever bakes one hears which are lost. What MMD really did is in <see cref="BakeRecordingTests"/>.</summary>
public sealed class MovesLostInMmdTests
{
    private const string ToProject = "作品（PMM）で渡すと、全部そのまま伝わります", OnlyTurned = "回転だけを使い、移動を使いません";

    // ---- Which bones ----

    [Theory]
    [InlineData(BoneFlags.Visible, true)]
    [InlineData(BoneFlags.Visible | BoneFlags.Rotatable | BoneFlags.Movable, true)]
    [InlineData(BoneFlags.Visible | BoneFlags.FixedAxis, false)]
    [InlineData(BoneFlags.Visible | BoneFlags.Movable | BoneFlags.FixedAxis, false)]
    [InlineData(BoneFlags.Rotatable, false)]
    [InlineData(BoneFlags.Movable, false)]
    [InlineData(BoneFlags.Movable | BoneFlags.FixedAxis, false)]
    public void Pmx_ByItsFlags(BoneFlags flags, bool isTaken)
    {
        var bone = Bone("a", default);
        bone.Flags = flags;
        Assert.Equal([isTaken], MmdAssumptions.TakesMoveFromMotion(Model(bone)));

        // The bone of an IK always, whatever else it is.
        bone = Bone("a", default).Ik(1, 1, 1);
        bone.Flags |= flags;
        Assert.Equal([true, false], MmdAssumptions.TakesMoveFromMotion(Model(bone, Seen("b"))));
    }

    /// <summary>A bone can have a part in several IKs: the last one counts, in the order of the bones, and within one the links after the bone itself and the target.</summary>
    [Fact]
    public void Pmx_LastIkCounts()
    {
        var model = Model(Seen("根"), Seen("鎖"), Seen("先"), Seen("前").Ik(2, 1, 1, Free(1), Free(4)), Seen("後").Ik(2, 1, 1, Free(3)));
        Assert.Equal([true, false, false, false, true], MmdAssumptions.TakesMoveFromMotion(model));
        model = Model(Seen("自分").Ik(1, 1, 1, Free(0)), Seen("先"));
        Assert.Equal([false, false], MmdAssumptions.TakesMoveFromMotion(model));
    }

    /// <summary>An IK whose target is no bone is gone once the file is read, so neither its chain nor its own bone counts for it. Of links that are no bones only these go.</summary>
    [Fact]
    public void Pmx_BrokenIk_DoesNotCount()
    {
        var (broken, other) = (Seen("ＩＫ").Ik(9, 1, 1, Free(0)), Seen("別のＩＫ").Ik(3, 1, 1, Free(9), Free(1)));
        broken.Flags &= ~BoneFlags.Visible;
        var model = Model(Seen("根"), Seen("鎖"), broken, Seen("先"), other);
        PmxReferences.Repair(model);
        Assert.Equal([true, false, false, false, true], MmdAssumptions.TakesMoveFromMotion(model));
    }

    private static Bone Seen(string name)
    {
        var bone = Bone(name, default);
        bone.Flags = BoneFlags.Visible | BoneFlags.Movable;
        return bone;
    }

    /// <summary>The number in the file alone, whatever the IKs say.</summary>
    [Fact]
    public void Pmd_ByItsKind()
    {
        Bone[] bones = [.. Enumerable.Range(0, 10).Select(kind => Bone($"{kind}", default))];
        foreach (var (kind, bone) in bones.Index())
        {
            bone.PmdKind = (byte)kind;
        }

        bones[9].Ik(1, 1, 1, Free(0));
        Assert.Equal([true, true, true, .. Enumerable.Repeat(false, 7)], MmdAssumptions.TakesMoveFromMotion(Model(ModelFormat.Pmd, bones)));

        // From a file.
        var small = PmdReader.Read(new MemoryStream(SmallPmd.WriteBones()));
        Assert.Equal(SmallPmd.Bones.Select(b => b.Kind), small.Bones.Select(b => b.PmdKind));
        Assert.Equal(SmallPmd.Bones.Select(b => b.Kind <= 2), MmdAssumptions.TakesMoveFromMotion(small));
    }

    // ---- What is lost of a motion ----

    /// <summary>体 with hair and a leg, each chain with its IK. 足 has a move in a key of its own, which is lost; 足ＩＫ and 体 have some that are not.</summary>
    /// <param name="change">Of the file of each model.</param>
    private static Project Dance(int models = 1, Action<ModelData>? change = null)
    {
        return Made(PhysicsNumber.One, [.. Enumerable.Range(0, models).Select(_ => (Data(), (Action<ProjectModel>)Move))]);

        ModelData Data()
        {
            var data = WithTwoIks();
            foreach (var bone in data.Bones)
            {
                bone.Flags |= BoneFlags.Visible;
            }

            change?.Invoke(data);
            return data;
        }

        static void Move(ProjectModel model)
        {
            Shake(model);
            model.Bone("足", Key(0), Key(7, new(0, -1.5f, 0)), Key(9));
            model.Bone("足ＩＫ", Key(0), Key(12, new(1, 2, 0)));
        }
    }

    /// <param name="moves">Those of the hair, all at frame 5, instead of what physics made.</param>
    private static (PmmModel Model, VmdData Motion) Baked(BakedPart part, params (string Bone, float Move)[] moves)
    {
        const int last = 20;
        var project = Dance();
        var baked = Bake(project, last, 0);
        var motion = BakedMotions.Of(BakeEdits.Apply(project.Document, baked, last, project.Document.Settings.PhysicsMode), baked[0], part);
        return (project.Document.Models[0], motion with { Bones = [.. motion.Bones.Select(t => t with { Keys = [.. t.Keys.Select(k => Changed(t.Name.Text, k))] })] });

        VmdBoneKey Changed(string name, VmdBoneKey key) =>
            name.StartsWith('髪') ? key with { Move = key.Frame == 5 ? new Vector3(0, 0, moves.FirstOrDefault(m => m.Bone == name).Move) : default } : key;
    }

    [Fact]
    public void Lost_LinksOfTheSwing_AreNamed()
    {
        var (model, motion) = Baked(BakedPart.SwingOnly, ("髪１", 0.03207f), ("髪２", -0.240875f));
        Assert.Equal([(2, 0.240875f), (1, 0.03207f)], BakedMotions.MovesLostInMmd(model, motion));
        var text = Speech.In(Language.Japanese, () => BakedMotions.LostInMmd(model, motion))!;
        Assert.Contains(OnlyTurned, text);
        Assert.Contains("違って見えることがあります。", text);
        Assert.Contains("は 0.241 です（髪２、髪１）", text);
        Assert.EndsWith(ToProject + "。", text);
        text = Speech.In(Language.English, () => BakedMotions.LostInMmd(model, motion))!;
        Assert.Contains("can differ from the baked one", text);
        Assert.Contains("0.241", text);
        Assert.Contains(": 髪２, 髪１. When you hand over the project (PMM) instead", text);
        Assert.False(Speech.HasJapanese(text.Replace("髪２", "").Replace("髪１", "")), text);
    }

    /// <summary>As much as is allowed between FacetStage and MMD is not worth a word.</summary>
    [Fact]
    public void Lost_HardlyMoved_IsNotTold()
    {
        var (model, motion) = Baked(BakedPart.SwingOnly, ("髪１", 0.001f), ("髪２", 0.0011f));
        Assert.Equal([2], BakedMotions.MovesLostInMmd(model, motion).Select(b => b.Bone));
        (model, motion) = Baked(BakedPart.SwingOnly, ("髪１", 0.001f));
        Assert.Empty(BakedMotions.MovesLostInMmd(model, motion));
        Assert.Null(BakedMotions.LostInMmd(model, motion));

        // Nobody knows the kinds of its bones then.
        (model, motion) = Baked(BakedPart.SwingOnly, ("髪１", 1));
        Assert.NotNull(BakedMotions.LostInMmd(model, motion));
        Assert.Null(BakedMotions.LostInMmd(model with { Data = null }, motion));
    }

    /// <summary>The keys that the user has made as well, but only when they are written.</summary>
    [Fact]
    public void Lost_Everything_LooksAtAllKeys()
    {
        var (model, motion) = Baked(BakedPart.Everything, ("髪１", 0.5f));
        Assert.Equal([(4, 1.5f), (1, 0.5f)], BakedMotions.MovesLostInMmd(model, motion));
        (model, motion) = Baked(BakedPart.SwingOnly);
        Assert.Empty(BakedMotions.MovesLostInMmd(model, motion));
    }

    /// <summary>The motion of the swing, for which each key of the hair in the baked project gets a move along X.</summary>
    /// <param name="move">From the position of the bone and the frame.</param>
    private static (PmmModel Model, VmdData Motion) WithMoves(Project project, Func<int, int, float> move)
    {
        const int last = 20;
        var baked = Bake(project, last, 0);
        var after = EditProjects.WithModel(BakeEdits.Apply(project.Document, baked, last, project.Document.Settings.PhysicsMode), 0,
            m => m with { Bones = [.. m.Bones.Select((keys, bone) => bone is 1 or 2 ? [.. keys.Select(key => key with { Move = new Vector3(move(bone, key.Frame), 0, 0) })] : keys)] });
        return (after.Models[0], BakedMotions.Of(after, baked[0], BakedPart.SwingOnly));
    }

    /// <summary>The second of two links that are alike in their first 15 bytes is not in the file, which is told before the bake. MMD cannot lose its moves any more.</summary>
    [Fact]
    public void Lost_BoneThatIsNotWritten_IsNotTold()
    {
        var project = Dance(change: data => (data.Bones[1].Name, data.Bones[2].Name) = ("左スカート前の先一", "左スカート前の先二"));
        var (model, motion) = WithMoves(project, (bone, _) => bone == 2 ? 5 : 0);
        Assert.Single(motion.Bones);
        Assert.Null(BakedMotions.LostInMmd(model, motion));
        (model, motion) = WithMoves(project, (bone, _) => bone == 2 ? 5 : 0.5f);
        Assert.Equal([(1, 0.5f)], BakedMotions.MovesLostInMmd(model, motion));
    }

    /// <summary>What the user has keyed behind the last baked frame is in the motion as well. Shake has no such key of the hair.</summary>
    [Fact]
    public void Lost_KeysBehindTheLastFrame_Count()
    {
        var project = Dance();
        project = project.With(EditProjects.WithModel(project.Document, 0, m => m with { Bones = m.Bones.SetItem(1, [.. m.Bones[1], m.Bones[1][0] with { Frame = 40 }]) }));
        var (model, motion) = WithMoves(project, (_, frame) => frame == 40 ? 2.5f : 0);
        Assert.Equal([(1, 2.5f)], BakedMotions.MovesLostInMmd(model, motion));
    }

    /// <summary>More than anybody reads.</summary>
    [Fact]
    public void Lost_Many_SaysHowMany()
    {
        var data = Model([.. Enumerable.Range(0, 15).Select(i => Bone($"b{i}", default))]);
        var model = Made(PhysicsNumber.Off, (data, _ => { })).Document.Models[0];
        var motion = Baked(BakedPart.SwingOnly).Motion;
        motion = motion with { Bones = [.. data.Bones.Select((bone, i) => new VmdTrack<VmdBoneKey>(VmdName.ToWrite(bone.Name, VmdName.TrackSize), [motion.Bones[0].Keys[0] with { Move = new(i + 1, 0, 0) }]))] };
        var text = Speech.In(Language.Japanese, () => BakedMotions.LostInMmd(model, motion))!;
        Assert.Contains("は 15 です（b14、b13、", text);
        Assert.Contains("b3など、全部で15個）", text);
    }

    // ---- After the bake ----

    /// <summary>Also when the project is written, too; and nobody hears of it who writes no motion. In the file nothing is missing.</summary>
    [Fact]
    public void Bake_TellsWhatIsLost()
    {
        using var folder = new TempFolder();
        var project = Dance();
        var plan = BakePlan.Of(project) with { Last = 20, Pmm = Path.Combine(folder.Path, "b.pmm"), MotionFolder = folder.Path, Part = BakedPart.Everything };
        foreach (var language in Enum.GetValues<Language>())
        {
            var result = Speech.In(language, () => Run(plan));
            var warning = Assert.Single(result.Warnings);
            Assert.StartsWith(language == Language.Japanese ? "モデル「m0」のモーション: MMDは" : "Motion of the model \"m0\": When MMD", warning);
            Assert.Contains("足", warning);
            Assert.Contains("1.5", warning);
            using var file = File.OpenRead(result.Files.Single(f => f.EndsWith(".vmd", StringComparison.Ordinal)));
            Assert.Contains(VmdReader.Read(file).Bones.Single(b => b.Name.Text == "足").Keys, key => key.Move.Y == -1.5f);
        }

        Assert.Empty(Run(plan with { MotionFolder = null }).Warnings);

        BakeResult Run(BakePlan its)
        {
            var result = new Baker().Run(project, its, PlayOptions.Usual, _ => { }, TestContext.Current.CancellationToken, null);
            Assert.Equal((BakeEnd.Done, null), (result.End, result.Error));
            return result;
        }
    }

    /// <summary>When the first motion is written, but none is in its place yet, nobody has one to hear of.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bake_EndsAfterTheFirstMotion_TellsNothing(bool isCancelled)
    {
        using var folder = new TempFolder();
        using var cancel = new CancellationTokenSource();
        var (seen, project) = (new List<string>(), Dance(models: 2));
        var result = new Baker { MotionWritten = Stop }.Run(project, PlanOfMotions(project, folder), PlayOptions.Usual, _ => { }, cancel.Token, null);
        Assert.Equal(isCancelled ? (BakeEnd.Cancelled, 1) : (BakeEnd.Failed, 2), (result.End, seen.Count));
        Assert.Empty(result.Files);
        Assert.Empty(result.Warnings);

        void Stop(string place)
        {
            seen.Add(place);
            if (isCancelled)
            {
                cancel.Cancel();
            }
            else
            {
                // Somebody else's.
                File.WriteAllBytes(place, [1]);
            }
        }
    }

    /// <summary>Only of the motions that got their names.</summary>
    [Fact]
    public void Bake_WritesOnlyTheFirst_TellsOfThat()
    {
        using var folder = new TempFolder();
        var project = Dance(models: 2);
        var plan = PlanOfMotions(project, folder);
        var second = Path.Combine(folder.Path, Baker.MotionNamesOf(project.File, project.Document, plan.Models)[1]);
        var result = new Baker { BeforeName = Take }.Run(project, plan, PlayOptions.Usual, _ => { }, TestContext.Current.CancellationToken, null);
        Assert.Equal(BakeEnd.Failed, result.End);
        Assert.Single(result.Files);
        Assert.StartsWith("モデル「m0」のモーション: MMDは", Assert.Single(result.Warnings));

        void Take(string place)
        {
            if (place == second)
            {
                File.WriteAllBytes(second, [1]);
            }
        }
    }

    private static BakePlan PlanOfMotions(Project project, TempFolder folder) => BakePlan.Of(project) with { Last = 20, Pmm = null, MotionFolder = folder.Path, Part = BakedPart.Everything };

    /// <summary>The command says it, and ends as well as without: all is written.</summary>
    [Fact]
    public void Command_TellsWhatIsLost()
    {
        using var folder = new TempFolder();
        var file = folder.Write("p.pmd", SmallPmd.WriteBones());
        var written = new Motions.Project { Physics = PhysicsNumber.One };
        var model = new ProjectModel(ModelInfo.Load(file), file);
        model.Bone("もも", Key(0), Key(5, new(0, 0, 2.25f)));
        written.Models.Add(model);
        var project = folder.Write("作品.pmm", Motions.PmmWriter.Write(written));
        var (code, text) = ViewerProgram.Run("bake", project, "--mmd", folder.Path, "--vmd", folder.Path, "--all");
        Assert.True(code == 0, text);
        var line = Assert.Single(text.Split('\n', StringSplitOptions.TrimEntries), line => line.Contains(OnlyTurned));
        Assert.StartsWith("警告: モデル「", line);
        Assert.Contains("は 2.25 です", line);
        Assert.Contains("もも", line);

        (code, text) = ViewerProgram.Run("bake", project, "--mmd", folder.Path, "--out", Path.Combine(folder.Path, "b.pmm"));
        Assert.True(code == 0, text);
        Assert.DoesNotContain(OnlyTurned, text);
    }
}
