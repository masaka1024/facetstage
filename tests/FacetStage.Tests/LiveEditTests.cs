using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using PmmWriter = FacetStage.Formats.PmmWriter;
using static FacetStage.Tests.EditProjects;

namespace FacetStage.Tests;

/// <summary>An edit is in the next picture, and nothing else of the scene notices it.</summary>
[Collection(GpuCollection.Name)]
public sealed class LiveEditTests(GpuFixture gpu)
{
    private const string Hair = "肩髪１";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
    private static readonly RegisterOptions PhysicsOff = new(SetsCurves: true, WithPhysics: false);

    /// <summary>Counts its pictures in a texture, in steps of 10 of 255, and shows that everywhere.</summary>
    private const string Counter = FxScene.Vs + FxScene.ScreenVs + """
        texture2D Sum : RENDERCOLORTARGET < string Format = "A8R8G8B8"; >;
        sampler S = sampler_state { texture = <Sum>; };
        float4 add() : COLOR0 { return float4(10 / 255.0, 0, 0, 1); }
        float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r, 0, 0, 1); }
        technique T < string MMDPass = "object_ss"; string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
          pass Add < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 add(); }
          pass Show < string Script = "Draw=Buffer;"; > { ZEnable = false; AlphaBlendEnable = false; VertexShader = compile vs_3_0 screen(); PixelShader = compile ps_3_0 show(); }
        }
        """;

    /// <summary>Stands in for a window. Never two pictures at a time.</summary>
    private sealed class Screen : IPlayerScreen
    {
        private int _count;

        /// <summary>Before the edits for the next picture are taken.</summary>
        public Action? Waiting { get; set; }

        /// <summary>While a picture is drawn.</summary>
        public Action<FrameState>? Drawing { get; set; }

        public int Count => Volatile.Read(ref _count);

        public Size? WaitForTurn()
        {
            Waiting?.Invoke();
            Thread.Sleep(2);
            return new Size(64, 36);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            renderer.Render(state);
            Drawing?.Invoke(state);
            Interlocked.Increment(ref _count);
        }

        public void Dispose()
        {
        }

        public void WaitForPictures(int count, PlayerSession session)
        {
            var until = Count + count;
            Assert.True(SpinWait.SpinUntil(() => Count >= until || session.Failure is not null, Patience), "No pictures.");
            Assert.Null(session.Failure);
        }
    }

    private async Task<(PlayerSession Session, Screen Screen, ProjectPlayTests.Mute Sound)> Open(string file, string mmd, Func<TimeSpan>? clock = null)
    {
        var (screen, sound) = (new Screen(), new ProjectPlayTests.Mute());
        var session = new PlayerSession(gpu.Gpu, _ => screen, () => sound, clock);
        Assert.Equal(new OpeningResult(Opening.Done), await session.Open(file, mmd).WaitAsync(Patience, TestContext.Current.CancellationToken));
        return (session, screen, sound);
    }

    private static PmmDocument Moved(PmmDocument document, float x) => PoseEdits.SetBone(document, 0, 0, new Vector3(x, 0, 0), Quaternion.Identity);

    private static byte[] Bytes<T>(ReadOnlySpan<T> values) where T : unmanaged => MemoryMarshal.AsBytes(values).ToArray();

    /// <summary>All matrices and weights of the models, to the bit.</summary>
    private static byte[][] PoseOf(Project project) =>
        [.. project.Models.SelectMany(m => (byte[][])[Bytes(m.Model.Worlds), Bytes(m.Model.Skin), Bytes(m.Model.Weights), [Convert.ToByte(m.Model.Visible)]])];

    private static byte[][] InputsOf(SceneModel model) =>
        [Bytes<Vector3>(model.Moves), Bytes<Quaternion>(model.Rotations), Bytes<float>(model.Morphs), Bytes<bool>(model.IkOn), Bytes<bool>(model.PhysicsOff), [Convert.ToByte(model.Visible)]];

    private static void AreSame(byte[][] expected, byte[][] actual, string what)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(expected[i].AsSpan().SequenceEqual(actual[i]), $"{what}: part {i} of the pose is another.");
        }
    }

    [Theory]
    [InlineData("sample1")]
    [InlineData("sample2")]
    [InlineData("sample3")]
    [InlineData("move_basic")]
    [InlineData("move_pmx")]
    [InlineData("move_rig")]
    [InlineData("move_parent")]
    [InlineData("move_parent_swapped")]
    [InlineData("physics_2")]
    public void NowOfAFrame_IsTheMotion(string name)
    {
        var (motion, other) = (ProjectFiles.Load(name), ProjectFiles.Load(name));
        var moved = 0;
        foreach (var frame in new[] { 0, 1, 37, 100, 333, 425, 700 })
        {
            var document = new NowValues(other.Document).At(frame);
            // The eye can stand beside the line to the middle, and no key says so.
            var eye = document.CameraNow.Eye;
            document = document.CameraNow.Follow.IsBone ? document : document with { CameraNow = document.CameraNow with { Eye = new Vector3(0, 0, eye.Z) } };
            var now = other.With(document);
            motion.Solve(frame);
            now.Solve(frame, PoseSource.Now);
            moved += motion.Models.Any(m => m.Model.Moves.ContainsAnyExcept(default(Vector3)) || m.Model.Rotations.ContainsAnyExcept(Quaternion.Identity)) ? 1 : 0;
            if (name is "move_rig" or "move_parent_swapped")
            {
                // Here bones and models hang on later ones, so on the frame before. While MMD stands, that shows the same.
                Assert.All(motion.Models.Zip(now.Models), pair => AreSame(InputsOf(pair.First.Model), InputsOf(pair.Second.Model), $"{name} {frame}"));
                continue;
            }

            AreSame(PoseOf(motion), PoseOf(now), $"{name} {frame}");

            Assert.Equal(motion.Camera.At(frame, BoneWorlds.Solved), now.Camera.Now(frame, BoneWorlds.Solved));
            Assert.Equal(motion.Light.At(frame), ProjectLight.Of(document.LightNow));
            Assert.Equal(motion.Gravity.At(frame), ProjectGravity.Of(document.GravityNow));
            Assert.Equal(motion.SelfShadow.At(frame).Distance, document.Settings.SelfShadowDistance);
            foreach (var (byKeys, byPanel) in motion.Accessories.Zip(now.Accessories))
            {
                // The panel has whole percents.
                var (expected, actual) = (byKeys.At(frame, BoneWorlds.Solved), byPanel.Now(BoneWorlds.Solved));
                Assert.InRange(actual.Opacity - expected.Opacity, -0.00501f, 0.00501f);
                Assert.Equal(expected with { Opacity = 0, Parent = default }, actual with { Opacity = 0, Parent = default });
            }
        }

        Assert.True(moved > 0, "Nothing moves in this project.");
    }

    /// <summary>The bodies begin at the same place for both, so hair hangs the same way too.</summary>
    [Fact]
    public void NowOfAFrame_WithPhysics_IsTheMotion()
    {
        var (motion, now) = (new ProjectPlayer(ProjectFiles.Load("sample1"), clock: () => 0), new ProjectPlayer(ProjectFiles.Load("sample1"), clock: () => 0));
        motion.Evaluate(100, playing: false);
        now.Use(now.Physics.Project.With(new NowValues(now.Physics.Project.Document).At(100)));
        now.Evaluate(100, playing: false, PoseSource.Now);
        AreSame(PoseOf(motion.Physics.Project), PoseOf(now.Physics.Project), "begun");

        // And whoever changes from one to the other at the same frame moves nothing.
        motion.Use(motion.Physics.Project.With(new NowValues(motion.Physics.Project.Document).At(100)));
        motion.Evaluate(100, playing: false, PoseSource.Now);
        motion.Evaluate(100, playing: false, PoseSource.Now);
        AreSame(PoseOf(now.Physics.Project), PoseOf(motion.Physics.Project), "changed");
    }

    /// <summary>MMD's recording has this view while the project is stopped, see <see cref="SampleTests.AsideWhileStopped"/>.</summary>
    [Fact]
    public void StoppedCamera_StandsWhereItWasSaved()
    {
        var player = new ProjectPlayer(ProjectFiles.Load("sample2"), PhysicsMode.Off, () => 0);
        var film = player.Evaluate(0, playing: true).Camera.View.Translation;
        player.Use(player.Physics.Project.With(new NowValues(player.Physics.Project.Document).WhenOpened()));
        player.Evaluate(0, playing: false, PoseSource.Now);
        var aside = player.Evaluate(0, playing: false, PoseSource.Now).Camera.View.Translation - film;
        Assert.True((aside - SampleTests.AsideWhileStopped).Length() < 0.0002f, $"{aside}");
    }

    /// <summary>Only what an edit touches is made anew.</summary>
    [Fact]
    public void With_SharesWhatDidNotChange()
    {
        var project = ProjectFiles.Load("sample3");
        Assert.Same(project, project.With(project.Document));
        // So that the edit does not have to take other keys out of the selection.
        project = project.With(KeyEdits.Register(project.Document, [new TrackRef(TrackKind.Bone, 0, 1)], 4000, Usual));
        var after = project.With(KeyEdits.Register(project.Document, [new TrackRef(TrackKind.Bone, 0, 1)], 5000, Usual));
        Assert.All(project.Models.Zip(after.Models), pair => Assert.Same(pair.First.Model, pair.Second.Model));
        Assert.NotSame(project.Models[0].Motion, after.Models[0].Motion);
        Assert.All(project.Models.Zip(after.Models).Skip(1), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(project.Accessories, after.Accessories);
        Assert.Same(project.Camera, after.Camera);
        Assert.Same(project.Sound, after.Sound);
        Assert.Same(project.Effects, after.Effects);
        Assert.Equal(5000, after.LastFrame);
        Assert.Throws<ArgumentException>(() => project.With(project.Document with { Models = project.Document.Models.RemoveAt(0) }));
        Assert.Throws<ArgumentException>(() => project.With(project.Document with { Models = project.Document.Models.Reverse().ToImmutableArray() }));
    }

    /// <summary>What is made from what was there before plays as if it had been read from a file.</summary>
    [Fact]
    public void With_PlaysLikeAProjectThatWasOpened()
    {
        using var folder = new TempFolder();
        string Saved(PmmDocument document)
        {
            var stream = new MemoryStream();
            PmmWriter.Write(stream, document);
            return folder.Write("saved.pmm", stream.ToArray());
        }

        var project = ProjectFiles.Load("move_parent");
        var model = project.Document.Models[0];
        var tracks = AllTracks(project.Document).Where(t => t is { Kind: TrackKind.Bone or TrackKind.Morph or TrackKind.Display, Owner: 0 }).ToArray();
        var steps = new List<PmmDocument> { project.Document };
        void Step(Func<PmmDocument, PmmDocument> edit) => steps.Add(edit(steps[^1]));
        Step(d => new NowValues(d).At(45));
        Step(d => PoseEdits.SetBone(d, 0, model.BoneNames.Length - 1, new Vector3(1, 2, 3), Turn(0.7f)));
        Step(d => KeyEdits.Register(d, tracks, 45, Usual));
        Step(d => tracks.Aggregate(d, (all, track) => all.Select(track, 45)));
        Step(d => KeyEdits.Move(d, 7));
        Step(KeyEdits.Delete);
        var edited = project;
        foreach (var document in steps.Concat(steps.AsEnumerable().Reverse()))
        {
            edited = edited.With(document);
            var opened = ProjectFiles.Open(Saved(document));
            Assert.Equal(opened.LastFrame, edited.LastFrame);
            foreach (var frame in new[] { 0f, 30, 44.5f, 48, 52, 90, 130 })
            {
                edited.Solve(frame);
                opened.Solve(frame);
                AreSame(PoseOf(opened), PoseOf(edited), $"{frame}");
            }
        }
    }

    [Fact]
    public async Task Edit_ShowsInTheNextPicture()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(ProjectPlayTests.Write(folder, "a"), folder.Path);
        using var end = session;
        var document = Moved(session.Project!.Document, 5);
        using var isShown = new ManualResetEventSlim();
        var (given, at, before) = (false, default(Vector3), default(Vector3));
        screen.Drawing = state => before = state.Objects[0].BoneWorlds[0].Translation;
        screen.WaitForPictures(2, session);
        Assert.Equal(default, before);
        Assert.Equal(default, session.Pose!.Models[0].Worlds[0].Translation);

        screen.Drawing = state =>
        {
            if (given && !isShown.IsSet)
            {
                at = state.Objects[0].BoneWorlds[0].Translation;
                isShown.Set();
            }
        };
        screen.Waiting = () =>
        {
            if (!given)
            {
                session.Use(document);
                given = true;
            }
        };
        Assert.True(isShown.Wait(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(new Vector3(5, 0, 0), at);
        screen.WaitForPictures(1, session);
        var pose = session.Pose!;
        Assert.Same(document, pose.Document);
        Assert.Same(document, session.Project!.Document);
        Assert.Equal((0, 64, 36), (pose.Frame, pose.Width, pose.Height));
        Assert.Equal(new Vector3(5, 0, 0), pose.Models[0].Worlds[pose.Models[0].Places[0]].Translation);

        // At another frame it is the motion, until there are values for that one too.
        session.Playback!.Seek(20);
        screen.WaitForPictures(2, session);
        Assert.Equal(default, session.Pose!.Models[0].Worlds[0].Translation);
        session.Use(Moved(new NowValues(document).At(20), 3));
        screen.WaitForPictures(2, session);
        Assert.Equal(new Vector3(3, 0, 0), session.Pose!.Models[0].Worlds[0].Translation);
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>One that comes too late, or that needs files.</summary>
    [Fact]
    public async Task Edit_OfAnotherProject_IsLeftOut()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(ProjectPlayTests.Write(folder, "a"), folder.Path);
        using var end = session;
        var old = session.Project!.Document;
        await session.Open(ProjectPlayTests.Write(folder, "b"), folder.Path).WaitAsync(Patience, TestContext.Current.CancellationToken);
        session.Use(Moved(old, 5));
        screen.WaitForPictures(2, session);
        Assert.Equal(default, session.Pose!.Models[0].Worlds[0].Translation);
        Assert.NotSame(old, session.Pose.Document);
        var present = session.Project!.Document;
        Assert.Throws<ArgumentException>(() => session.Use(present with { Models = [] }));

        // Also when nothing in the project says of which file it is, as in a new one.
        Assert.Throws<ArgumentException>(() => session.Use(present with { Models = [], Unknown = [] }));
        screen.WaitForPictures(2, session);
        session.Dispose();
        session.Use(present);
        Assert.Null(session.Pose);
    }

    /// <summary>Two new projects look the same, but the last edit of the one is none of the other.</summary>
    [Fact]
    public void Edit_OfAnotherEmptyProject_IsNotTaken()
    {
        var (first, second) = (Empty(), Empty());
        Assert.True(first.IsFor(first.Document with { Settings = first.Document.Settings with { CurrentFrame = 5 } }));
        Assert.False(first.IsFor(second.Document));
        Assert.Throws<ArgumentException>(() => first.With(second.Document));

        static Project Empty()
        {
            var project = ProjectFiles.Load("move_basic");
            var document = project.Document with { Models = [], Accessories = [], Unknown = [] };
            return new Project
            {
                File = "", Document = document, Width = 1, Height = 1, Models = [], Accessories = [], Camera = project.Camera, Light = project.Light, Gravity = project.Gravity,
                SelfShadow = project.SelfShadow, LastFrame = 0, EffectObjects = project.EffectObjects, EffectFiles = project.EffectFiles, Warnings = [],
            };
        }
    }

    /// <summary>What an effect gathers from picture to picture goes on, and so does what a stage shows in its screen.</summary>
    [Fact]
    public void Edit_KeepsEffectTargets()
    {
        using var folder = new TempFolder();
        var path = ProjectPlayTests.Write(folder, "a", Counter, hasSound: false);
        var player = new ProjectPlayer(ProjectFile.Open(path, folder.Path), clock: () => 0) { Size = (32, 16) };
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var first = player.Evaluate(0, playing: false);
        Counts(10, first);
        Counts(20, player.Evaluate(0, playing: false));
        var project = player.Physics.Project;
        var kept = first.Objects[0];
        for (var i = 3; i < 8; i++)
        {
            project = project.With(i % 2 == 0 ? KeyEdits.Register(project.Document, [new TrackRef(TrackKind.Bone, 0, 0)], 0, Usual) : Moved(project.Document, i));
            player.Use(project);
            var state = player.Evaluate(0, playing: false, PoseSource.Now);
            Assert.Same(first.Film, state.Film);
            Assert.Same(kept, state.Objects[0]);
            Assert.Equal(i - (i % 2 == 0 ? 1 : 0), state.Objects[0].BoneWorlds[0].Translation.X);
            Counts(i * 10, state);
        }

        // Also when the physics have to begin anew.
        var (physics, mode) = (player.Physics, player.Physics.Mode == PhysicsMode.Off ? PhysicsMode.Always : PhysicsMode.Off);
        player.Use(project.With(project.Document with { Settings = project.Document.Settings with { PhysicsMode = (int)mode } }));
        var last = player.Evaluate(0, playing: false, PoseSource.Now);
        Assert.NotSame(physics, player.Physics);
        Assert.Equal((mode, 7f), (player.Physics.Mode, last.Objects[0].BoneWorlds[0].Translation.X));
        Counts(80, last);
        Assert.Same(first.Film, last.Film);
        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();

        // The outlines and those materials that throw no shadow have the standard drawing.
        void Counts(int count, FrameState state) => Assert.Contains((count, 0, 0), gpu.Gpu.ReadImage(renderer.Render(state)).Rgba.Chunk(4).Select(c => ((int)c[0], (int)c[1], (int)c[2])).Distinct());
    }

    [Fact]
    public async Task Edit_WhilePlaying_GoesOn()
    {
        using var folder = new TempFolder();
        var (session, screen, sound) = await Open(ProjectPlayTests.Write(folder, "a"), folder.Path);
        using var end = session;
        var playback = session.Playback!;
        List<float> frames = [];
        screen.Drawing = state => frames.Add(state.Time);
        playback.Play();
        screen.WaitForPictures(5, session);
        var begins = playback.Next().Begins;
        for (var i = 1; i <= 5; i++)
        {
            // Without a key nothing of it is seen: while playing the motion counts. With one it is.
            var posed = Moved(session.Project!.Document, i);
            session.Use(posed);
            screen.WaitForPictures(2, session);
            Assert.Equal(i - 1, session.Pose!.Models[0].Worlds[0].Translation.X, 0.01f);
            session.Use(KeyEdits.Register(KeyEdits.Register(posed, [new TrackRef(TrackKind.Bone, 0, 0)], 0, Usual), [new TrackRef(TrackKind.Bone, 0, 0)], 9000, Usual));
            screen.WaitForPictures(2, session);
            Assert.Equal(i, session.Pose!.Models[0].Worlds[0].Translation.X, 0.01f);
            Assert.True(playback.IsPlaying && sound.IsPlaying);
        }

        Assert.Same(playback, session.Playback);
        Assert.Equal(begins, playback.Next().Begins);
        session.Dispose();
        Assert.True(frames[^1] > frames[0] && frames.Zip(frames.Skip(1)).All(pair => pair.First <= pair.Second));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// The user stops between two frames, or the graphics card is lost: the picture settles on the frame whose number is shown, as the film had it there, so that the next edit belongs
    /// to that frame and is seen.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edit_AfterStoppingBetweenFrames_Shows(bool halts)
    {
        const int from = 360, frame = 380;
        var seconds = 1.0;
        var (session, screen, sound) = await Open(ProjectFiles.PathOf("physics_2"), PmmFiles.Recording, () => TimeSpan.FromSeconds(Volatile.Read(ref seconds)));
        using var end = session;
        object? film = null;
        screen.Drawing = state => Volatile.Write(ref film, state.Film);
        var playback = session.Playback!;
        playback.Range = playback.Range with { StartsAtShown = true, Stays = !halts };
        playback.Seek(from);
        playback.Play();
        screen.WaitForPictures(2, session);
        Volatile.Write(ref seconds, seconds + ((frame - from + 0.37) / 30));
        screen.WaitForPictures(3, session);
        Assert.Equal(frame + 0.37, session.Pose!.Frame, 0.01);
        var (begins, playing) = (playback.Next().Begins, film);
        if (halts)
        {
            playback.Halt();
        }
        else
        {
            playback.Stop();
        }

        Assert.Equal(new PlayPoint(frame, begins, false), playback.Next());
        screen.WaitForPictures(3, session);

        // The window follows the 60 pictures a second that the project wants: what hangs on a swinging bone is half a frame behind it.
        var expected = new ProjectPlayer(ProjectFiles.Load("physics_2")) { FollowsFrameRate = true };
        expected.Evaluate(from, playing: true);
        expected.Evaluate(frame, playing: true);
        var there = expected.Physics.Project.Models[0].Model.Worlds.ToArray();
        Assert.InRange(Farthest(session.Pose!), 0, 0.0001f);
        Assert.Same(playing, film);

        // Values of now that are those of the motion move nothing; others are seen at once.
        var document = new NowValues(session.Project!.Document).At((int)playback.Frame);
        session.Use(document);
        screen.WaitForPictures(3, session);
        Assert.InRange(Farthest(session.Pose!), 0, 0.0001f);
        var bone = document.Models[0].Now.Bones[0];
        document = PoseEdits.SetBone(document, 0, 0, bone.Move + new Vector3(0.001f, 0, 0), bone.Turn);
        session.Use(document);
        screen.WaitForPictures(2, session);
        Assert.Equal(there[0].Translation.X + 0.001f, session.Pose!.Models[0].Worlds[0].Translation.X, 0.0001f);

        // Registered, it is a key of just this frame.
        document = KeyEdits.Register(document, [new TrackRef(TrackKind.Bone, 0, 0)], document.Settings.CurrentFrame, Usual);
        Assert.Contains(document.Models[0].Bones[0], k => k.Frame == frame && k.Move == bone.Move + new Vector3(0.001f, 0, 0));
        session.Use(document);
        screen.WaitForPictures(2, session);
        Assert.Equal(there[0].Translation.X + 0.001f, session.Pose!.Models[0].Worlds[0].Translation.X, 0.0001f);
        Assert.Same(playing, film);
        Assert.False(sound.IsPlaying);

        // It goes on from there.
        playback.Range = playback.Range with { Stays = true };
        playback.Play();
        screen.WaitForPictures(2, session);
        Volatile.Write(ref seconds, seconds + (0.5 / 30));
        screen.WaitForPictures(2, session);
        Assert.Equal((frame + 0.5f, begins), (session.Pose!.Frame, playback.Next().Begins));
        Assert.Same(playing, film);
        session.Dispose();
        gpu.CheckDebugLayer();

        // Of all bones, from where they were at the whole frame of the film.
        float Farthest(PoseState pose) => there.Zip(pose.Models[0].Worlds, (a, b) => (a.Translation - b.Translation).Length()).Max();
    }

    /// <summary>The bodies go on from where the film had them at that frame, step by step, and are not put anew.</summary>
    [Fact]
    public void Edit_AfterStoppingBetweenFrames_PutsNoBodyAnew()
    {
        const int frame = 380;
        var (film, player) = (new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0), new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0));
        film.Evaluate(360, playing: true);
        film.Evaluate(frame, playing: true);
        var there = film.Physics.Project.Models[0].Model.Worlds.ToArray();
        player.Evaluate(360, playing: true);
        player.Evaluate(frame + 0.37, playing: true);
        player.Evaluate(frame, playing: false);
        var model = player.Physics.Project.Models[0].Model;
        Assert.InRange(Farthest(), 0, 0.0001f);
        var document = new NowValues(player.Physics.Project.Document).At(frame);
        var bone = document.Models[0].Now.Bones[0];
        player.Use(player.Physics.Project.With(PoseEdits.SetBone(document, 0, 0, bone.Move + new Vector3(0.001f, 0, 0), bone.Turn)));
        player.Evaluate(frame, playing: false, PoseSource.Now);
        Assert.Equal(there[0].Translation.X + 0.001f, model.Worlds[0].Translation.X, 0.0001f);
        var moved = Farthest();
        player.Jump();
        player.Evaluate(frame, playing: false, PoseSource.Now);
        var anew = Farthest();

        // One step of a sixtieth of a second, at the speed that they had.
        Assert.True(moved is > 0.0005f and < 0.25f && anew > 2 * moved, $"{moved}, anew {anew}");

        float Farthest() => there.Zip(model.Worlds.ToArray(), (a, b) => (a.Translation - b.Translation).Length()).Max();
    }

    /// <summary>An edit that comes with the very picture in which a film settles moves the bodies just as one that comes with the next picture.</summary>
    [Theory]
    [InlineData(PhysicsMode.PlayingOnly)]
    [InlineData(PhysicsMode.Trace)]
    public void Edit_InThePictureThatSettles_MovesTheBodies(PhysicsMode mode)
    {
        const int frame = 380;
        var seconds = 0.0;
        ProjectPlayer New() => new(ProjectFiles.Load("physics_2"), mode, () => seconds);
        var (together, after) = (New(), New());
        foreach (var player in new[] { together, after })
        {
            player.Evaluate(360, playing: true);
            player.Evaluate(frame + 0.4, playing: true);
        }

        // At the same time, so that the bodies have as long in both from the edit on.
        after.Evaluate(frame, playing: false);
        Edit(together);
        Edit(after);
        for (var i = 0; i < 5; i++)
        {
            seconds += 1.0 / 30;
            together.Evaluate(frame, playing: false);
            after.Evaluate(frame, playing: false);
            AreSame(PoseOf(after.Physics.Project), PoseOf(together.Physics.Project), $"picture {i + 1}");
        }

        // All keys of the first bone go aside, so the pose of the motion itself is another.
        static void Edit(ProjectPlayer player) => player.Use(player.Physics.Project.With(WithModel(player.Physics.Project.Document, 0,
            m => m with { Bones = m.Bones.SetItem(0, [.. m.Bones[0].Select(k => k with { Move = k.Move + new Vector3(2, 0, 0) })]) })));
    }

    /// <summary>Without ﾌﾚ･ｽﾄｯﾌﾟ the frame comes back that was shown before, which is a new begin, and an edit there is seen too.</summary>
    [Fact]
    public async Task Edit_AfterGoingBackToTheFrameBefore_Shows()
    {
        using var folder = new TempFolder();
        var seconds = 1.0;
        var (session, screen, _) = await Open(ProjectPlayTests.Write(folder, "a", hasSound: false), folder.Path, () => TimeSpan.FromSeconds(Volatile.Read(ref seconds)));
        using var end = session;
        object? film = null;
        screen.Drawing = state => Volatile.Write(ref film, state.Film);
        var playback = session.Playback!;
        playback.Range = playback.Range with { StartsAtShown = true, Stays = false };
        playback.Seek(20);
        playback.Play();
        screen.WaitForPictures(2, session);
        Volatile.Write(ref seconds, 1.51);
        screen.WaitForPictures(2, session);
        var (begins, playing) = (playback.Next().Begins, film);
        playback.Stop();
        Assert.Equal(new PlayPoint(20, begins + 1, false), playback.Next());
        session.Use(Moved(new NowValues(session.Project!.Document).At(20), 5));
        screen.WaitForPictures(2, session);
        Assert.NotSame(playing, film);
        Assert.Equal(5, session.Pose!.Models[0].Worlds[0].Translation.X);
    }

    /// <summary>Whoever stops and plays on before the next picture is a little behind the last one, which is no jump either.</summary>
    [Fact]
    public void StoppedAndPlayedOn_BetweenTwoPictures_IsNoNewBegin()
    {
        var (film, other) = (new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0), new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0));
        foreach (var player in new[] { film, other })
        {
            player.Evaluate(360, playing: true);
        }

        var first = film.Evaluate(380.6, playing: true).Film;
        var back = film.Evaluate(380.2, playing: true);
        Assert.Same(first, back.Film);
        Assert.Equal(0, back.Elapsed);
        other.Evaluate(380.2, playing: true);
        AreSame(PoseOf(other.Physics.Project), PoseOf(film.Physics.Project), "a little back");
        other.Evaluate(390, playing: true);
        film.Evaluate(390, playing: true);
        AreSame(PoseOf(other.Physics.Project), PoseOf(film.Physics.Project), "and on");

        // Further back is one.
        Assert.NotSame(first, film.Evaluate(389, playing: true).Film);
    }

    /// <summary>Stopped on the motion, where keys are just taking a bone out of physics: an edit of something else moves nothing.</summary>
    [Fact]
    public void Edit_OfTheLight_WhileKeysTakeABoneOutOfPhysics_MovesNothing()
    {
        var clock = 0.0;
        var player = new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => clock);
        player.Evaluate(400, playing: true);
        player.Evaluate(425, playing: true);
        player.Evaluate(425, playing: false);
        var (before, project) = (PoseOf(player.Physics.Project), player.Physics.Project);
        player.Use(project.With(KeyEdits.Register(project.Document, [new TrackRef(TrackKind.Light, 0, 0)], 9000, Usual)));
        for (var i = 0; i < 130; i++)
        {
            clock += 1 / 60.0;
            player.Evaluate(425, playing: false);
        }

        AreSame(before, PoseOf(player.Physics.Project), "425");
    }

    /// <summary>It is calculated, so there is nothing to say: neither when an edit brings it nor when the panel does.</summary>
    [Fact]
    public void GravityNoise_IsNotSaid()
    {
        var player = new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0);
        player.Evaluate(0, playing: false);
        Assert.DoesNotContain(player.Physics.Warnings, w => w.Contains("ノイズ"));
        for (var i = 0; i < 3; i++)
        {
            var document = player.Physics.Project.Document;
            player.Use(player.Physics.Project.With(document with { Gravity = [.. document.Gravity.Select(k => k with { UsesNoise = true, Noise = i })] }));
            Assert.DoesNotContain(player.Physics.Warnings, w => w.Contains("ノイズ"));
        }

        var now = new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0);
        now.Use(now.Physics.Project.With(now.Physics.Project.Document with { GravityNow = now.Physics.Project.Document.GravityNow with { UsesNoise = true } }));
        Assert.DoesNotContain(now.Physics.Warnings, w => w.Contains("ノイズ"));
    }

    /// <summary>An edit of the pose while playing puts no body anywhere: they go on from where they are.</summary>
    [Fact]
    public void EditOfTheMotion_WhilePlaying_PutsNoBodyAnew()
    {
        const int frame = 380;
        var (plain, edited) = (new ProjectPlayer(ProjectFiles.Load("physics_2")), new ProjectPlayer(ProjectFiles.Load("physics_2")));
        for (var i = frame - 30; i < frame; i++)
        {
            plain.Evaluate(i, playing: true);
            edited.Evaluate(i, playing: true);
        }

        // All keys of the first bone by a hair, so that nothing but that is different.
        var project = edited.Physics.Project;
        edited.Use(project.With(WithModel(project.Document, 0, m => m with { Bones = m.Bones.SetItem(0, [.. m.Bones[0].Select(k => k with { Move = k.Move + new Vector3(0.001f, 0, 0) })]) })));
        plain.Evaluate(frame, playing: true);
        edited.Evaluate(frame, playing: true);
        var (expected, actual) = (plain.Physics.Project.Models[0].Model, edited.Physics.Project.Models[0].Model);
        Assert.Equal(expected.Worlds[0].Translation.X + 0.001f, actual.Worlds[0].Translation.X, 0.0001f);
        var farthest = Enumerable.Range(0, expected.Worlds.Length).Max(i => (expected.Worlds[i].Translation - actual.Worlds[i].Translation).Length());
        Assert.InRange(farthest, 0.0005f, 0.05f);
    }

    /// <summary>The bodies do not notice an edit that is not theirs.</summary>
    [Fact]
    public void Edit_WhilePlaying_KeepsTheBodies()
    {
        var (plain, edited) = (new ProjectPlayer(ProjectFiles.Load("physics_2")), new ProjectPlayer(ProjectFiles.Load("physics_2")));
        for (var frame = 0; frame <= 60; frame++)
        {
            if (frame % 7 == 3)
            {
                var project = edited.Physics.Project;
                edited.Use(project.With(KeyEdits.Register(project.Document, [new TrackRef(TrackKind.Light, 0, 0)], frame * 10, Usual)));
            }

            plain.Evaluate(frame, playing: true);
            edited.Evaluate(frame, playing: true);
            AreSame(PoseOf(plain.Physics.Project), PoseOf(edited.Physics.Project), $"{frame}");
        }
    }

    /// <summary>While it stands, hair follows from where it was, comes to rest, and then nothing is calculated any more.</summary>
    [Fact]
    public void Edit_WhileStopped_LetsHairFollow()
    {
        var clock = 0.0;
        var player = new ProjectPlayer(ProjectFiles.Load("sample1"), clock: () => clock);
        var document = new NowValues(player.Physics.Project.Document).At(0);
        player.Use(player.Physics.Project.With(document));
        Next();
        var (index, _, _, model, _) = player.Physics.Project.Models.First(m => m.Model.Data.RigidBodies.Any(b => b.Mode != 0));
        var hair = Enumerable.Range(0, model.Data.Bones.Length).Where(i => model.Data.RigidBodies.Any(b => b.Bone == i && b.Mode != 0)).ToArray();
        Assert.NotEmpty(hair);
        var solved = player.Physics.Solved;
        Next();
        Assert.Equal(solved, player.Physics.Solved);

        var before = Places();
        var centre = document.Models[index].BoneNames.Select(n => n.Text).ToList().IndexOf("センター");
        var old = document.Models[index].Now.Bones[centre];
        player.Use(player.Physics.Project.With(PoseEdits.SetBone(document, index, centre, old.Move + new Vector3(0.5f, 0, 0), old.Turn)));
        Next();
        // It lags behind: put to the new pose it would have come along at once.
        Assert.Contains(before.Zip(Places()), p => p.Second.X - p.First.X < 0.4f);

        // To register what is shown moves nothing, not even while the hair still swings.
        var shown = PoseOf(player.Physics.Project);
        player.Use(player.Physics.Project.With(KeyEdits.Register(player.Physics.Project.Document, [new TrackRef(TrackKind.Bone, index, centre)], 0, Usual)));
        player.Evaluate(0, playing: false, PoseSource.Now);
        AreSame(shown, PoseOf(player.Physics.Project), "registered");
        for (var i = 0; i < 400; i++)
        {
            Next();
        }

        // Not to the same place beside the body, as it depends on the way where a strand comes to lie.
        Assert.All(before.Zip(Places()), p => Assert.InRange(p.Second.X - p.First.X, 0.2f, 0.8f));
        var end = player.Physics.Solved;
        Next();
        Assert.Equal(end, player.Physics.Solved);

        void Next()
        {
            clock += 1 / 60.0;
            player.Evaluate(0, playing: false, PoseSource.Now);
        }

        Vector3[] Places() => [.. hair.Select(i => model.Worlds[i].Translation)];
    }

    [Fact]
    public async Task HundredEditsAtOnce_LastWins()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = await Open(ProjectPlayTests.Write(folder, "a"), folder.Path);
        using var end = session;
        using var isDrawing = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        List<float> seen = [];
        screen.Drawing = state =>
        {
            seen.Add(state.Objects[0].BoneWorlds[0].Translation.X);
            isDrawing.Set();
            goOn.Wait(Patience);
        };
        Assert.True(isDrawing.Wait(Patience, TestContext.Current.CancellationToken));

        // The drawing thread is busy the whole time, and nobody waits for it.
        var document = session.Project!.Document;
        for (var i = 1; i <= 100; i++)
        {
            document = Moved(document, i);
            session.Use(document);
        }

        Assert.Equal([0f], seen);
        goOn.Set();
        screen.WaitForPictures(4, session);
        Assert.Same(document, session.Pose!.Document);
        session.Dispose();
        Assert.Equal([0f, 100f], seen.Distinct());
    }

    /// <summary>The window thread drags and takes back while pictures are drawn from what it had made before.</summary>
    [Fact]
    public async Task UndoDuringDrag_IsSafe()
    {
        var (session, screen, _) = await Open(ProjectFiles.PathOf("sample1"), PmmFiles.Recording);
        using var end = session;
        var edits = new EditSession(new NowValues(session.Project!.Document).WhenOpened());
        edits.Changed += (_, now) => session.Use(now);
        session.Use(edits.Document);
        screen.WaitForPictures(2, session);
        var before = session.Pose!;
        var random = new Random(1);
        for (var round = 0; round < 20; round++)
        {
            using (edits.BeginGesture("回す"))
            {
                for (var i = 0; i < 30; i++)
                {
                    var bone = random.Next(edits.Document.Models[0].Bones.Length);
                    edits.Do("回す", d => PoseEdits.SetBone(d, 0, bone, default, Turn(0.01f * (i + 1))));
                    Assert.False(edits.Undo());
                }
            }

            edits.Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Bone, 0, round)], 0, Usual));
            if (round % 5 == 0)
            {
                screen.WaitForPictures(1, session);
            }

            Assert.True(edits.Undo() && edits.Undo());
        }

        // Undone is undone: the same bones as before, but for the hair that still swings.
        screen.WaitForPictures(2, session);
        var after = session.Pose!;
        Assert.Same(edits.Document, after.Document);
        Assert.False(edits.IsChanged);
        foreach (var (first, last) in before.Models.Zip(after.Models))
        {
            var isSwung = first.Data.RigidBodies.Where(b => b.Mode != 0).Select(b => b.Bone).ToHashSet();
            for (var i = 0; i < first.Data.Bones.Length; i++)
            {
                isSwung.UnionWith(isSwung.Contains(first.Data.Bones[i].Parent) ? [i] : []);
            }

            Assert.All(Enumerable.Range(0, first.Worlds.Length).Where(i => !isSwung.Contains(i)), i => Assert.Equal(first.Worlds[i], last.Worlds[i]));
        }

        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>What physics did becomes keys with 物理オフ, and those hold the hair where it was seen.</summary>
    [Fact]
    public void PhysicsPose_CanBeRegistered()
    {
        const int frame = 380;
        var player = new ProjectPlayer(ProjectFiles.Load("physics_2"), clock: () => 0);
        for (var i = frame - 30; i <= frame; i++)
        {
            player.Evaluate(i, playing: true);
        }

        var project = player.Physics.Project;
        project = project.With(new NowValues(project.Document).At(frame));
        player.Use(project);
        var keeper = new PoseKeeper();
        keeper.Take(project, player.Evaluate(frame, playing: false, PoseSource.Now), frame, player.Physics.Solved);
        var pose = keeper.Pose!;
        Assert.Same(pose, keeper.Pose);
        var model = pose.Models[0];
        var swung = Enumerable.Range(0, model.Places.Length).Where(i => model.Places[i] >= 0 && model.Swung[model.Places[i]] is not null).ToArray();
        Assert.Contains(project.Document.Models[model.Index].BoneNames.Select((n, i) => (n.Text, i)), b => b.Text == Hair && swung.Contains(b.i));
        var document = project.Document;
        foreach (var bone in swung)
        {
            var (move, turn) = model.Swung[model.Places[bone]]!.Value;
            document = PoseEdits.SetBone(document, model.Index, bone, move, turn);
        }

        document = KeyEdits.Register(document, [.. swung.Select(b => new TrackRef(TrackKind.Bone, model.Index, b))], frame, PhysicsOff);
        project = project.With(document);
        player.Use(project);
        for (var i = 0; i < 3; i++)
        {
            player.Evaluate(frame, playing: false, PoseSource.Now);
            Holds(project.Models[0].Model, "now");
        }

        project.Solve(frame);
        Holds(project.Models[0].Model, "motion");

        // The pose was a copy.
        Assert.Equal(model.Worlds, pose.Models[0].Worlds);

        void Holds(SceneModel shown, string what)
        {
            var unswung = Enumerable.Range(0, model.Worlds.Length).Where(i => model.Swung[i] is null).ToArray();
            Assert.NotEmpty(unswung);
            foreach (var i in swung.Select(b => model.Places[b]))
            {
                Assert.True((shown.Worlds[i].Translation - model.Worlds[i].Translation).Length() < 0.002f, $"{what} {model.Data.Bones[i].Name}: {shown.Worlds[i].Translation}, {model.Worlds[i].Translation}");
                Assert.True((Vector3.TransformNormal(Vector3.One, shown.Worlds[i]) - Vector3.TransformNormal(Vector3.One, model.Worlds[i])).Length() < 0.002f, $"{what} {model.Data.Bones[i].Name}");
            }
        }
    }

    /// <summary>With its effects and physics, after an edit has come to rest. As <see cref="FrameMemoryTests"/> has it: the state of the picture itself is new.</summary>
    [Fact]
    public void StoppedPicture_AllocatesNothing()
    {
        const int most = 1024, pictures = 100;
        var clock = 0.0;
        var player = new ProjectPlayer(ProjectFiles.Load("sample3"), clock: () => clock) { Size = (320, 180) };
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        var keeper = new PoseKeeper();
        var document = new NowValues(player.Physics.Project.Document).WhenOpened();
        player.Use(player.Physics.Project.With(document));
        Draw(5);
        player.Use(player.Physics.Project.With(PoseEdits.SetBone(document, 0, 3, default, Turn(0.3f))));
        Draw(300);
        var (solved, pose) = (player.Physics.Solved, keeper.Pose);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Draw(pictures);
        var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / pictures;
        TestContext.Current.TestOutputHelper!.WriteLine($"{bytes} bytes per picture");
        Assert.InRange(bytes, 0, most);
        Assert.Equal(solved, player.Physics.Solved);
        Assert.Same(pose, keeper.Pose);
        gpu.Gpu.Flush();
        gpu.CheckDebugLayer();

        void Draw(int count)
        {
            for (var i = 0; i < count; i++)
            {
                clock += 1 / 60.0;
                var state = player.Evaluate(document.Settings.CurrentFrame, playing: false, PoseSource.Now);
                renderer.Render(state);
                keeper.Take(player.Physics.Project, state, document.Settings.CurrentFrame, player.Physics.Solved);
            }
        }
    }
}

/// <summary>What an edit costs until its picture can be drawn. Alone, because other tests at the same time would be measured too.</summary>
[Collection(nameof(EditCostTests))]
public sealed class LiveEditCostTests
{
    private const double Most = 5;

    /// <summary>One key in the sample with eleven models: what the drawing thread does until the picture can be drawn, and that a film hardly notices it.</summary>
    [Fact]
    public void Edit_TakesUnder5ms()
    {
        var player = new ProjectPlayer(ProjectFiles.Load("sample3"));
        var session = new EditSession(new NowValues(player.Physics.Project.Document).WhenOpened());
        var frame = session.Frame;
        Use();

        // A window has drawn for a while before anybody edits, and .NET translates the code for good only after some dozens of pictures.
        const int before = 40, count = 5;
        for (var i = 0; i < 120; i++)
        {
            player.Evaluate(i, playing: true);
        }

        List<(double Edit, double Use, double Pose)> stopped = [], playing = [];
        for (var i = 0; i < before + count; i++)
        {
            stopped.Add((Time(() => Edit(i)), Time(Use), Time(() => player.Evaluate(frame, playing: false, PoseSource.Now))));
        }

        for (var i = 0; i < before + count; i++)
        {
            playing.Add((Time(() => Edit(i + 100)), Time(Use), Time(() => player.Evaluate(frame + 1 + i, playing: true))));
        }

        Tell("stopped", stopped);
        Tell("playing", playing);
        Assert.InRange(Median(stopped.TakeLast(count).Select(t => t.Use + t.Pose)), 0, Most);

        // Every picture of a film needs its pose, with or without an edit.
        Assert.InRange(Median(playing.TakeLast(count).Select(t => t.Use)), 0, 1);

        void Edit(int i)
        {
            session.Do("回す", d => PoseEdits.SetBone(d, 0, 3, default, EditProjects.Turn(0.01f * (i + 1))));
            session.Do("登録", d => KeyEdits.Register(d, [new TrackRef(TrackKind.Bone, 0, 3)], frame, EditProjects.Usual));
        }

        void Use() => player.Use(player.Physics.Project.With(session.Document));

        static void Tell(string what, List<(double Edit, double Use, double Pose)> times)
        {
            var last = times.TakeLast(count).ToArray();
            TestContext.Current.TestOutputHelper!.WriteLine(
                $"{what}: edit {Median(last.Select(t => t.Edit)):F3} ms, With and Use {Median(last.Select(t => t.Use)):F3}, pose {Median(last.Select(t => t.Pose)):F3}, all {Median(last.Select(t => t.Edit + t.Use + t.Pose)):F3}");
        }
    }

    private static double Time(Action act)
    {
        var start = Stopwatch.GetTimestamp();
        act();
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>One key more in a model whose 120 bones have 7,000 each.</summary>
    [Fact]
    public void EditOfADenseMotion_IsMadeQuickly()
    {
        const int bones = 120, keys = 7000;
        var data = new ModelData { Name = "人形", Bones = [.. Enumerable.Range(0, bones).Select(i => new Bone { Name = $"ボーン{i}", Parent = i - 1 })] };
        var small = EditProjects.Small();
        var model = small.Models[1];
        var key = model.Bones[1][1];
        model = model with
        {
            Data = data,
            BoneNames = [.. data.Bones.Select(b => (Cp932Text)b.Name)],
            Bones = [.. Enumerable.Range(0, bones).Select(_ => Enumerable.Range(0, keys).Select(k => key with { Frame = k, Turn = EditProjects.Turn(k * 0.001f), Place = 0 }).ToImmutableArray())],
            MorphNames = [], Morphs = [], IkBones = [], ParentableBones = [-1],
            Display = [new PmmDisplayKey(0, true, [], [PmmBoneRef.None], false)],
            Now = new PmmModelNow([.. Enumerable.Repeat(new PmmBoneNow(default, Quaternion.Identity, false, false, false), bones)], [], [], [new PmmParentNow(0, 0, PmmBoneRef.None)]),
        };
        var motion = new ModelMotion(model, data, _ => OutsideParent.None, []);
        List<double> times = [];
        for (var i = 0; i < 20; i++)
        {
            var next = model with { Bones = model.Bones.SetItem(i, [.. model.Bones[i], key with { Frame = keys + i }]) };
            times.Add(Time(() => motion = motion.With(next)));
            model = next;
            Assert.Equal(keys + i, motion.LastFrame);
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"With {Median(times.TakeLast(5)):F3} ms");
        Assert.InRange(Median(times.TakeLast(5)), 0, Most);
    }

    private static double Median(IEnumerable<double> times) => times.Order().ToArray() is var all ? all[all.Length / 2] : 0;
}
