using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Formats;
using FacetStage.Fx;
using FacetStage.Scene;
using Vortice.Direct3D;
using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>A picture of a film behind the scene.</summary>
/// <param name="Image">Null when there is none that can be shown. Else it stays as it is until the next one is asked for. Its opacity does not count.</param>
/// <param name="Number">Another one for another picture of the same film.</param>
/// <param name="Problem">For the user: what is wrong with the film; null for nothing.</param>
public readonly record struct FilmPicture(Image? Image, int Number, string? Problem);

/// <summary>Reads the films behind the scenes for a <see cref="FrameRenderer"/>, which knows no codecs.</summary>
public interface IBackdropFilms
{
    /// <summary>Called for each frame, by the thread that draws.</summary>
    /// <param name="file">Full path.</param>
    /// <param name="seconds">The time of the project.</param>
    FilmPicture At(string file, double seconds);

    /// <summary>Called by the same thread when a frame needs no film, or the file is to be read anew: nothing is to hold it until <see cref="At"/> comes again.</summary>
    void LetGo();
}

/// <summary>Of the pictures in the file of a background, in pixels.</summary>
public sealed record BackdropSize(int Width, int Height);

/// <summary>
/// The film and the still picture behind the scene. One of each is kept on the graphics card.
/// <para>
/// As measured in the recordings backdrop and backdrop_place. A film is smoothed between its own pixels. MMD's still pictures look as if they came from a texture that D3DX has made: 1024x1024 whatever the size of the
/// file, with all smaller levels and read with an anisotropic filter. ASSUMED from three sizes up to 640x360, where that is within 0.5 of 255 on average, also where the picture is made smaller; with the pixels of the file it was 3.2.
/// </para>
/// </summary>
/// <param name="isEdited">Whether <see cref="FilmSize"/> and <see cref="PictureSize"/> are to be known also for what has size 0, so that the mouse can make it larger.</param>
internal sealed class Backdrop(Gpu gpu, IBackdropFilms? films, Action<string> warn, bool isEdited = false) : IDisposable
{
    /// <summary>The place and the size of a background are for an output that is so wide.</summary>
    private const double UsualWidth = 1280;

    /// <summary>By so much of a pixel of the output it is larger on each side.</summary>
    private const double Border = 0.5;

    /// <summary>Of the texture of a still picture. ASSUMED: that a larger file keeps its own size, so that nothing of it is lost; none was recorded.</summary>
    private const int PictureSide = 1024;

    /// <summary>A picture of a film goes to the graphics card in parts of so many bytes, which fit into the memory that is there for each frame.</summary>
    private const int PartSize = 1 << 20;

    private const string Source = """
        Texture2D<float4> Picture : register(t0);
        SamplerState Smooth : register(s0);
        struct Pixel { float4 Position : SV_Position; float2 Place : TEXCOORD0; };
        Pixel vs(float2 position : POSITION, float2 place : TEXCOORD0)
        {
            Pixel pixel = { float4(position, 0, 1), place };
            return pixel;
        }

        float4 ps(Pixel pixel) : SV_Target
        {
            float4 color = Picture.Sample(Smooth, pixel.Place);
        #if OPAQUE
            return float4(color.rgb, 1);
        #else
            return float4(color.rgb * color.a, color.a);
        #endif
        }
        """;

    private static readonly VertexLayout Layout = new(Marshal.SizeOf<Vector4>(), new VertexElement("POSITION", 0, VertexType.Float2, 0), new VertexElement("TEXCOORD", 0, VertexType.Float2, 8));

    private static readonly RenderStates FilmStates = RenderStates.Default with { CullMode = D3D9Cull.None, ZEnable = false, ZWriteEnable = false };

    private static readonly RenderStates PictureStates = FilmStates with { AlphaBlendEnable = true, SrcBlend = D3D9Blend.One, DestBlend = D3D9Blend.InvSrcAlpha };

    private static readonly SamplerStates FilmSampler = new() { AddressU = D3D9Address.Clamp, AddressV = D3D9Address.Clamp, MagFilter = D3D9Filter.Linear, MinFilter = D3D9Filter.Linear };

    private static readonly SamplerStates PictureSampler = FilmSampler with { MinFilter = D3D9Filter.Anisotropic, MipFilter = D3D9Filter.Linear, MaxAnisotropy = 16 };

    private ShaderPair? _filmShaders, _pictureShaders;
    private ImmutableArray<BackdropState> _shown = [];

    /// <summary>The still picture, as long as the frames have it; without a texture when it cannot be used.</summary>
    private string? _pictureFile;
    private GpuTexture? _picture;

    /// <summary>Of the file; the texture has another one.</summary>
    private BackdropSize? _pictureSize;

    /// <summary>What <see cref="_film"/> has, or has to get before the next drawing.</summary>
    private (string File, int Number)? _filmPicture;
    private GpuTexture? _film;
    private Image? _image;
    private bool _isSent;

    /// <summary>The film for which there was no room on the graphics card. It is not tried again with each frame.</summary>
    private string? _tooLarge;

    /// <summary>Whether there is a film to be seen in this frame.</summary>
    private bool _hasFilm;

    /// <summary>For <see cref="ScreenCapture.Film"/>: the whole film of this frame; null when there is none.</summary>
    public GpuTexture? Film => _hasFilm ? _film : null;

    /// <summary>Of the film of this frame, and of the still picture; null when there is none that can be used.</summary>
    public BackdropSize? FilmSize { get; private set; }

    /// <inheritdoc cref="FilmSize"/>
    public BackdropSize? PictureSize { get; private set; }

    /// <summary>Gets all that a frame needs. Before anything of it is recorded.</summary>
    public void Prepare(FrameState state)
    {
        (_shown, _hasFilm, PictureSize) = (state.Backdrops, false, null);
        var film = state.CapturedFilm;
        var isAtZero = false;
        foreach (var backdrop in _shown)
        {
            // Without a size nothing is seen, and nothing is read for it. Only whoever edits has to know how large the file is: then it is, a film once. What is there already stays, as a drag can lead there and back.
            var isWanted = HasSize(backdrop) || (isEdited && backdrop.Size == 0);
            if (backdrop.IsFilm)
            {
                isAtZero = !HasSize(backdrop) && _filmPicture?.File == backdrop.File;
                film ??= isWanted && !isAtZero ? backdrop : null;
            }
            else if (isWanted || _pictureFile == backdrop.File)
            {
                PreparePicture(backdrop.File);
            }
        }

        if (_pictureFile is not null && !_shown.Any(backdrop => !backdrop.IsFilm && backdrop.File == _pictureFile))
        {
            // As with the film: it can be another one by the time that it comes back.
            _picture?.Dispose();
            (_picture, _pictureFile, _pictureSize) = (null, null, null);
        }

        if (film is not null)
        {
            PrepareFilm(film);
        }
        else if (!isAtZero)
        {
            LetGoOfFilm();
        }

        FilmSize = _film is null || (!_hasFilm && !isAtZero) ? null : FilmSize is { } last && (last.Width, last.Height) == (_film.Width, _film.Height) ? last : new BackdropSize(_film.Width, _film.Height);
    }

    /// <summary>The next frame reads the files again: they can have been changed.</summary>
    public void Reload()
    {
        LetGoOfFilm();
        _pictureFile = null;
    }

    private void LetGoOfFilm()
    {
        films?.LetGo();

        // It can be another film by the time that it comes back.
        (_filmPicture, _tooLarge) = (null, null);
    }

    /// <summary>Records the way of a new picture of the film to the graphics card.</summary>
    public void Send(CommandContext context)
    {
        if (_isSent || !_hasFilm)
        {
            return;
        }

        _isSent = true;
        var (texture, image) = (_film!, _image!);
        var rowSize = texture.Width * 4;
        var pitch = (rowSize + D3D12.TextureDataPitchAlignment - 1) / D3D12.TextureDataPitchAlignment * D3D12.TextureDataPitchAlignment;
        var most = Math.Max(PartSize / pitch, 1);
        context.Transition(texture, ResourceStates.CopyDest);
        for (var y = 0; y < texture.Height; y += most)
        {
            var rows = Math.Min(most, texture.Height - y);
            var part = context.Upload(rows * pitch, D3D12.TextureDataPlacementAlignment);
            for (var i = 0; i < rows; i++)
            {
                image.Rgba.AsSpan((y + i) * rowSize, rowSize).CopyTo(part.Bytes[(i * pitch)..]);
            }

            var layout = new PlacedSubresourceFootPrint
            {
                Offset = part.Offset, Footprint = new SubresourceFootPrint(texture.Info.Resource, (uint)texture.Width, (uint)rows, 1, (uint)pitch),
            };
            context.List.CopyTextureRegion(new TextureCopyLocation(texture.Resource, 0), 0, (uint)y, 0, new TextureCopyLocation(part.Resource, layout));
        }
    }

    /// <summary>What <see cref="Send"/> has recorded was not executed.</summary>
    public void NotSent() => _isSent = false;

    /// <summary>Draws all of them over the targets that are set.</summary>
    /// <param name="size">Of the targets.</param>
    public void Draw(CommandContext context, Vector2 size)
    {
        foreach (var backdrop in _shown)
        {
            var texture = !HasSize(backdrop) ? null : backdrop.IsFilm ? Film : _picture;
            if (texture is null)
            {
                continue;
            }

            var (width, height) = backdrop.IsFilm ? (texture.Width, texture.Height) : (PictureSize!.Width, PictureSize.Height);
            var scale = size.X / UsualWidth;
            if (Cut(backdrop.X, backdrop.Size, width, scale, size.X) is not { } across || Cut(backdrop.Y, backdrop.Size, height, scale, size.Y) is not { } down)
            {
                continue;
            }

            context.SetPipeline(backdrop.IsFilm ? _filmShaders ??= Compile(1) : _pictureShaders ??= Compile(0), backdrop.IsFilm ? FilmStates : PictureStates, Layout);
            context.SetTexture(ShaderStage.Pixel, 0, texture);
            context.SetSampler(ShaderStage.Pixel, 0, backdrop.IsFilm ? FilmSampler : PictureSampler);
            ReadOnlySpan<Vector4> corners =
            [
                new(across.From, -down.From, across.FromTexture, down.FromTexture), new(across.To, -down.From, across.ToTexture, down.FromTexture),
                new(across.From, -down.To, across.FromTexture, down.ToTexture), new(across.To, -down.To, across.ToTexture, down.ToTexture),
            ];
            context.SetVertices(corners);
            context.Draw(PrimitiveTopology.TriangleStrip, corners.Length);
        }
    }

    public void Dispose()
    {
        _film?.Dispose();
        _picture?.Dispose();
    }

    private static ShaderPair Compile(int isOpaque) =>
        new(ShaderCompiler.CompileOwn(Source, "vs", "vs_5_0"), ShaderCompiler.CompileOwn($"#define OPAQUE {isOpaque}\n{Source}", "ps", "ps_5_0"));

    /// <summary>A file can say anything. Without a size nothing is seen.</summary>
    private static bool HasSize(BackdropState backdrop) => float.IsFinite(backdrop.Size) && backdrop.Size != 0 && float.IsFinite(backdrop.X) && float.IsFinite(backdrop.Y);

    /// <summary>
    /// The part of one direction that is in the output, from -1 to 1 as Direct3D counts, with the places in the texture. What is outside is cut off here, as the graphics card does not calculate well
    /// with corners that are very far away. Below 0 the end comes before the beginning and the picture is turned by half a circle. ASSUMED: that MMD does so; it lets the size go there, but no picture of it was recorded.
    /// </summary>
    private static (float From, float To, float FromTexture, float ToTexture)? Cut(double place, double size, int pixels, double scale, double output)
    {
        const double Beside = 1;
        var (from, to) = ((place * scale) - Border, ((place + (pixels * size)) * scale) + Border);
        var (first, last) = (Math.Clamp(from, -Beside, output + Beside), Math.Clamp(to, -Beside, output + Beside));
        if (from == to || first == last)
        {
            return null;
        }

        // Half a pixel less, which the viewport adds as Direct3D 9 does.
        float Of(double at) => (float)(((at - 0.5) * 2 / output) - 1);
        float InTexture(double at) => (float)((at - from) / (to - from));
        return (Of(first), Of(last), InTexture(first), InTexture(last));
    }

    private void PrepareFilm(BackdropState backdrop)
    {
        if (films is null || backdrop.File == _tooLarge)
        {
            return;
        }

        var (image, number, problem) = films.At(backdrop.File, backdrop.Seconds);
        if (problem is not null)
        {
            warn(problem);
        }

        if (image is null)
        {
            return;
        }

        if (_film is null || (_film.Width, _film.Height) != (image.Width, image.Height))
        {
            _film?.Dispose();
            (_film, _filmPicture) = (null, null);
            try
            {
                _film = gpu.CreateTarget(image.Width, image.Height, D3D9Format.A8B8G8R8);
            }
            catch (GpuException error) when (error.Problem != GpuProblem.DeviceLost)
            {
                _tooLarge = backdrop.File;
                warn($"背景の動画「{backdrop.File}」を使えません。{error.Message}背景なしで表示します。");
                return;
            }
        }

        _isSent &= _filmPicture == (backdrop.File, number);
        (_filmPicture, _image, _hasFilm) = ((backdrop.File, number), image, true);
    }

    private void PreparePicture(string file)
    {
        if (_pictureFile == file)
        {
            PictureSize = _pictureSize;
            return;
        }

        _picture?.Dispose();
        (_picture, _pictureFile, _pictureSize) = (null, file, null);
        try
        {
            var image = ImageLoader.Load(file);
            _picture = image.Width <= PictureSide && image.Height <= PictureSide
                ? gpu.Upload(PictureSide, PictureSide, D3D9Format.A8B8G8R8,
                    [.. D3dxImage.Levels(D3dxImage.Stretch(image, PictureSide, PictureSide)).Select(level => new DdsMip(level.Width, level.Height, level.Width * 4, level.Rgba))])
                : gpu.Upload(image);
            PictureSize = _pictureSize = new BackdropSize(image.Width, image.Height);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or OutOfMemoryException or GpuException { Problem: not GpuProblem.DeviceLost })
        {
            warn($"背景の画像「{file}」を使えません。{FileProblem.Reason(error)}背景の画像なしで表示します。");
        }
    }
}
