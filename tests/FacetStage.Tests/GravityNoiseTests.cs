using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FacetStage.Compare;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Scene;
using Project = FacetStage.Scene.Project;

namespace FacetStage.Tests;

/// <summary>重力のノイズ, against the recording "noise": two films of MMD for each of six projects, whose model has weights that hang still without noise, and one on a spring.</summary>
public sealed class GravityNoiseTests
{
    /// <summary>For the spring: how far each 1/30 second carries it on, so that three pictures tell the pull; from the recording, by least squares over all stretches in which the pull stays. And how far it gives for a pull of 9.8.</summary>
    private const double Keeps = 1.89349, Loses = 0.92611, Gives = 3.144;

    /// <summary>The spring ends here; further on it says nothing.</summary>
    private const double Longest = 11.9;

    private const float Usual = 9.8f;

    /// <summary>Which frames of the films, without the first ones, in which MMD's spring still comes to rest from before.</summary>
    private const int FirstFrame = 12;

    private static OutputRecording Recording => RestRecordings.Get(RestRecipes.Noise);

    private static Project Open(string level) =>
        ProjectFiles.Open(Recording.PathOf(RestParts.NoiseLevels.Index().Single(l => l.Item.Name == level).Index is > 0 and var i ? $"before_{i + 1}.pmm" : "before.pmm"));

    private static PmmGravityKey Key(int frame, int? noise, float strength = Usual, Vector3? direction = null) => new(frame, noise is not null, noise ?? 10, strength, direction ?? -Vector3.UnitY, false);

    private static Project With(Project project, params PmmGravityKey[] keys) => project.With(project.Document with { Gravity = [.. keys], GravityNow = new NowValues(project.Document with { Gravity = [.. keys] }).Gravity(0) });

    /// <summary>The pull of each frame as parts of the usual 98, as a spring tells it; null where that cannot be said.</summary>
    private static double?[] Pulls(IReadOnlyList<float> heights)
    {
        var stretch = heights.Select(h => 14.0 - h).ToArray();
        return [.. Enumerable.Range(0, stretch.Length - 2).Select(i => stretch[i..(i + 3)].Any(s => s > Longest) ? (double?)null : (stretch[i + 2] - (Keeps * stretch[i + 1]) + (Loses * stretch[i])) / (1 - Keeps + Loses) / Gives)];
    }

    /// <summary>The stretches of at least 25 frames in which the pull stays: from which frame on, and the pull.</summary>
    private static List<(int First, double Pull)> Stretches(IReadOnlyList<float> heights)
    {
        var (pulls, found, first) = (Pulls(heights), new List<(int, double)>(), FirstFrame);
        for (var i = first + 1; i <= pulls.Length; i++)
        {
            if (i < pulls.Length && pulls[i] is { } pull && pulls[i - 1] is { } before && Math.Abs(pull - before) < 0.03)
            {
                continue;
            }

            if (i - first >= 25)
            {
                found.Add((first, pulls[first..i].Select(p => p!.Value).Order().ElementAt((i - first) / 2)));
            }

            first = i;
        }

        return found;
    }

    private static float[] Spring(IReadOnlyList<MotionFrame> film)
    {
        var bone = film[0].Models[0].Model.Bones.IndexOf(RestParts.Spring);
        return [.. film.Select(f => f.Models[0].Bones[bone].M42)];
    }

    private static float[] OurSpring(Project project, int last)
    {
        var log = new ProjectMotionLog(project, new ProjectPhysics(project));
        return Spring([.. Enumerable.Range(0, last + 1).Select(i => log.Frame(i))]);
    }

    /// <summary>
    /// MMD's two films of one project swing as differently as those of two projects, so the way is not compared but what makes it: how strong the pull can be with each number, that also a noise of 0 takes nine tenths
    /// of it away, how far it leans, and how long it stays. Without noise the spring hangs as deep as MMD's.
    /// </summary>
    [Fact]
    public void Noise_SwaysAsMmd()
    {
        var films = MotionLog.Read(Recording.PathOf(@"run\motion.bin")).Runs().Where(r => r.Count > 1).ToList();
        Assert.Equal(12, films.Count);
        var output = TestContext.Current.TestOutputHelper!;
        var pauses = new List<int>();
        foreach (var (level, (name, noise, isUsed)) in RestParts.NoiseLevels.Index().Where(l => l.Item.Name != "keys"))
        {
            var recorded = films.Skip(2 * level).Take(2).Select(f => Stretches(Spring(f))).ToList();
            var ours = Stretches(OurSpring(Open(name), RestScenes.NoiseLast));
            output.WriteLine($"{name}: MMD {string.Join(" / ", recorded.Select(Text))}; ours {Text(ours)}");
            Assert.All(recorded.Append(ours), Assert.NotEmpty);
            if (!isUsed)
            {
                Assert.All(recorded.Append(ours).SelectMany(s => s), s => Assert.Equal(1, s.Pull, 0.01));
                continue;
            }

            // What our pull can be is wide enough for all that MMD's was, and not much wider: it lies within what the formula says, as MMD's does.
            var (least, most) = (0.1 * 0.9, (Usual + (10 * noise)) / 98 * 1.1);
            Assert.All(recorded.Append(ours).SelectMany(s => s), s => Assert.InRange(s.Pull, least - 0.005, most + 0.005));
            var possible = Enumerable.Range(0, 2000).Select(i => -GravityNoise.At(-Vector3.UnitY, Usual, noise, i * GravityNoise.StepsEach, 1).Y / 98.0).ToList();
            Assert.All(possible, p => Assert.InRange(p, least - 0.001, most + 0.001));
            Assert.All(recorded.SelectMany(s => s), s => Assert.InRange(s.Pull, possible.Min() - 0.005, possible.Max() + 0.005));
            Assert.InRange(possible.Max(), 0.9 * most, most + 0.001);
            if (noise is 10 or 50)
            {
                // These two never reach the end of the spring for long, so that each change is seen.
                // The first choice of a film was made before it began, while MMD stood, so it is only the rest of one.
                var first = recorded.Select(s => s[1].First).ToList();
                output.WriteLine($"  the first ones end at {string.Join(", ", first)}: left out");
                Assert.All(first, f => Assert.InRange(f, 0, (GravityNoise.StepsEach / 2) + 10));
                foreach (var pause in recorded.SelectMany(s => s.Skip(1).Zip(s.Skip(2), (a, b) => b.First - a.First)))
                {
                    // One that lasts two choices has one in it that the spring cannot tell, as it was at its end or the pull nearly the same. None may be of another length.
                    var isOne = pause < 2 * ((GravityNoise.StepsEach / 2) - 10);
                    output.WriteLine($"  {pause} frames{(isOne ? "" : ": left out, two choices or more")}");
                    if (isOne)
                    {
                        pauses.Add(pause);
                    }
                }
            }
        }

        Assert.True(pauses.Count >= 4);
        output.WriteLine($"MMD stays for {string.Join(", ", pauses)} frames");
        Assert.All(pauses, p => Assert.InRange(p, GravityNoise.StepsEach / 2 - 10, GravityNoise.StepsEach / 2 + 10));

        static string Text(List<(int First, double Pull)> stretches) => string.Join(", ", stretches.Select(s => $"{s.First}: {s.Pull:F3}"));
    }

    /// <summary>The slow weight hangs where the pull goes to once it has come to rest. MMD's leaned by 8 degrees at most.</summary>
    [Fact]
    public void Noise_LeansAsFarAsMmds()
    {
        var films = MotionLog.Read(Recording.PathOf(@"run\motion.bin")).Runs().Where(r => r.Count > 1).ToList();
        var most = Math.Atan(Math.Sqrt(2) * 0.1 / 0.9) * 180 / Math.PI;
        var leans = new List<double>();
        foreach (var level in new[] { 2, 3, 4 })
        {
            foreach (var film in films.Skip(2 * level).Take(2))
            {
                // The one that loses the most of its speed, at the end of a stretch.
                var bone = film[0].Models[0].Model.Bones.IndexOf(RestParts.Swings[2].Bone);
                foreach (var (first, last) in new[] { (100, 124), (260, 286), (425, 450) })
                {
                    var down = film.Skip(first).Take(last - first).Select(f => Vector3.TransformNormal(-Vector3.UnitY, f.Models[0].Bones[bone])).Aggregate((a, b) => a + b);
                    leans.Add(Math.Acos(-Vector3.Normalize(down).Y) * 180 / Math.PI);
                }
            }
        }

        var ours = Enumerable.Range(0, 2000).Select(i => Vector3.Normalize(GravityNoise.At(-Vector3.UnitY, Usual, 10, i * GravityNoise.StepsEach, 1))).Select(d => Math.Acos(-d.Y) * 180 / Math.PI).ToList();
        TestContext.Current.TestOutputHelper!.WriteLine($"MMD {string.Join(", ", leans.Select(l => $"{l:F1}"))}; ours up to {ours.Max():F1}, in the middle {ours.Order().ElementAt(1000):F1}");
        Assert.All(leans, l => Assert.InRange(l, 0, most));
        Assert.All(ours, l => Assert.InRange(l, 0, most));
        Assert.InRange(leans.Max(), 0.6 * ours.Max(), ours.Max());
    }

    /// <summary>The value hangs on the number of the step and on nothing else, stays for 5.5 seconds and is another one then.</summary>
    [Fact]
    public void Value_HangsOnTheStepOnly()
    {
        Vector3 At(long step, ulong seed = 5, int noise = 10) => GravityNoise.At(-Vector3.UnitY, Usual, noise, step, seed);
        var far = At(1_000_000_000_000);
        var steps = Enumerable.Range(0, 4 * GravityNoise.StepsEach).Select(i => At(i)).ToArray();
        Assert.Equal(steps.Reverse(), Enumerable.Range(1, steps.Length).Select(i => At(steps.Length - i)));
        Assert.Equal(4, steps.Distinct().Count());
        Assert.Equal(steps[0], steps[GravityNoise.StepsEach - 1]);
        Assert.NotEqual(steps[0], steps[GravityNoise.StepsEach]);
        Assert.Equal(far, At(1_000_000_000_000));
        Assert.NotEqual(At(0, 5), At(0, 6));

        // Without any number the pull is a tenth.
        Assert.InRange(At(0, noise: 0).Length(), 9.8f * 0.89f, 9.8f * 1.12f);
    }

    /// <summary>The same project sways the same, whoever opens it, and in each film; also when it begins in the middle. Another project sways another way.</summary>
    [Fact]
    public void Noise_Twice_IsTheSame()
    {
        var first = Hash(Open("50"));
        Assert.Equal(first, Hash(Open("50")));
        Assert.Equal(Hash(Open("50"), 60), Hash(Open("50"), 60));
        Assert.NotEqual(first, Hash(Open("10")));

        // An edit of the gravity does not take other numbers: where nothing changed it sways as before.
        var project = Open("50");
        Assert.Equal(Pull(project, 200), Pull(With(project, [.. project.Document.Gravity, Key(300, 50), Key(500, 0)]), 200));
        Assert.Equal(Pull(project, 400), PullAfterPlaying(project, 390, 400));
    }

    /// <summary>
    /// As MMD, the number goes evenly from key to key, but a pull that was chosen stays until the next choice; "not used" takes it away at once; and used again it waits, as only what was used counts.
    /// The films of MMD: chosen at 126 to 129 the number is about 53, at 360 all is as usual, and from 480 on too, until 573 to 584. Ours chooses at 0, 165 and 330, then has 135 frames left.
    /// </summary>
    [Fact]
    public void Noise_FollowsItsKeysAsMmds()
    {
        var project = Open("keys");
        var usual = new Vector3(0, -98, 0);
        var pulls = Enumerable.Range(0, 900).Select(i => Pull(project, i)).ToArray();
        Assert.InRange(pulls[0].Length(), 9.8f * 0.89f, 9.8f * 1.12f);
        var changes = Enumerable.Range(1, 899).Where(i => pulls[i] != pulls[i - 1]).ToArray();
        Assert.Equal([165, 330, 360, 615, 780], changes);
        Assert.All(pulls[360..615], p => Assert.Equal(usual, p));
        Assert.All(new[] { 0, 165, 330, 615, 780 }, i => Assert.NotEqual(usual, pulls[i]));

        // At 165 the number is 69: the same choice with another number at once gives another pull, and with that one the same.
        var even = With(project, Key(0, 0), Key(165, 69), Key(166, 0));
        Assert.Equal(pulls[165], Pull(even, 165));
        Assert.Equal(pulls[165], Pull(even, 300));
        Assert.NotEqual(pulls[165], Pull(With(project, Key(0, 0), Key(165, 0)), 165));

        // MMD's own films of these keys.
        var films = MotionLog.Read(Recording.PathOf(@"run\motion.bin")).Runs().Where(r => r.Count > 1).Skip(10).Take(2).Select(f => Stretches(Spring(f))).ToList();
        Assert.All(films, f =>
        {
            Assert.InRange(f[0].Pull, 0.085, 0.115);
            Assert.Contains(f, s => s.First is >= 358 and <= 365 && Math.Abs(s.Pull - 1) < 0.01);
            Assert.DoesNotContain(f, s => s.First is > 365 and < 560);
        });
    }

    /// <summary>The window and a film with 60 pictures a second have the same gravity at each frame, whether the window plays to there or begins there.</summary>
    [Theory]
    [InlineData("50")]
    [InlineData("keys")]
    public void Window_HasTheNoiseOfTheFilm(string level)
    {
        var (window, film) = (new ProjectPlayer(Open(level), clock: () => 0) { FollowsFrameRate = true }, new ProjectPlayer(Open(level), clock: () => 0) { PerSecond = 60 });
        var pulls = new HashSet<Vector3>();
        for (var i = 0; i <= 2 * RestScenes.NoiseLast; i++)
        {
            window.Evaluate(i / 2.0, true);
            film.Evaluate(i / 2.0, true);
            if (i % 2 == 0)
            {
                Assert.Equal(film.Physics.Gravity, window.Physics.Gravity);
                pulls.Add(film.Physics.Gravity);
            }
        }

        Assert.Equal(4, pulls.Count);
        Assert.Equal(film.Physics.Gravity, Pull(Open(level), RestScenes.NoiseLast));
    }

    /// <summary>A stage without bodies does not change how all others sway.</summary>
    [Fact]
    public void ModelWithoutBodies_ChangesNothing()
    {
        var project = Open("50");
        var stage = ProjectFiles.Open(RestRecordings.Get(RestRecipes.Bodies).PathOf("before_2.pmm")).Models[1];
        Assert.Empty(stage.Model.Data.RigidBodies);
        var more = project.For(ModelEdits.AddModel(project.Document, stage.File, stage.Model.Data), null);
        Assert.Equal(2, more.Models.Length);
        Assert.Equal(Pull(project, 0), Pull(more, 0));
    }

    /// <summary>What the panel says now counts for the picture that stands.</summary>
    [Fact]
    public void Noise_OfThePanel_IsShownAtOnce()
    {
        var project = Open("off");
        var usual = Pull(project, 0, PoseSource.Now);
        Assert.Equal(new Vector3(0, -98, 0), usual);
        var noisy = project.With(SceneEdits.SetGravity(project.Document, project.Document.GravityNow with { UsesNoise = true, Noise = 0 }));
        Assert.InRange(Pull(noisy, 0, PoseSource.Now).Length(), 9.8f * 0.89f, 9.8f * 1.12f);
        Assert.Equal(usual, Pull(noisy, 0));

        // Where the panel shows what the keys say, it is their pull.
        var keys = Open("50");
        Assert.Equal(Pull(keys, 0), Pull(keys, 0, PoseSource.Now));
    }

    [Fact]
    public void Noise_TellsNothing()
    {
        foreach (var (name, _, _) in RestParts.NoiseLevels)
        {
            var physics = new ProjectPhysics(Open(name));
            physics.Jump(0);
            physics.Use(With(physics.Project, Key(0, 30)));
            physics.Play(1);
            Assert.Empty(physics.Warnings);
        }
    }

    /// <summary>
    /// What was written down at the end of stage 4 (258844a), to the bit: on the screen as it is played by default, as films of 30 and 60, with pictures between the frames, and jumping while it stands.
    /// The numbers can be others on another PC or with another .NET; then those of 258844a have to be made there again.
    /// </summary>
    [Theory]
    [InlineData("physics_1", "screen", "EE1E1F88396D9C25")]
    [InlineData("physics_1", "film30", "A964A6D3D1F66B49")]
    [InlineData("physics_1", "film60", "7732D875998CB95B")]
    [InlineData("physics_1", "loose", "FECB0AEB01E98785")]
    [InlineData("physics_1", "standing", "62A961ECBA04966D")]
    [InlineData("physics_2", "screen", "1EA0B095D4CC2605")]
    [InlineData("physics_2", "film30", "2FD6C160275FD9AC")]
    [InlineData("physics_2", "film60", "F8E75CB28AD6DD91")]
    [InlineData("noise", "screen", "A4468DA659069058")]
    [InlineData("noise", "film60", "BFBA5F19AC5DCF16")]
    [InlineData("rate60", "screen", "0F4CC04D14677476")]
    [InlineData("rate60", "film30", "E435E1C502D328AD")]
    [InlineData("rate60", "film60", "98AE5387D02E0B2A")]
    [InlineData("rate60", "loose", "AC84757D2391441F")]
    [InlineData("rate60", "standing", "EF6200D52D2BF1F3")]
    [InlineData("sample2", "screen", "D27A617204757C4E")]
    [InlineData("sample2", "film30", "A43A10B01C29E5E9")]
    [InlineData("sample2", "film60", "83283A1D97A0C7B1")]
    public void NoNoise_IsAsStage4(string name, string kind, string expected)
    {
        // Played in the window with 30 pictures a second nothing changed either.
        foreach (var isWindow in kind is "screen" or "loose" or "standing" ? new[] { false, true } : [false])
        {
            var project = name is "noise" or "rate60" ? ProjectFiles.Open(RestRecordings.Get(name).PathOf("before.pmm")) : ProjectFiles.Load(name);
            if (isWindow)
            {
                project = project.With(project.Document with { Settings = project.Document.Settings with { FrameRate = 30 } });
            }

            int? perSecond = kind switch { "film30" => 30, "film60" => 60, _ => null };
            var player = new ProjectPlayer(project, clock: () => 0) { PerSecond = perSecond, FollowsFrameRate = isWindow };
            var (last, step) = (name == "physics_2" ? 470 : 150, kind switch { "film60" => 0.5, "loose" => 0.7, "standing" => 30, _ => 1 });
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var i = 0; i * step <= last; i++)
            {
                player.Evaluate(i * step, kind != "standing");
                foreach (var model in project.Models)
                {
                    hash.AppendData(MemoryMarshal.AsBytes(model.Model.Worlds));
                }
            }

            Assert.Equal(expected, Convert.ToHexString(hash.GetHashAndReset())[..16]);
        }
    }

    private static Vector3 Pull(Project project, int frame, PoseSource source = PoseSource.Motion)
    {
        var physics = new ProjectPhysics(project);
        physics.Jump(frame, source);
        return physics.Gravity;
    }

    private static Vector3 PullAfterPlaying(Project project, int from, int to)
    {
        var physics = new ProjectPhysics(project);
        physics.Jump(from);
        physics.Play(to);
        return physics.Gravity;
    }

    private static string Hash(Project project, int? perSecond = null)
    {
        var player = new ProjectPlayer(project, clock: () => 0) { PerSecond = perSecond };
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var step = 30.0 / (perSecond ?? 30);
        for (var i = 0; i * step <= 200; i++)
        {
            player.Evaluate(i * step, true);
            hash.AppendData(MemoryMarshal.AsBytes(project.Models[0].Model.Worlds));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
