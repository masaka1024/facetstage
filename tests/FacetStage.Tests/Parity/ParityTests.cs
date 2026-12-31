using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Render;
using Vortice.Direct3D;

namespace FacetStage.Tests.Parity;

/// <summary>
/// Passes of ray-mmd against the pictures of Microsoft's Direct3D 9. "recorded" has the inputs MMD had in a recorded
/// scene, "nosky" the same with the pixels of the sky as when there is none, "nosky-real" a recording without a
/// sky, "synthetic" random inputs. All are made smaller so that the test is quick; "tools\parity" does the same at
/// full size with more passes.
/// </summary>
[Collection(GpuCollection.Name)]
public sealed class ParityTests(GpuFixture gpu, ParityTests.Shaders shaders) : IClassFixture<ParityTests.Shaders>
{
    /// <summary>For 8-bit targets the step one number may be off.</summary>
    private const int Steps = 1;

    /// <summary>For float targets a number must be within one of the two.</summary>
    private const double Relative = 1e-3;
    private const double Absolute = 1e-4;

    private static readonly VertexLayout Layout = new(32,
        new VertexElement("POSITION", 0, VertexType.Float3, 0), new VertexElement("NORMAL", 0, VertexType.Float3, 12), new VertexElement("TEXCOORD", 0, VertexType.Float2, 24));

    /// <summary>The compiled effects are shared by the inputs of a pass.</summary>
    public sealed class Shaders : IDisposable
    {
        private readonly FxFiles _files = new();
        private readonly Dictionary<string, FxEffect> _effects = [];

        internal ShaderPair Get(ParityCase input, string library, out RenderStateBlock states)
        {
            var compiler = EffectCompiler.Find(library);
            Assert.SkipWhen(compiler is null, $"{library} がWindowsにありません。");
            if (!_effects.TryGetValue(input.Effect, out var effect))
            {
                _effects[input.Effect] = effect = FxEffect.Load(TestPaths.Require("ray:" + input.Effect));
            }

            var pass = effect.Techniques.Single(technique => technique.Name == input.Technique).Passes.Single(pass => pass.Name == input.Pass);
            states = pass.RenderStates;
            return PassBridge.Compile(effect, pass, _files.Cache, compiler!);
        }

        public void Dispose() => _files.Dispose();
    }

    public static TheoryData<string, string> Inputs
    {
        get
        {
            // PSSM1 and the material have no G-buffer to read, so no sky.
            (string Pass, string Kinds)[] passes =
            [
                ("PSSM1", "recorded synthetic"), ("Material", "recorded synthetic"), ("EnvLight", "recorded nosky synthetic"), ("PointLight", "recorded nosky synthetic"),
                ("ShadowMapGen", "recorded nosky nosky-real synthetic"), ("SSDO", "recorded nosky nosky-real synthetic"), ("ShadingOpacity", "recorded nosky nosky-real synthetic"),
                ("ShadingTransparent", "recorded nosky nosky-real synthetic"), ("HDRTonemapping", "recorded nosky-real synthetic"), ("FXAA", "recorded nosky-real synthetic"),
            ];
            var data = new TheoryData<string, string>();
            foreach (var (pass, kinds) in passes)
            {
                foreach (var kind in kinds.Split(' '))
                {
                    data.Add($"{pass} {kind}", "D3DCompiler_43.dll");
                    data.Add($"{pass} {kind}", "d3dcompiler_47.dll");
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public void Parity_WithDirect3D9(string name, string library)
    {
        var path = Path.Combine(TestPaths.Require("reference:"), "..", "parity", "cases", name + ".zip");
        Assert.SkipWhen(!File.Exists(path) && !HasAnyCase(Path.GetDirectoryName(path)!), $"{path} がありません（tools\\parity の data で作れます）。");
        Assert.True(File.Exists(path), $"{path} だけがありません。ほかはあるので、tools\\parity の data で全部を作り直してください。");
        var input = ParityCase.Load(path);
        var pair = shaders.Get(input, library, out var own);
        var drawn = Draw(input, pair, own.Apply(new RenderStateBlock([.. input.States.Select(state => new RenderStateSetting(state.Key, state.Value))]).Apply(RenderStates.Default)));
        Assert.All(input.Targets.Zip(drawn), target => Assert.Equal("", Differences(target.First, target.Second)));
    }

    /// <summary>Without any case this machine has no such data; with only some of them something went wrong.</summary>
    private static bool HasAnyCase(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.zip").Any();

    private static D3D9Format Format(int number) => number switch
    {
        21 => D3D9Format.A8R8G8B8,
        22 => D3D9Format.X8R8G8B8,
        28 => D3D9Format.A8,
        50 => D3D9Format.L8,
        112 => D3D9Format.G16R16F,
        113 => D3D9Format.A16B16G16R16F,
        114 => D3D9Format.R32F,
        115 => D3D9Format.G32R32F,
        116 => D3D9Format.A32B32G32R32F,
        _ => throw new ArgumentException($"{number}"),
    };

    private static int PixelSize(int format) => format switch { 28 or 50 => 1, 21 or 22 or 112 or 114 => 4, 113 or 115 => 8, _ => 16 };

    private byte[][] Draw(ParityCase input, ShaderPair pair, RenderStates states)
    {
        var (width, height) = (input.Targets[0].Width, input.Targets[0].Height);
        var textures = input.Textures.ToDictionary(texture => texture.Key, texture => Upload(texture.Value, texture.Value.Data));
        var before = input.Targets.Select(target => target.Before is { } data ? Upload(target, data) : null).ToArray();
        var targets = input.Targets.Select(target => gpu.Gpu.CreateTarget(target.Width, target.Height, Format(target.Format))).ToArray();
        using var depth = input.HasDepth ? gpu.Gpu.CreateDepth(width, height) : null;
        gpu.Gpu.Submit(context =>
        {
            for (var i = 0; i < targets.Length; i++)
            {
                if (before[i] is { } old)
                {
                    context.Copy(old, targets[i]);
                }
            }

            context.SetTargets(depth, targets);
            context.SetViewport(0, 0, width, height);
            var color = new Vector4(input.Clear >> 16 & 255, input.Clear >> 8 & 255, input.Clear & 255, input.Clear >> 24) / 255;
            context.Clear((before[0] is null ? ClearParts.Target : 0) | (depth is null ? 0 : ClearParts.Depth | ClearParts.Stencil), color, 1, 0, RenderStates.Default);
            context.SetPipeline(pair, states, Layout);
            context.SetVertices<float>(input.Vertices);
            foreach (var slot in pair.Textures)
            {
                context.SetTexture(slot.Stage, slot.TextureRegister, slot.Texture is null ? null : textures.GetValueOrDefault(slot.Texture), slot.States.SrgbTexture);
                context.SetSampler(slot.Stage, slot.SamplerRegister, slot.States);
            }

            if (pair.HasAlphaTest)
            {
                context.SetConstants(ShaderStage.Pixel, PassBridge.AlphaTestRegister, PassBridge.AlphaTestConstants(states));
            }

            foreach (var part in input.Parts)
            {
                SetConstants(context, ShaderStage.Vertex, pair.VsConstants, part);
                SetConstants(context, ShaderStage.Pixel, pair.PsConstants, part);
                if (input.Indices.Length > 0)
                {
                    context.SetIndices(input.Indices);
                    context.DrawIndexed(PrimitiveTopology.TriangleList, part.Primitives * 3, part.Start);
                }
                else
                {
                    context.Draw((PrimitiveTopology)input.Topology, part.Primitives + 2);
                }
            }
        });
        var result = targets.Select(target => gpu.Gpu.ReadBack(target)).ToArray();
        foreach (var texture in textures.Values.Concat(before).Concat(targets))
        {
            texture?.Dispose();
        }

        gpu.CheckDebugLayer();
        return result;
    }

    private static void SetConstants(CommandContext context, ShaderStage stage, ConstantLayout layout, ParityCase.Part part)
    {
        var values = layout.CreateValues();
        foreach (var entry in layout.Entries)
        {
            if (part.Values.TryGetValue(entry.Name, out var numbers))
            {
                entry.Write(values, numbers);
            }
        }

        if (layout.Size > 0)
        {
            context.SetConstants(stage, layout.Register, values.Finish());
        }
    }

    private GpuTexture Upload(ParityCase.Picture picture, byte[] data)
    {
        var levels = new List<DdsMip>();
        var at = 0;
        for (var level = 0; level < picture.Levels; level++)
        {
            var (width, height) = (Math.Max(1, picture.Width >> level), Math.Max(1, picture.Height >> level));
            var row = width * PixelSize(picture.Format);
            levels.Add(new DdsMip(width, height, row, data[at..(at + (row * height))]));
            at += row * height;
        }

        return gpu.Gpu.Upload(picture.Width, picture.Height, Format(picture.Format), levels, false);
    }

    /// <summary>Empty when all numbers are within the limits.</summary>
    private static string Differences(ParityCase.Picture expected, byte[] actual)
    {
        Assert.Equal(expected.Data.Length, actual.Length);
        var (first, second) = (Numbers(expected.Data, expected.Format), Numbers(actual, expected.Format));
        var channels = first.Length / (expected.Width * expected.Height);
        var over = new SortedSet<int>();
        for (var i = 0; i < first.Length; i++)
        {
            var (a, b) = ((double)first[i], (double)second[i]);
            var difference = Math.Abs(a - b);
            var same = a.Equals(b) || a == b || (expected.Format < 100 ? difference <= Steps : difference <= Absolute || difference / Math.Max(Math.Abs(a), Math.Abs(b)) <= Relative);

            // The fourth byte of X8R8G8B8 is nothing.
            if (!same && !(expected.Format == 22 && i % 4 == 3))
            {
                over.Add(i / channels);
            }
        }

        return over.Count == 0 ? "" : $"{over.Count} pixels: {string.Join("; ", over.Take(3).Select(pixel => $"({pixel % expected.Width},{pixel / expected.Width}) {Show(first, pixel)}, not {Show(second, pixel)}"))}";

        string Show(float[] numbers, int pixel) => string.Join(' ', numbers.Skip(pixel * channels).Take(channels).Select(number => number.ToString("G6", CultureInfo.InvariantCulture)));
    }

    private static float[] Numbers(byte[] data, int format) => format switch
    {
        112 or 113 => [.. MemoryMarshal.Cast<byte, Half>(data).ToArray().Select(half => (float)half)],
        > 113 => MemoryMarshal.Cast<byte, float>(data).ToArray(),
        _ => [.. data.Select(value => (float)value)],
    };
}
