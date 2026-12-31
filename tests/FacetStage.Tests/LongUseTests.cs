using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Motions;
using FacetStage.Render;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// As much as somebody does in an hour, without his pauses, in the real window: play, edit, undo, save, again and again, and now and then a model comes and goes or the project is opened again. What the
/// program holds must not grow with it. The history is let go in between, as that is to grow: it has a limit of its own.
/// </summary>
/// <remarks>For a longer run set FACETSTAGE_LONG_USE_MINUTES, for example to 60. Then every minute gives a line.</remarks>
[Collection(GpuCollection.Name)]
public sealed partial class LongUseTests(GpuFixture gpu) : IDisposable
{
    public const string Variable = "FACETSTAGE_LONG_USE_MINUTES";

    /// <summary>Rounds until everything has been used and has the size that it keeps.</summary>
    private const int WarmUp = 40;

    /// <summary>A round has 14 commands; an hour with one every three seconds has 1200.</summary>
    private const int Rounds = 90;

    /// <summary>Rounds from one opening of the project to the next, so that also what each leaves only a little of is far above the noise in the end.</summary>
    private const int Opening = 3;

    /// <summary>GpuTimeline.MaxInFlight and two that are being recorded.</summary>
    private const int MostLists = 10;

    /// <summary>Of so many looks the smallest number counts, as what is just being done holds something too.</summary>
    private const int Looks = 5;

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private readonly record struct Held(double Private, double Native, double Managed, double Video, double Shared, int Handles, int Threads, int Drawn, int Windows)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"private {Private:F1} MB, native {Native:F1} MB, managed {Managed:F2} MB, GPU {Video:F1} MB, shared {Shared:F1} MB, {Handles} handles, {Threads} threads, {Drawn} GDI, {Windows} USER");

        public static Held Least(Held a, Held b) => new(Math.Min(a.Private, b.Private), Math.Min(a.Native, b.Native), Math.Min(a.Managed, b.Managed), Math.Min(a.Video, b.Video), Math.Min(a.Shared, b.Shared), Math.Min(a.Handles, b.Handles),
            Math.Min(a.Threads, b.Threads), Math.Min(a.Drawn, b.Drawn), Math.Min(a.Windows, b.Windows));
    }

    [Fact]
    public void AnHourOfUse_HoldsNoMore()
    {
        var minutes = double.TryParse(Environment.GetEnvironmentVariable(Variable), CultureInfo.InvariantCulture, out var asked) ? asked : 0;
        var output = TestContext.Current.TestOutputHelper!;
        var project = ProjectPlayTests.Write(_folder, "a");
        var second = _folder.Write("b.pmx", RigModel.Write());
        var sound = _folder.Write("t.wav", ProjectPlayTests.Silence(20));
        using var process = Process.GetCurrentProcess();
        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, @"設定\settings.json"));
        window.Open(project);
        window.Do(form => form.Editor.WorkOn(0));
        var (clock, round, told) = (Stopwatch.StartNew(), 0, 0.0);
        void Go(int until, double untilMinutes)
        {
            for (; round < until || clock.Elapsed.TotalMinutes < untilMinutes; round++)
            {
                Round(window, project, second, sound, round);
                if (minutes > 0 && clock.Elapsed.TotalMinutes >= told)
                {
                    output.WriteLine($"{clock.Elapsed.TotalMinutes:F0} min, round {round}: {Look(window, process)}");
                    told++;
                }
            }
        }

        Go(WarmUp, minutes / 10);
        var before = Smallest();
        Go(WarmUp + Rounds, minutes);
        var after = Smallest();
        output.WriteLine($"{round} rounds in {clock.Elapsed.TotalSeconds:F0} s: {before}{Environment.NewLine}-> {after}{Environment.NewLine}The sound was opened {window.Sound.Opens} times, closed {window.Sound.Closes}");
        Assert.Null(window.Session.Failure);

        // Without a fault the graphics memory is the same to a tenth of a megabyte. The small model that comes every fifth round makes 1.5 when it stays, a scene that stays several hundred.
        // The project was opened 30 times in between: one thread, one handle or 20 KB left by each is too much.
        Assert.InRange(after.Native, 0, before.Native + 10);

        // What is uploaded for the pictures lies here, in pages of 4 MB, and in none of the other numbers. Without a fault it is the same to a tenth of a megabyte; one page more may be needed in a
        // busier moment, two are a leak.
        Assert.InRange(after.Shared, 0, before.Shared + 6);

        // Only a coarse net, for what is in none of the numbers above. Of the whole the driver keeps more or less for later: healthy runs lie anywhere from 309 to 552 MB, and one has grown by 113 in
        // itself. So even from the one end to the other, 243, has to pass.
        Assert.InRange(after.Private, 0, before.Private + 300);
        Assert.InRange(after.Managed, 0, before.Managed + 0.5);
        Assert.InRange(after.Video, 0, before.Video + 1);
        Assert.InRange(after.Handles, 0, before.Handles + 15);
        Assert.InRange(after.Threads, 0, before.Threads + 3);
        Assert.InRange(after.Drawn, 0, before.Drawn + 5);
        Assert.InRange(after.Windows, 0, before.Windows + 5);

        // Each project that was played has opened the device and has to let it go; only the last one may still have it. The device itself is not that of the PC, so what WaveDevice holds is not seen here.
        Assert.InRange(window.Sound.Opens - window.Sound.Closes, 0, 1);
        Assert.InRange(window.Sound.Opens, Rounds / Opening, int.MaxValue);
        gpu.CheckDebugLayer();

        Held Smallest()
        {
            var least = Look(window, process);
            for (var i = 1; i < Looks; i++)
            {
                Round(window, project, second, sound, 1);
                least = Held.Least(least, Look(window, process));
            }

            return least;
        }
    }

    private static void Round(PlayerWindow window, string project, string second, string sound, int round)
    {
        var moved = 1 + (round % 50);
        window.Run(Command.Play);
        window.WaitForPictures(6);
        window.Run(Command.Play);
        window.WaitUntil(form => form.Editor.CanEdit);
        window.Do(form =>
        {
            // A drag with the mouse, and what follows it.
            form.Editor.GoTo(moved);
            using (form.Editor.BeginGesture("引く"))
            {
                for (var i = 1; i <= 5; i++)
                {
                    form.Editor.Do("引く", document => PoseEdits.SetBone(document, 0, 0, new Vector3(i, moved, 0), Quaternion.Identity));
                }
            }

            form.Editor.Do("登録", document => KeyEdits.Register(document, [new TrackRef(TrackKind.Bone, 0, 0)], moved, EditProjects.Usual));
            Assert.Equal("登録", form.Editor.Edit!.UndoName);
        });
        window.WaitForPictures(2);
        window.Run(Command.Save);
        window.WaitUntil(form => !form.Editor.Edit!.IsChanged);
        window.Run(Command.Undo);
        window.Run(Command.Redo);
        window.WaitForPictures(1);
        if (round % 5 == 0)
        {
            window.Dialogs.File = second;
            window.Run(Command.LoadModel);
            window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Models.Length == 2);
            window.WaitForPictures(2);
            window.Run(Command.Undo);
            window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.Document.Models.Length == 1);
        }

        while (window.Get(form => form.Editor.Edit!.UndoName is not null))
        {
            window.Run(Command.Undo);
        }

        window.WaitForPictures(1);
        if (round % Opening == Opening - 1)
        {
            if (round % 2 == 0)
            {
                // Another sound lets go of the one that was played; every other time the opening has to.
                window.Dialogs.File = sound;
                window.Run(Command.LoadSound);
                window.WaitUntil(form => form.Editor.CanEdit && form.Editor.Edit!.UndoName is not null);
                window.WaitForPictures(1);
                window.Run(Command.Undo);
                window.WaitUntil(form => form.Editor.CanEdit);
            }

            window.Open(project);
            window.Do(form => form.Editor.WorkOn(0));
        }
    }

    private Held Look(PlayerWindow window, Process process)
    {
        using (var isFilled = new ManualResetEventSlim())
        {
            window.AtNextPicture((own, _) =>
            {
                FillPools(own);
                isFilled.Set();
            });
            window.WaitUntil(_ => isFilled.IsSet);
        }

        for (var i = 0; i < 2; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        process.Refresh();
        const double megabyte = 1 << 20;
        return new Held(process.PrivateMemorySize64 / megabyte, AllocatedNative() / megabyte, GC.GetTotalMemory(true) / megabyte, gpu.Gpu.VideoMemory / megabyte, gpu.Gpu.SharedMemory / megabyte, process.HandleCount, process.Threads.Count,
            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
    }

    /// <summary>
    /// The heaps of descriptors and the pages for uploads are as many as the busiest moment needed, so on a busy PC another 0.8 or 4 MB can come at any time, up to one for each list that the GPU
    /// may have before it and those that are being recorded. Here all of them are there at each look, with nothing under way: so whatever did not come back is there once more, and is counted.
    /// </summary>
    private static void FillPools(Gpu gpu)
    {
        gpu.Flush();
        var uploads = (UploadMemory)typeof(Gpu).GetField("_uploads", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gpu)!;
        foreach (var page in Enumerable.Range(0, MostLists).Select(_ => uploads.Rent(1)).ToArray())
        {
            uploads.Return(page);
        }

        foreach (var name in new[] { "_textureHeaps", "_samplerHeaps" })
        {
            var pool = (TableHeapPool)typeof(Gpu).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(gpu)!;
            foreach (var heap in Enumerable.Range(0, MostLists).Select(_ => pool.Rent()).ToArray())
            {
                pool.Return(heap);
            }
        }
    }

    /// <summary>What Windows, the driver and the libraries hold in the heaps of the process, without what these only keep for later: that makes the private memory differ by 200 MB between two runs.</summary>
    private static long AllocatedNative()
    {
        var heaps = new nint[1024];
        var count = GetProcessHeaps(heaps.Length, heaps);
        Assert.InRange(count, 1, heaps.Length);
        long sum = 0;
        foreach (var heap in heaps.AsSpan(0, count))
        {
            var summary = new HeapNumbers { Size = Marshal.SizeOf<HeapNumbers>() };
            Assert.True(HeapSummary(heap, 0, ref summary));
            sum += summary.Allocated;
        }

        return sum;
    }

    /// <summary>HEAP_SUMMARY of Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct HeapNumbers
    {
        public int Size;
        public nint Allocated, Committed, Reserved, MostReserved;
    }

    [LibraryImport("kernel32.dll")]
    private static partial int GetProcessHeaps(int count, [Out] nint[] heaps);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HeapSummary(nint heap, int flags, ref HeapNumbers summary);

    [LibraryImport("user32.dll")]
    private static partial int GetGuiResources(nint process, int kind);
}
