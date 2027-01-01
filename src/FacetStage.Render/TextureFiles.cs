using System.Numerics;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;

namespace FacetStage.Render;

/// <summary>Who makes the smaller levels of a texture: nobody, the graphics card (as for the textures of a model), or D3DX (for files of an effect).</summary>
internal enum SmallerLevels { None, Gpu, D3dx }

/// <summary>Loads image files as textures, each one once. A file that cannot be used gives a warning and null.</summary>
/// <param name="watch">Is told what cannot be used, see <see cref="TryAgain"/>; null when nobody watches files.</param>
/// <param name="cancel">Before the next file this object then throws an <see cref="OperationCanceledException"/>.</param>
internal sealed class TextureFiles(Gpu gpu, Action<string> warn, FileWatch? watch = null, CancellationToken cancel = default) : IDisposable
{
    private readonly Dictionary<(string File, SmallerLevels Levels), AnimatedTexture?> _animations = [];

    /// <summary>Files that were not there or could not be used.</summary>
    private readonly HashSet<string> _bad = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Those of effects apart from those of models, which stay as they are when the file changes.</summary>
    private readonly Dictionary<(string File, SmallerLevels Levels, bool IsOfEffect, TextureKind Kind), GpuTexture?> _textures = [];

    /// <summary>The same by every name they were asked for, because finding out the full path takes longer than everything else.</summary>
    private readonly Dictionary<(string Name, SmallerLevels Levels, bool IsOfEffect, TextureKind Kind), GpuTexture?> _names = [];

    /// <summary>The pictures that effects have read, by the names in <see cref="_textures"/> and <see cref="_animations"/>, and as somebody asked for them first.</summary>
    private readonly Dictionary<string, string> _ofEffects = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a model names, or the number of a shared toon, and the file for it; null when there is none.</summary>
    private readonly Dictionary<(string? Name, int Shared), string?> _toons = [];
    private readonly Dictionary<string, Vector3> _corners = new(StringComparer.OrdinalIgnoreCase);
    private GpuTexture? _white;
    private GpuTexture? _black;

    /// <summary>Whether the file that is being read is wanted by an effect.</summary>
    private bool _isOfEffect;

    public IReadOnlyCollection<string> Bad => _bad;

    /// <summary>The pictures that effects have read, for the <see cref="FileWatch"/>.</summary>
    public IReadOnlyCollection<string> OfEffects => _ofEffects.Values;

    /// <summary>Gets what is wrong with a picture that an effect loads.</summary>
    public Action<EffectNote>? NotesOfEffects { get; init; }

    /// <summary>For tests: how many files are on the graphics card.</summary>
    public int Count => _textures.Values.Concat<object?>(_animations.Values).Count(texture => texture is not null);

    /// <summary>
    /// Files that could not be used are looked at again if they are among these, and pictures of effects are read again. What was loaded for a model stays as it is: MMD does not look at
    /// pictures again either.
    /// </summary>
    public void TryAgain(IReadOnlySet<string> changed)
    {
        Renew(changed);
        if (!_bad.Overlaps(changed))
        {
            return;
        }

        _bad.ExceptWith(changed);
        foreach (var key in _textures.Where(entry => entry.Value is null).Select(entry => entry.Key).ToArray())
        {
            _textures.Remove(key);
        }

        foreach (var key in _animations.Where(entry => entry.Value is null).Select(entry => entry.Key).ToArray())
        {
            _animations.Remove(key);
        }

        // All of these are quickly found again.
        _names.Clear();
        _toons.Clear();
        _corners.Clear();
    }

    /// <summary>The pictures of effects among these are read again. One that cannot be used now stays as it was until its file changes once more.</summary>
    private void Renew(IReadOnlySet<string> changed)
    {
        foreach (var (name, file) in _ofEffects.Where(entry => changed.Contains(entry.Value)).ToArray())
        {
            foreach (var (key, old) in _textures.Where(entry => entry.Key.IsOfEffect && entry.Key.File.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                if (old is not null && ReadAgain(file, () => LoadNew(file, key.Levels, key.Kind)) is { } texture)
                {
                    _textures[key] = texture;
                    old.Dispose();
                    _names.Clear();
                }
            }

            foreach (var (key, old) in _animations.Where(entry => FullName(entry.Key.File).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                if (old is not null && ReadAgain(file, () => LoadNewAnimation(file, key.Levels)) is { } animation)
                {
                    _animations[key] = animation;
                    old.Dispose();
                }
            }
        }
    }

    /// <summary>Null when it stays as it was.</summary>
    private T? ReadAgain<T>(string file, Func<T> load) where T : class
    {
        _isOfEffect = true;
        try
        {
            return load();
        }
        catch (Exception error) when (IsAboutFile(error) || IsAboutMemory(error))
        {
            if (FileWatch.IsHeld(error))
            {
                watch?.TryAgain(file);
            }

            var reason = error is FileNotFoundException or DirectoryNotFoundException ? "ファイルがなくなりました。" : IsAboutMemory(error) ? "メモリーが足りません。" : FileProblem.Reason(error);
            Warn(file, $"テクスチャ「{file}」が変わりましたが、使えないため、前の絵のまま描き続けます。{reason}");
            return null;
        }
    }

    private static bool IsAboutFile(Exception error) => error is IOException or UnauthorizedAccessException or FormatException || GpuException.IsAboutContent(error);

    private static bool IsAboutMemory(Exception error) => error is OutOfMemoryException or GpuException { Problem: GpuProblem.OutOfMemory };

    /// <summary>
    /// Releases all that neither these models nor these files of effects need, so that nothing of an object stays on the graphics card when it has gone. A picture that is still being drawn may
    /// use it: a <see cref="GpuTexture"/> goes only after that. What is wanted again later is loaded again. A picture that both have is there twice, and each goes with its own.
    /// </summary>
    /// <param name="files">Full paths.</param>
    public void KeepOnly(IEnumerable<ModelData> models, IEnumerable<string> files)
    {
        // The shared toons are few and small, and belong to no model.
        var ofEffects = files.Distinct().Select(FullName).ToHashSet();
        var ofModels = models.Distinct().SelectMany(model => model.TexturePaths).OfType<string>().Distinct().Select(FullName).ToHashSet();
        var shared = FullName(SharedToons);
        foreach (var (key, texture) in _textures.Where(entry => !(entry.Key.IsOfEffect ? ofEffects : ofModels).Contains(entry.Key.File) && !entry.Key.File.StartsWith(shared, StringComparison.Ordinal)).ToArray())
        {
            texture?.Dispose();
            _textures.Remove(key);
        }

        foreach (var (key, animation) in _animations.Where(entry => !ofEffects.Contains(FullName(entry.Key.File))).ToArray())
        {
            animation?.Dispose();
            _animations.Remove(key);
        }

        foreach (var name in _ofEffects.Keys.Where(name => !ofEffects.Contains(name)).ToArray())
        {
            _ofEffects.Remove(name);
        }

        // As short as before.
        _names.Clear();
    }

    /// <summary>All files are read again when they are wanted. As in <see cref="KeepOnly"/> a picture that is still being drawn keeps what it has.</summary>
    public void ForgetAll()
    {
        foreach (var texture in _textures.Values.Concat<IDisposable?>(_animations.Values))
        {
            texture?.Dispose();
        }

        _textures.Clear();
        _animations.Clear();
        _ofEffects.Clear();
        _bad.Clear();
        _names.Clear();
        _toons.Clear();
        _corners.Clear();
    }

    private static string SharedToons => Path.Combine(AppContext.BaseDirectory, "Assets");

    private static string FullName(string file) => EffectPath.Full(file, Environment.CurrentDirectory).ToUpperInvariant();

    /// <summary>The picture that stands for screen.bmp; null when the project does not want that. Then <see cref="ScreenCapture.Off"/> says what an accessory shows.</summary>
    public GpuTexture? Screen { get; set; }

    /// <summary>For screen.bmp when it has nothing to show.</summary>
    public GpuTexture Black => _black ??= gpu.Upload(new Image(1, 1, [0, 0, 0, 255]), false);

    /// <summary>For materials without a toon texture.</summary>
    public GpuTexture White => _white ??= gpu.Upload(new Image(1, 1, [255, 255, 255, 255]), false);

    /// <param name="isOfEffect">An effect loads it. A picture that models have too is said for whoever wanted it first.</param>
    /// <param name="kind">What the shader reads it as. Only a DDS file can be more than a picture.</param>
    public GpuTexture? Load(string file, SmallerLevels levels, bool isOfEffect = false, TextureKind kind = TextureKind.Texture2D)
    {
        return _names.TryGetValue((file, levels, isOfEffect, kind), out var texture) ? texture : LoadFirst(file, levels, isOfEffect, kind);
    }

    private GpuTexture? LoadFirst(string file, SmallerLevels levels, bool isOfEffect, TextureKind kind)
    {
        var key = (FullName(file), levels, isOfEffect, kind);
        if (!_textures.TryGetValue(key, out var texture))
        {
            cancel.ThrowIfCancellationRequested();
            var since = DateTime.UtcNow;
            _textures.Add(key, texture = TryLoad(file, () => LoadNew(file, levels, kind), isOfEffect));
            if (isOfEffect && texture is not null)
            {
                Follow(file, since);
            }
        }

        _names.Add((file, levels, isOfEffect, kind), texture);
        return texture;
    }

    /// <summary>From now on it is read again when it changes.</summary>
    private void Follow(string file, DateTime since)
    {
        if (_ofEffects.TryAdd(FullName(file), file))
        {
            watch?.AddSlow(file, since);
        }
    }

    /// <summary>For an ANIMATEDTEXTURE.</summary>
    public AnimatedTexture? LoadAnimation(string file, SmallerLevels levels)
    {
        if (!_animations.TryGetValue((file, levels), out var animation))
        {
            cancel.ThrowIfCancellationRequested();
            var since = DateTime.UtcNow;
            _animations.Add((file, levels), animation = TryLoad(file, () => LoadNewAnimation(file, levels), isOfEffect: true));
            if (animation is not null)
            {
                Follow(file, since);
            }
        }

        return animation;
    }

    private AnimatedTexture LoadNewAnimation(string file, SmallerLevels levels)
    {
        var source = AnimationLoader.Load(EffectPath.Openable(file));
        foreach (var warning in source.Warnings)
        {
            Warn(file, $"テクスチャ「{file}」: {warning}");
        }

        var pictures = new List<GpuTexture>();
        try
        {
            foreach (var picture in source.Pictures)
            {
                pictures.Add(Upload(D3dxImage.Stretch(picture), levels));
            }
        }
        catch
        {
            pictures.ForEach(picture => picture.Dispose());
            throw;
        }

        var end = 0.0;
        return new AnimatedTexture([.. pictures], [.. source.Seconds.Select(seconds => end += seconds)]);
    }

    /// <summary>Texture, sphere map (or sub texture) or toon of a material; null when it has none or it is not there.</summary>
    /// <remarks>
    /// With smaller levels: the eyes of the recorded pictures are a mix of the first two. That the recording gives one level
    /// is no contradiction, D3D9 says so of every texture whose levels it makes itself.
    /// </remarks>
    public GpuTexture? Load(ObjectState item, int index) => item.Model.IsScreen(index) ? Screen ?? (item.HasGroundShadow ? Black : null) : index >= 0 && PathOf(item.Model, index) is { } file ? Load(file, SmallerLevels.Gpu) : null;

    /// <summary>A texture whose file is missing does not count.</summary>
    /// <param name="isStandard">
    /// For what MMD draws itself. It makes an accessory with a shadow black where screen.bmp has nothing to show; an effect is told that there is no texture (recorded: tex_a1, sel_UseTexture).
    /// </param>
    public bool HasTexture(ObjectState item, Material material, bool isStandard) => HasImage(item, material.TextureIndex, isStandard);

    /// <summary>A sphere map or a sub texture.</summary>
    public bool HasSphere(ObjectState item, Material material, bool isStandard) => material.SphereMode != SphereMode.None && HasImage(item, material.SphereIndex, isStandard);

    private bool HasImage(ObjectState item, int index, bool isStandard) => index >= 0 && (item.Model.IsScreen(index) ? Screen is not null || (isStandard && item.HasGroundShadow) : PathOf(item.Model, index) is not null);

    /// <summary>The toon texture of a material.</summary>
    public GpuTexture LoadToon(ModelData model, Material material) => ToonPath(model, material) is { } file && Load(file, SmallerLevels.None) is { } texture ? texture : White;

    /// <summary>
    /// MMD's shadow colour: the pixel at the bottom left of the toon texture, divided by 256 and not by 255 (recorded: exactly
    /// 205/256, 245/256, 225/256 and 154/256 for the first three shared toons).
    /// </summary>
    /// <remarks>
    /// The texture is stretched to a power of two, but MMD still counts the rows of the file: of a toon with 100 rows it takes
    /// row 99 of 128 (recorded with a model that has one, to within one step of 255).
    /// </remarks>
    public Vector3 ToonColor(ModelData model, Material material)
    {
        if (ToonPath(model, material) is not { } file)
        {
            return Vector3.One;
        }

        if (!_corners.TryGetValue(file, out var color))
        {
            _corners.Add(file, color = LoadCorner(file));
        }

        return color;
    }

    /// <summary>Apart from <see cref="ToonColor"/>, which then needs no new memory for a file that is known.</summary>
    private Vector3 LoadCorner(string file)
    {
        var pixel = TryLoad(file, () =>
        {
            var image = ImageLoader.Load(file);
            return D3dxImage.StretchedPixel(image, 0, image.Height - 1);
        });
        return pixel is null ? Vector3.One : new Vector3(pixel[0], pixel[1], pixel[2]) / 256;
    }

    public void Dispose()
    {
        _white?.Dispose();
        _black?.Dispose();
        foreach (var texture in _textures.Values)
        {
            texture?.Dispose();
        }

        foreach (var animation in _animations.Values)
        {
            animation?.Dispose();
        }
    }

    private static string? PathOf(ModelData model, int index) => index < model.TexturePaths.Length ? model.TexturePaths[index] : null;

    /// <summary>Shared toon 04, counted from 0: where it changes to its shadow colour was chosen, no recorded picture shows it (see tools/toons).</summary>
    public const int UncheckedToon = 3;

    /// <summary>Shared toon 07 and those after it, counted from 0: no recording has them, also their colours are chosen.</summary>
    public const int FirstUnknownToon = 6;

    /// <summary>What stands for MMD's shared toons is part of this program (tools/toons makes the files).</summary>
    private string? ToonPath(ModelData model, Material material)
    {
        if (material.ToonIndex < 0)
        {
            return null;
        }

        var key = material.SharedToon ? (null, material.ToonIndex) : (PathOf(model, material.ToonIndex), -1);
        if (!_toons.TryGetValue(key, out var file))
        {
            file = material.SharedToon ? Path.Combine(SharedToons, $"toon{material.ToonIndex + 1:00}.png") : key.Item1;
            if (!File.Exists(file))
            {
                if (file is not null)
                {
                    AddBad(file);
                }

                file = null;
            }

            _toons.Add(key, file);
        }

        return file;
    }

    /// <summary>Null with a warning when the file cannot be used, also when what it becomes does not fit into memory.</summary>
    internal T? TryLoad<T>(string file, Func<T> load, bool isOfEffect = false) where T : class
    {
        _isOfEffect = isOfEffect;
        try
        {
            return load();
        }
        catch (Exception error) when (IsAboutFile(error))
        {
            AddBad(file);
            if (FileWatch.IsHeld(error))
            {
                watch?.TryAgain(file);
            }

            Warn(file, error is FileNotFoundException or DirectoryNotFoundException ? $"テクスチャ「{file}」がありません。テクスチャなしとして描きます。" : $"テクスチャ「{file}」を使えません。{FileProblem.Reason(error)}");
            return null;
        }
        catch (Exception error) when (IsAboutMemory(error))
        {
            AddBad(file);
            Warn(file, $"テクスチャ「{file}」は、メモリー不足のため使えません。テクスチャなしとして描きます。");
            return null;
        }
    }

    private GpuTexture LoadNew(string file, SmallerLevels levels, TextureKind kind)
    {
        var mips = levels != SmallerLevels.None;
        Span<byte> start = stackalloc byte[4];
        using (var stream = File.OpenRead(EffectPath.Openable(file)))
        {
            start = start[..stream.ReadAtLeast(start, start.Length, false)];
        }

        // Like D3DX, by the content and not by the name.
        if (start.StartsWith("DDS "u8))
        {
            var image = DdsLoader.Load(file, kind switch { TextureKind.Cube => DdsShape.Cube, TextureKind.Volume => DdsShape.Volume, _ => DdsShape.Picture });
            var texture = kind != TextureKind.Texture2D ? gpu.UploadSolid(image, mips) : gpu.Upload(image, mips, divide: levels == SmallerLevels.Gpu); // MMD asks for A8R8G8B8, for which D3DX divides
            WarnAboutSize(image.Width, image.Height);
            foreach (var warning in image.Warnings)
            {
                Warn(file, $"テクスチャ「{file}」: {warning}");
            }

            return texture;
        }

        if (kind != TextureKind.Texture2D)
        {
            throw new FormatException($"「{file}」は1枚の画像です。{(kind == TextureKind.Cube ? "キューブ" : "3D")}のテクスチャにできるのは、そのために作られた.ddsファイルだけです。");
        }

        if (start.StartsWith("#?"u8))
        {
            var image = ImageLoader.LoadHdr(file);
            var texture = gpu.Upload(image, mips);
            WarnAboutSize(image.Width, image.Height);
            return texture;
        }

        return Upload(D3dxImage.Stretch(ImageLoader.Load(file)), levels);

        // Other pictures are stretched as recorded. What becomes of these two kinds no recording shows.
        void WarnAboutSize(int width, int height)
        {
            if (!BitOperations.IsPow2(width) || !BitOperations.IsPow2(height))
            {
                Warn(file, $"テクスチャ「{file}」の大きさ {width}x{height} は、2を何度か掛けた数（256や512など）ではありません。DDSとHDRの画像をMMDがこのときどう扱うかは、まだ確かめていません。元の大きさのまま使います。");
            }
        }
    }

    private GpuTexture Upload(Image image, SmallerLevels levels) => levels == SmallerLevels.D3dx
        ? gpu.Upload(image.Width, image.Height, D3D9Format.A8B8G8R8, [.. D3dxImage.Levels(image).Select(level => new DdsMip(level.Width, level.Height, level.Width * 4, level.Rgba))])
        : gpu.Upload(image, levels != SmallerLevels.None);

    private void Warn(string file, string text)
    {
        warn(text);
        if (_isOfEffect)
        {
            NotesOfEffects?.Invoke(new EffectNote(file, 0, text));
        }
    }

    private void AddBad(string file)
    {
        _bad.Add(file);
        watch?.Add(file);
    }
}
