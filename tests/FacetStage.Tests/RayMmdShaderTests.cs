using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FacetStage.Fx;
using FacetStage.Render;

namespace FacetStage.Tests;

/// <summary>Every pass of ray-mmd must become shaders and a pipeline.</summary>
[Collection(GpuCollection.Name)]
public class RayMmdShaderTests(GpuFixture gpu, RayMmdShaderTests.CommonCache common) : IClassFixture<RayMmdShaderTests.CommonCache>
{
    /// <summary>One empty cache for all tests here: what many configurations have in common is compiled once.</summary>
    public sealed class CommonCache : IDisposable
    {
        private readonly FxFiles _files = new();

        /// <summary>More than the program itself uses, because these tests compile thousands of passes.</summary>
        private readonly ShaderHostClient _hosts = new(ShaderHostClient.DefaultFile, ShaderHostLimits.Default with { Hosts = 10 });

        public CommonCache() => Compiler = EffectCompiler.Best(_hosts);

        public ShaderCache Cache => _files.Cache;

        internal EffectCompiler Compiler { get; }

        public void Dispose()
        {
            _hosts.Dispose();
            _files.Dispose();
        }
    }

    private const int EffectFiles = 515;

    /// <summary>What a model offers: the vertices of the later tasks have at least these.</summary>
    private static readonly VertexLayout Model = new(44,
        new VertexElement("POSITION", 0, VertexType.Float3, 0),
        new VertexElement("NORMAL", 0, VertexType.Float3, 12),
        new VertexElement("TEXCOORD", 0, VertexType.Float2, 24),
        new VertexElement("TEXCOORD", 1, VertexType.Float3, 32));

    private static readonly TargetFormats Targets = new(
        D3D9Format.A8R8G8B8, D3D9Format.A8R8G8B8, D3D9Format.A8R8G8B8, D3D9Format.A8R8G8B8, D3D9Format.D24S8);

    /// <summary>The options and values of the seven configurations; number k uses value k + 1 of each, going round.</summary>
    private static readonly (string Name, int[] Values)[] Options =
    [
        ("SUN_LIGHT_ENABLE", [0, 1, 2]), ("SUN_SHADOW_QUALITY", [0, 1, 2, 3, 4, 5]), ("IBL_QUALITY", [1, 2]), ("FOG_ENABLE", [0, 1]),
        ("MULTI_LIGHT_ENABLE", [0, 1]), ("OUTLINE_QUALITY", [0, 1, 2, 3]), ("TOON_ENABLE", [0, 1, 2]), ("SSDO_QUALITY", [0, 1, 2, 3, 4, 5, 6]),
        ("SSR_QUALITY", [0, 1, 2, 3]), ("SSSS_QUALITY", [0, 1]), ("BOKEH_QUALITY", [0, 1]), ("HDR_EYE_ADAPTATION", [0, 1, 2]),
        ("HDR_BLOOM_MODE", [0, 1, 2, 3, 4]), ("HDR_FLARE_MODE", [0, 1, 2, 3]), ("HDR_STAR_MODE", [0, 1, 2, 3, 4]),
        ("HDR_TONEMAP_OPERATOR", [0, 1, 2, 3, 4, 5, 6]), ("AA_QUALITY", [0, 1, 2, 3, 4, 5]), ("POST_DISPERSION_MODE", [0, 1, 2]),
    ];

    private sealed record Built(string File, FxPass Pass, ShaderPair Shaders);

    private static string[] EffectsIn(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*.fx", SearchOption.AllDirectories).Where(path => path.EndsWith(".fx", StringComparison.OrdinalIgnoreCase))];

    /// <summary>
    /// Compiles all passes of the files on all processors, sources that expand to the same text only once, then
    /// makes a pipeline of each. Returns the files that failed, with the reason.
    /// </summary>
    private Dictionary<string, string> Build(string[] files)
    {
        var watch = Stopwatch.StartNew();
        var failures = new ConcurrentDictionary<string, string>();
        var distinct = new ConcurrentDictionary<string, FxEffect>();
        var same = new ConcurrentBag<(string File, string Identity)>();
        Parallel.ForEach(files, file =>
        {
            try
            {
                var effect = FxEffect.Load(file);
                Assert.Empty(effect.Warnings);
                distinct.TryAdd(effect.Identity, effect);
                same.Add((file, effect.Identity));
            }
            catch (FxException error)
            {
                failures[file] = error.Message;
            }
        });
        var loaded = watch.Elapsed;

        var filesOf = same.ToLookup(item => item.Identity, item => item.File);
        var built = new ConcurrentBag<Built>();
        var passes = distinct.Values.SelectMany(effect => effect.Techniques.SelectMany(technique => technique.Passes).Select(pass => (effect, pass))).ToArray();
        Parallel.ForEach(Partitioner.Create(passes, EnumerablePartitionerOptions.NoBuffering), item =>
        {
            var (effect, pass) = item;
            try
            {
                var shaders = PassBridge.Compile(effect, pass, common.Cache, common.Compiler);
                Check(effect, shaders);
                built.Add(new Built(effect.Dependencies[0], pass, shaders));
            }
            catch (FxException error)
            {
                foreach (var file in filesOf[effect.Identity])
                {
                    failures[file] = error.Message;
                }
            }
        });
        var compiled = watch.Elapsed;

        var before = gpu.Gpu.Pipelines.Count;
        foreach (var (_, pass, shaders) in built)
        {
            Assert.NotNull(gpu.Gpu.Pipelines.Get(shaders, pass.RenderStates.Apply(new RenderStates { AlphaBlendEnable = true }), Targets, Model));
        }

        gpu.CheckDebugLayer();
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{files.Length} files, {distinct.Count} distinct, {passes.Length} passes, {failures.Count} failed files, "
            + $"{built.Select(item => item.Shaders.Identity).Distinct().Count()} distinct shader pairs, {gpu.Gpu.Pipelines.Count - before} new pipelines; "
            + $"read {loaded.TotalSeconds:F1} s, compiled {(compiled - loaded).TotalSeconds:F1} s, pipelines {(watch.Elapsed - compiled).TotalSeconds:F1} s");
        return new Dictionary<string, string>(failures);
    }

    /// <summary>Everything a shader wants must be something the renderer can find.</summary>
    private static void Check(FxEffect effect, ShaderPair shaders)
    {
        Assert.All(shaders.Textures, slot => Assert.NotNull(effect.FindParam(slot.Texture!)));
        Assert.All(shaders.VsConstants.Entries.Concat(shaders.PsConstants.Entries), entry => Assert.NotNull(effect.FindParam(entry.Name)));
        Assert.True(shaders.VsConstants.Register == 0 && shaders.PsConstants.Register == 0);

        // The compiler and the parser must agree on the values in the file.
        foreach (var layout in new[] { shaders.VsConstants, shaders.PsConstants })
        {
            foreach (var entry in layout.Entries)
            {
                var written = effect.FindParam(entry.Name)!.Default;
                if (written is not null)
                {
                    Assert.True(entry.Rows == 1);
                    float[] values = written is Array array ? [.. array.Cast<object>().Select(Convert.ToSingle)] : [Convert.ToSingle(written)];
                    Assert.Equal(entry.Count, values.Length);
                    Assert.All(entry.Read(layout.CreateValues()).Zip(values), pair => Assert.Equal(pair.Second, pair.First ?? pair.Second));
                }
            }
        }
    }

    /// <summary>Values read by eye from the files of ray-mmd.</summary>
    [Theory]
    [InlineData(@"ray:Main\main_ex_alpha.fx", "alphaThreshold", 1.1f)]
    [InlineData(@"ray:Materials\Emissive\material_lighting.fx", "emissiveIntensity", 2f)]
    [InlineData(@"ray:Materials\Programmable\Water\material_water.fx", "smoothnessBaseSpecular", 0.02f)]
    public void Constants_StartWithTheValuesOfTheFile(string file, string name, float expected)
    {
        var effect = FxEffect.Load(TestPaths.Require(file));
        Assert.Equal(expected, effect.FindParam(name)!.Default);
        var found = 0;
        foreach (var pass in effect.Techniques.SelectMany(technique => technique.Passes))
        {
            var constants = PassBridge.Compile(effect, pass, common.Cache).PsConstants;
            if (constants.Find(name) is { } entry)
            {
                Assert.Equal([expected], entry.Read(constants.CreateValues()));
                found++;
            }
        }

        Assert.NotEqual(0, found);
    }

    /// <summary>The 31 passes of ray.fx are the 31 draws at the end of the recorded frame, before MMD's own last one.</summary>
    [Fact]
    public void RayFx_StatesAreThoseOfTheRecordedFrame()
    {
        const int FirstDraw = 146;
        var effect = FxEffect.Load(TestPaths.Require("ray:ray.fx"));
        using var log = JsonDocument.Parse(File.ReadAllBytes(TestPaths.Require("reference:scene2/run1/frame.json")));
        var draws = log.RootElement.GetProperty("events").EnumerateArray().Where(e => e.GetProperty("kind").GetString() == "Draw").Skip(FirstDraw).ToArray();
        var technique = effect.Techniques[0];
        var order = Regex.Matches((string)technique.Annotations.Find("Script")!, @"\bPass=(\w+);").Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(31, order.Length);
        Assert.Equal(order.Length + 1, draws.Length);
        var (statesCompared, samplersCompared) = (0, 0);
        for (var i = 0; i < order.Length; i++)
        {
            var pass = Assert.Single(technique.Passes, pass => pass.Name == order[i]);
            var recorded = draws[i].GetProperty("states");
            foreach (var setting in pass.RenderStates.Settings)
            {
                Assert.True(
                    recorded.GetProperty(setting.Name).GetDouble() == setting.Value,
                    $"{pass.Name} {setting.Name}: {setting.Value}, recorded {recorded.GetProperty(setting.Name)}");
                statesCompared++;
            }

            // MMD's own toon texture
            // stays in slot 1 where a pass does not use that slot.
            var expected = draws[i].GetProperty("textures").EnumerateArray()
                .Where(texture => texture.ValueKind == JsonValueKind.Object && !IsLeftOver(texture)).Select(texture => Recorded(texture.GetProperty("sampler"))).Order().ToArray();
            var actual = PassBridge.Compile(effect, pass, common.Cache).Textures.Where(slot => slot.Stage == ShaderStage.Pixel).Select(slot => Told(slot.States)).Order().ToArray();
            Assert.True(expected.SequenceEqual(actual), $"{pass.Name}\nrecorded {string.Join(" | ", expected)}\nactual   {string.Join(" | ", actual)}");
            samplersCompared += actual.Length;
        }

        TestContext.Current.TestOutputHelper!.WriteLine($"{order.Length} passes, {statesCompared} states, {samplersCompared} samplers");
        Assert.Equal((146, 77), (statesCompared, samplersCompared));

        static bool IsLeftOver(JsonElement texture) => texture.GetProperty("id").GetInt32() == 7;

        static string Recorded(JsonElement sampler)
        {
            int Of(string name) => sampler.GetProperty(name).GetInt32();
            return $"{Of("ADDRESSU")} {Of("ADDRESSV")} {Of("MAGFILTER")} {Of("MINFILTER")} {Of("MIPFILTER")} {Of("SRGBTEXTURE")} {Of("BORDERCOLOR")} {Of("MAXMIPLEVEL")}";
        }

        static string Told(SamplerStates states) =>
            $"{(int)states.AddressU} {(int)states.AddressV} {(int)states.MagFilter} {(int)states.MinFilter} {(int)states.MipFilter} {(states.SrgbTexture ? 1 : 0)} {states.BorderColor} {states.MaxMipLevel}";
    }

    [Fact]
    public void AllRayMmd_Default()
    {
        var files = EffectsIn(TestPaths.Require("ray:"));
        Assert.Equal(EffectFiles, files.Length);
        Assert.Empty(Build(files));
    }

    [Fact]
    public void AllRayMmd_SevenConfigs()
    {
        var source = TestPaths.Require("ray:");
        using var copies = new TempFolder();
        var files = new List<string>();
        for (var k = 0; k < 7; k++)
        {
            var folder = Path.Combine(copies.Path, k.ToString());
            Copy(source, folder);
            Configure(Path.Combine(folder, "ray.conf"), k);
            files.AddRange(EffectsIn(folder));
        }

        Assert.Equal(7 * EffectFiles, files.Count);

        // Without shadows (number 5) ray-mmd leaves out a value these four need; Direct3D 9 refuses them as well.
        var failures = Build([.. files]);
        Assert.Equal(
            ["PSSM1.fx", "PSSM2.fx", "PSSM3.fx", "PSSM4.fx"],
            failures.Keys.Select(path => Path.GetFileName(path)).Order());
        Assert.All(failures, failure => Assert.StartsWith(Path.Combine(copies.Path, "5") + Path.DirectorySeparatorChar, failure.Key));
        TestContext.Current.TestOutputHelper!.WriteLine(failures.Values.First());
    }

    /// <summary>Only what the compiler reads; the models and textures stay where they are.</summary>
    private static void Copy(string source, string target)
    {
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".fx" or ".fxsub" or ".conf")
            {
                var copy = Path.Combine(target, Path.GetRelativePath(source, path));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(path, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
            }
        }
    }

    private static void Configure(string path, int k)
    {
        var text = File.ReadAllText(path, Encoding.Latin1);
        foreach (var (name, values) in Options)
        {
            var define = new Regex($@"(#define\s+{name}\s+)\d+");
            Assert.Single(define.Matches(text));
            text = define.Replace(text, match => match.Groups[1].Value + values[(k + 1) % values.Length]);
        }

        File.WriteAllText(path, text, Encoding.Latin1);
    }
}
