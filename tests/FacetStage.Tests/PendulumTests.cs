using System.Numerics;
using PmmWriter = FacetStage.Motions.PmmWriter;
using FacetStage.Motions;
using FacetStage.Physics;
using static FacetStage.Motions.Shared;

namespace FacetStage.Tests;

/// <summary>
/// The pendulum of the recording "film", by our own physics: films that begin after different waits must show the same swing, or their comparison would say nothing; and what is to be
/// found out, another number of steps or another start, must be larger than that by far.
/// </summary>
public sealed class PendulumTests : IDisposable
{
    /// <summary>Of the recordings: 270 pixels for the height that a camera at 45 with MMD's angle of 30 degrees sees.</summary>
    private const float Pixel = 24.1f / OutputScenes.Height;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>Where the weight is beside its support, picture by picture from the frame at which the film begins, after a violent push and a wait.</summary>
    /// <param name="pushed">Whether it was moving before; otherwise it only stood.</param>
    /// <param name="wait">Frames between the push and the film. The keys stand for MMD, which goes on calculating while its dialog is open.</param>
    /// <param name="perFrame">Pictures for a frame.</param>
    private Vector3[] Swing(bool pushed, int wait, int perFrame = 1)
    {
        if (!File.Exists(Path.Combine(_folder.Path, "a.pmd")))
        {
            _folder.Write("a.pmd", SmallPmd.WritePendulum());
        }

        var start = 20 + wait;
        var model = Folders.Load(Path.Combine(_folder.Path, "a.pmd"));
        var before = pushed ? new[] { Move(0, 0, 0, 0), Move(5, 4, 0, 0), Move(12, -4, 0, 0), Move(20, 0, 0, 0) } : [Move(0, 0, 0, 0)];
        model.Bone(SmallPmd.Support, [.. before, .. OutputParts.Pushes.Select(p => Move(start + p.Frame, p.X, 0, 0))]);
        var file = _folder.Write("a.pmm", PmmWriter.Write(new Project { Models = { model }, Physics = PhysicsNumber.One }));
        var project = ProjectFiles.Open(file);
        var physics = new ProjectPhysics(project);
        physics.Jump(0);
        for (var frame = 1; frame <= start; frame++)
        {
            physics.Play(frame);
        }

        var scene = project.Models[0].Model;
        var (weight, support) = (scene.IndexOf("振り子先"), scene.IndexOf(SmallPmd.Support));
        var places = new List<Vector3>();
        for (var i = 0; i <= OutputScenes.Last * perFrame; i++)
        {
            physics.Play(start + ((float)i / perFrame));
            places.Add(scene.Worlds[weight].Translation - scene.Worlds[support].Translation);
        }

        return [.. places];
    }

    private static float Most(IEnumerable<Vector3> a, IEnumerable<Vector3> b) => a.Zip(b, Vector3.Distance).Max();

    [Fact]
    public void Swing_DoesNotHangOnTheWait()
    {
        var swing = Swing(pushed: false, 0);
        var amplitude = swing.Max(p => MathF.Abs(p.X - swing[0].X));
        var waits = new[] { 150, 300, 317, 600 }.Select(w => (Wait: w, Off: Most(swing, Swing(pushed: true, w)))).ToList();
        var stood = Most(swing, Swing(pushed: false, 300));

        // Otherwise the picture would not show it: one frame earlier or later, and at rest at the frame 20 instead of swinging.
        var shifted = Most(swing.Skip(1), swing);
        var atTwenty = Vector3.Distance(swing[20], swing[0]);
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"amplitude {amplitude}, stood {stood}, {string.Join(", ", waits.Select(w => $"after {w.Wait}: {w.Off}"))}, one frame {shifted}, at 20 {atTwenty}, a pixel is {Pixel}");

        Assert.True(amplitude > 2, $"{amplitude}");
        Assert.True(swing[0].X == 0 || MathF.Abs(swing[0].X) < 0.001f, $"{swing[0]}");
        // Below half a pixel, a hundredth of the swing. What is left does not shrink with a longer wait, so it is no swing from before.
        Assert.All(waits.Append((Wait: 0, Off: stood)), w => Assert.True(w.Off < Pixel / 2 && w.Off < 0.011f * amplitude, $"{w}"));
        Assert.True(shifted > 4 * Pixel, $"{shifted}");
        Assert.True(atTwenty > 10 * Pixel, $"{atTwenty}");
    }

    /// <summary>With 60 pictures in a second ours is the same at each whole frame. Were MMD's time to run at another speed, or its bodies to be put back, many pixels would lie between.</summary>
    [Fact]
    public void ThirtyAndSixty_AreToldApart()
    {
        var (thirty, sixty) = (Swing(pushed: true, 300), Swing(pushed: true, 317, perFrame: 2));
        var same = Most(thirty, sixty.Where((_, i) => i % 2 == 0));

        // The steps of a picture taken for each of the 60: everything happens twice as fast.
        var fast = Most(thirty.Take(31), thirty.Where((_, i) => i % 2 == 0));
        TestContext.Current.TestOutputHelper!.WriteLine($"the same {same}, twice as fast {fast}");
        Assert.True(same < Pixel / 2, $"{same}");
        Assert.True(fast > 40 * same && fast > 10 * Pixel, $"{fast}");
    }
}
