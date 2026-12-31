using System.Numerics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What a frame leaves behind for the garbage collector, whose pauses are seen as a stutter.</summary>
[Collection(GpuCollection.Name)]
public sealed class FrameMemoryTests(GpuFixture gpu)
{
    private const int FramesBefore = 300;
    private const int Frames = 100;
    private const int MostBytes = 1024;

    /// <summary>MMD's own look and ray-mmd, with bones, morphs, camera and time that change in each frame.</summary>
    [Theory]
    [InlineData("scene1")]
    [InlineData("check_stage_ss0")]
    [InlineData("scene2")]
    [InlineData("scene3")]
    public void Frame_AllocatesNothing(string scene)
    {
        var state = RaySceneChecks.Load(scene);
        using var renderer = new FrameRenderer(gpu.Gpu) { KeepsLog = false };
        for (var frame = 0; frame < FramesBefore; frame++)
        {
            Draw(frame);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < Frames; frame++)
        {
            Draw(FramesBefore + frame);
        }

        var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / Frames;
        TestContext.Current.TestOutputHelper!.WriteLine($"{bytes} bytes per frame");
        Assert.InRange(bytes, 0, MostBytes);
        gpu.Gpu.Flush();
        gpu.CheckDebugLayer();

        void Draw(int frame)
        {
            foreach (var item in state.Objects)
            {
                var model = item.Pose;
                if (model.Rotations.Length > 0)
                {
                    model.Rotations[model.Rotations.Length / 2] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, frame * 0.01f);
                }

                foreach (ref var weight in model.Morphs)
                {
                    weight = MathF.Abs(MathF.Sin(frame * 0.1f)) * 0.1f;
                }

                model.SolveBeforePhysics();
                model.SolveAfterPhysics();
            }

            // As the viewer does it: the state of the frame itself is new.
            renderer.Render(state.With(state.Camera, state.Width, state.Height, frame / 30f, 1 / 30f));
        }
    }
}
