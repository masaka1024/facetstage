using StbImageSharp;

namespace FacetStage.Formats;

/// <summary>Decodes image files to RGBA. What a file is comes from its content, so .sph, .spa and toon files work too.</summary>
public static class ImageLoader
{
    /// <summary>Loads a bmp, jpg, png, tga or gif (first frame) as 8-bit RGBA.</summary>
    public static Image Load(string path) => Decode(path, bytes =>
    {
        if (ImageCheck.IsHdr(bytes))
        {
            throw new FormatException("HDR画像は LoadHdr で読みます");
        }

        var result = ImageResult.FromMemory(ImageCheck.Validate(bytes) ? PngData.Rebuild(bytes) : bytes, ColorComponents.RedGreenBlueAlpha);
        return new Image(result.Width, result.Height, result.Data);
    });

    /// <summary>Loads a Radiance .hdr without clipping values above 1, with the numbers D3DX9 would give.</summary>
    public static FloatImage LoadHdr(string path) => Decode(path, bytes =>
    {
        if (!ImageCheck.IsHdr(bytes))
        {
            throw new FormatException("HDR画像ではありません");
        }

        return HdrReader.Read(bytes);
    });

    internal static T Decode<T>(string path, Func<byte[], T> decode)
    {
        try
        {
            return decode(WholeFile.Read(path));
        }
        catch (OutOfMemoryException error)
        {
            throw new FormatException($"画像「{path}」は大きすぎて、メモリに入りません。", error);
        }
        catch (Exception error) when (error is not (IOException or UnauthorizedAccessException) || error is EndOfStreamException)
        {
            // StbImageSharp reports bad data with various exception types.
            throw new FormatException($"画像「{path}」を読めません（{FileProblem.Reason(error).TrimEnd('。')}）。", error);
        }
    }
}
