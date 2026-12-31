using System.Numerics;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>How late what hangs on a swinging bone follows it in the window, which hangs on how many pictures a second the project wants. Against the recording "rate60": MMD playing in its window.</summary>
public sealed class SwingRateTests
{
    private const int Last = 300;

    /// <summary>Of a picture: its time in frames, where the weight would hang if it followed its bone at once, and where it hangs, both from its support, which keys move.</summary>
    private readonly record struct Hanging(float Frame, Vector3 AtOnce, Vector3 Shown);

    private static Project Open(float rate)
    {
        var project = ProjectFiles.Open(RestRecordings.Get(RestRecipes.Rate60).PathOf("before.pmm"));
        return project.With(project.Document with { Settings = project.Document.Settings with { FrameRate = rate } });
    }

    private static ProjectPlayer Window(float rate) => new(Open(rate), clock: () => 0) { FollowsFrameRate = true };

    private static List<Hanging> Of(IEnumerable<MotionFrame> film)
    {
        var data = Open(30).Models[0].Model.Data;
        var (support, bone, end) = (Find(SmallPmd.Support), Find("振り子"), Find("振り子先"));
        var arm = data.Bones[end].Position - data.Bones[bone].Position;
        return [.. film.Select(f => (f.Time, f.Models.Single(m => Path.GetFileName(m.Model.File) == RestParts.Pendulum).Bones)).Select(f =>
            new Hanging(FrameTime.ToFrames(f.Time), Vector3.Transform(arm, f.Bones[bone]) - f.Bones[support].Translation, f.Bones[end].Translation - f.Bones[support].Translation))];

        int Find(string name) => Array.FindIndex(data.Bones, b => b.Name == name);
    }

    private static List<Hanging> Play(ProjectPlayer player, Project project, double step)
    {
        var data = project.Models.Single(m => Path.GetFileName(m.File) == RestParts.Pendulum).Model;
        var (support, bone, end) = (data.IndexOf(SmallPmd.Support), data.IndexOf("振り子"), data.IndexOf("振り子先"));
        var arm = data.Data.Bones[end].Position - data.Data.Bones[bone].Position;
        var film = new List<Hanging>();
        for (var i = 0; i * step <= Last; i++)
        {
            player.Evaluate(i * step, true);
            film.Add(new((float)(i * step), Vector3.Transform(arm, data.Worlds[bone]) - data.Worlds[support].Translation, data.Worlds[end].Translation - data.Worlds[support].Translation));
        }

        return film;
    }

    private static List<Hanging> Play(float rate, double step)
    {
        var project = Open(rate);
        return Play(new ProjectPlayer(project, clock: () => 0) { FollowsFrameRate = true }, project, step);
    }

    private static List<Hanging> Film(int perSecond)
    {
        var project = Open(60);
        return Play(new ProjectPlayer(project, clock: () => 0) { PerSecond = perSecond }, project, 30.0 / perSecond);
    }

    /// <summary>By how many frames the weight follows its bone: with which it hangs best where the bone was then.</summary>
    private static (double Late, double Off) Lateness(List<Hanging> film)
    {
        var best = (Late: -1.0, Off: double.MaxValue);
        for (var late = 0; late <= 150; late++)
        {
            var (sum, at) = (0.0, 0);
            var asked = film.Where(p => p.Frame is >= 3 and <= Last - 1).ToList();
            foreach (var picture in asked)
            {
                var then = picture.Frame - (late / 100f);
                while (film[at + 1].Frame < then)
                {
                    at++;
                }

                var t = (then - film[at].Frame) / (film[at + 1].Frame - film[at].Frame);
                sum += Vector3.DistanceSquared(Vector3.Lerp(film[at].AtOnce, film[at + 1].AtOnce, t), picture.Shown);
            }

            best = sum / asked.Count < best.Off ? (late / 100.0, sum / asked.Count) : best;
        }

        return (best.Late, Math.Sqrt(best.Off));
    }

    /// <summary>One frame with 30 pictures a second, half a frame with 60, and none that could be seen without a limit.</summary>
    [Fact]
    public void Swing_IsAsLateAsMmds()
    {
        var films = MotionLog.Read(RestRecordings.Get(RestRecipes.Rate60).PathOf(@"run\motion.bin")).Runs().Where(r => r.Count > 1).ToList();
        Assert.Equal(4, films.Count);
        foreach (var (rate, step, recorded, expected) in new[] { (30f, 1, films[0], 1), (60f, 0.5, films[1], 0.5), (60f, 0.5, films[3], 0.5), (0f, 0.06, films[2], 0) })
        {
            var (mmd, ours) = (Lateness(Of(recorded)), Lateness(Play(rate, step)));
            TestContext.Current.TestOutputHelper!.WriteLine($"{rate}: MMD {mmd}, ours {ours}");
            Assert.Equal(expected, mmd.Late, 0.05);
            Assert.Equal(expected, ours.Late, 0.05);
            Assert.Equal(mmd.Late, ours.Late, 0.05);
        }
    }

    /// <summary>What is seen in the window with 60 pictures a second is what a film with 60 has, and what its pictures without a delay of their own lie apart is nothing beside the delay of half a frame.</summary>
    [Fact]
    public void Window60_SwingsAsTheFilm60()
    {
        var (window, late, film) = (Play(60, 0.5), Play(30, 0.5), Film(60));
        var (off, before) = (Most(window, film), Most(late, film));
        TestContext.Current.TestOutputHelper!.WriteLine($"apart {off}, with a delay of 1/30 second {before}");
        Assert.True(before > 0.3f, $"{before}");
        Assert.True(off < 0.05f && off < 0.15f * before, $"{off}");
        Assert.Equal(film.Count, window.Count);

        static float Most(List<Hanging> a, List<Hanging> b) => a.Zip(b, (p, q) => Vector3.Distance(p.Shown, q.Shown)).Max();
    }

    /// <summary>The bodies do not hang on how many pictures are wanted, nor what is shown of their own bones.</summary>
    [Fact]
    public void Bodies_AreTheSameWithEachRate()
    {
        var expected = Play(30, 0.5).Select(p => p.AtOnce).ToArray();
        Assert.Equal(expected, Play(60, 0.5).Select(p => p.AtOnce));
        Assert.Equal(expected, Play(0, 0.5).Select(p => p.AtOnce));
        Assert.NotEqual(Play(30, 0.5).Select(p => p.Shown), Play(60, 0.5).Select(p => p.Shown));
    }

    /// <summary>Where a film stops the picture stays; and a file of a picture is as before, with the delay of 1/30 second, whatever the window shows.</summary>
    [Fact]
    public void Picture_IsAsBefore()
    {
        var (window, usual) = (Window(60), new ProjectPlayer(Open(60), clock: () => 0));
        for (var i = 0; i <= 30; i++)
        {
            window.Evaluate(i, true);
            usual.Evaluate(i, true);
        }

        var stopped = Pose(window, window.Evaluate(30, false));
        Assert.Equal(stopped, Pose(window, window.Evaluate(30, false)));
        var expected = Pose(usual, usual.Evaluate(30, false));
        Assert.NotEqual(expected, stopped);
        window.FollowsFrameRate = false;
        Assert.Equal(expected, Pose(window, window.Evaluate(30, false)));
        window.FollowsFrameRate = true;
        Assert.Equal(stopped, Pose(window, window.Evaluate(30, false)));

        static Matrix4x4[] Pose(ProjectPlayer player, FrameState state) => [.. state.Objects.SelectMany(o => o.Pose.Worlds.ToArray())];
    }

    /// <summary>The file of a picture was given up while physics had to be made anew: the window has its own delay again, as before it.</summary>
    [Fact]
    public void GivenUpPicture_LeavesTheDelayOfTheWindow()
    {
        var (window, other) = (Window(60), Window(60));
        for (var i = 0; i <= 30; i++)
        {
            window.Evaluate(i, true);
            other.Evaluate(i, true);
        }

        var before = window.Last!;
        window.FollowsFrameRate = false;
        window.Use(before.Project.With(before.Project.Document with { Settings = before.Project.Document.Settings with { HasPhysicsFloor = !before.Project.Document.Settings.HasPhysicsFloor } }));
        window.Cancel = new CancellationToken(true);
        Assert.ThrowsAny<OperationCanceledException>(() => window.Evaluate(30, true));
        window.FollowsFrameRate = true;
        window.Cancel = default;
        window.GoBack(before, before.Project);
        Assert.Equal(
            other.Evaluate(31, true).Objects.SelectMany(o => o.Pose.Worlds.ToArray()), window.Evaluate(31, true).Objects.SelectMany(o => o.Pose.Worlds.ToArray()));
    }

    /// <summary>A picture that was given up is as if it had never been asked for, also with half a delay.</summary>
    [Fact]
    public void GivenUp_GoesOnTheSame()
    {
        var (first, second) = (Window(60), Window(60));
        for (var i = 0; i <= 60; i++)
        {
            first.Evaluate(i / 2.0, true);
            second.Evaluate(i / 2.0, true);
        }

        using var stop = new CancellationTokenSource();
        second.Cancel = stop.Token;
        var steps = 0;
        second.Stepping = () =>
        {
            if (++steps == 3)
            {
                stop.Cancel();
            }
        };
        var before = second.Last!;
        Assert.ThrowsAny<OperationCanceledException>(() => second.Evaluate(45, true));
        (second.Cancel, second.Stepping) = (default, null);
        second.GoBack(before, before.Project);
        for (var i = 60; i <= 90; i++)
        {
            var (a, b) = (first.Evaluate(i / 2.0, true), second.Evaluate(i / 2.0, true));
            Assert.Equal(a.Objects.SelectMany(o => o.Pose.Worlds.ToArray()), b.Objects.SelectMany(o => o.Pose.Worlds.ToArray()));
        }
    }
}
