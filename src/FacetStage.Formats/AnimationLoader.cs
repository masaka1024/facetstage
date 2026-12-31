using StbImageSharp;

namespace FacetStage.Formats;

/// <summary>The pictures of an animation, all of the same size.</summary>
/// <param name="Seconds">How long each is shown.</param>
/// <param name="Warnings">For the user.</param>
public sealed record AnimatedImage(Image[] Pictures, double[] Seconds, string[] Warnings);

/// <summary>Decodes animated GIF files. Other pictures are animations that stand still.</summary>
public static class AnimationLoader
{
    /// <summary>Bytes of all pictures together.</summary>
    private const long MostBytes = 512L << 20;

    /// <summary>
    /// UNDECIDED: what MME makes of a picture with the time 0. Taken as a tenth of a second, as browsers do; all together they must take some time.
    /// </summary>
    private const double UsualSeconds = 0.1;

    /// <exception cref="FormatException">It is no picture, or it is damaged.</exception>
    public static AnimatedImage Load(string path) => ImageLoader.Decode(path, bytes =>
    {
        if (!bytes.AsSpan().StartsWith("GIF8"u8))
        {
            // An animated PNG has this chunk before its picture.
            var isAnimated = bytes.AsSpan(0, Math.Min(bytes.Length, 1 << 16)).IndexOf("acTL"u8) > 0;
            return new AnimatedImage([ImageLoader.Load(path)], [UsualSeconds], isAnimated ? ["動くPNGには対応していません。最初の絵だけを使います。"] : []);
        }

        ImageCheck.Validate(bytes);
        var pictures = new List<Image>();
        var seconds = new List<double>();
        var warnings = new List<string>();
        using var stream = new MemoryStream(bytes);
        try
        {
            foreach (var frame in ImageResult.AnimatedGifFramesFromStream(stream, ColorComponents.RedGreenBlueAlpha))
            {
                if ((pictures.Count + 1L) * frame.Data.Length > MostBytes)
                {
                    warnings.Add($"絵が多すぎます。最初の{pictures.Count}枚だけを使います。");
                    break;
                }

                // The decoder goes on in the same array.
                pictures.Add(new Image(frame.Width, frame.Height, [.. frame.Data]));
                seconds.Add(frame.DelayInMs > 0 ? frame.DelayInMs / 1000.0 : UsualSeconds);
            }
        }
        catch (Exception error) when (pictures.Count > 0 && error is not OutOfMemoryException)
        {
            warnings.Add($"途中で壊れています。最初の{pictures.Count}枚だけを使います。");
        }

        return pictures.Count > 0 ? new AnimatedImage([.. pictures], [.. seconds], [.. warnings]) : throw new FormatException("絵がありません");
    });
}
