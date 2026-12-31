using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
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

/// <summary>Projects from the file to the picture: playing, opening and closing without a window, and the commands.</summary>
[Collection(GpuCollection.Name)]
public sealed class ProjectPlayTests(GpuFixture gpu)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>Stands in for a window: takes a picture about every 5 ms.</summary>
    private sealed class Screen : IPlayerScreen
    {
        public ConcurrentQueue<float> Frames { get; } = [];

        public bool IsDisposed { get; set; }

        public bool IsHidden { get; set; }

        /// <summary>Takes as many pictures as there are.</summary>
        public bool IsFast { get; init; }

        public PlayerSession? Session { get; set; }

        /// <summary>What happens while a picture is being drawn.</summary>
        public Action? Drawing { get; set; }

        /// <summary>What happens before the frame of the next picture is known.</summary>
        public Action? Waiting { get; set; }

        public Size? WaitForTurn()
        {
            Waiting?.Invoke();
            if (!IsFast)
            {
                Thread.Sleep(5);
            }

            return IsHidden ? null : new Size(64, 36);
        }

        public void Show(FrameRenderer renderer, FrameState state, OverlayState? overlay)
        {
            Assert.False(IsDisposed);
            Assert.Equal((64, 36), (state.Width, state.Height));
            renderer.Render(state);
            Drawing?.Invoke();
            Frames.Enqueue(state.Time * 30);
        }

        public void Dispose() => IsDisposed = true;

        public void WaitForPictures(int count)
        {
            var until = Frames.Count + count;
            Assert.True(SpinWait.SpinUntil(() => Frames.Count >= until, Patience), $"No pictures. {Session?.Failure}");
        }
    }

    /// <summary>Takes everything and plays nothing that anybody could hear.</summary>
    internal sealed class Mute : IWaveDevice
    {
        private readonly Stopwatch _watch = new();
        private int _rate;

        public bool IsPlaying { get; private set; }

        public bool IsOpen { get; private set; }

        /// <summary>How often it was opened and closed. All sounds of a window take this one, so what stays open twice is a sound that was not let go.</summary>
        public int Opens { get; private set; }

        public int Closes { get; private set; }

        /// <summary>How often something was to be heard.</summary>
        public int Plays { get; private set; }

        public WaveOpening Open(WaveFormat format)
        {
            (_rate, IsOpen) = (format.Rate, true);
            Opens++;
            return WaveOpening.Opened;
        }

        public bool Write(nint samples, int bytes)
        {
            _watch.Restart();
            Plays++;
            return IsPlaying = true;
        }

        public bool IsDone => false;

        public WaveCount? Played => new WaveCount((uint)(_watch.Elapsed.TotalSeconds * _rate));

        public bool Reset()
        {
            IsPlaying = false;
            return true;
        }

        /// <summary>For a device that makes trouble when it is closed.</summary>
        public Action? Closing { get; set; }

        public void Close()
        {
            IsOpen = false;
            Closes++;
            Closing?.Invoke();
        }
    }

    /// <summary>A small project of its own: one model with the effect that has its name, and a sound.</summary>
    /// <param name="hasSound">Off for programs of their own, which would play it on the device of the PC.</param>
    internal static string Write(TempFolder folder, string name, string? effect = null, bool hasSound = true)
    {
        var model = folder.Write(name + ".pmx", RigModel.Write());
        if (effect is not null)
        {
            folder.Write(name + ".fx", Encoding.UTF8.GetBytes(effect));
        }

        var project = new Motions.Project { Models = { new ProjectModel(ModelInfo.Load(model), model) } };
        project.Models[0].Bone(project.Models[0].Info.Bones[0], new BoneKey(0, default, System.Numerics.Quaternion.Identity), new BoneKey(9000, default, System.Numerics.Quaternion.Identity));
        return folder.Write(name + ".pmm", hasSound ? WithSound(PmmWriter.Write(project), folder) : PmmWriter.Write(project));
    }

    /// <summary>Puts a silent sound into a project: the mark and the name stand behind the numbers for repeating and the first and last frame.</summary>
    private static byte[] WithSound(byte[] pmm, TempFolder folder)
    {
        // Beside the project, as a PMM cannot write the name of this folder.
        folder.Write("s.wav", Silence(100));
        var file = "s.wav"u8;

        // What the writer leaves empty: four numbers, the look and three marks, two numbers, the mark of the sound.
        byte[] before = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        var at = pmm.AsSpan().LastIndexOf(before) + before.Length - 1;
        Assert.True(at > before.Length);
        pmm[at] = 1;
        file.CopyTo(pmm.AsSpan(at + 1));
        return pmm;
    }

    /// <summary>A WAV without a sound.</summary>
    internal static byte[] Silence(int seconds)
    {
        const int rate = 8000;
        var size = rate * seconds * 2;
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write("RIFF"u8);
            w.Write(size + 36);
            w.Write("WAVEfmt "u8);
            w.Write(16);
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write(rate);
            w.Write(rate * 2);
            w.Write((ushort)2);
            w.Write((ushort)16);
            w.Write("data"u8);
            w.Write(size);
            w.Write(new byte[size]);
        }

        return stream.ToArray();
    }

    private (PlayerSession Session, Screen Screen, Mute Sound) Start()
    {
        var (screen, sound) = (new Screen(), new Mute());
        return (screen.Session = new PlayerSession(gpu.Gpu, _ => screen, () => sound), screen, sound);
    }

    private static Task<OpeningResult> Within(Task<OpeningResult> opening) => opening.WaitAsync(Patience, TestContext.Current.CancellationToken);

    [Fact]
    public async Task BrokenPmm_KeepsCurrentProject()
    {
        using var folder = new TempFolder();
        var (session, screen, sound) = Start();
        using var _ = session;
        Assert.Equal(Opening.Failed, (await Within(session.Open(Path.Combine(folder.Path, "無い.pmm"), folder.Path))).Outcome);
        Assert.Null(session.Project);

        Assert.Equal(new OpeningResult(Opening.Done), await Within(session.Open(Write(folder, "a"), folder.Path)));
        var (project, playback) = (session.Project!, session.Playback!);
        Assert.Equal((0, false), (playback.Frame, playback.IsPlaying));
        playback.Range = playback.Range with { StartsAtShown = true };
        playback.Seek(300);
        playback.Play();
        screen.WaitForPictures(5);
        Assert.True(sound.IsPlaying);

        // One that another program holds.
        using (File.Open(Write(folder, "f"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = await Within(session.Open(Path.Combine(folder.Path, "f.pmm"), folder.Path));
            Assert.Equal(new OpeningResult(Opening.Failed, $"「{Path.Combine(folder.Path, "f.pmm")}」は、別のプログラムが使用中です。"), held);
        }

        // Not a PMM at all, one that ends in the middle, and one that is not there.
        var broken = File.ReadAllBytes(project.File)[..^2000];
        string missing = Path.Combine(folder.Path, "d.pmm");
        foreach (var file in new[] { folder.Write("b.pmm", [1, 2, 3]), folder.Write("c.pmm", broken), missing })
        {
            var result = await Within(session.Open(file, folder.Path));
            TestContext.Current.TestOutputHelper!.WriteLine(result.Error ?? "");
            Assert.Equal(Opening.Failed, result.Outcome);
            Assert.Contains(file == missing ? $"「{missing}」がありません。" : "読めません", result.Error);
            Assert.Same(project, session.Project);
            Assert.Same(playback, session.Playback);
            Assert.True(playback.IsPlaying && sound.IsPlaying);
            screen.WaitForPictures(5);
        }

        Assert.True(screen.Frames.SkipWhile(frame => frame < 300).Zip(screen.Frames.SkipWhile(frame => frame < 300).Skip(1)).All(pair => pair.First <= pair.Second));
        Assert.Null(session.Failure);

        // A good one takes its place, and what played before is silent.
        Assert.Equal(Opening.Done, (await Within(session.Open(Write(folder, "e"), folder.Path))).Outcome);
        Assert.EndsWith("e.pmm", session.Project!.File);
        Assert.False(sound.IsPlaying || sound.IsOpen);
        Assert.Equal(0, session.Playback!.Frame);
        screen.WaitForPictures(3);
        Assert.Equal(0, screen.Frames.Last());
        session.Dispose();
        gpu.CheckDebugLayer();
    }

    /// <summary>The window is closed in the middle of a picture.</summary>
    [Fact]
    public async Task Close_WhilePlaying()
    {
        using var folder = new TempFolder();
        var (session, screen, sound) = Start();
        using var end = session;
        await Within(session.Open(Write(folder, "a"), folder.Path));
        session.Playback!.Play();
        screen.WaitForPictures(5);
        Assert.True(sound.IsPlaying);

        using var isDrawing = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        screen.Drawing = () =>
        {
            isDrawing.Set();
            goOn.Wait(Patience);
        };
        Assert.True(isDrawing.Wait(Patience, TestContext.Current.CancellationToken));
        var closing = Task.Run(session.Dispose, TestContext.Current.CancellationToken);

        // It is silent at once, but the picture is waited for.
        Assert.True(SpinWait.SpinUntil(() => !sound.IsPlaying && !sound.IsOpen, Patience));
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(closing.IsCompleted);
        Assert.False(screen.IsDisposed);
        var pictures = screen.Frames.Count;
        goOn.Set();
        await closing.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.Equal((pictures + 1, true), (screen.Frames.Count, screen.IsDisposed));
        Assert.Null(session.Project);
        Assert.Null(session.Failure);
        Assert.Equal(Opening.GivenUp, (await Within(session.Open(Path.Combine(folder.Path, "a.pmm"), folder.Path))).Outcome);
        session.Dispose();

        // The GPU is that of the caller and works on.
        using var scene = new FxScene(gpu);
        scene.Add("b.pmx", FxScene.Solid("1, 0, 0, 1"));
        Assert.Equal(["255 0 0"], scene.Render());
        gpu.CheckDebugLayer();
    }

    /// <summary>The window is closed just before a picture: that one is still of the film, and not the frame that would come back when playing stops.</summary>
    [Fact]
    public async Task Close_ShowsNoOtherFrame()
    {
        using var folder = new TempFolder();
        var (session, screen, sound) = Start();
        using var end = session;
        await Within(session.Open(Write(folder, "a"), folder.Path));
        var playback = session.Playback!;
        playback.Range = playback.Range with { First = 300 };
        playback.Play();
        screen.WaitForPictures(5);
        using var isWaiting = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        screen.Waiting = () =>
        {
            isWaiting.Set();
            goOn.Wait(Patience);
        };
        Assert.True(isWaiting.Wait(Patience, TestContext.Current.CancellationToken));
        var pictures = screen.Frames.Count;
        var closing = Task.Run(session.Dispose, TestContext.Current.CancellationToken);
        Assert.True(SpinWait.SpinUntil(() => !sound.IsPlaying && !sound.IsOpen, Patience));
        goOn.Set();
        await closing.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.Equal(pictures + 1, screen.Frames.Count);
        Assert.True(screen.Frames.Last() >= 300);
        Assert.False(playback.IsPlaying);
    }

    /// <summary>While an effect is being converted that takes a minute: the user gives up, opens another project instead, or closes the window.</summary>
    [Fact]
    public async Task Opening_CanBeGivenUp()
    {
        // Seconds. By itself the conversion ends after 20 to 60, with an error.
        const double AtOnce = 10;
        using var folder = new TempFolder();
        var (session, screen, sound) = Start();
        using var end = session;
        await Within(session.Open(Write(folder, "a"), folder.Path));
        session.Playback!.Play();

        // For objects with self shadow, as in a new project.
        string Slow(string name) => Write(folder, name, ShaderHostTests.Endless.Replace("technique T", "technique T < string MMDPass = \"object_ss\"; >"));

        var first = await Converting("slow1");

        // Nobody hears the present one while its picture stands still, and it goes on where it stood.
        Assert.False(sound.IsPlaying);
        var stood = screen.Frames.Last();
        var watch = Stopwatch.StartNew();
        session.GiveUpOpening();
        Assert.Equal(Opening.GivenUp, (await Within(first)).Outcome);
        screen.WaitForPictures(1);
        Assert.InRange(screen.Frames.SkipWhile(frame => frame < stood).Skip(1).First() - stood, 0, 15);
        Assert.True(sound.IsPlaying);
        screen.WaitForPictures(3);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, AtOnce);
        Assert.EndsWith("a.pmm", session.Project!.File);
        Assert.True(session.Playback!.IsPlaying);

        var second = await Converting("slow2");
        watch.Restart();
        var third = session.Open(Write(folder, "b"), folder.Path);
        Assert.Equal(Opening.GivenUp, (await Within(second)).Outcome);
        Assert.Equal(Opening.Done, (await Within(third)).Outcome);
        Assert.EndsWith("b.pmm", session.Project!.File);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, AtOnce);

        var last = await Converting("slow3");
        watch.Restart();
        session.Dispose();
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, AtOnce);
        Assert.Equal(Opening.GivenUp, (await Within(last)).Outcome);
        Assert.Null(session.Failure);
        gpu.CheckDebugLayer();

        async Task<Task<OpeningResult>> Converting(string name)
        {
            var opening = session.Open(Slow(name), folder.Path);

            // From when the conversion begins there are no pictures.
            var (count, since) = (screen.Frames.Count, Stopwatch.StartNew());
            while (since.Elapsed.TotalSeconds < 1.5)
            {
                Assert.False(opening.IsCompleted);
                await Task.Delay(20, TestContext.Current.CancellationToken);
                if (count != screen.Frames.Count)
                {
                    (count, since) = (screen.Frames.Count, Stopwatch.StartNew());
                }
            }

            return opening;
        }
    }

    /// <summary>The user drags on by a few frames while it plays: physics begins there anew and does not go over what lies between.</summary>
    [Fact]
    public async Task SmallSeek_BeginsPhysicsAnew()
    {
        // The clock stands still, so that the frame is known.
        var screen = new Screen();
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new Mute(), () => TimeSpan.FromSeconds(1));
        await Within(session.Open(ProjectFiles.PathOf("physics_2"), PmmFiles.Recording));
        session.Playback!.Range = session.Playback.Range with { StartsAtShown = true };
        session.Playback.Seek(200);
        session.Playback.Play();
        screen.WaitForPictures(3);
        session.Playback.Seek(210);
        screen.WaitForPictures(3);
        Assert.Equal(210, screen.Frames.Last(), 0.001);
        var (expected, project) = (new ProjectPhysics(ProjectFiles.Load("physics_2")), session.Project!);
        expected.Jump(210);
        session.Dispose();
        Assert.Null(session.Failure);
        Assert.Equal(expected.Project.Models[0].Model.Worlds.ToArray(), project.Models[0].Model.Worlds.ToArray());
    }

    /// <summary>
    /// The end of a film in the middle of a movement. With ﾌﾚ･ｽﾄｯﾌﾟ the picture that stays is the pose that the film had reached; without it the frame from before
    /// comes back, whose picture is that of any jump there.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task End_ShowsTheRightPose(bool stays)
    {
        var seconds = 1.0;
        var screen = new Screen();
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new Mute(), () => TimeSpan.FromSeconds(Volatile.Read(ref seconds)));
        await Within(session.Open(ProjectFiles.PathOf("physics_2"), PmmFiles.Recording));
        var playback = session.Playback!;
        playback.Range = new PlayRange(100, 160, false, StartsAtShown: false, stays);
        playback.Seek(40);
        playback.Play();
        while (playback.IsPlaying)
        {
            screen.WaitForPictures(2);
            Volatile.Write(ref seconds, seconds + 0.45);
        }

        screen.WaitForPictures(3);
        Assert.Equal(stays ? 160 : 40, screen.Frames.Last(), 0.001);
        var (expected, project) = (new ProjectPhysics(ProjectFiles.Load("physics_2")) { FollowsFrameRate = true }, session.Project!);
        expected.Jump(stays ? 100 : 40);
        expected.Play(stays ? 160 : 40);
        session.Dispose();
        Assert.Null(session.Failure);
        Assert.Equal(expected.Project.Models[0].Model.Worlds.ToArray(), project.Models[0].Model.Worlds.ToArray());
    }

    /// <summary>Minimised: the sound goes on, and when somebody looks again the picture is where the sound is.</summary>
    [Fact]
    public async Task Hidden_GoesOnWithoutPictures()
    {
        using var folder = new TempFolder();
        var (session, screen, _) = Start();
        using var end = session;
        await Within(session.Open(Write(folder, "a"), folder.Path));
        session.Playback!.Play();
        screen.WaitForPictures(3);
        screen.IsHidden = true;
        await Task.Delay(100, TestContext.Current.CancellationToken);
        var (count, frame) = (screen.Frames.Count, session.Playback.Frame);
        await Task.Delay(1300, TestContext.Current.CancellationToken);
        Assert.Equal(count, screen.Frames.Count);
        Assert.True(session.Playback.Frame > frame + 30);
        screen.IsHidden = false;
        screen.WaitForPictures(1);
        Assert.True(screen.Frames.ElementAt(count) > frame + 30);
    }

    /// <summary>The limit of MMD's menu, on a screen that would take many more. None, or a senseless one, means as many as the screen takes.</summary>
    [Theory]
    [InlineData(30, 25, 33)]
    [InlineData(60, 50, 66)]
    [InlineData(0, 80, 100_000)]
    [InlineData(float.NaN, 80, 100_000)]
    [InlineData(-1, 80, 100_000)]
    public async Task FrameRate_LimitsThePictures(float limit, int least, int most)
    {
        using var folder = new TempFolder();
        var file = File.ReadAllBytes(Write(folder, "a"));

        // Behind the mark of the sound: its name, the film, the picture and three marks.
        var at = file.AsSpan().LastIndexOf("s.wav"u8) + 256 + 272 + 269 + 3;
        Assert.Equal(60, BitConverter.ToSingle(file, at));
        BitConverter.TryWriteBytes(file.AsSpan(at), limit);
        var screen = new Screen { IsFast = true };
        using var session = new PlayerSession(gpu.Gpu, _ => screen, () => new Mute());
        await Within(session.Open(folder.Write("b.pmm", file), folder.Path));
        session.Playback!.Play();
        screen.WaitForPictures(10);
        var (before, watch) = (session.Shown, Stopwatch.StartNew());
        await Task.Delay(2000, TestContext.Current.CancellationToken);
        Assert.InRange((session.Shown - before) / watch.Elapsed.TotalSeconds, least, most);
    }

    /// <summary>
    /// The graphics card is lost while a film plays. Once: it is opened again and the same frame stands there, stopped. Then once more at once: the project is let go, but the next one
    /// can be opened, and all of it can be closed. With Windows' software renderer, whose device can be taken away.
    /// </summary>
    [Fact]
    public async Task DeviceLost_GoesOnOnce_ThenWaitsForAProject()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var folder = new TempFolder();
        using var warp = Gpu.Create(debug: true, warp: true);
        var (screen, sound) = (new Screen(), new Mute());
        using var session = new PlayerSession(warp, _ =>
        {
            screen.IsDisposed = false;
            return screen;
        }, () => sound);
        var told = new ConcurrentQueue<bool>();
        session.GpuLost += told.Enqueue;
        await Within(session.Open(Write(folder, "a"), folder.Path));
        var (project, playback) = (session.Project, session.Playback!);
        playback.Play();
        screen.WaitForPictures(20);
        Lose();
        Assert.True(SpinWait.SpinUntil(() => !told.IsEmpty, Patience));
        Assert.Equal([true], told);

        // That of the picture which got lost, a sixtieth of a second behind the last one that was shown, but settled on the whole frame before.
        var frame = playback.Frame;
        screen.WaitForPictures(3);
        Assert.InRange(frame - screen.Frames.ElementAt(screen.Frames.Count - 5), -1, 5);
        Assert.Equal(Math.Floor(frame), frame);
        Assert.Equal((project, playback, false, false), (session.Project, session.Playback, playback.IsPlaying, sound.IsPlaying));
        Assert.True(frame > 0);
        Assert.Equal(frame, screen.Frames.Last(), 0.001);

        // So an edit is seen there.
        session.Use(PoseEdits.SetBone(new NowValues(project!.Document).At((int)frame), 0, 0, new System.Numerics.Vector3(5, 0, 0), System.Numerics.Quaternion.Identity));
        screen.WaitForPictures(3);
        Assert.Equal(5, session.Pose!.Models[0].Worlds[0].Translation.X);
        playback.Range = playback.Range with { StartsAtShown = true };
        playback.Play();
        screen.WaitForPictures(5);
        Assert.True(sound.IsPlaying && screen.Frames.Last() > frame);

        Lose();
        Assert.True(SpinWait.SpinUntil(() => told.Count > 1, Patience));
        Assert.Equal([true, false], told);
        Assert.Null(session.Project);
        Assert.Null(session.Failure);
        Assert.False(sound.IsPlaying || sound.IsOpen);
        Assert.Equal(Opening.Failed, (await Within(session.Open(folder.Write("b.pmm", [1, 2, 3]), folder.Path))).Outcome);
        Assert.Equal(Opening.Done, (await Within(session.Open(Path.Combine(folder.Path, "a.pmm"), folder.Path))).Outcome);
        session.Playback!.Play();
        screen.WaitForPictures(3);
        Assert.NotSame(warp, session.Gpu);
        var last = session.Gpu;
        session.Dispose();
        Assert.Null(session.Failure);
        Assert.Empty(last.DebugErrors);
        Assert.Empty(warp.DebugErrors);

        // On the drawing thread between two pictures: the software renderer crashes when its device goes while it draws.
        void Lose() => screen.Waiting = () =>
        {
            screen.Waiting = null;
            session.Gpu.Flush();
            using var device = session.Gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
            device.RemoveDevice();
        };
    }

    /// <summary>After a loss the project cannot be made anew on the next GPU, which is unusable at once here: the project is let go of, and the program does not end.</summary>
    [Fact]
    public async Task ErrorWhileItIsMadeAnew_LetsGoOfTheProject()
    {
        Assert.SkipUnless(gpu.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
        using var folder = new TempFolder();
        using var warp = Gpu.Create(debug: true, warp: true);
        var (screen, screens) = (new Screen(), 0);
        using var session = new PlayerSession(warp, own =>
        {
            screen.IsDisposed = false;
            if (++screens == 2)
            {
                own.Dispose();
            }

            return screen;
        }, () => new Mute());
        var failed = new ConcurrentQueue<string>();
        session.ProjectFailed += (project, _) => failed.Enqueue(Path.GetFileName(project.File));
        await Within(session.Open(Write(folder, "a"), folder.Path));
        screen.WaitForPictures(3);
        screen.Waiting = () =>
        {
            screen.Waiting = null;
            session.Gpu.Flush();
            using var device = session.Gpu.Device.QueryInterface<Vortice.Direct3D12.ID3D12Device5>();
            device.RemoveDevice();
        };
        Assert.True(SpinWait.SpinUntil(() => !failed.IsEmpty || session.Failure is not null, Patience));
        Assert.Null(session.Failure);
        Assert.Equal(["a.pmm"], failed);
        Assert.Null(session.Project);
        Assert.Equal(Opening.Failed, (await Within(session.Open(folder.Write("b.pmm", [1, 2, 3]), folder.Path))).Outcome);
        session.Dispose();
        Assert.Null(session.Failure);
    }

    /// <summary>Each opening ends with one error and not with one after the other, and as soon as there is no error any more all is well.</summary>
    [Fact]
    public async Task ErrorWithEveryPicture_IsSaidOnce()
    {
        using var folder = new TempFolder();
        var (session, screen, sound) = Start();
        using var end = session;
        var tries = 0;
        var file = Write(folder, "a");
        for (var i = 1; i <= 3; i++)
        {
            screen.IsDisposed = false;
            screen.Drawing = () =>
            {
                Interlocked.Increment(ref tries);
                throw new GpuException("メモリー不足です。") { Problem = GpuProblem.OutOfMemory };
            };
            Assert.Equal(Opening.Done, (await Within(session.Open(file, folder.Path))).Outcome);
            Assert.True(SpinWait.SpinUntil(() => session.Project is null, Patience));
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.Equal((i, null), (tries, session.Failure));
        }

        (screen.IsDisposed, screen.Drawing) = (false, null);
        Assert.Equal(Opening.Done, (await Within(session.Open(file, folder.Path))).Outcome);
        session.Playback!.Play();
        screen.WaitForPictures(5);
        Assert.True(sound.IsPlaying);
        session.Dispose();
        Assert.Null(session.Failure);
        gpu.CheckDebugLayer();
    }

    /// <summary>The picture of a project does not depend on when it is made.</summary>
    [Fact]
    public void Render_SameFrameTwice_SamePng()
    {
        using var folder = new TempFolder();
        var (project, mmd) = (ProjectFiles.PathOf("effects_misc"), PmmFiles.Recording);
        string[] files = [Path.Combine(folder.Path, "a.png"), Path.Combine(folder.Path, "b.png"), Path.Combine(folder.Path, "c.png")];
        foreach (var (file, frame) in files.Zip([156, 156, 20]))
        {
            var (code, text) = ViewerProgram.Run("render", project, "--frame", $"{frame}", "--out", file, "--mmd", mmd);
            Assert.True(code == 0, text);
            Assert.Contains($"書き出しました: {file}", text);
        }

        Assert.Equal(File.ReadAllBytes(files[0]), File.ReadAllBytes(files[1]));
        Assert.NotEqual(File.ReadAllBytes(files[0]), File.ReadAllBytes(files[2]));
    }

    [Fact]
    public void WrongArguments_AreSaid()
    {
        using var folder = new TempFolder();
        var project = ProjectFiles.PathOf("move_basic");
        var copy = folder.Write("p.pmm", File.ReadAllBytes(project));
        Assert.Contains("--frame", Fails(2, "render", project, "--out", "x.png"));
        Assert.Contains("--frame", Fails(2, "render", project, "--frame", "-1", "--out", "x.png"));
        Assert.Contains("PMMにだけ", Fails(2, "render", "x.json", "--frame", "1", "--out", "x.png"));
        Assert.Contains("--out", Fails(2, "motion", project));
        Assert.Contains("PMMを指定", Fails(2, "motion", "x.json", "--out", "x.bin"));
        Assert.Contains("フォルダーがありません", Fails(2, "motion", project, "--out", "x.bin", "--mmd", Path.Combine(folder.Path, "none")));
        Assert.Contains("PMMは指定できません", Fails(2, "motion", copy, "--out", copy, "--mmd", PmmFiles.Recording));
        Assert.Contains("PMMは指定できません", Fails(2, "render", copy, "--frame", "0", "--out", copy, "--mmd", PmmFiles.Recording));
        Assert.Equal(File.ReadAllBytes(project), File.ReadAllBytes(copy));
        var broken = folder.Write("q.pmm", [1, 2, 3]);
        Assert.Contains("描けませんでした", Fails(1, "render", broken, "--frame", "0", "--out", "x.png", "--mmd", PmmFiles.Recording));
        Assert.Contains("書き出せませんでした", Fails(1, "motion", broken, "--out", "x.bin", "--mmd", PmmFiles.Recording));

        static string Fails(int code, params string[] args)
        {
            var result = ViewerProgram.Run(args);
            Assert.True(result.Code == code, result.Text);
            return result.Text;
        }
    }

    /// <summary>The usual mistakes, and nothing in English.</summary>
    [Theory]
    [InlineData("missing folder", "a.png」のフォルダーがありません。")]
    [InlineData("folder", "」はフォルダーです。ファイルの名前を指定してください。")]
    [InlineData("write-protected", "a.png」は書き込みが禁止されています（読み取り専用）。")]
    [InlineData("in use", "a.png」は、別のプログラムが使用中です。")]
    [InlineData("empty", "ファイルやフォルダーの名前が空か、使えない名前です。")]
    public void BadOutput_IsSaidInJapanese(string what, string expected)
    {
        using var folder = new TempFolder();
        var project = Write(folder, "p");
        var file = Path.Combine(folder.Path, "a.png");
        using var held = what == "in use" ? File.Open(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None) : null;
        switch (what)
        {
            case "missing folder":
                file = Path.Combine(folder.Path, "none", "a.png");
                break;
            case "folder":
                file = folder.Path;
                break;
            case "write-protected":
                File.WriteAllBytes(file, [1, 2, 3]);
                File.SetAttributes(file, FileAttributes.ReadOnly);
                break;
            case "empty":
                file = "";
                break;
        }

        var before = Directory.GetFileSystemEntries(folder.Path);
        foreach (var (command, failure) in new[] { (new[] { "render", project, "--frame", "0" }, "描けませんでした"), (["motion", project], "書き出せませんでした") })
        {
            var (code, text) = ViewerProgram.Run([.. command, "--out", file, "--mmd", folder.Path]);
            Assert.Equal(1, code);
            Assert.StartsWith(failure + ": ", text.Split('\n').Last(line => line.Trim().Length > 0));
            Assert.Contains(expected, text);
            Assert.DoesNotMatch("[A-Za-z]+ [a-z]+ [a-z]+", text);
        }

        if (what == "write-protected")
        {
            Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
            File.SetAttributes(file, FileAttributes.Normal);
        }

        held?.Dispose();
        Assert.Equal(before, Directory.GetFileSystemEntries(folder.Path));
    }

    /// <summary>Those that a test cannot bring about, and texts that are not .NET's.</summary>
    [Fact]
    public void ErrorTexts_AreJapanese()
    {
        const int Windows = unchecked((int)0x80070000);
        Assert.Equal(@"「C:\a 'b'.bin」を書き込む空きが、ディスクにありません。", ErrorText.Of(new IOException(@"There is not enough space on the disk. : 'C:\a 'b'.bin'", Windows + 112)));
        Assert.Equal(@"「C:\x」を読み書きする権限がありません。", ErrorText.Of(new UnauthorizedAccessException(@"Access to the path 'C:\x' is denied.")));
        Assert.Equal("ファイルを読み書きする権限がありません。", ErrorText.Of(new UnauthorizedAccessException("Access to the path is denied.")));

        // Any other one of Windows is what Windows calls it, in the language of the user.
        Assert.Equal(new Win32Exception(1117).Message, ErrorText.Of(new IOException("The request could not be performed because of an I/O device error.", Windows + 1117)));

        Assert.Equal(@"「C:\x」: " + new Win32Exception(183).Message, ErrorText.Of(new IOException(@"Cannot create 'C:\x' because a file or directory with the same name already exists.", Windows + 183)));

        // What this program says itself stays, but not what .NET says within it.
        Assert.Equal("「a.pmm」がありません。", ErrorText.Of(new FileNotFoundException("「a.pmm」がありません。")));
        Assert.Equal("「a」を読めません。ファイルを読み書きする権限がありません。",
            ErrorText.Of(new FormatException("「a」を読めません。Access to the path is denied.", new UnauthorizedAccessException("Access to the path is denied."))));
    }

    /// <summary>The song of the project, also when it is switched off, and the pictures of its models.</summary>
    [Fact]
    public void FilesOfTheProject_AreNotOverwritten()
    {
        using var folder = new TempFolder();
        var project = Write(folder, "p");
        var (song, muted) = (Path.Combine(folder.Path, "s.wav"), File.ReadAllBytes(project));
        var before = File.ReadAllBytes(song);
        muted[muted.AsSpan().LastIndexOf("s.wav"u8) - 1] = 0;
        foreach (var file in new[] { project, folder.Write("m.pmm", muted) })
        {
            foreach (var command in new[] { new[] { "render", file, "--frame", "0" }, ["motion", file] })
            {
                var (code, text) = ViewerProgram.Run([.. command, "--out", song, "--mmd", folder.Path]);
                Assert.True(code == 2, text);
                Assert.Contains("PMMが使うファイルは指定できません", text);
            }
        }

        Assert.Equal(before, File.ReadAllBytes(song));
        var sample = ProjectFiles.Load("sample2");
        var files = ProjectFile.FilesOf(sample).ToHashSet();
        Assert.Subset(files, sample.Models.SelectMany(model => model.Model.Data.TexturePaths).OfType<string>().ToHashSet());
        Assert.Subset(files, sample.Accessories.SelectMany(accessory => accessory.Data.TexturePaths).OfType<string>().ToHashSet());
        Assert.Contains(files, file => file.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) && File.Exists(file));
    }

    /// <summary>What was there stays until all of the new one is written.</summary>
    [Fact]
    public void Write_ErrorInTheMiddle_KeepsTheOldFile()
    {
        using var folder = new TempFolder();
        var file = folder.Write("a.bin", [1, 2, 3]);
        Assert.Throws<IOException>(() => OutputFiles.Write(file, stream =>
        {
            stream.Write([4, 5]);
            stream.Flush();
            throw new IOException("half");
        }));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        OutputFiles.Write(file, stream => stream.Write([4, 5]));
        Assert.Equal([4, 5], File.ReadAllBytes(file));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(folder.Path)));

        // Known before the work, which can take minutes.
        Assert.Throws<DirectoryNotFoundException>(() => OutputFiles.Write(Path.Combine(folder.Path, "none", "a"), _ => Assert.Fail("began")));
        Assert.Throws<UnauthorizedAccessException>(() => OutputFiles.Write(folder.Path, _ => Assert.Fail("began")));
        using var held = File.OpenRead(file);
        Assert.Throws<IOException>(() => OutputFiles.Write(file, _ => Assert.Fail("began")));
    }

    /// <summary>What it is written to first has to fit, too: also where the name is as long as Windows takes one, and in a folder that is far down.</summary>
    [Theory]
    [InlineData(242, false)]
    [InlineData(243, false)]
    [InlineData(255, false)]
    [InlineData(255, true)]
    public void Picture_LongName(int length, bool isDeep)
    {
        using var folder = new TempFolder();
        var place = isDeep ? Directory.CreateDirectory(Path.Combine(folder.Path, new string('深', 120), new string('い', 120))).FullName : folder.Path;
        var file = Path.Combine(place, new string('長', length - 4) + ".png");
        foreach (var content in new byte[][] { [1, 2, 3], [4, 5] })
        {
            OutputFiles.Write(file, stream => stream.Write(content));
            Assert.Equal(content, File.ReadAllBytes(file));
            Assert.Single(Directory.GetFileSystemEntries(place));
        }

        // Numbered ones have it only where there was one before.
        File.Delete(file);
        var name = new string('番', length - "_000001.png".Length);
        for (var i = 0; i < 2; i++)
        {
            using var film = new Film.PngFilm(place, name, 1, 1);
            film.Add([1, 2, 3, 255]);
            film.Finish();
            Assert.Equal(Film.PngFilm.FileName(name, 1), Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(place))));
        }
    }

    /// <summary>Another program opens the old file while the new one is being written: which file it is about, and why, is said.</summary>
    [Theory]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.ReadWrite)]
    public void Write_FileTakenMeanwhile_IsNamed(FileShare share)
    {
        using var folder = new TempFolder();
        var file = folder.Write("a.bin", [1, 2, 3]);
        FileStream? held = null;
        var error = Assert.ThrowsAny<IOException>(() => OutputFiles.Write(file, _ => held = File.Open(file, FileMode.Open, FileAccess.Read, share)));
        held!.Dispose();
        Assert.Equal($"「{file}」は、別のプログラムが使用中です。", ErrorText.Of(error));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(file));
        Assert.Equal(file, Assert.Single(Directory.GetFiles(folder.Path)));
    }

    /// <summary>A careless number in the PMM would write files without end.</summary>
    [Fact]
    public void Motion_TooManyFrames_IsRefused()
    {
        using var folder = new TempFolder();
        var project = folder.Write("q.pmm", PmmFiles.WithPlayPanel(File.ReadAllBytes(Write(folder, "p")), false, false, false, 3, 999_999_999));
        var file = Path.Combine(folder.Path, "motion.bin");
        var (code, text) = ViewerProgram.Run("motion", project, "--out", file, "--mmd", folder.Path);
        Assert.Equal(1, code);
        Assert.Contains("書き出せませんでした: PMMの再生の範囲がフレーム3から999999999までで、長すぎます。", text);
        Assert.False(File.Exists(file));
    }

    /// <summary>From 開始 to 終了 of the project, as MMD plays it.</summary>
    [Fact]
    public void Motion_WritesWhatIsPlayed()
    {
        using var folder = new TempFolder();
        var project = folder.Write("q.pmm", PmmFiles.WithPlayPanel(File.ReadAllBytes(Write(folder, "p")), false, false, false, 3, 7));
        var file = Path.Combine(folder.Path, "motion.bin");
        var (code, text) = ViewerProgram.Run("motion", project, "--out", file, "--mmd", folder.Path);
        Assert.True(code == 0, text);
        Assert.Contains("フレーム 3から7まで", text);
        Assert.Equal([3, 4, 5, 6, 7], MotionLog.Read(file).Frames.Select(frame => frame.Number));
    }

    /// <summary>What the command writes is what the comparison with MMD reads, and as good as what it calculates itself.</summary>
    [Fact]
    public void Motion_GoesThroughTheComparison()
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "motion.bin");
        var (code, text) = ViewerProgram.Run("motion", ProjectFiles.PathOf("move_basic"), "--out", file, "--mmd", PmmFiles.Recording);
        Assert.True(code == 0, text);
        var own = MotionLog.Read(file);
        Assert.Equal(Enumerable.Range(0, 381), own.Frames.Select(frame => frame.Number));
        var recorded = MotionLog.Read(Path.Combine(TestPaths.Require("motion:"), "move_basic", "run", "motion.bin"));
        var result = MotionCompare.Compare(recorded.LongestRun(), own.LongestRun(), (0, 380), 0);
        Assert.Empty(result.Problems);
        Assert.InRange(result.WorstBone, 0, MotionResult.BoneLimit);
        Assert.InRange(result.WorstMorph, 0, MotionResult.MorphLimit);
        Assert.InRange(result.WorstCamera, 0, MotionResult.CameraLimit);
    }

    /// <summary>
    /// effects_misc: TIME and ELAPSEDTIME, with and without SyncInEditMode, against the pictures of MMD with MME, by the way that a player takes. Playing: frames 0, 10, 20,
    /// 39, 57, 96, 156 and 291, each after the one before it, as in the film. Before frame 0 MMD had not drawn for a while; its patch for ELAPSEDTIME shows that and is left out.
    /// Stopped: 150, twice, with 6.3 seconds between; the clock is read from the picture, as nobody knows when it began.
    /// </summary>
    [Fact]
    public void EffectTime_PlayingAndStopped()
    {
        (string Name, float X)[] patches = [("TIME, synchronised", 0), ("TIME", 0.18f), ("ELAPSEDTIME", 0.36f), ("animated texture", 0.54f)];
        var clock = 0.0;
        List<string> bad = [];
        var project = ProjectFiles.Load("effects_misc");
        var player = new ProjectPlayer(project, clock: () => clock);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        foreach (var frame in new[] { 0, 10, 20, 39, 57, 96, 156, 291 })
        {
            var expected = Recorded("effects_misc", $"image_{frame:D6}.png");
            player.Size = (expected.Width, expected.Height);
            clock += 3;
            if (frame > 0)
            {
                player.Evaluate(frame - 1, playing: true);
            }

            Compare($"{frame}", expected, player.Evaluate(frame, playing: true), 0, patches.Where(patch => frame > 0 || patch.Name != "ELAPSEDTIME"));
        }

        foreach (var (picture, time, elapsed) in new[] { ("image_000150.png", 195, 48), ("image_000150_2.png", 100, 51) })
        {
            var expected = Recorded("effects_misc_stopped", picture);
            clock = 0;
            player = new ProjectPlayer(project, clock: () => clock) { Size = (expected.Width, expected.Height) };
            clock = (time / 25.5) - (elapsed / 2550.0);
            player.Evaluate(150, playing: false);
            clock = time / 25.5;

            // On their left, where MMD's handles for moving bones do not cover them.
            Compare(picture, expected, player.Evaluate(150, playing: false), -0.07f, patches);
        }

        gpu.CheckDebugLayer();
        Assert.Empty(bad);

        void Compare(string what, Formats.Image expected, FrameState state, float beside, IEnumerable<(string Name, float X)> places)
        {
            var actual = gpu.Gpu.ReadImage(RaySceneChecks.Draw(renderer, state));
            foreach (var (name, x) in places)
            {
                var at = (((int)(0.91 * expected.Height) * expected.Width) + (int)((x + beside + 1) / 2 * expected.Width)) * 4;
                var difference = Enumerable.Range(at, 3).Max(i => Math.Abs(expected.Rgba[i] - actual.Rgba[i]));
                TestContext.Current.TestOutputHelper!.WriteLine($"{what}, {name}: {difference}");
                if (difference > 0)
                {
                    bad.Add($"{what}, {name}: {difference}");
                }
            }
        }
    }

    private static Formats.Image Recorded(string name, string picture) => ImageLoader.Load(Path.Combine(TestPaths.Require("motion:"), name, "run", picture));
}
