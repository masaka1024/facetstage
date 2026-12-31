using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>Size, format and so on of a texture an effect can draw to.</summary>
internal sealed record TargetSpec(int Width, int Height, D3D9Format Format, int Mips, bool Antialias)
{
    private const int LargestSize = 16384;

    /// <summary>A size that cannot be is brought to the nearest one that can, from 1 to <see cref="LargestSize"/> (chosen, what MME does was not tried).</summary>
    /// <exception cref="GpuException">The format is not known.</exception>
    public static TargetSpec Read(FxParam parameter, int screenWidth, int screenHeight, Action<string> warn)
    {
        var isDepth = EffectProgram.Is(parameter, "RENDERDEPTHSTENCILTARGET");
        var notes = parameter.Annotations;
        var (width, height) = (screenWidth, screenHeight);
        if (Find("Dimensions", 2) is { } dimensions)
        {
            (width, height) = ((int)dimensions[0], (int)dimensions[1]);
        }
        else if ((Find("Width", 1), Find("Height", 1)) is var (wide, high) && (wide ?? high) is not null)
        {
            (width, height) = ((int)(wide?[0] ?? 64), (int)(high?[0] ?? 64));
        }
        else if (Find("ViewportRatio", 2) is { } ratio)
        {
            (width, height) = (Part(screenWidth, ratio[0]), Part(screenHeight, ratio[1]));
        }

        if (width is < 1 or > LargestSize || height is < 1 or > LargestSize)
        {
            var (asked, askedHeight) = (width, height);
            (width, height) = (Math.Clamp(width, 1, LargestSize), Math.Clamp(height, 1, LargestSize));
            warn($"「{parameter.Name}」の大きさ {asked}x{askedHeight} は使えません（1から{LargestSize}まで）。{width}x{height} にします。");
        }

        var otherwise = isDepth ? "D24S8" : "A8R8G8B8";
        var format = FormatTable.Get(notes.Find("Format") as string ?? otherwise);
        if (format.IsDepth != isDepth || format.IsCompressed)
        {
            // D3DX replaces compressed formats in the same way (measured).
            warn($"形式 {format.Format} は「{parameter.Name}」には使えません。{otherwise} にします。");
            format = FormatTable.Get(otherwise);
        }

        // MME knows 0 (all levels) and 1. Other numbers are corrected as in D3DX: more than there are, or less than none, means all.
        var levels = (int)((Find("Miplevels", 1) ?? Find("Levels", 1))?[0] ?? 1);
        levels = levels < 0 || levels > 1 + BitOperations.Log2((uint)Math.Max(width, height)) ? 0 : levels;
        return new TargetSpec(width, height, format.Format, levels, Find("AntiAlias", 1) is { } antialias && antialias[0] != 0);

        float[]? Find(string name, int count) => SemanticBinder.Numbers(notes, name, count, warn);

        // A small part of the screen can be less than a pixel.
        static int Part(int size, float ratio) => ratio > 0 ? Math.Max((int)(size * ratio), 1) : 0;
    }
}

/// <summary>A colour or depth texture made for effects.</summary>
internal sealed class EffectTarget : IDisposable
{
    /// <summary>MMD's own antialiasing on the recorded PC.</summary>
    public const int Samples = 8;

    public EffectTarget(Gpu gpu, FxParam parameter, TargetSpec spec)
    {
        (Spec, _semantic) = (spec, parameter.Semantic);
        var samples = spec.Antialias ? Samples : 1;
        if (EffectProgram.Is(parameter, "RENDERDEPTHSTENCILTARGET"))
        {
            Depth = gpu.CreateDepth(spec.Width, spec.Height, spec.Format, samples);
        }
        else if (EffectProgram.Is(parameter, "OFFSCREENRENDERTARGET"))
        {
            Offscreen = RenderTargets.Create(gpu, spec.Width, spec.Height, spec.Format, spec.Mips, samples);
            Color = Offscreen.Colors[0];
        }
        else
        {
            Color = new RenderSurface(gpu, spec.Width, spec.Height, spec.Format, spec.Mips, samples);
        }
    }

    private readonly string _semantic;

    public TargetSpec Spec { get; }

    /// <summary>Whether it is what this declaration would get, so that it can stay with what is in it.</summary>
    public bool Fits(FxParam parameter, TargetSpec spec) => Spec == spec && EffectProgram.Is(parameter, _semantic);

    public RenderSurface? Color { get; }

    public GpuTexture? Depth { get; }

    /// <summary>An offscreen target comes with a depth buffer of its own.</summary>
    public RenderTargets? Offscreen { get; }

    public static bool IsTarget(FxParam parameter) =>
        EffectProgram.Is(parameter, "RENDERCOLORTARGET") || EffectProgram.Is(parameter, "RENDERDEPTHSTENCILTARGET") || EffectProgram.Is(parameter, "OFFSCREENRENDERTARGET");

    public void Dispose()
    {
        Offscreen?.Dispose();
        Color?.Dispose();
        Depth?.Dispose();
    }
}

/// <summary>
/// An effect on one object: MME gives each object textures of its own, except those declared "shared", which all effects
/// have together.
/// </summary>
internal sealed class EffectInstance(EffectProgram program, int owner)
{
    /// <summary>What <see cref="FileOf"/> gave for the textures read so far, by the name of the parameter.</summary>
    private readonly Dictionary<string, (string File, bool Mips)?> _paths = [];

    /// <summary>Another one after its files have changed, see <see cref="Renew"/>.</summary>
    public EffectProgram Program { get; private set; } = program;

    /// <summary>Index of the object. It changes when objects before it come or go.</summary>
    public int Owner { get; set; } = owner;

    /// <summary>The <see cref="FxRuntime.Frame"/> in which it last asked for the ELAPSEDTIME that also goes on while the project is stopped.</summary>
    public int ElapsedIn { get; set; }

    /// <summary>That in which what it drew last hung on what was kept from the picture before.</summary>
    public int PastIn { get; set; }

    /// <summary>The effect as its files are now.</summary>
    public void Renew(EffectProgram program) => Program = program;

    /// <summary>By the name of the parameter. Filled by <see cref="EffectTargets"/>.</summary>
    public Dictionary<string, EffectTarget> Targets { get; } = [];

    /// <summary>By the name of the parameter with TEXTUREVALUE: the pixels of its texture as they were when the frame began. Filled by <see cref="EffectValues"/>.</summary>
    public Dictionary<string, float[]> Values { get; } = [];

    /// <summary>For shared textures loaded from a file, by the name of the parameter: who declares the file. Filled by <see cref="SharedFiles"/>.</summary>
    public Dictionary<string, (EffectProgram Program, FxParam Parameter)> Files { get; } = [];

    /// <summary>Before the shared files are looked for again.</summary>
    public void ForgetFiles()
    {
        Files.Clear();
        _paths.Clear();
    }

    /// <summary>What a shader reads.</summary>
    /// <param name="surface">Set when it is something that can also be drawn to.</param>
    public GpuTexture? Find(TextureSlot slot, DrawState draw, RenderSurface? selfShadowMap, out RenderSurface? surface)
    {
        surface = null;
        if (slot.Texture is null)
        {
            // "sampler X : register(s0)" stands for the texture MMD itself has set there: with self shadow the depth from the light.
            if (slot.ApplicationRegister != 0 || draw.Pass != MmdPass.ObjectSs)
            {
                return null;
            }

            // A material without shadows from others reads white, as far away as can be (recorded).
            surface = (draw.ModelMaterial.Flags & MaterialFlags.SelfShadow) != 0 ? selfShadowMap : null;
            return surface is null ? draw.Textures.White : null;
        }

        if (Targets.TryGetValue(slot.Texture, out var target))
        {
            surface = target.Color;
            return null;
        }

        if (Program.FindParam(slot.Texture) is not { } parameter)
        {
            return null;
        }

        var model = draw.State.Model;
        var material = draw.ModelMaterial;
        return EffectProgram.Is(parameter, "MATERIALTEXTURE") ? draw.Textures.Load(draw.State, material.TextureIndex)
            : EffectProgram.Is(parameter, "MATERIALSPHEREMAP") ? draw.HasSphere ? draw.Textures.Load(draw.State, material.SphereIndex) : null
            : EffectProgram.Is(parameter, "MATERIALTOONTEXTURE") ? draw.UsesToon ? draw.Textures.LoadToon(model, material) : null
            : LoadFile(parameter, draw, slot.Kind);
    }

    /// <summary>The texture a TEXTUREVALUE names. Those of materials do not count: when the values are read, no material is drawn yet.</summary>
    /// <param name="surface">As in <see cref="Find"/>.</param>
    public GpuTexture? FindForValues(string name, DrawState draw, out RenderSurface? surface)
    {
        surface = null;
        if (Program.FindParam(name) is not { Rows: 0 } parameter)
        {
            return null;
        }

        if (Targets.TryGetValue(parameter.Name, out var target))
        {
            surface = target.Color;
            return null;
        }

        return LoadFile(parameter, draw, TextureKind.Texture2D);
    }

    private GpuTexture? LoadFile(FxParam parameter, DrawState draw, TextureKind kind)
    {
        var (program, source) = Files.GetValueOrDefault(parameter.Name, (Program, parameter));
        if (!_paths.TryGetValue(parameter.Name, out var path))
        {
            _paths.Add(parameter.Name, path = FileOf(program, source));
        }

        if (path is not var (file, mips))
        {
            return null;
        }

        var levels = mips ? SmallerLevels.D3dx : SmallerLevels.None;
        return program.AnimationOf(source) is { } animation ? draw.Textures.LoadAnimation(file, levels)?.At(animation.Seconds(draw)) : draw.Textures.Load(file, levels, isOfEffect: true, kind);
    }

    /// <summary>
    /// The file a texture is to be loaded from. Relative names start at the folder of the effect. Null also for a file that must
    /// not be looked for, see <see cref="ForeignPath"/>; <see cref="EffectProgram"/> has warned about it.
    /// </summary>
    public static (string File, bool Mips)? FileOf(EffectProgram program, FxParam parameter)
    {
        if (parameter.Annotations.Find("ResourceName") is not string { Length: > 0 } name || ForeignPath.Is(name))
        {
            return null;
        }

        var levels = parameter.Annotations.Find("Miplevels") ?? parameter.Annotations.Find("Levels");
        return (EffectPath.Full(name, Path.GetDirectoryName(program.File)!), levels is null || SemanticBinder.Numbers(levels, 1)[0] != 1);
    }
}
