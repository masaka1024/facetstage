using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>Models and accessories that come and go, their orders, and what hangs on what: against MMD's recordings, and what no recording has.</summary>
public sealed class ObjectEditTests
{
    private static PmmDocument Small { get; } = EditProjects.Small();

    private static ModelData Doll => Small.Models[0].Data!;

    /// <summary>model_add: first an accessory, then a model with names that a project cannot have.</summary>
    [Fact]
    public void Add_MatchesMmd()
    {
        var recording = EditRecordings.Get("model_add");
        var (after, after2) = (recording.After, recording.Project("after_2"));
        var hat = after.Accessories.Single();
        var edited = ModelEdits.AddAccessory(recording.Before, hat.File);
        EditRuleTests.Same(after, edited, "accessory");

        var model = after2.Models.Single();
        edited = ModelEdits.AddModel(edited, model.File, model.Data!);
        Assert.Equal((model.Number, model.DrawOrder, model.CalculationOrder), (edited.Models[0].Number, edited.Models[0].DrawOrder, edited.Models[0].CalculationOrder));

        // The eye is written in another way while a model is edited, for which CameraInFile is there.
        Assert.Contains(model.BoneNames, n => n.Text.Length == 0);
        EditRuleTests.Same(after2 with { CameraNow = edited.CameraNow }, edited, "model");
        EditProjects.IsWhole(edited);
    }

    /// <summary>model_delete: numbers and references of the others stay, orders close up, and a new model takes the number that is free.</summary>
    [Fact]
    public void Remove_MatchesMmd()
    {
        var recording = EditRecordings.Get("model_delete");
        var (before, after, after2) = (recording.Before, recording.After, recording.Project("after_2"));
        Assert.Equal([0, 1, 2], before.Models.Select(m => m.Number));
        var edited = ModelEdits.RemoveModel(before, 1);
        EditRuleTests.Same(WithAccessoriesOf(after, edited), edited, "removed");
        Assert.True(edited.View.IsEditingCamera);
        EditProjects.IsWhole(edited);

        var meiko = after2.Models[1];
        edited = ModelEdits.AddModel(edited, meiko.File, meiko.Data!);
        Assert.Equal([0, 1, 2], edited.Models.Select(m => m.Number));
        EditRuleTests.Same(WithAccessoriesOf(after2, edited) with { CameraNow = edited.CameraNow }, edited, "added");
    }

    /// <summary>MMD leaves the number of the bone where there is no model any more, and calculates accessories without a key anew when カメラ編 comes: 編集の働き.md.</summary>
    private static PmmDocument WithAccessoriesOf(PmmDocument mmd, PmmDocument edited) => mmd with
    {
        Accessories =
        [
            .. mmd.Accessories.Zip(edited.Accessories, (its, own) => its with
            {
                Keys = [.. its.Keys.Select(k => k with { Parent = Plain(k.Parent) })],
                Now = its.Now with { Parent = Plain(its.Now.Parent), Transparency = own.Now.Transparency, Position = own.Now.Position, Turn = own.Now.Turn, Size = own.Now.Size },
            }),
        ],
    };

    private static PmmBoneRef Plain(PmmBoneRef bone) => bone.IsNone ? PmmBoneRef.None : bone;

    /// <summary>orders: the three windows, and an accessory that goes.</summary>
    [Fact]
    public void Orders_MatchMmd()
    {
        var recording = EditRecordings.Get("orders");
        var edited = ModelEdits.SetDrawOrder(recording.Before, InOrder(recording.After, m => m.DrawOrder));
        EditRuleTests.Same(WithAccessoriesOf(recording.After, edited), edited, "drawn");

        var after2 = recording.Project("after_2");
        edited = ModelEdits.SetCalculationOrder(edited, InOrder(after2, m => m.CalculationOrder));
        EditRuleTests.Same(WithAccessoriesOf(after2, edited), edited, "calculated");

        var after3 = recording.Project("after_3");
        edited = ModelEdits.SetAccessories(edited, [.. after3.Accessories.Index().OrderBy(a => a.Item.DrawOrder).Select(a => (a.Index, a.Item.Name.Text))], after3.Settings.FirstAccessoryAfterModels);
        EditRuleTests.Same(WithAccessoriesOf(after3, edited) with { AccessoryPanel = edited.AccessoryPanel }, edited, "accessories");

        // On purpose another one: after its window MMD's panel shows the accessory that is drawn first; here the one that was shown stays.
        Assert.Equal((2, 0), (after3.AccessoryPanel.Selected, edited.AccessoryPanel.Selected));

        edited = ModelEdits.RemoveAccessory(edited, 1);
        var after4 = recording.Project("after_4");
        Assert.Equal([0, 2], after4.Accessories.Select(a => a.Number));
        EditRuleTests.Same(WithAccessoriesOf(after4, edited), edited, "removed");
        EditProjects.IsWhole(edited);

        static int[] InOrder(PmmDocument document, Func<PmmModel, int> order) => [.. document.Models.Index().OrderBy(m => order(m.Item)).Select(m => m.Index)];
    }

    /// <summary>The .emm that MME has written beside each step of orders: the objects have the numbers of the order in which they are drawn, and they stay their own.</summary>
    [Fact]
    public void Orders_NumberTheEffectsAsMmeDoes()
    {
        var recording = EditRecordings.Get("orders");
        var after = recording.After;
        var content = new ProjectContent(after, List("after"));

        // Each has an effect of its own, by which it is known again.
        content = content with
        {
            Effects = content.Effects! with { Tabs = [content.Effects.Tabs[0] with { Entries = [.. content.Effects.Objects.Select(o => new EmmEntry(o.Id, null, EmmEffect.File, Path.GetFileName(o.File) + ".fx", null))] }] },
        };
        Same("after");
        Do(d => ModelEdits.SetDrawOrder(d, InOrder(recording.Before)));
        Assert.NotEqual(List("after").Objects.Select(o => o.File), content.Effects!.Objects.Select(o => o.File));
        Do(d => ModelEdits.SetDrawOrder(d, InOrder(after)));
        Same("after");
        Do(d => ModelEdits.SetCalculationOrder(d, [2, 0, 1]));
        Same("after_2");
        var after3 = recording.Project("after_3");
        Do(d => ModelEdits.SetAccessories(d, [.. after3.Accessories.Index().OrderBy(a => a.Item.DrawOrder).Select(a => (a.Index, a.Item.Name.Text))], after3.Settings.FirstAccessoryAfterModels));
        Same("after_3");
        Do(d => ModelEdits.RemoveAccessory(d, 1));
        Same("after_4");

        // Read as MME has written it, nothing has to be looked for by its file.
        foreach (var name in new[] { "after", "after_2", "after_3", "after_4" })
        {
            var (document, list) = (recording.Project(name), List(name));
            var found = EmmObjects.Match(list, document, []);
            Assert.Equal(list.Objects.Length, found.Count);
            Assert.All(list.Objects.Where(o => !o.IsAccessory), o => Assert.EndsWith(o.File, document.Models[found[o.Id].Index].File.Text));
        }

        void Do(Func<PmmDocument, PmmDocument> edit) => content = ModelEdits.Do(content, edit);

        void Same(string name)
        {
            var list = List(name);
            Assert.Equal(list.Objects.Select(o => (o.Id, o.File)), content.Effects!.Objects.Select(o => (o.Id, o.File)));
            Assert.All(content.Effects.Objects, o => Assert.Equal(Path.GetFileName(o.File) + ".fx", content.Effects.Tabs[0].Find(o.Id)!.File));
        }

        EmmData List(string name) => EmmReader.Read(new MemoryStream(File.ReadAllBytes(recording.PathOf(name + ".emm"))));

        static int[] InOrder(PmmDocument document) => [.. document.Models.Index().OrderBy(m => m.Item.DrawOrder).Select(m => m.Index)];
    }

    /// <summary>Two models of one file are known only by the order in which they are drawn: when it is read, after it was changed, and after undo.</summary>
    [Fact]
    public void Twins_KeepTheirEffects_WhenTheOrderChanges()
    {
        var twins = Twins();
        var effects = ListOf("Pmd1 = C:\\t.pmx\nPmd2 = C:\\t.pmx\nAcs3 = C:\\a\\hat.x\n[Effect]\nPmd1 = first.fx\nPmd2 = second.fx");
        Assert.Equal(["second.fx", "first.fx"], Of(twins, effects));

        var session = new EditSession(twins, effects);
        session.Do("a", c => ModelEdits.Do(c, d => ModelEdits.SetDrawOrder(d, [0, 1])));
        Assert.Equal(["Pmd2=first.fx", "Pmd1=second.fx"], session.Effects!.Tabs[0].Entries.Select(e => $"{e.Id}={e.File}"));
        Assert.Equal(["second.fx", "first.fx"], Of(session.Document, session.Effects));

        // An accessory that is drawn before the models now.
        session.Do("b", c => ModelEdits.Do(c, d => ModelEdits.SetAccessories(d, [(0, "hat")], 1)));
        Assert.Equal(["Acs1", "Pmd2", "Pmd3"], session.Effects.Objects.Select(o => o.Id));
        Assert.Equal(["second.fx", "first.fx"], Of(session.Document, session.Effects));
        Assert.True(session.Undo() && session.Undo());
        Assert.Same(effects, session.Effects);
        Assert.Equal(["second.fx", "first.fx"], Of(session.Document, session.Effects!));
    }

    /// <summary>FacetStage numbered the accessories and then the models, as they stand in the project. Such a list says it itself when it cannot be the other.</summary>
    [Fact]
    public void Twins_OfAnOldList_KeepTheirEffects()
    {
        var twins = Twins();
        var old = ListOf("Acs1 = C:\\a\\hat.x\nPmd2 = C:\\t.pmx\nPmd3 = C:\\t.pmx\n[Effect]\nPmd2 = first.fx\nPmd3 = second.fx");
        Assert.Equal(["first.fx", "second.fx"], Of(twins, old));

        // The next edit numbers it anew.
        var after = ModelEdits.Do(new ProjectContent(twins, old), d => ModelEdits.AddModel(d, @"C:\new.pmx", Doll));
        Assert.Equal(["Pmd1", "Pmd2", "Pmd3", "Acs4"], after.Effects!.Objects.Select(o => o.Id));
        Assert.Equal(["first.fx", null, "second.fx"], Of(after.Document, after.Effects));

        // One that fits both is one of MME.
        var before = twins with { Settings = twins.Settings with { FirstAccessoryAfterModels = 1 } };
        Assert.Equal(["second.fx", "first.fx"], Of(before, old));

        // One object is not where the old order has it: then the drawing order counts, and the files.
        var other = ListOf("Acs1 = C:\\a\\hat.x\nPmd2 = C:\\t.pmx\nPmd3 = C:\\other.pmx\n[Effect]\nPmd2 = first.fx\nPmd3 = second.fx");
        Assert.Equal(["first.fx", null], Of(twins, other));
    }

    /// <summary>The second is drawn first, and the accessory after both.</summary>
    private static PmmDocument Twins() => Small with
    {
        Models = [.. Small.Models.Select((m, i) => m with { File = @"C:\t.pmx", DrawOrder = 2 - i })], Settings = Small.Settings with { FirstAccessoryAfterModels = 0 },
    };

    private static EmmData ListOf(string objects) => EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes("[Object]\n" + objects + "\n")));

    /// <summary>The effect of each model, in the order of the project.</summary>
    private static string?[] Of(PmmDocument document, EmmData effects)
    {
        var found = EmmObjects.Match(effects, document, []);
        return [.. document.Models.Select((_, i) => found.Where(f => f.Value == new ProjectObject(false, i)).Select(f => effects.Tabs[0].Find(f.Key)?.File).SingleOrDefault())];
    }

    /// <summary>The list 対象ボーン of all models that MMD has put into a project here.</summary>
    [Fact]
    public void ParentableBones_AreThoseOfMmd()
    {
        var models = new[] { "model_add", "model_delete", "orders", "parent_none" }.SelectMany(name => EditRecordings.Get(name).Series().SelectMany(s => s.Project.Models)).DistinctBy(m => m.File).ToArray();
        Assert.True(models.Length >= 5);
        Assert.All(models, m => Assert.Equal(m.ParentableBones, ModelInProject.ParentableBones(m.Data!)));
    }

    /// <summary>parent_none and parent_keep: 外親登録 leaves the values of the bone, フレーム登録 keeps the place.</summary>
    [Fact]
    public void Parent_MatchesMmd()
    {
        var none = EditRecordings.Get("parent_none");
        var edited = none.Before;
        foreach (var (bone, parent, keeps) in new (string, PmmBoneRef, bool)[] { ("左足ＩＫ", PmmBoneRef.None, true), ("右足ＩＫ", PmmBoneRef.Ground, true), ("", new PmmBoneRef(0, IndexOf(none.Before, 0, "右手首")), false) })
        {
            edited = Hung(edited, none.PathOf("before.pmm"), bone.Length == 0 ? -1 : IndexOf(edited, 1, bone), parent, keeps);
        }

        Compare(none.After, edited, "左足ＩＫ", "右足ＩＫ");

        var keep = EditRecordings.Get("parent_keep");
        edited = Hung(keep.Before, keep.PathOf("before.pmm"), IndexOf(keep.Before, 1, "センター"), new PmmBoneRef(0, IndexOf(keep.Before, 0, "左手首")), false);
        edited = KeyEdits.Register(edited, [new TrackRef(TrackKind.Bone, 1, IndexOf(edited, 1, "センター"))], 10, EditProjects.Usual);
        Compare(keep.After, edited);

        // From behind Ctrl+Z of MMD, which leaves the parent.
        edited = Hung(keep.Project("after_undo"), keep.PathOf("after_undo.pmm"), IndexOf(keep.Before, 1, "センター"), PmmBoneRef.None, true);
        Compare(keep.Project("after_2"), edited, "センター");

        static PmmDocument Hung(PmmDocument document, string file, int bone, PmmBoneRef parent, bool keeps) =>
            ModelEdits.SetParent(document, 1, bone, parent, keeps ? PoseOf(document, file) : null, EditProjects.Usual);

        static void Compare(PmmDocument mmd, PmmDocument own, params string[] moved)
        {
            foreach (var bone in moved.Select(name => IndexOf(mmd, 1, name)))
            {
                var (its, ours) = (mmd.Models[1].Bones[bone].Single(k => k.Frame == 10), own.Models[1].Bones[bone].Single(k => k.Frame == 10));
                TestContext.Current.TestOutputHelper!.WriteLine($"{mmd.Models[1].BoneNames[bone]}: MMD {its.Move} {its.Turn}, FacetStage {ours.Move} {ours.Turn}");
                Assert.InRange(Vector3.Distance(its.Move, ours.Move), 0, 0.001f);
                Assert.InRange(1 - Math.Abs(Quaternion.Dot(its.Turn, ours.Turn)), -1e-6f, 1e-6f);
            }

            // The marks for what is selected are the one thing on purpose: MMD has them on a bone that its panel does not show.
            mmd = mmd with { Models = mmd.Models.SetItem(1, Like(mmd.Models[1], own.Models[1])), CameraNow = own.CameraNow };
            EditRuleTests.Same(mmd, own);

            PmmModel Like(PmmModel model, PmmModel other) => model with
            {
                Panel = model.Panel with { SelectedBone = other.Panel.SelectedBone },
                Now = model.Now with { Bones = [.. model.Now.Bones.Zip(other.Now.Bones, (b, o) => b with { IsSelected = o.IsSelected, Move = Vector3.Distance(b.Move, o.Move) < 0.001f ? o.Move : b.Move, Turn = o.Turn })] },
                Bones =
                [
                    .. model.Bones.Zip(other.Bones, (keys, others) => keys.Length != others.Length ? keys
                        : [.. keys.Zip(others, (k, o) => Vector3.Distance(k.Move, o.Move) < 0.001f && Math.Abs(Quaternion.Dot(k.Turn, o.Turn)) > 1 - 1e-6f ? k with { Move = o.Move, Turn = o.Turn } : k)]),
                ],
            };
        }
    }

    internal static int IndexOf(PmmDocument document, int model, string bone) => document.Models[model].BoneNames.IndexOf(bone);

    /// <summary>The picture of now.</summary>
    internal static PoseState PoseOf(PmmDocument document, string file)
    {
        var project = FacetStage.Scene.Project.Create(file, document, new AssetLocator(PmmFiles.Recording, file));
        var frame = document.Settings.CurrentFrame;
        project.Solve(frame, PoseSource.Now);
        var keeper = new PoseKeeper();
        keeper.Take(project, new FrameState { Camera = new Camera(Vector3.Zero, 45, Vector3.Zero, 0.5f, 1), Light = new Light(-Vector3.UnitY, Vector3.One), Objects = [], Width = 1280, Height = 720 }, frame, 1);
        return keeper.Pose!;
    }

    /// <summary>How many are drawn before the models is a number of its own, and can be changed when there are none. The window does not offer that yet.</summary>
    [Fact]
    public void SetAccessories_WithoutAny_KeepsTheNumber()
    {
        var after = ModelEdits.SetAccessories(ModelEdits.NewProject(), [], 0);
        Assert.Equal((0, 0), (after.Settings.FirstAccessoryAfterModels, after.Accessories.Length));
    }

    /// <summary>With numbers that have gaps, with others that follow it and all kinds of keys: undo is exactly what was.</summary>
    [Fact]
    public void AddRemoveUndo_KeepsNumbers()
    {
        var session = new EditSession(Small);
        session.Do("a", d => ModelEdits.AddModel(d, @"C:\new.pmx", Doll));
        session.Do("b", d => ModelEdits.AddAccessory(d, @"C:\new.x"));
        Assert.Equal([0, 1, 5], session.Document.Models.Select(m => m.Number));
        Assert.Equal([0, 1], session.Document.Accessories.Select(a => a.Number));
        Assert.Equal([0, 1, 5], session.Document.Settings.Ranges!.Value.Select(r => r.Model));
        EditProjects.IsWhole(session.Document);
        var full = session.Document;
        session.Do("c", d => ModelEdits.RemoveModel(d, 0));
        session.Do("d", d => ModelEdits.RemoveAccessory(d, 0));
        Assert.Equal([1, 5], session.Document.Models.Select(m => m.Number));
        Assert.Equal([1], session.Document.Accessories.Select(a => a.Number));
        Assert.Equal([1, 5], session.Document.Settings.Ranges!.Value.Select(r => r.Model));
        EditProjects.IsWhole(session.Document);
        Assert.True(session.IsChanged);
        Assert.True(session.Undo() && session.Undo());
        Assert.Same(full, session.Document);
        Assert.True(session.Undo() && session.Undo());
        Assert.Same(Small, session.Document);
        Assert.False(session.IsChanged);
        Assert.True(session.Redo() && session.Redo());
        Assert.Same(full, session.Document);
    }

    /// <summary>One on which another model hangs: that one keeps its values and hangs on nothing. The ground is another thing.</summary>
    [Fact]
    public void RemoveParentModel()
    {
        var document = EditProjects.WithModel(Small, 1, m => m with { Display = m.Display.SetItem(2, m.Display[2] with { Parents = [.. m.Display[2].Parents.Select(_ => PmmBoneRef.Ground)] }) });
        Assert.Contains(document.Models[1].Display, k => k.Parents.Any(p => p.Model == 0));
        var after = ModelEdits.RemoveModel(document, 0);
        var model = after.Models.Single();
        Assert.Equal(5, model.Number);
        Assert.Equal(document.Models[1].Display.Select(k => k.Frame), model.Display.Select(k => k.Frame));
        Assert.All(model.Display[..2], k => Assert.All(k.Parents, p => Assert.Equal(PmmBoneRef.None, p)));
        Assert.All(model.Display[2].Parents, p => Assert.Equal(PmmBoneRef.Ground, p));
        Assert.Equal(document.Models[1].Bones, model.Bones);
        Assert.Empty(PmmCheck.Added(document, after));
    }

    /// <summary>One that the camera and an accessory follow, in keys and now.</summary>
    [Fact]
    public void RemoveFollowedModel()
    {
        var document = Small.InCameraMode();
        document = document with
        {
            CameraNow = document.CameraNow with { Follow = new PmmBoneRef(5, 1) },
            Accessories = [document.Accessories[0] with { Now = document.Accessories[0].Now with { Parent = new PmmBoneRef(5, 2) } }],
        };
        var after = ModelEdits.RemoveModel(document, 1);
        Assert.DoesNotContain(after.Camera, k => k.Follow.IsBone);
        Assert.DoesNotContain(after.Accessories[0].Keys, k => k.Parent.IsBone);
        Assert.False(after.CameraNow.Follow.IsBone || after.Accessories[0].Now.Parent.IsBone);
        Assert.Equal(document.Camera.Select(k => k with { Follow = PmmBoneRef.None }).Select(k => (k.Position, k.Angle, k.Distance)), after.Camera.Select(k => (k.Position, k.Angle, k.Distance)));
        Assert.Equal(document.Accessories[0].Now with { Parent = PmmBoneRef.None, IsVisible = false }, after.Accessories[0].Now);
        Assert.False(after.Accessories[0].Keys[1].IsVisible);
        Assert.Equal(document.Accessories[0].Keys[2], after.Accessories[0].Keys[2]);
        Assert.Empty(PmmCheck.Added(document, after));
        Assert.Equal(0, after.View.SelectedModel);
    }

    /// <summary>A damaged file, or one of another program, names models that it has not. A new model does not get such a number, as all of it would hang on that one then without a word.</summary>
    [Fact]
    public void Add_TakesNoNumberThatIsStillNamed()
    {
        var hat = Small.Accessories[0];
        var document = EditProjects.WithModel(Small, 0, m => m with
        {
            Display = [m.Display[0] with { Parents = m.Display[0].Parents.SetItem(0, new PmmBoneRef(6, 0)) }, .. m.Display[1..]],
            Now = m.Now with { Parents = m.Now.Parents.SetItem(0, m.Now.Parents[0] with { Parent = new PmmBoneRef(7, 0) }) },
        });
        document = document with
        {
            Camera = [document.Camera[0] with { Follow = new PmmBoneRef(1, 0) }, .. document.Camera[1..]],
            CameraNow = document.CameraNow with { Follow = new PmmBoneRef(2, 0) },
            Accessories = [hat with { Keys = [hat.Keys[0] with { Parent = new PmmBoneRef(3, 0) }, .. hat.Keys[1..]], Now = hat.Now with { Parent = new PmmBoneRef(4, 0) } }],
        };
        var after = ModelEdits.AddModel(document, @"C:\neu.pmx", EditProjects.Doll);
        Assert.Equal([0, 5, 8], after.Models.Select(m => m.Number));
        Assert.Equal(PmmCheck.Problems(document), PmmCheck.Problems(after));

        // When there is no other number left it is the smallest that no model has, so that a model can come at all.
        var key = document.Camera[^1];
        document = document with { Camera = [.. document.Camera, .. Enumerable.Range(0, 256).Select(i => key with { Frame = key.Frame + 1 + i, Place = 0, Follow = new PmmBoneRef(i, 0) })] };
        Assert.Equal([0, 1, 5], ModelEdits.AddModel(document, @"C:\neu.pmx", EditProjects.Doll).Models.Select(m => m.Number));
    }

    /// <summary>What ray-mmd and others have been told about an object stays with it, whatever comes before it.</summary>
    [Fact]
    public void Add_KeepsOtherEffects()
    {
        var effects = EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes("""
            [Info]
            Version = 3
            [Object]
            Acs1 = C:\a\hat.x
            Pmd2 = C:\0.pmx
            Pmd3 = C:\5.pmx
            [Effect]
            Acs1 = ray.fx
            Pmd2 = zero.fx
            Pmd2[1] = part.fx
            Pmd3 = five.fx
            [Effect@Map]
            Owner = Acs1
            Pmd2 = map0.fx
            Pmd3 = map5.fx
            Pmd3.show = false
            """)));
        var session = new EditSession(Small, effects);
        Assert.Equal(["ray.fx", "zero.fx", "part.fx", "five.fx"], effects.Tabs[0].Entries.Select(e => e.File));
        session.Do("a", c => ModelEdits.Do(c, d => ModelEdits.AddModel(d, @"C:\new.pmx", Doll)));
        Assert.Equal(["Acs1=ray.fx", "Pmd2=zero.fx", "Pmd2=part.fx", "Pmd3=five.fx"], Main());
        Assert.Equal([@"C:\a\hat.x", @"C:\0.pmx", @"C:\5.pmx", @"C:\new.pmx"], session.Effects!.Objects.Select(o => o.File));
        Assert.Equal(["Pmd2=map0.fx", "Pmd3=map5.fx"], [.. session.Effects.Tabs[1].Entries.Where(e => e.File is not null).Select(e => $"{e.Id}={e.File}")]);

        session.Do("b", c => ModelEdits.Do(c, d => ModelEdits.RemoveModel(d, 0)));
        Assert.Equal(["Acs1=ray.fx", "Pmd2=five.fx"], Main());
        Assert.DoesNotContain(session.Effects!.Objects, o => o.File == @"C:\0.pmx");
        session.Do("c", c => ModelEdits.Do(c, d => ModelEdits.RemoveAccessory(d, 0)));
        Assert.Equal(["Pmd1=five.fx"], Main());
        Assert.Single(session.Effects!.Tabs);

        Assert.True(session.Undo() && session.Undo() && session.Undo());
        Assert.Same(effects, session.Effects);

        string[] Main() => [.. session.Effects!.Tabs[0].Entries.Select(e => $"{e.Id}={e.File}")];
    }

    /// <summary>Two of the same file: the list knows them only by their order, the edit by their numbers.</summary>
    [Fact]
    public void Remove_OneOfTwins_KeepsTheEffectOfTheOther()
    {
        var twins = Small with { Models = [.. Small.Models.Select(m => m with { File = @"C:\t.pmx" })] };
        var effects = EmmReader.Read(new MemoryStream(FacetStage.Motions.PmmWriter.Bytes("[Object]\nAcs1 = C:\\a\\hat.x\nPmd2 = C:\\t.pmx\nPmd3 = C:\\t.pmx\n[Effect]\nPmd2 = first.fx\nPmd3 = second.fx")));
        var after = ModelEdits.Do(new ProjectContent(twins, effects), d => ModelEdits.RemoveModel(d, 0));
        Assert.Equal(["Pmd2=second.fx"], after.Effects!.Tabs[0].Entries.Select(e => $"{e.Id}={e.File}"));
    }

    /// <summary>What MMD's file cannot hold is refused with a reason or made to fit, so that the project can be saved.</summary>
    [Fact]
    public void Names_ThatAFileCannotHave_NeverStopSaving()
    {
        Assert.Contains("書けない文字", Assert.Throws<EditException>(() => ModelEdits.AddModel(Small, @"C:\한국\a.pmx", Doll)).Message);
        Assert.Throws<EditException>(() => ModelEdits.AddAccessory(Small, @"C:\" + new string('あ', 130) + ".x"));

        var place = new VacData("帽子♥" + new string('長', 80), "a.x", 2, new Vector3(1, 2, 3), new Vector3(0.1f, 0, 0), "頭");
        var after = ModelEdits.AddAccessory(Small, @"C:\a.vac", null, place);
        var its = after.Accessories[^1];
        Assert.StartsWith("帽子?長", its.Name.Text);
        Assert.Equal((new PmmBoneRef(5, 1), place.Position, place.Turn, 2f), (its.Now.Parent, its.Now.Position, its.Now.Turn, its.Now.Size));
        EditProjects.IsWhole(after);

        var model = new ModelData { Name = "모델" + new string('長', 200), Bones = [new Bone { Name = "뼈" }], DisplayFrames = [.. Enumerable.Range(0, 300).Select(i => new DisplayFrame($"{i}", "", false, []))] };
        after = ModelEdits.AddModel(Small, @"C:\a.pmx", model);
        Assert.Equal((255, 255), (after.Models[1].Panel.FrameRows, after.Models[1].Panel.OpenFrames.Length));
        EditProjects.IsWhole(after);
        EditProjects.IsWhole(ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\empty.pmx", new ModelData()));
    }

    /// <summary>The file has one byte for each number.</summary>
    [Fact]
    public void Add_MoreThanTheFileHolds_IsRefused()
    {
        var document = ModelEdits.NewProject();
        for (var i = 0; i < 255; i++)
        {
            document = ModelEdits.AddAccessory(ModelEdits.AddModel(document, @"C:\a.pmx", new ModelData()), @"C:\a.x");
        }

        EditProjects.IsWhole(document);
        Assert.Contains("255", Assert.Throws<EditException>(() => ModelEdits.AddModel(document, @"C:\a.pmx", Doll)).Message);
        Assert.Throws<EditException>(() => ModelEdits.AddAccessory(document, @"C:\a.x"));
    }

    /// <summary>A damaged file can give two objects the same number. It can still be opened and saved, with the same one chosen.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DoubledNumbers_CanBeSaved(int chosen)
    {
        var document = EditRecordings.Get("model_delete").Before;
        document = document with
        {
            Accessories = [],
            Models = [document.Models[0], document.Models[0]],
            View = document.View with { IsEditingCamera = false, SelectedModel = chosen },
            Settings = document.Settings with { Ranges = [(0, 3), (0, 3)] },
        };
        using var file = new MemoryStream();
        PmmWriter.Write(file, document);
        Assert.Equal(chosen, PmmFiles.Read(file.ToArray()).View.SelectedModel);
    }

    /// <summary>The accessory that a file names as chosen is its number: orders, after_4, has 2 where only two are left.</summary>
    [Fact]
    public void ChosenAccessory_IsANumberInTheFile()
    {
        var document = ModelEdits.RemoveAccessory(ModelEdits.AddAccessory(ModelEdits.AddAccessory(Small, @"C:\b.x"), @"C:\c.x"), 1);
        document = document with { AccessoryPanel = document.AccessoryPanel with { Selected = 1 }, View = document.View with { SelectedModel = 1 } };
        Assert.Equal(2, document.Accessories[1].Number);
        var stream = new MemoryStream();
        PmmWriter.Write(stream, document);
        var again = PmmFiles.Read(stream.ToArray(), _ => Doll);
        Assert.Equal((1, 1), (again.AccessoryPanel.Selected, again.View.SelectedModel));
        byte[] chosen = [2, .. BitConverter.GetBytes(document.AccessoryPanel.Scroll), 2, .. "hat"u8];
        Assert.True(stream.ToArray().AsSpan().IndexOf(chosen) > 0);
    }

    [Fact]
    public void Parent_OnItselfOrNothing_IsRefused()
    {
        Assert.Throws<EditException>(() => ModelEdits.SetParent(Small, 1, 2, new PmmBoneRef(5, 0), null, EditProjects.Usual));
        Assert.Throws<EditException>(() => ModelEdits.SetParent(Small, 1, 2, new PmmBoneRef(3, 0), null, EditProjects.Usual));
        Assert.Throws<EditException>(() => ModelEdits.SetParent(Small, 1, 2, new PmmBoneRef(0, 99), null, EditProjects.Usual));
        Assert.Throws<EditException>(() => ModelEdits.SetParent(Small, 1, 1, new PmmBoneRef(0, 0), null, EditProjects.Usual));
    }

    /// <summary>The rows that are chosen in the camera mode: they go with their accessory, wherever it stands then, and those of one that has gone are not chosen any more.</summary>
    [Fact]
    public void ChosenRows_FollowTheirAccessory()
    {
        var three = ModelEdits.AddAccessory(ModelEdits.AddAccessory(ModelEdits.AddAccessory(ModelEdits.NewProject(), @"C:\a.x"), @"C:\b.x"), @"C:\c.x");
        TrackRef[] rows = [.. Enumerable.Range(0, 3).Select(i => new TrackRef(TrackKind.Accessory, i, 0))];
        var marks = new TimelineMarks([], rows[2]) { Others = [rows[0], rows[1], new TrackRef(TrackKind.Light, 0, 0)] };
        var two = ModelEdits.RemoveAccessory(three, 0);
        var moved = marks.For(three, two);
        Assert.Equal(rows[1], moved.Chosen);
        Assert.Equal([rows[0], new TrackRef(TrackKind.Light, 0, 0)], moved.Others.OrderBy(row => row.Kind == TrackKind.Light));
        Assert.Null(new TimelineMarks([], rows[0]).For(three, two).Chosen);
        Assert.Same(marks, marks.For(three, three));
        Assert.Same(marks, marks.For(three, three with { Settings = three.Settings with { CurrentFrame = 5 } }));

        // The one clicked last has gone, and others are still chosen: one of them counts, as after a click with Ctrl.
        var last = marks.For(three, ModelEdits.RemoveAccessory(three, 2));
        Assert.Equal((3, true), (last.Others.Count + 1, last.Chosen is not null));
    }

    /// <summary>A damaged file has two accessories with one number: nothing may end the program, and each still is where it was. The first one wins where nobody can say.</summary>
    [Fact]
    public void DoubledNumbers_OfAccessories_EndNothing()
    {
        var two = ModelEdits.AddAccessory(ModelEdits.AddAccessory(ModelEdits.NewProject(), @"C:\a.x"), @"C:\a.x");
        two = two with { Accessories = [.. two.Accessories.Select(a => a with { Number = 0 })] };
        TrackRef[] rows = [new(TrackKind.Accessory, 0, 0), new(TrackKind.Accessory, 1, 0)];
        var three = ModelEdits.AddAccessory(two, @"C:\b.x");
        Assert.Equal(rows[0], TimelineMarks.None.Choose(rows[0], false).For(two, three).Chosen);
        Assert.Equal(rows[1], TimelineMarks.None.Choose(rows[1], false).For(two, three).Chosen);
        foreach (var row in rows)
        {
            var pasted = KeyClipboard.Copy(two.Select(row, 0)).Paste(three, 7, PasteKind.Same);
            Assert.Equal([row.Owner == 0 ? 2 : 1, row.Owner == 1 ? 2 : 1, 1], pasted.Accessories.Select(a => a.Keys.Length));
        }

        var effects = ListOf("Acs1 = C:\\a.x\nAcs2 = C:\\a.x\n[Effect]\nAcs1 = first.fx\nAcs2 = second.fx");
        Assert.Contains(ModelEdits.Do(new ProjectContent(two, effects), d => ModelEdits.AddModel(d, @"C:\a.pmx", Doll)).Effects!.Tabs[0].Entries, e => e.File == "first.fx");
    }

    /// <summary>What is behind the models stays there when one before them goes; ASSUMED, as no recording has it.</summary>
    [Fact]
    public void RemoveAccessory_BeforeTheModels_KeepsTheOthersBehind()
    {
        var document = ModelEdits.NewProject();
        foreach (var name in new[] { "a", "b", "c" })
        {
            document = ModelEdits.AddAccessory(document, $@"C:\{name}.x");
        }

        document = document with { Settings = document.Settings with { FirstAccessoryAfterModels = 2 } };
        Assert.Equal(["b"], Before(ModelEdits.RemoveAccessory(document, 0)));
        Assert.Equal(["a"], Before(ModelEdits.RemoveAccessory(document, 1)));
        Assert.Equal(["a", "b"], Before(ModelEdits.RemoveAccessory(document, 2)));

        // With nothing behind them there is nothing to keep, and the next that comes is drawn where MMD draws it.
        var first = ModelEdits.AddAccessory(ModelEdits.NewProject(), @"C:\a.x");
        Assert.Equal(1, ModelEdits.RemoveAccessory(first, 0).Settings.FirstAccessoryAfterModels);

        static string[] Before(PmmDocument document) =>
            [.. document.Accessories.Where(a => a.DrawOrder < document.Settings.FirstAccessoryAfterModels).Select(a => Path.GetFileNameWithoutExtension(a.File.Text))];
    }

    /// <summary>Which group is open is remembered for a model, not for whichever has its number.</summary>
    [Fact]
    public void OpenGroups_AreNotThoseOfANewModel()
    {
        var bare = new ModelData { Name = "m", Bones = [new Bone { Name = "骨" }] };
        var document = ModelEdits.AddModel(ModelEdits.NewProject(), @"C:\a.pmx", bare);
        var group = TimelineRows.Of(document).Single(row => row.IsGroup && row.Tracks.Any(t => t.Kind == TrackKind.Bone));
        var (opened, marks) = TimelineRows.SetOpen(document, TimelineMarks.None, group.Group, true);
        Assert.Contains(TimelineRows.Of(opened, marks), row => row.IsOpen);
        var other = ModelEdits.AddModel(ModelEdits.RemoveModel(opened, 0), @"C:\a.pmx", bare);
        Assert.Equal(opened.Models[0].Number, other.Models[0].Number);
        Assert.DoesNotContain(TimelineRows.Of(other, marks), row => row.IsOpen);
        Assert.Contains(TimelineRows.Of(opened with { Settings = other.Settings }, marks), row => row.IsOpen);
    }

    /// <summary>A project never opens a file on another PC, so none comes in, and the user hears why and what he can do.</summary>
    [Theory]
    [InlineData(@"\\nas\mmd\miku.pmx")]
    [InlineData("//nas/mmd/miku.pmx")]
    public void Files_OnAShare_AreRefused(string file)
    {
        foreach (var add in new Func<PmmDocument>[] { () => ModelEdits.AddModel(Small, file, Doll), () => ModelEdits.AddAccessory(Small, file) })
        {
            var reason = Assert.Throws<EditException>(add).Message;
            Assert.Contains("ドライブ", reason);
            Assert.Contains("コピー", reason);
        }
    }

    /// <summary>In the same project an accessory is the same whatever its name is, also when others have come or gone since the keys were copied.</summary>
    [Fact]
    public void Paste_OfAnAccessoryWithALostName_FindsIt()
    {
        var two = ModelEdits.AddAccessory(ModelEdits.AddAccessory(ModelEdits.NewProject(), @"C:\a.x"), @"C:\b.x");
        two = two with { Accessories = [two.Accessories[0], two.Accessories[1] with { Name = "?" }] };
        var row = new TrackRef(TrackKind.Accessory, 1, 0);
        var copied = KeyClipboard.Copy(two.Select(row, 0));
        var one = ModelEdits.RemoveAccessory(two, 0);
        var pasted = copied.Paste(one, 7, PasteKind.Same, out var missing);
        Assert.Empty(missing);
        Assert.Equal([0, 7], pasted.Accessories[0].Keys.Select(k => k.Frame));
        Assert.Equal([0, 7], copied.Paste(ModelEdits.SetAccessories(one, [(0, "neu")], 0), 7, PasteKind.Same).Accessories[0].Keys.Select(k => k.Frame));

        // Its own has gone, and nobody knows which other is meant.
        Assert.Throws<EditException>(() => copied.Paste(ModelEdits.RemoveAccessory(two, 1), 7, PasteKind.Same));
    }

    /// <summary>
    /// One of two has gone and the other one has its name now: the keys of the one that has gone must not go where those of the other belong. Found by chance, see <see cref="RoundTrip"/>; it ended the program.
    /// </summary>
    [Fact]
    public void Paste_OfAnAccessoryThatHasGone_TakesNoOtherOnesPlace()
    {
        var two = ModelEdits.AddAccessory(ModelEdits.AddAccessory(ModelEdits.NewProject(), @"C:\a.x"), @"C:\b.x");
        var gone = two.Accessories[0].Name.Text;
        var copied = KeyClipboard.Copy(two.Select(new TrackRef(TrackKind.Accessory, 0, 0), 0).Select(new TrackRef(TrackKind.Accessory, 1, 0), 0));
        Assert.Equal(2, copied.Count);
        var one = ModelEdits.SetAccessories(ModelEdits.RemoveAccessory(two, 0), [(0, gone)], 0);
        var pasted = copied.Paste(one, 7, PasteKind.Same, out var missing);
        Assert.Equal([gone], missing);
        Assert.Equal([0, 7], Assert.Single(pasted.Accessories).Keys.Select(k => k.Frame));
    }

    /// <summary>MMD leaves a name empty that Shift_JIS lacks. When there are as many bones as in the file, it is the one at the same place; else nobody knows.</summary>
    [Fact]
    public void EmptyNames_AreFoundByTheirPlace()
    {
        Assert.Equal([0, 1, 2, 3], NameMap.Find(["頭", "", "首", ""], ["頭", "é", "首", "ö"]));
        Assert.Equal([0, -1, 1], NameMap.Find(["頭", "", "首"], ["頭", "首", "é", "ö"]));

        // The place is taken: the file was sorted anew.
        Assert.Equal([1, -1], NameMap.Find(["頭", ""], ["é", "頭"]));
        Assert.Equal([0, -1], NameMap.Find(["頭", "gone"], ["頭", "é"]));

        // Cut by MMD at 19 bytes, and by this program for a while at 20 and at 18.
        Assert.Equal([0, 1], NameMap.Find(["頭", "とても長い名前のボ・"], ["頭", "とても長い名前のボーンです"]));
        Assert.Equal([0, 1], NameMap.Find(["頭", "とても長い名前のボ"], ["頭", "とても長い名前のボーンです"]));
        Assert.Equal([0, 1], NameMap.Find(["頭", "とても長い名前のボー"], ["頭", "とても長い名前のボーンです"]));
        Assert.Equal([0, -1], NameMap.Find(["頭", "とても長い名前"], ["頭", "とても長い名前のボーンです"]));

        // As MMD has written it: model_add.
        var model = EditRecordings.Get("model_add").Project("after_2").Models.Single();
        Assert.Contains(model.BoneNames, name => name.Text.Length == 0);
        Assert.DoesNotContain(-1, NameMap.Find(model.BoneNames.Select(n => n.Text), model.Data!.Bones.Select(b => b.Name)));
    }

    /// <summary>What a removed model needs in memory counts for how much can be taken back: the oldest steps go for it.</summary>
    [Fact]
    public void Undo_CountsTheRemovedModels()
    {
        var big = new ModelData { Vertices = new Vertex[1_000_000], Indices = new int[3] };
        var edit = new EditSession(Small, limit: 400_000_000);
        for (var i = 0; i < 20; i++)
        {
            var data = new ModelData { Vertices = big.Vertices, Indices = big.Indices };
            edit.Do("a", document => ModelEdits.AddModel(document, @"C:\a.pmx", data));
            edit.Do("b", document => ModelEdits.RemoveModel(document, document.Models.Length - 1));
        }

        var steps = 0;
        for (; edit.Undo(); steps++)
        {
        }

        Assert.InRange(steps, 2, 20);
    }
}
