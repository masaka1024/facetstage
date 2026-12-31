using System.Numerics;
using System.Windows.Forms;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;
using Vortice.Direct3D12;

namespace FacetStage.Tests;

/// <summary>The window of "show". What it shows is read from the buffer that goes to the screen.</summary>
[Collection(GpuCollection.Name)]
public sealed class ViewerTests(GpuFixture gpu)
{
    private const int RightDown = 0x204, RightUp = 0x205, MiddleDown = 0x207, MiddleUp = 0x208, Move = 0x200, Wheel = 0x20A;

    /// <summary>The first picture is that of "render"; so is one after the window had all kinds of other sizes.</summary>
    [Theory]
    [InlineData("scene1")]
    [InlineData("scene1_aa")]
    [InlineData("scene2")]
    [InlineData("scene2_full")]
    [InlineData("scene3")]
    public void Picture_IsThatOfRender_AlsoAfterOtherSizes(string scene)
    {
        var state = RaySceneChecks.Load(scene);
        Image expected;
        using (var renderer = new FrameRenderer(gpu.Gpu))
        {
            expected = gpu.Gpu.ReadImage(RaySceneChecks.Draw(renderer, state));
        }

        // The clock stands still, because the clouds of scene 3 move.
        using var window = new ViewerWindow(gpu.Gpu, state, () => 0);
        CheckSame(expected, window.First);
        foreach (var (width, height) in new[] { (1600, 900), (640, 720), (1281, 1), (333, 77) })
        {
            window.Resize(width, height);
            var other = window.Next();
            Assert.Equal((width, height), (other.Width, other.Height));
        }

        window.Resize(1280, 720);
        window.Minimize();
        window.Restore();
        CheckSame(expected, window.Next());
        window.Close();
        gpu.CheckDebugLayer();
    }

    /// <summary>A target must follow the window: this one is half as wide, and the effect asks for the size of the screen.</summary>
    [Fact]
    public void Effects_SeeTheSizeOfTheWindow()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", FxScene.Vs + $$"""
            float2 Size : VIEWPORTPIXELSIZE;
            float4 ps() : COLOR0 { return float4(Size.x / 1000, Size.y / 1000, 0, 1); }
            technique T { pass P { {{FxScene.Pass("ps()")}} } }
            """);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        window.Resize(400, 200);
        Assert.Equal("102 51 0", Middle(window.Next()));
        window.Resize(800, 600);
        Assert.Equal("204 153 0", Middle(window.Next()));
        window.Close();
        gpu.CheckDebugLayer();
    }

    /// <summary>As with the window of "play", see <see cref="PlayerFormTests"/>.</summary>
    [Fact]
    public void ErrorInTheWindowOfATest_FailsTheTest()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", FxScene.Vs + $"float4 ps() : COLOR0 {{ return 1; }} technique T {{ pass P {{ {FxScene.Pass("ps()")} }} }}");
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        window.Do(form =>
        {
            // Where it would go instead of the test, and instead of the window of .NET.
            Application.ThreadException += (_, _) => { };
            form.BeginInvoke(() => throw new InvalidOperationException("Thrown by a test"));
        });
        Assert.Equal("Thrown by a test", Assert.Throws<InvalidOperationException>(window.Close).Message);
    }

    /// <summary>
    /// What an effect keeps is as after the four frames of "render" when the first picture is shown, and starts again in another
    /// size when it is as large as the window: nothing of the old one may be left. The effect counts the frames.
    /// </summary>
    [Fact]
    public void KeptContents_SettleFirst_AndStartAgainInAnotherSize()
    {
        using var scene = new FxScene(gpu);
        scene.Assign(scene.Add("a.pmx"), "main", "count.fx", $$"""
            {{FxScene.Vs}}
            texture2D Sum : RENDERCOLORTARGET < string Format = "R32F"; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return 1; }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r / 255, 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; CullMode = NONE; {{FxScene.Pass("add()")}} }
              pass Show { ZEnable = false; AlphaBlendEnable = false; CullMode = NONE; {{FxScene.Pass("show()")}} }
            }
            """);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        Assert.Equal($"{FrameRenderer.FramesUntilStill} 0 0", Middle(window.First));
        window.WaitUntil(form => form.Session.Shown > 40);
        window.Resize(300, 200);
        Assert.InRange(int.Parse(Middle(window.Next()).Split(' ')[0]), FrameRenderer.FramesUntilStill, 30);
        window.Close();
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Minimised_DrawsNothing()
    {
        using var scene = Simple();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        _ = window.First;
        var visible = window.Session.Shown;
        window.Minimize();

        // What was being drawn may still come, however long that takes.
        window.WaitUntil(form => form.Session.IsResting);
        var before = window.Session.Shown;
        Assert.True(before >= visible);
        Thread.Sleep(400);
        Assert.Equal(before, window.Session.Shown);
        window.Restore();
        window.Next();
        Assert.True(window.Session.Shown > before);
        window.Close();
        gpu.CheckDebugLayer();
    }

    /// <summary>On a slow PC the picture that was begun when the window went away takes long. It comes, and no other.</summary>
    [Fact]
    public void Minimised_OnlyThePictureThatWasBegunComes()
    {
        using var scene = Simple();
        var isSlow = false;
        using var begun = new ManualResetEventSlim();
        using var goesOn = new ManualResetEventSlim();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame(), () =>
        {
            if (Volatile.Read(ref isSlow))
            {
                begun.Set();
                goesOn.Wait(TimeSpan.FromSeconds(60));
            }

            return 0;
        });
        _ = window.First;
        Volatile.Write(ref isSlow, true);
        Assert.True(begun.Wait(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        var before = window.Session.Shown;
        window.Minimize();

        // Longer than the 300 ms after which it was thought to be over.
        Thread.Sleep(500);
        Assert.Equal((before, false), (window.Session.Shown, window.Session.IsResting));
        goesOn.Set();
        window.WaitUntil(form => form.Session.IsResting);
        Assert.Equal(before + 1, window.Session.Shown);
        Thread.Sleep(400);
        Assert.Equal(before + 1, window.Session.Shown);
        window.Close();
        gpu.CheckDebugLayer();
    }

    /// <summary>What an effect moves by ELAPSEDTIME must not jump by all the time in which nothing was drawn. This one adds it up.</summary>
    [Fact]
    public void ElapsedTime_LeavesOutWhatWasMinimised()
    {
        using var scene = new FxScene(gpu);
        scene.Assign(scene.Add("a.pmx"), "main", "sum.fx", $$"""
            {{FxScene.Vs}}
            float Elapsed : ELAPSEDTIME;
            texture2D Sum : RENDERCOLORTARGET < int Width = 1; int Height = 1; string Format = "R32F"; >;
            sampler S = sampler_state { texture = <Sum>; };
            float4 add() : COLOR0 { return float4(Elapsed, 0, 0, 1); }
            float4 show() : COLOR0 { return float4(tex2D(S, 0.5).r / 100, tex2D(S, 0.5).r > 0, 0, 1); }
            technique T < string Script = "RenderColorTarget0=Sum; Pass=Add; RenderColorTarget0=; Pass=Show;"; > {
              pass Add { ZEnable = false; AlphaBlendEnable = true; SrcBlend = ONE; DestBlend = ONE; CullMode = NONE; {{FxScene.Pass("add()")}} }
              pass Show { ZEnable = false; AlphaBlendEnable = false; CullMode = NONE; {{FxScene.Pass("show()")}} }
            }
            """);

        // A thousandth of a second for each frame, and a thousand seconds while nothing is drawn.
        var (frames, hidden) = (0, 0);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame(), () => (Interlocked.Increment(ref frames) / 1000f) + Volatile.Read(ref hidden));
        window.Next();
        window.Minimize();
        window.WaitUntil(form => form.Session.IsResting);
        Volatile.Write(ref hidden, 1000);
        window.Restore();
        var colors = Middle(window.Next()).Split(' ');
        Assert.InRange(int.Parse(colors[0]), 0, 10);
        Assert.Equal("255", colors[1]);
        window.Close();
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Mouse_MovesTheCamera_AndHomeBringsItBack()
    {
        using var scene = Simple();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        var first = window.First;
        var start = window.Session.View;

        // Nothing is held, or only the left button.
        window.SendToPicture((Move, 0, 10, 10), (Move, 0, 50, 50), (0x201, 1, 50, 50), (Move, 1, 90, 90), (0x202, 0, 90, 90));
        Assert.Equal(start, window.Session.View);

        window.SendToPicture((RightDown, 2, 10, 10), (Move, 2, 30, 15), (Move, 2, 40, 20), (RightUp, 0, 40, 20), (Move, 0, 99, 99));
        Assert.Equal(start.Rotated(20, 5).Rotated(10, 5), window.Session.View);
        Assert.False(window.HasFocus);

        var turned = window.Session.View;
        window.SendToPicture((MiddleDown, 16, 10, 10), (Move, 16, -20, 15), (MiddleUp, 0, -20, 15));
        Assert.Equal(turned.Moved(-30, 5, 720), window.Session.View);

        var moved = window.Session.View;
        window.SendToPicture((Wheel, 240 << 16, 0, 0));
        Assert.Equal(moved.Zoomed(2), window.Session.View);
        Assert.NotEqual(first.Rgba, window.Next().Rgba);

        // Somebody else took the mouse in the middle of a movement.
        var zoomed = window.Session.View;
        window.Do(form =>
        {
            window.SendToPicture((RightDown, 2, 10, 10));
            form.Picture.Capture = false;
            window.SendToPicture((Move, 2, 30, 15));
        });
        Assert.Equal(zoomed, window.Session.View);

        window.Do(form =>
        {
            var key = Message.Create(form.Picture.Handle, 0x100, (int)Keys.Home, 0);
            form.Picture.PreProcessMessage(ref key);
            typeof(Control).GetMethod("WndProc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(form.Picture, [key]);
        });
        Assert.Equal(start, window.Session.View);
        CheckSame(first, window.Next());
        window.Close();
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Close_WhileDraggingAndResizing_IsClean()
    {
        using var scene = Simple();
        for (var i = 0; i < 5; i++)
        {
            using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
            if (i > 0)
            {
                _ = window.First;
            }

            window.Do(form =>
            {
                form.Picture.Capture = true;
                for (var size = 0; size < 10 * i; size++)
                {
                    form.ClientSize = new System.Drawing.Size(300 + (size * 7), 400 + (size * 3));
                }

                form.Close();
            });
            window.WaitForEnd();
        }

        gpu.CheckDebugLayer();
    }

    /// <summary>The clock runs from the first picture on, and effects hear about it.</summary>
    [Fact]
    public void Time_IsReal()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", FxScene.Vs + $$"""
            float Time : TIME; float Elapsed : ELAPSEDTIME;
            float4 ps() : COLOR0 { return float4(Time / 100, Elapsed > 0 && Elapsed < 60 ? 1 : 0, 0, 1); }
            technique T { pass P { {{FxScene.Pass("ps()")}} } }
            """);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        Assert.Equal("0 0 0", Middle(window.First));

        // Only then it runs, and on a busy PC the first picture can wait long for that.
        window.WaitUntil(form => form.Session.Shown > 0);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Thread.Sleep(1500);
        var later = Middle(window.Next()).Split(' ');

        // 2.55 steps for a second.
        Assert.InRange(int.Parse(later[0]), 3, (int)(watch.Elapsed.TotalSeconds * 2.55) + 4);
        Assert.Equal("255", later[1]);
        window.Close();
        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Warnings_AreListed_AndNoneIsSaidInWords()
    {
        using var scene = Simple();
        using (var window = new ViewerWindow(gpu.Gpu, scene.Frame()))
        {
            window.WaitUntil(form => form.Lines.Any());
            Assert.Equal(["警告はありません。"], window.Get(form => form.Lines.ToArray()));
            window.Close();
        }

        scene.Assign(scene.Objects[0], "main", "壊れた.fx", "nonsense");
        var state = scene.Frame();
        state.Warnings.Add("場面の注意");
        using (var window = new ViewerWindow(gpu.Gpu, state))
        {
            window.WaitUntil(form => form.Lines.Any());
            var lines = window.Get(form => form.Lines.ToArray());
            Assert.Equal(2, lines.Length);
            Assert.Equal("警告: 場面の注意", lines[0]);
            Assert.Contains("壊れた.fx", lines[1]);
            window.Close();
        }

        gpu.CheckDebugLayer();
    }

    [Fact]
    public void Sizes_DoNotAddUpInMemory()
    {
        var state = RaySceneChecks.Load("scene2");
        using var window = new ViewerWindow(gpu.Gpu, state, () => 0);
        ChangeSizes();
        var before = gpu.Gpu.VideoMemory;
        for (var i = 0; i < 5; i++)
        {
            ChangeSizes();
        }

        // One set of the targets of ray-mmd is more than 100 MB.
        Assert.InRange(gpu.Gpu.VideoMemory - before, long.MinValue, 16 << 20);
        window.Close();
        gpu.CheckDebugLayer();

        void ChangeSizes()
        {
            window.Resize(800, 450);
            window.Next();
            window.Resize(1280, 720);
            window.Next();
        }
    }

    /// <summary>Everything is made anew and the scene goes on, also with what the effect keeps, which settles first.</summary>
    [Fact]
    public void DeviceLost_Recovers()
    {
        using var scene = Simple();
        using var lossy = new LossyWindow(gpu, scene.Frame());
        var first = lossy.Window.First;
        var before = lossy.Window.Session.Gpu;
        lossy.Losses = 1;
        lossy.Window.WaitUntil(form => form.Session.Gpu != before);
        CheckSame(first, lossy.Window.Next());
        lossy.Window.Resize(400, 300);
        Assert.Equal((400, 300), (lossy.Window.Next().Width, lossy.Window.Next().Height));
        Assert.Equal("", lossy.Window.Get(form => form.Message));
        Assert.Null(lossy.Window.Session.Failure);
        var after = lossy.Window.Session.Gpu;
        lossy.Window.Close();
        Assert.Empty(after.DebugErrors);

        // It was disposed when the other one took its place; what was left of it then is in the list.
        Assert.Empty(before.DebugErrors);
    }

    /// <summary>Not for ever: when each new device is lost as well, the user is told.</summary>
    [Fact]
    public void DeviceLostAgainAndAgain_IsSaidInTheWindow()
    {
        using var scene = Simple();
        using var lossy = new LossyWindow(gpu, scene.Frame());
        _ = lossy.Window.First;
        lossy.Losses = int.MaxValue;
        lossy.Window.WaitUntil(form => form.Message.Length > 0);
        Assert.Contains("GPUが使えなくなりました", lossy.Window.Get(form => form.Message));
        Assert.Equal(GpuProblem.DeviceLost, Assert.IsType<GpuException>(lossy.Window.Session.Failure).Problem);
        lossy.Window.Close();
    }

    /// <summary>A window that draws with Windows' software renderer, whose device can be taken away.</summary>
    private sealed class LossyWindow : IDisposable
    {
        private readonly Gpu _warp;
        private int _losses;

        public LossyWindow(GpuFixture fixture, FrameState scene)
        {
            Assert.SkipUnless(fixture.Gpu.DebugActive, "デバッグレイヤーがないため、確認できません。");
            _warp = Gpu.Create(debug: true, warp: true);

            // On the drawing thread between two frames: the software renderer crashes when its device goes while it draws.
            Window = new ViewerWindow(_warp, scene, () =>
            {
                if (Volatile.Read(ref _losses) > 0)
                {
                    Interlocked.Decrement(ref _losses);
                    var gpu = Window!.Session.Gpu;
                    gpu.Flush();
                    using var device = gpu.Device.QueryInterface<ID3D12Device5>();
                    device.RemoveDevice();
                }

                return 0;
            });
        }

        public ViewerWindow Window { get; }

        /// <summary>How often the device goes from now on, once for each frame.</summary>
        public int Losses
        {
            set => Volatile.Write(ref _losses, value);
        }

        public void Dispose()
        {
            Window.Dispose();
            _warp.Dispose();
        }
    }

    /// <summary>Nothing is drawn in a minimised window, so nothing can be measured; waiting until somebody restores it could take for ever.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Measurement_OfAMinimisedWindow_Ends(bool isMinimisedAtOnce)
    {
        using var scene = Simple();
        using var measure = new FrameMeasure(gpu.Gpu, 60, warmUp: 0);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame(), measure: measure);
        if (!isMinimisedAtOnce)
        {
            _ = window.First;
        }

        window.Minimize();
        window.WaitForEnd(TimeSpan.FromSeconds(30));
        Assert.Contains("最小化", window.Session.Failure?.Message);
        Assert.Null(measure.Result);
        gpu.CheckDebugLayer();
    }

    /// <summary>Without a measurement it waits, but not when it is closed.</summary>
    [Fact]
    public void MinimisedWindow_ClosesAtOnce()
    {
        using var scene = Simple();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        _ = window.First;
        window.Minimize();
        window.WaitUntil(form => form.Session.IsResting);
        Assert.Null(window.Session.Failure);
        window.Do(form => form.Close());
        window.WaitForEnd(TimeSpan.FromSeconds(10));
        gpu.CheckDebugLayer();
    }

    /// <summary>As <see cref="PlayerFormTests.TestWindow_MinimisedFromOutside_OpensAgain"/>.</summary>
    [Fact]
    public void TestWindow_MinimisedFromOutside_OpensAgain()
    {
        using var scene = Simple();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        _ = window.First;
        Assert.True(WindowReport.Minimise(Environment.ProcessId));
        Assert.True(SpinWait.SpinUntil(() => window.Get(form => form.WindowState) == FormWindowState.Normal, TimeSpan.FromSeconds(10)), "It stays minimised.");
        _ = window.Next();
        Assert.False(window.HasFocus);
        window.Minimize();
        Thread.Sleep(300);
        Assert.Equal(FormWindowState.Minimized, window.Get(form => form.WindowState));
    }

    /// <summary>The window of the tests must not take an error for a window that is closed already.</summary>
    [Fact]
    public void ErrorWhileClosing_IsNotLost()
    {
        using var scene = Simple();
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        var isBroken = true;
        window.Do(form => form.FormClosing += (_, _) =>
        {
            if (isBroken)
            {
                isBroken = false;
                throw new InvalidOperationException("Thrown while closing");
            }
        });
        Assert.Equal("Thrown while closing", Assert.Throws<InvalidOperationException>(window.Close).Message);
    }

    /// <summary>In the window effects are read again when they are saved.</summary>
    [Fact]
    public void EffectSavedWhileShown_IsUsed()
    {
        using var scene = new FxScene(gpu);
        scene.Add("a.pmx", FxScene.Solid("1, 0, 0, 1"));
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame());
        Assert.Equal("255 0 0", Middle(window.First));
        scene.Files.Write("0.fx", FxScene.Solid("0, 1, 0, 1"));
        Assert.True(SpinWait.SpinUntil(() => Middle(window.Next()) == "0 255 0", TimeSpan.FromSeconds(30)));
        window.Close();
        gpu.CheckDebugLayer();
    }

    /// <summary>A measurement ends by itself and has numbers for everything.</summary>
    [Fact]
    public void Measurement_ClosesTheWindow()
    {
        using var scene = Simple();
        using var measure = new FrameMeasure(gpu.Gpu, 1.5, warmUp: 0.2);
        using var window = new ViewerWindow(gpu.Gpu, scene.Frame(), measure: measure);
        window.WaitForEnd();
        var result = measure.Result!;
        Assert.True(result.Frames > 10);
        Assert.InRange(result.Seconds, 1.5, 10);
        Assert.Equal(result.Frames / result.Seconds, result.FramesPerSecond, 3);
        Assert.All(new[] { result.Frame, result.Cpu, result.Gpu }, spread => Assert.True(spread.Median > 0 && spread.Worst >= spread.P99 && spread.P99 >= spread.Median));
        Assert.True(result.Memory.Length >= 2);
        Assert.All(result.Memory, sample => Assert.True(sample.PrivateBytes > 0 && sample.ManagedHeap > 0 && sample.VideoMemory > 0));
        gpu.CheckDebugLayer();
    }

    /// <summary>
    /// Whoever disposes the measurement releases the GPU next, so a sample that is being taken has to be finished first. Here one
    /// takes as long as the test wants.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Measurement_WaitsForTheSampleOfTheMemory(bool endsByItself)
    {
        var token = TestContext.Current.CancellationToken;
        using var isSampling = new ManualResetEventSlim();
        using var mayGoOn = new ManualResetEventSlim();
        using var measure = new FrameMeasure(gpu.Gpu, endsByItself ? 0 : 60, warmUp: 0)
        {
            VideoMemory = () =>
            {
                isSampling.Set();
                mayGoOn.Wait(token);
                return 1;
            },
        };
        try
        {
            Assert.True(measure.AddFrame(TimeSpan.Zero));
            Assert.True(isSampling.Wait(TimeSpan.FromSeconds(30), token));
            var end = Task.Run(() =>
            {
                if (endsByItself)
                {
                    measure.AddFrame(TimeSpan.Zero);
                }
                else
                {
                    measure.Dispose();
                }
            }, token);
            Assert.NotSame(end, await Task.WhenAny(end, Task.Delay(300, token)));
            mayGoOn.Set();
            await end.WaitAsync(TimeSpan.FromSeconds(30), token);
            Assert.Equal(endsByItself ? 1 : null, measure.Result?.Memory.Length);
        }
        finally
        {
            mayGoOn.Set();
        }
    }

    /// <summary>In the middle of the scene, from as far as possible, and in windows that are hardly there: no number in any target gets lost.</summary>
    [Theory]
    [InlineData(0, 320, 180)]
    [InlineData(-50_000, 320, 180)]
    [InlineData(50_000, 320, 180)]
    [InlineData(45, 320, 1)]
    [InlineData(45, 1, 180)]
    [InlineData(45, 1, 1)]
    public void ExtremeViews_GiveNumbers(float distance, int width, int height)
    {
        var state = RaySceneChecks.Load("scene2");
        var camera = (ViewPoint.Of(state.Camera) with { Distance = distance }).ToCamera(width, height);
        using var renderer = new FrameRenderer(gpu.Gpu);
        for (var frame = 0; frame < 2; frame++)
        {
            var dumps = new List<TargetDump>();
            renderer.Render(state.With(camera, width, height, 0, 0), dumps);
            Assert.All(dumps, dump => Assert.Equal(0, RecordedTargets.NotFinite(dump.Target.Format, dump.Pixels)));
        }

        Assert.Empty(renderer.Warnings);
        gpu.CheckDebugLayer();
    }

    private FxScene Simple()
    {
        var scene = new FxScene(gpu) { Background = new Vector3(1, 0, 0) };
        scene.Add("a.pmx", right: 0.2f);
        return scene;
    }

    private static string Middle(Image image) => string.Join(' ', image.Rgba.Skip(((image.Height / 2 * image.Width) + (image.Width / 2)) * 4).Take(3));

    private static void CheckSame(Image expected, Image actual)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        Assert.Equal(0, expected.Rgba.Zip(actual.Rgba).Count(pair => pair.First != pair.Second));
    }
}
