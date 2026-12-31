using System.Collections.Immutable;
using System.Numerics;
using FacetStage.Edit;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using FacetStage.Viewer;
using static FacetStage.Tests.BoneModels;
using PmmWriter = FacetStage.Motions.PmmWriter;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>The swing of physics as values of keys: with these alone, without physics and without the IK of what swings, all that physics moves is where it was.</summary>
[Collection(GpuCollection.Name)]
public sealed class SwingBakeTests(GpuFixture gpu, FilmShaders shaders) : IClassFixture<FilmShaders>
{
    private const float Limit = 0.001f;

    private static void Say(string text) => TestContext.Current.TestOutputHelper!.WriteLine(text);

    private static ImmutableArray<BakedModel> Bake(Project project, int last, List<string>? warnings = null, PlayOptions? options = null, Action<int>? progress = null, CancellationToken? cancel = null) =>
        SwingBake.Run(project, WithPhysics(project), last, options ?? PlayOptions.Usual, progress ?? (_ => { }), warnings ?? [], cancel ?? TestContext.Current.CancellationToken);

    internal static int[] WithPhysics(Project project) => [.. project.Models.Where(m => ProjectBones.MovedByPhysics(m.Source)!.Contains(true)).Select(m => m.Index)];

    /// <summary>The project with these keys in it: without physics, or with it when other models that swing have none.</summary>
    internal static Project Keyed(Project project, ImmutableArray<BakedModel> baked) =>
        project.With(BakeEdits.Apply(project.Document, baked, baked.SelectMany(m => m.Bones).Max(t => t.Poses.Length) - 1, (int)SwingBake.ModeOf(project, PlayOptions.Usual)));

    internal static ProjectPlayer Player(Project project) => new(project) { PerSecond = 30 };

    private static Matrix4x4[][] Worlds(Project project) => [.. project.Models.Select(m => m.Model.Worlds.ToArray())];

    /// <summary>For each model and bone of the files, how far the keys alone have it from where the film shows it at most, and at which frame.</summary>
    private static (float Distance, int Frame)[][] Differences(Func<Project> load, ImmutableArray<BakedModel> baked, int last)
    {
        var (played, keyed) = (load(), Keyed(load(), baked));
        var player = Player(played);
        var worst = played.Models.Select(m => new (float Distance, int Frame)[m.Model.Data.Bones.Length]).ToArray();
        for (var frame = 0; frame <= last; frame++)
        {
            player.Evaluate(frame, playing: true);
            keyed.Solve(frame);
            for (var m = 0; m < worst.Length; m++)
            {
                for (var bone = 0; bone < worst[m].Length; bone++)
                {
                    var distance = Vector3.Distance(played.Models[m].Model.Worlds[bone].Translation, keyed.Models[m].Model.Worlds[bone].Translation);
                    worst[m][bone] = distance <= worst[m][bone].Distance ? worst[m][bone] : (distance, frame);
                }
            }
        }

        return worst;
    }

    /// <summary>What the user is told of a bake that is to be put in the project like this.</summary>
    internal static List<string> Check(Project keyed, ImmutableArray<BakedModel> baked, Action<int>? progress = null, CancellationToken? cancel = null)
    {
        List<string> warnings = [];
        SwingBake.Check(keyed, baked, PlayOptions.Usual, progress ?? (_ => { }), warnings, cancel ?? TestContext.Current.CancellationToken);
        return warnings;
    }

    /// <summary>All bones that physics moves are where the film shows them (<see cref="Differences"/> plays that with a player of its own), and the check says so too.</summary>
    /// <param name="also">Other bones that have to be there too.</param>
    private static void IsTheSamePlace(Func<Project> load, int last, params string[] also)
    {
        List<string> warnings = [];
        var project = load();
        var baked = Bake(project, last, warnings);
        Assert.Empty(warnings);
        Assert.All(baked.SelectMany(m => m.Bones), t => Assert.Equal(last + 1, t.Poses.Length));
        Assert.Empty(Check(Keyed(load(), baked), baked));
        var worst = Differences(load, baked, last);
        var checkedBones = 0;
        var tooFar = new List<string>();
        for (var m = 0; m < worst.Length; m++)
        {
            var model = project.Models[m];
            var bones = model.Model.Data.Bones;
            var isMoved = Moved(model.Model.Data);
            var farthest = (Distance: 0f, Text: "none");
            foreach (var (bone, (distance, frame)) in worst[m].Index())
            {
                var isAsked = isMoved[bone] || also.Contains(bones[bone].Name);
                checkedBones += isAsked ? 1 : 0;
                if (isAsked && !(distance <= farthest.Distance))
                {
                    farthest = (distance, $"{bones[bone].Name} {distance:G4} at {frame}");
                }

                if (isAsked && !(distance <= Limit))
                {
                    tooFar.Add($"{model.Source.ShownName}: {bones[bone].Name} {distance:G4} at {frame}");
                }
            }

            Say($"{model.Source.ShownName}: {isMoved.Count(b => b)} bones of physics, farthest {farthest.Text}");
            var others = worst[m].Index().Where(b => !isMoved[b.Index] && !(b.Item.Distance <= Limit)).OrderByDescending(b => b.Item.Distance)
                .Select(b => $"  {(IsBelow(b.Index) ? "below" : "beside")} {bones[b.Index].Name}: {b.Item.Distance:F4} at {b.Item.Frame}").ToArray();
            Say(string.Join('\n', others.Prepend($"  others farther than {Limit}: {others.Length}")));

            bool IsBelow(int bone) => bones[bone].Parent is >= 0 and var parent && (isMoved[parent] || IsBelow(parent));
        }

        Assert.True(checkedBones > 0);
        Assert.True(tooFar.Count == 0, string.Join('\n', tooFar));
    }

    private static bool[] Moved(ModelData data)
    {
        var moved = new bool[data.Bones.Length];
        foreach (var body in data.RigidBodies.Where(b => b.Mode != 0 && (uint)b.Bone < (uint)moved.Length))
        {
            moved[body.Bone] = true;
        }

        return moved;
    }

    [Theory]
    [InlineData("sample2")]
    [InlineData("sample3")]
    [InlineData("alicia")]
    [InlineData(WorkScenes.Hair)]
    public void Bake_ThenKeysAlone_IsTheSamePlace(string name)
    {
        var last = Math.Min(299, SwingTests.Load(name).LastFrame);
        Say($"frames 0 to {last}");
        IsTheSamePlace(() => SwingTests.Load(name), last);
    }

    [Fact]
    public void Bake_IsTheSwingOfTheFilm()
    {
        const int last = 40;
        using var folder = new TempFolder();
        var project = FilmExportTests.Pendulum(folder);
        var film = new List<Vector3[]>();
        var plan = new FilmPlan(0, last, 30, FilmExportTests.Side, FilmExportTests.Side, false, true);
        var exporter = new FilmExporter { Shaders = shaders.Cache, Drawing = (_, state) => film.Add([.. state.Objects[0].Pose.Worlds.ToArray().Select(w => w.Translation)]) };
        var result = exporter.Run(gpu.Gpu, project, PlayOptions.Usual, plan, plan.OpenAvi(project, null), Path.Combine(folder.Path, "a.avi"), _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((FilmEnd.Done, last + 1), (result.End, film.Count));

        var keyed = Keyed(project, Bake(project, last));
        var bone = project.Models[0].Model.IndexOf(SmallPmd.Pendulum);
        var (support, tip) = (project.Models[0].Model.IndexOf(SmallPmd.Support), project.Models[0].Model.IndexOf("振り子先"));
        Assert.True(film.Max(p => Vector3.Distance(p[tip], film[0][tip])) > 1, "nothing swung");
        for (var frame = 0; frame <= last; frame++)
        {
            keyed.Solve(frame);
            Near(film[frame][bone], keyed.Models[0].Model.Worlds[bone].Translation, Limit);

            // What hangs on it shows its turn, and in the film follows it a picture later.
            if (frame > 0)
            {
                keyed.Solve(frame - 1);
                var before = keyed.Models[0].Model.Worlds[tip].Translation - keyed.Models[0].Model.Worlds[support].Translation;
                Near(film[frame][tip] - film[frame][support], before, Limit);
            }
        }
    }

    internal static RigidBody Body(int bone, Vector3 at, byte mode = 1) => new($"{bone}", "", bone, 0, 0, 0, new Vector3(0.5f), at, default, 1, 0.1f, 0.1f, 0, 0.5f, mode);

    internal static Joint Hinge(int a, int b, Vector3 at) => new("", "", 0, a, b, at, default, default, default, new Vector3(-3), new Vector3(3), default, default);

    /// <summary>A project of models that are in no file.</summary>
    internal static Project Made(PhysicsNumber mode, params (ModelData Data, Action<ProjectModel> Move)[] models)
    {
        var written = new Motions.Project { Physics = mode };
        foreach (var (i, (data, move)) in models.Index())
        {
            data.Name = $"m{i}";
            var model = new ProjectModel(new ModelInfo(data), $@"C:\m{i}.pmx");
            move(model);
            written.Models.Add(model);
        }

        var document = PmmFiles.Read(PmmWriter.Write(written), file => models[int.Parse(Path.GetFileNameWithoutExtension(file)[1..], null)].Data);
        const string name = @"C:\made.pmm";
        return Project.Create(name, document, new AssetLocator(PmmFiles.Recording, name));
    }

    internal static BoneKey Key(int frame, Vector3 move = default, float turn = 0, bool isOff = false) => new(frame, move, Around(Vector3.UnitZ, turn)) { PhysicsOff = isOff };

    /// <summary>Goes to and fro, so that all swings.</summary>
    internal static void Shake(ProjectModel model) => model.Bone("体", Key(0), Key(8, new(3, 0, 1), 20), Key(16, new(-2, 1, 0), -30), Key(30, new(1, 0, -2), 10), Key(60));

    /// <summary>体 with 髪１, 髪２ and 髪３ below each other, of which physics moves the asked ones.</summary>
    internal static ModelData Hair(params int[] swinging)
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("髪１", new(0, 18, 0), 0), Bone("髪２", new(0, 16, 0), 1), Bone("髪３", new(0, 14, 0), 2));
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), .. swinging.Select(b => Body(b, data.Bones[b].Position - Vector3.UnitY))];
        data.Joints = [.. swinging.Select((b, i) => Hinge(i, i + 1, data.Bones[b].Position))];
        return data;
    }

    [Fact]
    public void Bake_ReadingChangesNothing()
    {
        foreach (var isParentFirst in new[] { true, false })
        {
            foreach (var keyed in new[] { 0, 1 })
            {
                IsTheSame(() => OnHair(isParentFirst), model => model.Index == keyed);
            }
        }

        foreach (var load in new Func<Project>[] { () => SwingTests.Load("sample2"), LoadOff, () => OnHair(isParentFirst: true), () => OnHair(isParentFirst: false), () => OnHair(isParentFirst: true, isHidden: true) })
        {
            IsTheSame(load, null);
        }

        static void IsTheSame(Func<Project> load, Func<PlayedModel, bool>? isKeyed)
        {
            var (read, plain) = (load(), load());
            var (reader, player) = (Player(read), Player(plain));
            for (var frame = 0; frame <= 90; frame++)
            {
                reader.Evaluate(frame, playing: true);
                player.Evaluate(frame, playing: true);
                Assert.Equal(Worlds(plain), Worlds(read));
                reader.Physics.SolveWithoutDelay(isKeyed);
            }
        }
    }

    [Fact]
    public void Bake_Twice_IsTheSame()
    {
        var project = SwingTests.Load("sample2");
        var (first, second) = (Bake(project, 40), Bake(project, 40));
        Assert.Equal(first.Select(m => m.Model), second.Select(m => m.Model));
        foreach (var (a, b) in first.Zip(second))
        {
            Assert.True(a.IkOff.SequenceEqual(b.IkOff));
            Assert.Equal(a.Bones.Select(t => t.Bone), b.Bones.Select(t => t.Bone));
            Assert.All(a.Bones.Zip(b.Bones), t => Assert.True(t.First.Poses.SequenceEqual(t.Second.Poses) && t.First.Places.SequenceEqual(t.Second.Places)));
        }
    }

    /// <summary>What morphs and append add is not in the key, or it would be there twice.</summary>
    /// <param name="swings">Whether physics moves the bone that is followed as well.</param>
    [Theory]
    [InlineData(ModelFormat.Pmx, false, false)]
    [InlineData(ModelFormat.Pmx, true, false)]
    [InlineData(ModelFormat.Pmx, true, true)]
    [InlineData(ModelFormat.Pmd, false, false)]
    public void Key_OfBoneWithMorphAndAppend(ModelFormat format, bool swings, bool isAfterPhysics)
    {
        var data = Model(format, Bone("体", new(0, 20, 0)), Bone("元", new(2, 20, 0), 0),
            Bone("髪", new(0, 18, 1), 0).Append(1, 0.5f, BoneFlags.AppendRotation | BoneFlags.AppendTranslation), Bone("先", new(1, 14, 0), 2));
        data.Bones[2].Flags |= isAfterPhysics ? BoneFlags.AfterPhysics : 0;
        data.Morphs =
        [
            new Morph { Name = "a", Type = MorphType.Bone, Bones = [new BoneOffset(2, new Vector3(1, 2, 3), Around(new(1, 2, 0), 50))] },
            new Morph { Name = "b", Type = MorphType.Bone, Bones = [new BoneOffset(2, new Vector3(-2, 0, 1), Around(new(0, 1, 3), -70)), new BoneOffset(1, Vector3.One, Around(Vector3.UnitX, 20))] },
        ];
        var (played, keyed) = (new SceneModel(data), new SceneModel(data));
        Pose(played);
        played.SolveBeforePhysics();
        var worlds = new Dictionary<int, Matrix4x4> { [2] = Matrix4x4.CreateFromQuaternion(Around(new(3, 1, 2), 100)) * Matrix4x4.CreateTranslation(3, 15, -2) };
        if (swings)
        {
            worlds[1] = Matrix4x4.CreateFromQuaternion(Around(new(-1, 1, 2), 80)) * Matrix4x4.CreateTranslation(1, 19, 4);
        }

        Assert.All(worlds, w => Assert.True(played.SetPhysicsWorld(w.Key, w.Value)));
        played.SolveAfterPhysics();

        Pose(keyed);
        foreach (var bone in worlds.Keys)
        {
            var key = played.KeyOf(bone);
            (keyed.Moves[bone], keyed.Rotations[bone]) = (key.Move, key.Turn);
        }

        keyed.SolveAll();
        Assert.All(worlds, w => Assert.InRange(Distance(w.Value, keyed.Worlds[w.Key]), 0, 0.0001f));
        Assert.InRange(Distance(played.Worlds[3], keyed.Worlds[3]), 0, 0.0001f);

        // The others keep what the keys say, to the last bit.
        Assert.Equal(new BakedPose(played.Moves[0], played.Rotations[0]), played.KeyOf(0));

        static void Pose(SceneModel model)
        {
            (model.Moves[0], model.Rotations[0]) = (new(1, 2, 3), Around(new(1, 1, 0), 40));
            (model.Moves[1], model.Rotations[1]) = (new(0, 1, 0), Around(new(0, 1, 1), 60));
            (model.Morphs[0], model.Morphs[1]) = (0.7f, 0.4f);
        }
    }

    [Fact]
    public void Key_BehindBoneWithoutPhysics() => IsTheSamePlace(() => Made(PhysicsNumber.One, (Hair(1, 3), Shake)), 60);

    /// <summary>The bone between two that swing takes a part of the first one's turn. With the keys it has that of the same frame.</summary>
    [Fact]
    public void Key_BehindBoneThatFollowsPhysics() => IsTheSamePlace(() =>
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("髪", new(2, 18, 0), 0), Bone("補助", new(0, 16, 0), 0).Append(1, 0.5f), Bone("先", new(0, 14, 0), 2));
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), Body(1, new(2, 17, 0)), Body(3, new(0, 13, 0))];
        data.Joints = [Hinge(0, 1, new(2, 18, 0)), Hinge(0, 2, new(0, 14, 0))];
        return Made(PhysicsNumber.One, (data, Shake));
    }, 60);

    /// <summary>A whole model with hair hangs on the hair of another.</summary>
    [Fact]
    public void Key_OnBoneOfAnotherModelThatSwings() => IsTheSamePlace(() => OnHair(isParentFirst: true), 60);

    /// <summary>Two models with hair, of which one hangs as a whole on the hair of the other.</summary>
    private static Project OnHair(bool isParentFirst, bool isHidden = false, ModelData? child = null)
    {
        (ModelData, Action<ProjectModel>) parent = (Hair(1, 2, 3), model =>
        {
            Shake(model);
            if (isHidden)
            {
                model.Display(0);
                model.Display(20, visible: false);
                model.Display(40);
            }
        });
        (ModelData, Action<ProjectModel>) hanging = (child ?? Hair(1, 3), model => model.Display(0, parents: (null, new Parent(isParentFirst ? 0 : 1, 3))));
        return isParentFirst ? Made(PhysicsNumber.One, parent, hanging) : Made(PhysicsNumber.One, hanging, parent);
    }

    /// <summary>Hair whose last bone is only turned by physics, below one that physics does not move.</summary>
    private static ModelData OnlyTurned(params int[] swinging)
    {
        var data = Hair(swinging);
        data.RigidBodies[^1] = data.RigidBodies[^1] with { Mode = 2 };
        return data;
    }

    /// <summary>髪２ hangs on 髪１, which has the higher number.</summary>
    internal static ModelData LaterParent()
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("髪２", new(0, 16, 0), 2), Bone("髪１", new(0, 18, 0), 0));
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), Body(2, new(0, 17, 0)), Body(1, new(0, 15, 0))];
        data.Joints = [Hinge(0, 1, new(0, 18, 0)), Hinge(1, 2, new(0, 16, 0))];
        return data;
    }

    /// <summary>What physics has to say reaches the user of the bake, in both languages.</summary>
    [Fact]
    public void Bake_WhatPhysicsSays_IsInBoth()
    {
        var data = Hair(1);
        data.NameEnglish = "Hairy";

        // IKs that ask for more than anybody can wait for.
        data.Bones = [.. data.Bones, .. Enumerable.Range(4, 250).Select(i => Bone($"{i}", new(5, i, 0), i == 4 ? 0 : i - 1)),
            .. Enumerable.Range(0, 20).Select(i => Bone($"ＩＫ{i}", new(0, i % 2 == 0 ? 900 : -900, i), 0).Ik(253, 256, 0.001f, [.. Enumerable.Range(4, 249).Reverse().Select(Free)]))];
        data.IkOrder = [.. Enumerable.Range(254, 20)];
        data.RigidBodies = [.. data.RigidBodies, Body(3, new(0, 13, 0)) with { Name = "石", LinearDamping = 0 }];
        var project = Made(PhysicsNumber.One, (data, model =>
        {
            Shake(model);
            model.Display(0);
            model.Display(1, ikOff: [.. Enumerable.Range(0, 20).Select(i => $"ＩＫ{i}")]);
        }));
        project = project.With(project.Document with { Gravity = [project.Document.Gravity[0] with { Strength = 3e5f }] });
        List<string> warnings = [];
        Bake(project, 90, warnings);
        Assert.Equal(3, warnings.Count);
        Says("剛体「石」が遠くへ離れすぎた", "The rigid body \"石\" of the model \"Hairy\"");
        Says("物理演算の値が壊れた", "The physics of the model \"Hairy\"");
        Says("IKの計算が多すぎる", "whose IK was too much");

        void Says(string japanese, string english) => Assert.Contains(english, Notice.EnglishOf(Assert.Single(warnings, w => w.Contains(japanese))));
    }

    /// <summary>A leg whose IK hangs on 髪３ of a model that is calculated later, with something that swings below the knee.</summary>
    private static Project LegOnHair()
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("足", new(0, 18, 0), 0), Bone("ひざ", new(0, 14, 0.1f), 1), Bone("足首", new(0, 10, 0), 2), Bone("飾り", new(1, 14, 0), 2),
            Bone("足ＩＫ", new(0, 10, 0)).Ik(3, 20, 1, Free(2), Free(1)));
        data.RigidBodies = [Body(2, new(0, 14, 0), 0), Body(4, new(1, 13, 0))];
        data.Joints = [Hinge(0, 1, new(1, 14, 0))];
        return Made(PhysicsNumber.One, (data, model => model.Display(0, parents: ("足ＩＫ", new Parent(1, 3)))), (Hair(1, 2, 3), Shake));
    }

    /// <summary>甲 turns with 髪, which is calculated later, 乙 with 甲, and 先 hangs on 乙.</summary>
    private static ModelData Followers()
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("甲", new(0, 18, 0), 0).Append(4, 1), Bone("乙", new(0, 16, 0), 0).Append(1, 1), Bone("先", new(3, 14, 0), 2), Bone("髪", new(5, 18, 0), 0));
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), Body(4, new(5, 17, 0)), Body(3, new(3, 13, 0))];
        data.Joints = [Hinge(0, 1, new(5, 18, 0)), Hinge(0, 2, new(3, 14, 0))];
        return data;
    }

    /// <summary>What keys cannot hold is found by playing them: one warning for the model, in both languages, with what really is the difference.</summary>
    [Theory]
    [InlineData("later model", "m0", 30)]
    [InlineData("later parent", "m0", 1)]
    [InlineData("only turned", "m0", 1)]
    [InlineData("only turned on another model", "m1", 10)]
    [InlineData("leg", "m0", 20)]
    [InlineData("followers", "m0", 5)]
    public void Check_WhatKeysCannotHold_IsTold(string kind, string name, float least)
    {
        Project Load() => kind switch
        {
            "later model" => OnHair(isParentFirst: false),
            "later parent" => Made(PhysicsNumber.One, (LaterParent(), Shake)),
            "only turned" => Made(PhysicsNumber.One, (OnlyTurned(1, 3), Shake)),
            "leg" => LegOnHair(),
            "followers" => Made(PhysicsNumber.One, (Followers(), Shake)),
            _ => OnHair(isParentFirst: true, child: OnlyTurned(1)),
        };
        List<string> warnings = [];
        var project = Load();
        var baked = Bake(project, 60, warnings);
        Assert.Empty(warnings);
        var model = project.Models.Single(m => m.Source.ShownName == name);
        var isMoved = Moved(model.Model.Data);
        var far = Differences(Load, baked, 60)[model.Index].Index().Where(b => isMoved[b.Index] && b.Item.Distance > Limit).OrderByDescending(b => b.Item.Distance)
            .Select(b => (model.Model.Data.Bones[b.Index].Name, b.Item.Distance, b.Item.Frame)).ToArray();
        warnings = Check(Keyed(Load(), baked), baked);
        Say(string.Join(", ", far) + "\n" + string.Join('\n', warnings.Select(w => w + "\n" + Notice.EnglishOf(w))));

        var warning = Assert.Single(warnings);
        var english = Notice.EnglishOf(warning);
        Assert.True(far[0].Distance > least);
        var number = far[0].Distance.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("元と違う所があります", warning);
        Assert.Contains($"モデル「{name}」", warning);
        Assert.Contains(string.Join("、", far.Select(b => $"「{b.Name}」")), warning);
        Assert.Contains($"{number}（{far[0].Frame} フレーム）", warning);
        Assert.Contains($"\"{name}\"", english);
        Assert.Contains(string.Join(", ", far.Select(b => $"\"{b.Name}\"")), english);
        Assert.Contains($"{number} at frame {far[0].Frame}", english);
    }

    /// <summary>Of many bones only the five that are farthest are named, and only of the models that got keys, also when another one swings on.</summary>
    [Fact]
    public void Check_NamesFiveOfTheKeyedModels()
    {
        const int links = 8;
        var data = Model([Bone("体", new(0, 20, 0)), .. Enumerable.Range(1, links).Select(i => Bone($"髪{i}", new(0, 20 - (2 * i), 0), i - 1))]);
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), .. Enumerable.Range(1, links).Select(b => Body(b, data.Bones[b].Position - Vector3.UnitY))];
        data.Joints = [.. Enumerable.Range(1, links).Select(b => Hinge(b - 1, b, data.Bones[b].Position))];
        Project Load() => Made(PhysicsNumber.One, (data, Shake), (Hair(1, 2, 3), Shake));
        var baked = SwingBake.Run(Load(), [0], 30, PlayOptions.Usual, _ => { }, [], TestContext.Current.CancellationToken);
        var moved = baked.SetItem(0, baked[0] with { Bones = [.. baked[0].Bones.Select((t, i) => t with { Places = t.Places.SetItem(7, t.Places[7] + new Vector3(100 * (i + 1), 0, 0)) })] });
        var warning = Assert.Single(Check(Keyed(Load(), baked), moved));
        Assert.Contains("「髪8」、「髪7」、「髪6」、「髪5」、「髪4」など 8 本", warning);
        Assert.Contains("（7 フレーム）", warning);
        Assert.Contains("\"髪4\" and 3 more", Notice.EnglishOf(warning));
        Assert.DoesNotContain("m1", warning);
    }

    [Fact]
    public void Check_TellsEachFrame_AndCanBeCancelled()
    {
        Project Load() => Made(PhysicsNumber.One, (Hair(1), Shake));
        var baked = Bake(Load(), 20);
        List<int> told = [];
        Check(Keyed(Load(), baked), baked, told.Add);
        Assert.Equal(Enumerable.Range(1, 21), told);

        using var cancel = new CancellationTokenSource();
        told.Clear();
        Assert.ThrowsAny<OperationCanceledException>(() => Check(Keyed(Load(), baked), baked, frames =>
        {
            told.Add(frames);
            if (frames == 10)
            {
                cancel.Cancel();
            }
        }, cancel.Token));
        Assert.Equal(10, told.Count);
    }

    /// <summary>Only the model that hangs on the hair of another gets keys, and that one goes on swinging: then it still hangs where MMD shows that hair, one picture late.
    /// Seen from its body, as the hair of the other swings a little otherwise when bodies in the same world follow keys, and more so with every frame.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bake_OnlyTheModelThatHangs_IsTheSamePlace(bool isParentFirst)
    {
        var (played, loaded) = (OnHair(isParentFirst), OnHair(isParentFirst));
        var child = isParentFirst ? 1 : 0;
        List<string> warnings = [];
        var baked = SwingBake.Run(OnHair(isParentFirst), [child], 60, PlayOptions.Usual, _ => { }, warnings, TestContext.Current.CancellationToken);
        Assert.Empty(warnings);
        var keyed = Keyed(loaded, baked);
        var (player, other) = (Player(played), Player(keyed));
        for (var frame = 0; frame <= 60; frame++)
        {
            player.Evaluate(frame, playing: true);
            other.Evaluate(frame, playing: true);
            foreach (var bone in new[] { 1, 3 })
            {
                Near(FromBody(played, bone), FromBody(keyed, bone), Limit);
            }
        }

        Vector3 FromBody(Project project, int bone)
        {
            var worlds = project.Models[child].Model.Worlds;
            Assert.True(Matrix4x4.Invert(worlds[0], out var toBody));
            return Vector3.Transform(worlds[bone].Translation, toBody);
        }
    }

    /// <summary>Hair whose keys have it out of physics from 0 to 45, with an IK that also turns the bone above it.</summary>
    private static Project LoadOff() => Made(PhysicsNumber.Two, (OffHair(), model =>
    {
        Shake(model);
        model.Bone("髪ＩＫ", Key(0), Key(20, new(3, 2, 1)), Key(40, new(-3, 3, 2)), Key(60));
        foreach (var name in new[] { "髪１", "髪２" })
        {
            model.Bone(name, Key(0), Key(20, turn: 15, isOff: true), Key(35, turn: -15, isOff: true), Key(45), Key(60));
        }
    }));

    private static ModelData OffHair()
    {
        var data = Model(Bone("体", new(0, 20, 0)), Bone("根", new(0, 18, 0), 0), Bone("髪１", new(0, 16, 0), 1), Bone("髪２", new(0, 14, 0), 2), Bone("髪先", new(0, 12, 0), 3),
            Bone("髪ＩＫ", new(0, 12, 0), 0).Ik(4, 20, 1, Free(3), Free(2), Free(1)));
        data.RigidBodies = [Body(0, new(0, 20, 0), 0), Body(2, new(0, 15, 0)), Body(3, new(0, 13, 0))];
        data.Joints = [Hinge(0, 1, new(0, 16, 0)), Hinge(1, 2, new(0, 14, 0))];
        return data;
    }

    /// <summary>While the hair is out of physics its IK works, also on the bone above that physics never moves.</summary>
    [Fact]
    public void Bake_KeysWithPhysicsOff_KeepTheirPose()
    {
        var project = LoadOff();
        var model = Assert.Single(Bake(project, 60));
        Assert.Equal(["根", "髪１", "髪２"], model.Bones.Select(t => (string)project.Document.Models[0].BoneNames[t.Bone]));
        Assert.Equal([0], model.IkOff);
        Assert.Equal([0, 61, 61], model.Bones.Select(t => t.Places.Length));
        IsTheSamePlace(LoadOff, 60, "根");
    }

    /// <summary>Where the IK never works what it could turn needs no keys.</summary>
    [Fact]
    public void Bake_IkThatNeverWorks_LeavesItsOtherBones()
    {
        var project = LoadOff();
        project = project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = (int)PhysicsMode.Always } });
        var model = Assert.Single(Bake(project, 60));
        Assert.Equal(["髪１", "髪２"], model.Bones.Select(t => (string)project.Document.Models[0].BoneNames[t.Bone]));
        Assert.Equal([0], model.IkOff);
    }

    [Fact]
    public void Bake_HiddenModel_FollowsItsKeys()
    {
        Project Load() => Made(PhysicsNumber.One, (Hair(1, 2, 3), model =>
        {
            Shake(model);
            model.Bone("髪１", Key(0), Key(60, new(1, 2, 3), 90));
            model.Display(0);
            model.Display(20, visible: false);
            model.Display(40);
        }));

        var project = Load();
        var poses = Bake(project, 60)[0].Bones.Single(t => t.Bone == 1).Poses;
        for (var frame = 0; frame <= 60; frame++)
        {
            project.Apply(frame);
            var own = new BakedPose(project.Models[0].Model.Moves[1], project.Models[0].Model.Rotations[1]);
            Assert.Equal(frame is >= 20 and < 40, own.Move == poses[frame].Move);
            Assert.True(frame is < 20 or >= 40 || MathF.Abs(Quaternion.Dot(own.Turn, poses[frame].Turn)) > 0.99999f);
        }

        IsTheSamePlace(() => Load(), 60);
    }

    /// <summary>
    /// While a model is hidden, nothing swings and the IK of its hair works. Another model that hangs on this hair is still to be seen, so the keys have the pose after the IK, also for the bone that physics never moves.
    /// </summary>
    [Fact]
    public void Bake_HiddenModelWithIk_CarriesTheOther()
    {
        static Project Load()
        {
            var data = OffHair();
            return Made(PhysicsNumber.One, (data, model =>
            {
                Shake(model);
                model.Bone("髪ＩＫ", Key(0), Key(20, new(3, 2, 1)), Key(40, new(-3, 3, 2)), Key(60));
                model.Display(0);
                model.Display(20, visible: false);
                model.Display(40);
            }), (Hair(1, 3), model => model.Display(0, parents: (null, new Parent(0, 3)))));
        }

        var model = Bake(Load(), 60)[0];
        Assert.Equal([1, 2, 3], model.Bones.Select(t => t.Bone));
        IsTheSamePlace(Load, 60, "根");
    }

    /// <summary>The same turn has two ways to be written. The keys of this project change between them at 10 and 20.</summary>
    [Fact]
    public void Turns_DoNotFlip()
    {
        var project = Made(PhysicsNumber.Two, (Hair(1, 2, 3), model =>
        {
            Shake(model);
            model.Bone("髪１", new[] { 0, 10, 20, 30 }.Select((f, i) => new BoneKey(f, default, Around(Vector3.UnitX, 5 * i) * (i % 2 == 0 ? 1 : -1)) { PhysicsOff = true }).ToArray());
        }));
        project.Apply(9);
        var before = project.Models[0].Model.Rotations[1];
        project.Apply(10);
        Assert.True(Quaternion.Dot(before, project.Models[0].Model.Rotations[1]) < 0, "The keys do not flip, so this shows nothing.");
        IsSteady(Bake(project, 40));
        IsSteady(Bake(SwingTests.Load("alicia"), 120));

        static void IsSteady(ImmutableArray<BakedModel> baked)
        {
            foreach (var track in baked.SelectMany(m => m.Bones))
            {
                Assert.All(track.Poses.Zip(track.Poses.Skip(1)), p => Assert.True(Quaternion.Dot(p.First.Turn, p.Second.Turn) >= 0));
            }
        }
    }

    [Fact]
    public void Bake_Cancelled_Throws()
    {
        using var cancel = new CancellationTokenSource();
        var done = 0;
        var project = Made(PhysicsNumber.One, (Hair(1, 2, 3), Shake));
        Assert.ThrowsAny<OperationCanceledException>(() => Bake(project, 60, cancel: cancel.Token, progress: frames =>
        {
            done = frames;
            if (frames == 10)
            {
                cancel.Cancel();
            }
        }));
        Assert.Equal(10, done);
    }

    [Fact]
    public void Bake_TellsEachFrame()
    {
        List<int> told = [];
        Bake(Made(PhysicsNumber.One, (Hair(1), Shake)), 5, progress: told.Add);
        Assert.Equal([1, 2, 3, 4, 5, 6], told);
    }

    [Fact]
    public void Bake_ModeIsThatOfTheFilm()
    {
        var project = Made(PhysicsNumber.Off, (Hair(1), Shake));
        var always = PlayOptions.Usual with { OnOffWhilePlaying = true };
        Assert.Equal((PhysicsMode.Off, PhysicsMode.PlayingOnly), (SwingBake.ModeOf(project, PlayOptions.Usual), SwingBake.ModeOf(project, always)));
        Assert.Throws<ArgumentException>(() => Bake(project, 5));
        var poses = Assert.Single(Bake(project, 20, options: always)).Bones[0].Poses;
        Assert.True(poses.Distinct().Count() > 10);
    }

    /// <summary>Numbers that nobody can use are those of the frame before, and the user is told once for a model.</summary>
    [Fact]
    public void Bake_BrokenNumbers_KeepTheFrameBefore()
    {
        var good = new BakedPose(Vector3.One, Quaternion.Identity);
        Assert.Equal((good, true), SwingBake.Checked(good, null));
        Assert.Equal((good, false), SwingBake.Checked(new BakedPose(new Vector3(float.NaN), Quaternion.Identity), good));
        Assert.Equal((good, false), SwingBake.Checked(default, good));
        Assert.Equal((new BakedPose(default, Quaternion.Identity), false), SwingBake.Checked(default, null));
        Assert.Equal((good with { Turn = -good.Turn }, true), SwingBake.Checked(good, good with { Turn = -good.Turn }));
    }

    [Fact]
    public void IkOnPhysics_OnlyWithPhysics()
    {
        var data = Hair(1, 2);
        data.Bones = [.. data.Bones, Bone("足", default, 0), Bone("足先", -Vector3.UnitY, 4), Bone("足ＩＫ", -Vector3.UnitY).Ik(5, 20, 1, Free(4)), Bone("髪ＩＫ", new(0, 14, 0), 0).Ik(3, 20, 1, Free(2), Free(1))];
        data.IkOrder = [6, 7];
        var model = Made(PhysicsNumber.One, (data, _ => { })).Document.Models[0];
        Assert.Equal([1], ProjectBones.IkOnPhysics(model));
        Assert.Empty(ProjectBones.IkOnPhysics(model with { Data = null }));
    }
}
