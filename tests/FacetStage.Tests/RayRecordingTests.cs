using System.Runtime.InteropServices;
using FacetStage.Compare;
using FacetStage.Film;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Motions;
using FacetStage.Physics;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>
/// ray-mmd 1.5.2 with its lights, skies, materials and settings (ray.conf) against films that MMD has written: the folder 記録の作業\ray_段階5 beside the "check" of testdata.json, whose 手順.md says what is
/// in which scene. Skipped as long as it is not there.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class RayRecordingTests(GpuFixture gpu)
{
    /// <summary>The limits for ray-mmd, of 255.</summary>
    private const double MostMean = 3, MostBlock = 12;

    /// <summary>
    /// Its own place for converted effects, beside the program of the tests, and not that of the user. It stays there, as to convert all variants of ray-mmd takes long.
    /// </summary>
    private static readonly ShaderCache Shaders = new(Path.Combine(AppContext.BaseDirectory, "ray_shaders"));

    /// <summary>The program's own shaders are kept apart from the effects of a film.</summary>
    static RayRecordingTests() => ShaderCompiler.OwnCache = Shaders;

    /// <summary>
    /// From the beginning of the film on, as MMD wrote it, so that the lights with shadows (b_light_2) and what gets used to the light (b_conf_C, b_conf_D) are in it. The second list was recorded later:
    /// darker scenes for two that are mostly white, the lights with shadows that others outshine, and the first pictures of a film with an eye that adapts.
    /// </summary>
    /// <param name="list">The folder of the list that has the scene, in that of the recordings.</param>
    [Theory]
    [InlineData("", "a1_moved")]
    [InlineData("", "a2_still")]
    [InlineData("", "a3_nosky")]
    [InlineData("", "b_mat_1")]
    [InlineData("", "b_mat_2")]
    [InlineData("", "b_conf_A")]
    [InlineData("", "b_conf_B")]
    [InlineData("", "b_conf_C")]
    [InlineData("", "b_conf_D")]
    [InlineData("", "b_conf_E")]
    [InlineData("", "b_conf_F")]
    [InlineData("", "b_light_1")]
    [InlineData("", "b_light_2")]
    [InlineData("", "b_light_3")]
    [InlineData("", "b_light_4")]
    [InlineData("", "c1_skin")]
    [InlineData("", "c2_skin_aa")]
    [InlineData("", "c3_skin_small")]
    [InlineData("追加", "d_light_4_dark")]
    [InlineData("追加", "d_conf_B_dark")]
    [InlineData("追加", "d_conf_C_start", 0, 5, 30)]
    [InlineData("追加", "d_light_spot")]
    [InlineData("追加", "d_light_point_ies")]
    [InlineData("追加", "d_light_spot_ies")]
    public void Ray_Film_WithinLimits(string list, string name, params int[] frames)
    {
        var folder = Path.Combine(TestPaths.Require("check:"), "..", "記録の作業", "ray_段階5");
        var (plan, project, recorded) = (Path.Combine(folder, list, "記録.json"), Path.Combine(folder, list, "作品", name + ".pmm"), Path.Combine(folder, "記録", name, "run"));
        Assert.SkipUnless(File.Exists(plan) && File.Exists(project), $"ray-mmdの場面「{name}」（記録の作業\\ray_段階5）がありません。比べていません。");
        Assert.SkipUnless(File.Exists(Path.Combine(recorded, "done.txt")), $"MMDの記録「{name}」がまだありません（ray_段階5\\手順.md）。比べていません。");
        var recording = Assert.Single(WorkRecording.Read(File.ReadAllText(plan)), r => r.Name == name);
        var problem = RecordingCheck.Problem(recording, recorded);
        Assert.True(problem is null, $"{name}: {problem}");
        if (frames.Length > 0)
        {
            Assert.Equal(frames, recording.Images);
        }

        // By its whole name: "image_000000_2.png" beside the first one is MMD's window, in another size.
        var results = Draw(recording, project).Select(drawn => (drawn.Frame, Result: Compare(ImageLoader.Load(Path.Combine(recorded, $"image_{drawn.Frame:D6}.png")), drawn.Picture))).ToList();

        var text = string.Join('\n', results.Select(r => $"{name} {r.Frame}: {r.Result}"));
        TestContext.Current.TestOutputHelper!.WriteLine(text);
        gpu.CheckDebugLayer();
        Assert.True(results.TrueForAll(r => r.Result.MaskedMean <= MostMean && r.Result.WorstBlock <= MostBlock), text);
    }

    /// <summary>The mean is over what is not of the colour in the corner, there or here: a black sky would hide much.</summary>
    private static CompareResult Compare(Image expected, Image actual)
    {
        var corner = new Image(expected.Width, expected.Height, [.. Enumerable.Range(0, expected.Rgba.Length).Select(i => expected.Rgba[i % 4])]);
        return ImageCompare.Compare(expected, actual, [.. ImageCompare.MaskFromPair(expected, corner).Zip(ImageCompare.MaskFromPair(actual, corner), (first, second) => first || second)]);
    }

    /// <summary>The pictures that MMD's recorder has kept, from a film that goes on to the last of them and is written nowhere.</summary>
    private List<(int Frame, Image Picture)> Draw(WorkRecording recording, string file)
    {
        var project = ProjectFiles.Open(file);
        var plan = new FilmPlan(0, recording.Images.Max(), 30, recording.Width, recording.Height, false, true);
        var (pictures, number) = (new List<(int, Image)>(), 0);
        var exporter = new FilmExporter
        {
            Shaders = Shaders,
            Taken = bgra =>
            {
                if (recording.Images.Contains(number++))
                {
                    pictures.Add((number - 1, new Image(plan.Width, plan.Height, Turned(bgra))));
                }
            },
        };
        using var folder = new TempFolder();
        var options = PlayOptions.Usual with { Antialiases = recording.Antialiasing };
        var result = exporter.Run(gpu.Gpu, project, options, plan, _ => new Nowhere(), folder.Path, _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal((FilmEnd.Done, plan.Count, null), (result.End, result.Pictures, result.Error));
        Assert.Equal(recording.Images, pictures.Select(picture => picture.Item1));
        return pictures;

        static byte[] Turned(byte[] bgra)
        {
            var rgba = bgra.AsSpan().ToArray();
            foreach (ref var pixel in MemoryMarshal.Cast<byte, uint>(rgba.AsSpan()))
            {
                pixel = (pixel & 0xFF00FF00) | ((pixel & 0xFF) << 16) | ((pixel >> 16) & 0xFF);
            }

            return rgba;
        }
    }

    private sealed class Nowhere : IFilmWriter
    {
        public void Add(ReadOnlySpan<byte> bgra)
        {
        }

        public void Finish()
        {
        }

        public void Dispose()
        {
        }
    }
}
