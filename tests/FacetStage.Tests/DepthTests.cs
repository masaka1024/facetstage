using BulletPhysics;
using FacetStage.Compare;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// How deep hair and clothes go into the body of their own model, compared with the recordings of MMD. The sway does not show it: with the right one,
/// a skirt was inside a leg for a whole film.
/// </summary>
public sealed class DepthTests
{
    /// <summary>What counts: less than this is where bodies rest and rub, in MMD too.</summary>
    private const float Deep = 0.5f;

    public static TheoryData<string> Films => ["sample1", "sample2", "sample3", "physics_1", "physics_2", "physics_3"];

    /// <summary>
    /// The bounds come from MMD alone. Its two runs of a film differ by up to 1.8 times in what they are deeper than 0.5, summed over all frames, and by up
    /// to 0.26 in the deepest place. So we may have twice that sum of the larger one, and 0.3 more than its deepest.
    /// <para>
    /// Within the bound is not the same as in MMD: the two runs of physics_3 are alike to the last bit, so our 1.5 times there, nearly all of it 後髪前列２ of
    /// 巡音ルカ in 上半身2, is a real difference.
    /// </para>
    /// </summary>
    [Theory]
    [MemberData(nameof(Films))]
    public void Bodies_GoNoDeeperThanInMmd(string name)
    {
        var project = ProjectFiles.Load(name);
        var recording = name.StartsWith("sample", StringComparison.Ordinal) ? name + "_physics" : name;
        var runs = new[] { "run", "run_2" }.Select(r => SwayTests.Recording(recording, r).LongestRun()).ToArray();
        var ours = Measure(project, new ProjectMotionLog(project, new ProjectPhysics(project)).Like(runs[0]).Frames);
        var inMmd = runs.Select(r => Measure(project, r)).ToArray();

        var text = $"{ours}\nMMD: {string.Join("\nMMD: ", inMmd)}";
        TestContext.Current.TestOutputHelper!.WriteLine(text);
        Assert.True(inMmd.All(m => m.Sum > 0));
        Assert.True(ours.Sum <= 2 * inMmd.Max(m => m.Sum), text);
        Assert.True(ours.Most <= inMmd.Max(m => m.Most) + 0.3f, text);
    }

    /// <summary>
    /// Where playing begins, no skirt stays in a leg. Single frames may be deep, as in MMD, but not all of ten. 亞北ネル's was pulled through hers
    /// at frame 0, and stayed there for the whole film. From 22 in sample3 the
    /// skirt of 咲音メイコ stays in when bodies without a bone begin at their place in the file.
    /// </summary>
    [Theory]
    [InlineData("sample2", 0)]
    [InlineData("sample3", 0)]
    [InlineData("sample3", 22)]
    public void Start_LeavesNoSkirtInALeg(string name, int start)
    {
        var physics = new ProjectPhysics(ProjectFiles.Load(name));
        physics.Jump(start);
        for (var frame = start + 1; frame <= start + 30; frame++)
        {
            physics.Play(frame);
        }

        var stuck = InLegs();
        for (var frame = start + 31; frame <= start + 40; frame++)
        {
            physics.Play(frame);
            stuck.IntersectWith(InLegs());
        }

        Assert.Empty(stuck);

        HashSet<string> InLegs()
        {
            var bodies = physics.Models[0]!.World.Bodies;
            var (first, pairs, deep) = (0, 0, new HashSet<string>());
            foreach (var model in physics.Project.Models)
            {
                var own = model.Model.Data.RigidBodies.Index().ToList();
                foreach (var (skirt, part) in own.Where(b => b.Item.Mode != 0 && b.Item.Name.Contains("ｽｶｰﾄ", StringComparison.Ordinal)))
                {
                    foreach (var (leg, limb) in own.Where(b => b.Item.Mode == 0 && b.Item.Name.Contains("もも", StringComparison.Ordinal)))
                    {
                        pairs++;
                        if (Depth(bodies[first + skirt], bodies[first + leg]) > Deep)
                        {
                            deep.Add($"{model.Source.Name}, {part.Name} in {limb.Name}");
                        }
                    }
                }

                first += own.Count;
            }

            Assert.True(pairs > 50, $"{pairs}");
            return deep;
        }
    }

    private sealed record Depths(double Sum, int Count, float Most, string Where)
    {
        public override string ToString() => $"sum {Sum:F2}, {Count} times, at most {Most:F2} ({Where})";
    }

    /// <summary>
    /// Over all frames and all pairs of one body that swings and one that follows a bone, of the same model, that can touch. Bodies without a bone are not
    /// measured, as a recording has only bones: so not 亞北ネル's side panels, but those that they are tied to.
    /// </summary>
    private static Depths Measure(Project project, IReadOnlyList<MotionFrame> frames)
    {
        var (sum, count, most, where) = (0.0, 0, 0f, "");
        for (var m = 0; m < project.Models.Length; m++)
        {
            var data = project.Models[m].Model.Data;
            var (pose, physics) = (new SceneModel(data), new ModelPhysics(data));
            var bodies = physics.World.Bodies;
            var pairs = (from a in Enumerable.Range(0, bodies.Count)
                         from b in Enumerable.Range(0, bodies.Count)
                         where data.RigidBodies[a] is { Mode: not 0, Bone: >= 0 } && data.RigidBodies[b] is { Mode: 0, Bone: >= 0 }
                             && PhysicsWorld.ShouldCollide(bodies[a], bodies[b])
                         select (a, b)).ToArray();
            for (var f = 0; f < frames.Count; f++)
            {
                pose.Reset();
                pose.SolveBeforePhysics();
                for (var bone = 0; bone < data.Bones.Length; bone++)
                {
                    pose.SetPhysicsWorld(bone, frames[f].Models[m].Bones[bone]);
                }

                physics.Reset(pose);    // puts each body to its bone
                foreach (var (a, b) in pairs)
                {
                    if (Depth(bodies[a], bodies[b]) is > Deep and var depth)
                    {
                        (sum, count) = (sum + depth - Deep, count + 1);
                        (most, where) = depth > most ? (depth, $"{data.Name}, {bodies[a].Name} in {bodies[b].Name} at {f}") : (most, where);
                    }
                }
            }
        }

        return new Depths(sum, count, most, where);
    }

    internal static float Depth(BulletPhysics.RigidBody a, BulletPhysics.RigidBody b)
    {
        var reach = a.Shape.BoundingRadius + b.Shape.BoundingRadius;
        if ((a.WorldTransform.Origin - b.WorldTransform.Origin).LengthSquared > reach * reach)
        {
            return 0;
        }

        var contacts = new List<ContactPoint>();
        lock (PhysicsSpace.Engine)
        {
            GjkEpa.Detect(a, b, contacts);
        }

        return contacts.Select(c => -c.Distance).DefaultIfEmpty().Max();
    }
}
