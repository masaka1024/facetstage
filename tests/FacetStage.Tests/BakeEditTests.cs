using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using static FacetStage.Tests.BoneModels;
using static FacetStage.Tests.EditProjects;
using static FacetStage.Tests.SwingBakeTests;
using PmmWriter = FacetStage.Formats.PmmWriter;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>A project whose swing is in its keys, of what <see cref="SwingBake"/> took down.</summary>
public sealed class BakeEditTests
{
    private const int Last = 20;

    private static void Say(string text) => TestContext.Current.TestOutputHelper!.WriteLine(text);

    internal static ImmutableArray<BakedModel> Bake(Project project, int last, params int[] models) =>
        SwingBake.Run(project, models, last, PlayOptions.Usual, _ => { }, [], TestContext.Current.CancellationToken);

    private static BakedPose Pose(int frame) => new(new(frame, 1, 2), EditProjects.Turn(0.01f * frame));

    /// <summary>The hair of the second model of <see cref="Small"/>, and its only IK off.</summary>
    private static ImmutableArray<BakedModel> Baked(int last = Last, int model = 1) =>
        [new BakedModel(model, [new BakedTrack(EditProjects.Hair.Item, [.. Enumerable.Range(0, last + 1).Select(Pose)], [])], [0])];

    /// <summary>The hair has selected keys at 5 and 25 as well, bent and without the mark.</summary>
    private static PmmDocument WithHair() => WithModel(Small(), 1, m =>
    {
        var key = m.Bones[EditProjects.Hair.Item][0];
        ImmutableArray<byte> bent = [.. Enumerable.Range(1, 16).Select(i => (byte)i)];
        return m with
        {
            Bones = m.Bones.SetItem(EditProjects.Hair.Item, [key, key with { Frame = 5, Move = Vector3.One, Interpolation = bent, IsSelected = true, Place = 900 }, key with { Frame = 25, Interpolation = bent, IsSelected = true, Place = 901 }]),
        };
    });

    private static byte[] Bytes(PmmDocument document)
    {
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        return stream.ToArray();
    }

    [Fact]
    public void Apply_EachFrameHasItsKey()
    {
        var before = WithHair();
        var after = BakeEdits.Apply(before, Baked(), Last, 1);
        var keys = after.Models[1].Bones[EditProjects.Hair.Item];
        Assert.Equal([.. Enumerable.Range(0, Last + 1), 25], keys.Select(k => k.Frame));
        Assert.All(keys.Take(Last + 1), k =>
        {
            Assert.Equal(Pose(k.Frame), new BakedPose(k.Move, k.Turn));
            Assert.Equal((true, false), (k.IsPhysicsOff, k.IsSelected));
            Assert.Equal(Enumerable.Repeat(new KeyCurve(20, 20, 107, 107), 4), Enum.GetValues<BoneCurve>().Select(c => KeyCurves.Of(k, c)));
        });
        Assert.Equal(before.Models[1].Bones[EditProjects.Hair.Item][^1] with { IsPhysicsOff = true }, keys[^1]);
        IsWhole(after);

        // The last one is that of the display, which has its switches back at 61.
        Assert.Equal(61, BakeEdits.Apply(WithModel(before, 1, m => m with { LastFrame = 3 }), Baked(60), 60, 1).Models[1].LastFrame);
        Assert.Throws<ArgumentException>(() => BakeEdits.Apply(before, Baked(), Last + 1, 1));
    }

    [Fact]
    public void Apply_LeavesAllElse()
    {
        var before = WithHair().Select(Head, 10);
        var after = BakeEdits.Apply(before, Baked(), Last, 2);
        var (old, model) = (before.Models[1], after.Models[1]);
        Assert.Same(before.Models[0], after.Models[0]);
        Assert.All(new[] { Centre, Head, Foot }, track => Assert.True(old.Bones[track.Item] == model.Bones[track.Item]));
        Assert.True(old.Morphs == model.Morphs);
        Assert.True(before.Camera == after.Camera && before.Light == after.Light && before.SelfShadow == after.SelfShadow && before.Gravity == after.Gravity);
        Assert.True(before.Accessories == after.Accessories);
        Assert.Equal(before.Settings, after.Settings with { PhysicsMode = before.Settings.PhysicsMode, TimelineState = before.Settings.TimelineState });
    }

    /// <summary>A model that cannot be baked, as the project does not have the bones that physics moves in its file: it swings all the same, and goes on when all others are baked.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public void Apply_OtherSwingsWithBonesNotInProject_GoesOn(bool swings, int mode)
    {
        var project = Made(PhysicsNumber.One, (SwingBakeTests.Hair(1), Shake), (SwingBakeTests.Hair(), Shake));
        var other = swings ? SwingBakeTests.Hair(1) : SwingBakeTests.Hair();
        other.Bones[1].Name = "新しい髪";
        var document = WithModel(project.Document, 1, m => m with { Data = other });
        Assert.Empty(PhysicsKeys.BonesOf(document.Models[1]));
        Assert.Equal(swings ? [1] : [], ProjectBones.SwingNotInProject(document.Models[1]));
        Assert.Equal(mode, BakeEdits.Apply(document, Bake(project, Last, 0), Last, 1).Settings.PhysicsMode);
    }

    [Fact]
    public void Apply_OriginalStays()
    {
        var document = Marked();
        var before = Bytes(document);
        var after = BakeEdits.Apply(document, Baked(), Last, 1);
        Assert.Equal(before, Bytes(document));
        Assert.NotEqual(before, Bytes(after));
    }

    /// <summary>体 with two bones of hair and a leg, and an IK for each.</summary>
    internal static ModelData WithTwoIks()
    {
        var data = SwingBakeTests.Hair(1, 2);
        data.Bones = [.. data.Bones, BoneModels.Bone("足", new(3, 20, 0), 0), BoneModels.Bone("足先", new(3, 16, 0), 4), BoneModels.Bone("足ＩＫ", new(3, 16, 0)).Ik(5, 20, 1, Free(4)),
            BoneModels.Bone("髪ＩＫ", new(0, 14, 0), 0).Ik(3, 20, 1, Free(2), Free(1))];
        data.IkOrder = [6, 7];
        return data;
    }

    /// <summary>With other switches at 0, 10 and 30; the project ends at 60.</summary>
    internal static Project Switching() => Made(PhysicsNumber.One, (WithTwoIks(), model =>
    {
        Shake(model);
        model.Display(0);
        model.Display(10, visible: false, ikOff: ["足ＩＫ"], parents: ("足ＩＫ", new Parent(1, 0)));
        model.Display(30, ikOff: ["髪ＩＫ"]);
    }), (SwingBakeTests.Hair(), Shake));

    [Fact]
    public void Apply_IkOff_OnlyThose()
    {
        var document = Switching().Document;
        document = document.Select(new TrackRef(TrackKind.Display, 0, 0), 10);
        var before = document.Models[0];
        Assert.Equal([1], ProjectBones.IkOnPhysics(before));
        var baked = Bake(Switching(), Last, 0);
        var after = BakeEdits.Apply(document, baked, Last, 1).Models[0].Display;
        Assert.Equal([0, 10, Last + 1, 30], after.Select(k => k.Frame));
        Assert.Equal([[true, false], [false, false], [false, true], [true, false]], after.Select(k => k.Ik.ToArray()));
        Assert.Equal([true, false, false, true], after.Select(k => k.IsVisible));
        Assert.Equal([false, true, false, false], after.Select(k => k.IsSelected));
        Assert.All(new[] { (0, 0), (1, 1), (2, 1), (3, 2) }, p => Assert.Equal(before.Display[p.Item2].Parents, after[p.Item1].Parents));
        Assert.Contains(after[2].Parents, p => p.IsBone);
        Assert.Same(before.Display[2], after[3]);

        // There is one already.
        baked = Bake(Switching(), 29, 0);
        after = BakeEdits.Apply(document, baked, 29, 1).Models[0].Display;
        Assert.Equal([0, 10, 30], after.Select(k => k.Frame));
        Assert.Same(before.Display[2], after[2]);
    }

    /// <summary>In front of its first key a track has the value of this key, so the IKs have to be off there too. What was at 5 counts again behind the end.</summary>
    [Theory]
    [InlineData(5, new[] { 0, 5, Last + 1, 30 })]
    [InlineData(Last + 1, new[] { 0, Last + 1, 30 })]
    [InlineData(Last + 5, new[] { 0, Last + 1, Last + 5, 30 })]
    public void Apply_DisplayBeginsLater_IkIsOffFromTheStart(int first, int[] frames)
    {
        var document = WithModel(Switching().Document, 0, m => m with { Display = [m.Display[1] with { Frame = first, Ik = [false, true], IsSelected = true }, m.Display[2]] });
        var before = document.Models[0].Display;
        var applied = BakeEdits.Apply(document, Bake(Switching(), Last, 0), Last, 1);
        var after = applied.Models[0].Display;
        Assert.Equal(frames, after.Select(k => k.Frame));
        Assert.All(after.Where(k => k.Frame <= Last), k => Assert.Equal([false, false], k.Ik));
        Assert.All(after.Where(k => k.Frame is > Last and < 30), k => Assert.Equal([false, true], k.Ik));
        Assert.All(after.Where(k => k.Frame < 30), k => Assert.Equal((before[0].IsVisible, before[0].Parents), (k.IsVisible, k.Parents)));
        Assert.Equal([first], after.Where(k => k.IsSelected).Select(k => k.Frame));
        IsWhole(applied);
    }

    [Fact]
    public void Apply_LastIsTheEnd_NoKeyBehind()
    {
        var project = Switching();
        Assert.Equal(60, project.LastFrame);
        Assert.Equal([0, 10, 30], Display(60));
        Assert.Equal([0, 10, 30, 60], Display(59));

        // The camera alone goes on: the models are still to be seen there.
        project = project.With(project.Document with { Camera = [.. project.Document.Camera, project.Document.Camera[0] with { Frame = 90, Place = 900 }] });
        Assert.Equal([0, 10, 30, 61], Display(60));

        int[] Display(int last) => [.. BakeEdits.Apply(project.Document, Bake(project, last, 0), last, 1).Models[0].Display.Select(k => k.Frame)];
    }

    [Fact]
    public void Mode_AllPartTrace()
    {
        var both = Small();
        var one = WithModel(both, 0, m => m with { Data = WithBodies(m.Data!) });
        ImmutableArray<BakedModel> two = [.. Baked(model: 0), .. Baked()];
        Assert.Equal((0, 0, 0), (Mode(both, two, 1), Mode(both, two, 3), Mode(one, Baked(), 1)));
        Assert.Equal((2, 2, 3), (Mode(both, Baked(), 1), Mode(both, Baked(), 2), Mode(both, Baked(), 3)));

        // Nobody knows what is in a file that is missing.
        var missing = WithModel(both, 0, m => m with { Data = null });
        Assert.Equal((2, 3), (Mode(missing, Baked(), 1), Mode(missing, Baked(), 3)));

        static int Mode(PmmDocument document, ImmutableArray<BakedModel> baked, int mode) => BakeEdits.Apply(document, baked, Last, mode).Settings.PhysicsMode;
    }

    /// <summary>In both models a bone that physics moves and one that it does not have the mark, in a key and now.</summary>
    private static PmmDocument Marked()
    {
        var document = Small();
        foreach (var place in new[] { 0, 1 })
        {
            document = WithModel(document, place, m => m with
            {
                Bones = [.. m.Bones.Select(keys => keys.SetItem(0, keys[0] with { IsPhysicsOff = true }))],
                Now = m.Now with { Bones = [.. m.Now.Bones.Select(b => b with { IsPhysicsOff = true, IsEdited = true })] },
            });
        }

        return document;
    }

    [Fact]
    public void Part_OfAlways_OthersLoseTheirMark()
    {
        var hair = EditProjects.Hair.Item;
        var before = WithModel(Marked(), 0, m => m with { Bones = m.Bones.SetItem(hair, [m.Bones[hair][0], .. new[] { 7, Last, Last + 9 }.Select(f => m.Bones[hair][0] with { Frame = f, Place = 900 + f })]) });
        var other = BakeEdits.Apply(before, Baked(), Last, 1).Models[0];
        Assert.Equal([0, 7, Last, Last + 9], other.Bones[hair].Select(k => k.Frame));
        Assert.All(other.Bones[hair], k => Assert.False(k.IsPhysicsOff));
        Assert.Equal(before.Models[0].Now.Bones[hair] with { IsPhysicsOff = false }, other.Now.Bones[hair]);
        Assert.True(before.Models[0].Bones[Head.Item] == other.Bones[Head.Item]);
        Assert.Equal(before.Models[0].Now.Bones[Head.Item], other.Now.Bones[Head.Item]);

        // Where the marks counted before they stay.
        Assert.All(new[] { 2, 3 }, mode => Assert.Same(before.Models[0], BakeEdits.Apply(before, Baked(), Last, mode).Models[0]));
        var baked = BakeEdits.Apply(before, Baked(), Last, 1).Models[1];
        Assert.All(baked.Bones[hair], k => Assert.True(k.IsPhysicsOff));
    }

    /// <summary>For each model how far its bones are at most from where they were before the others got keys.</summary>
    private static (float Distance, string Bone, int Frame)[] Changes(Func<Project> load, int last, params int[] baked)
    {
        var (played, part) = (load(), load());
        part = Keyed(part, Bake(load(), last, baked));
        var (player, other) = (Player(played), Player(part));
        var worst = new (float Distance, string Bone, int Frame)[played.Models.Length];
        for (var frame = 0; frame <= last; frame++)
        {
            player.Evaluate(frame, playing: true);
            other.Evaluate(frame, playing: true);
            foreach (var (i, model) in played.Models.Index())
            {
                for (var bone = 0; bone < model.Model.Worlds.Length; bone++)
                {
                    var distance = Vector3.Distance(model.Model.Worlds[bone].Translation, part.Models[i].Model.Worlds[bone].Translation);
                    if (!(distance <= worst[i].Distance))
                    {
                        worst[i] = (distance, model.Model.Data.Bones[bone].Name, frame);
                    }
                }
            }
        }

        Say($"{string.Join(", ", baked)} baked, up to {last}: " + string.Join("; ", worst.Select((w, i) => $"{i} {played.Models[i].Source.ShownName}: {w.Distance:G4} {w.Bone} at {w.Frame}")));
        return worst;
    }

    /// <summary>Two that are 200 apart, each with several strands of hair, which are islands of their own for the engine.</summary>
    private static Project Apart() => Made(PhysicsNumber.One, (Strands(), Shake),
        (Strands(), model => model.Bone("体", [.. new[] { 0, 7, 19, 33, 60 }.Select((f, i) => Key(f, new(200 + (i % 2 * 3), i, 0), 20 * (i % 3)))])));

    /// <summary>体 with four strands of three bones.</summary>
    private static ModelData Strands()
    {
        var data = new ModelData();
        List<Bone> bones = [BoneModels.Bone("体", new(0, 20, 0))];
        List<RigidBody> bodies = [Body(0, new(0, 20, 0), 0)];
        List<Joint> joints = [];
        foreach (var strand in Enumerable.Range(0, 4))
        {
            var parent = 0;
            foreach (var link in Enumerable.Range(1, 3))
            {
                var at = new Vector3(5 * strand, 20 - (2 * link), 0);
                bones.Add(BoneModels.Bone($"髪{strand}{link}", at, parent));
                bodies.Add(Body(bones.Count - 1, at - Vector3.UnitY));
                joints.Add(Hinge(parent, bones.Count - 1, at));
                parent = bones.Count - 1;
            }
        }

        (data.Bones, data.RigidBodies, data.Joints) = ([.. bones], [.. bodies], [.. joints]);
        return data;
    }

    /// <summary>With 常に演算 the marks of the other one did not count, and it swings on as if they were not there.</summary>
    [Fact]
    public void Part_OfAlways_MarkedOthersSwingAsBefore()
    {
        Assert.InRange(Changes(Marked, 60, 0)[1].Distance, 0, 0.001f);

        static Project Marked()
        {
            var project = Apart();
            return project.With(WithModel(project.Document, 1, m => m with
            {
                Bones = [.. m.Bones.Select((keys, bone) => bone == 0 ? keys : [keys[0] with { IsPhysicsOff = true }, .. new[] { 10, 25, 40 }.Select(f => keys[0] with { Frame = f, IsPhysicsOff = true, Place = 900 + (50 * bone) + f })])],
            }));
        }
    }

    /// <summary>
    /// With keys for the first one in the project. With keys for the second it only tells how much it is: as Bullet does, <see cref="JointOrder"/> sorts the joints of all models at once, those between bodies that
    /// follow keys to the front, and this changes the order among the joints of the other model.
    /// </summary>
    [Fact]
    public void Part_Apart_OthersSwingAsBefore()
    {
        Assert.InRange(Changes(Apart, 60, 0)[1].Distance, 0, 0.001f);
        Changes(Apart, 60, 1);
    }

    /// <summary>The hair has keys behind the baked frames that say nothing of physics. It follows them, as it would without any, and does not begin to swing there while the other model does.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Part_BehindTheEnd_NothingSwings(int mode)
    {
        Project Load() => Made((PhysicsNumber)mode, (SwingBakeTests.Hair(1, 2, 3), model =>
        {
            Shake(model);
            model.Bone("髪１", Key(0), Key(30, turn: 40), Key(45, turn: -20));
            model.Bone("髪３", Key(0), Key(21, turn: 10), Key(22, turn: 20));
        }), (SwingBakeTests.Hair(1, 2, 3), Shake));
        var baked = Bake(Load(), Last, 0);
        var (part, still) = (Keyed(Load(), baked), Keyed(Load(), baked));
        Assert.Equal(mode == 3 ? 3 : 2, part.Document.Settings.PhysicsMode);
        still = still.With(still.Document with { Settings = still.Document.Settings with { PhysicsMode = 0 } });
        var (player, other) = (Player(part), Player(still));
        var swung = 0f;
        for (var frame = 0; frame <= 60; frame++)
        {
            player.Evaluate(frame, playing: true);
            other.Evaluate(frame, playing: true);
            for (var bone = 0; bone < 4; bone++)
            {
                Assert.InRange(Away(0, bone), 0, 0.0001f);
            }

            swung = Math.Max(swung, Away(1, 3));
        }

        Assert.True(swung > 1, "The other one does not swing.");

        float Away(int model, int bone) => Vector3.Distance(part.Models[model].Model.Worlds[bone].Translation, still.Models[model].Model.Worlds[bone].Translation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Part_Apart_NothingToWarnOf(int model)
    {
        var baked = Bake(Apart(), 60, model);
        Assert.Empty(Check(Keyed(Apart(), baked), baked));
    }

    /// <summary>Those of the sample dance beside each other and touch, so this only tells how much it is.</summary>
    [Fact]
    public void Part_OthersSwingAsBefore()
    {
        var project = SwingTests.Load("sample2");
        var last = Math.Min(299, project.LastFrame);
        var swinging = WithPhysics(project);
        foreach (var model in swinging)
        {
            var changes = Changes(() => SwingTests.Load("sample2"), last, model);
            Assert.All(changes.Where((_, i) => !swinging.Contains(i)), change => Assert.Equal(0, change.Distance));
        }
    }

    [Fact]
    public void Now_IsThatOfTheKeys()
    {
        var before = PoseEdits.SetBone(WithHair(), 1, EditProjects.Hair.Item, new(7, 8, 9), EditProjects.Turn(1));
        before = before with { Settings = before.Settings with { CurrentFrame = 20 } };
        var after = BakeEdits.Apply(before, Baked(30), 30, 1);
        var now = after.Models[1].Now;
        var bone = now.Bones[EditProjects.Hair.Item];
        Assert.True(Vector3.Distance(Pose(20).Move, bone.Move) < 1e-6f && (Pose(20).Turn - bone.Turn).Length() < 1e-6f);
        Assert.Equal((false, true, before.Models[1].Now.Bones[EditProjects.Hair.Item].IsSelected), (bone.IsEdited, bone.IsPhysicsOff, bone.IsSelected));
        Assert.Equal([false], now.Ik);
        Assert.Equal(20, after.Settings.CurrentFrame);
        Assert.Same(after.Models[1], new NowValues(after).ModelAt(1, 20));
    }

    [Fact]
    public void Written_AndReadAgain_IsTheSame()
    {
        IsWhole(BakeEdits.Apply(WithHair(), Baked(), Last, 1), "small");
        var project = Switching();
        IsWhole(BakeEdits.Apply(project.Document, Bake(project, Last, 0), Last, 1), "with two IKs");
    }

    [Fact]
    public void Played_FromTheMiddle_IsTheSame()
    {
        Project Load() => SwingTests.Load("sample2");
        var baked = Bake(Load(), 150, WithPhysics(Load()));
        var (whole, late) = (Keyed(Load(), baked), Keyed(Load(), baked));
        Assert.Equal(0, whole.Document.Settings.PhysicsMode);
        var (player, other) = (Player(whole), Player(late));
        for (var frame = 0; frame <= 150; frame++)
        {
            player.Evaluate(frame, playing: true);
            if (frame >= 100)
            {
                other.Evaluate(frame, playing: true);
                Assert.All(whole.Models.Zip(late.Models), m => Assert.True(m.First.Model.Worlds.ToArray().AsSpan().SequenceEqual(m.Second.Model.Worlds.ToArray()), $"{m.First.Source.ShownName} at {frame}"));
            }
        }
    }

    /// <summary>Only the first two frames count: what the project had behind the end, and what the user does to other keys afterwards, change nothing.</summary>
    [Fact]
    public void IsBaked_TellsThem()
    {
        var project = Switching();
        Assert.False(BakeEdits.IsBaked(project.Document.Models[0]));
        Assert.False(BakeEdits.IsBaked(WithHair().Models[1]));
        var two = BakeEdits.Apply(project.Document, Bake(project, Last, 0), Last, 1).Models[0];
        var one = BakeEdits.Apply(WithHair(), Baked(), Last, 1).Models[1];
        foreach (var (model, bone) in new[] { (two, 2), (one, EditProjects.Hair.Item) })
        {
            Assert.True(BakeEdits.IsBaked(model));
            var keys = model.Bones[bone];
            foreach (var at in new[] { 0, 1, 2, 10, Last })
            {
                Assert.Equal(at > 1, IsBaked(keys.SetItem(at, keys[at] with { IsPhysicsOff = false })));
                Assert.Equal(at > 1, IsBaked(keys.RemoveAt(at)));
            }

            Assert.True(IsBaked(keys.Add(keys[^1] with { Frame = 100, IsPhysicsOff = false })));
            Assert.False(IsBaked(keys[..1]));
            Assert.False(BakeEdits.IsBaked(model with { Data = null }));

            bool IsBaked(ImmutableArray<PmmBoneKey> changed) => BakeEdits.IsBaked(model with { Bones = model.Bones.SetItem(bone, changed) });
        }

        // The project has keys behind the end: at 25, and here at 22 and 23.
        Assert.All(new[] { 24, 23, 22 }, last => Assert.True(BakeEdits.IsBaked(BakeEdits.Apply(WithHair(), Baked(last), last, 1).Models[1])));
        var document = WithModel(project.Document, 0, m => m with
        {
            Bones = m.Bones.SetItem(1, [m.Bones[1][0], m.Bones[1][0] with { Frame = Last + 2, Place = 900 }, m.Bones[1][0] with { Frame = Last + 3, Place = 901 }]),
        });
        Assert.True(BakeEdits.IsBaked(BakeEdits.Apply(document, Bake(project, Last, 0), Last, 1).Models[0]));

        // Nothing swings.
        Assert.False(BakeEdits.IsBaked(one with { Data = WithBodies(one.Data!) }));
    }
}
