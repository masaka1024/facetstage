namespace FacetStage.Formats;

/// <summary>An 8-bit RGBA image: rows top to bottom, 4 bytes per pixel.</summary>
public record Image(int Width, int Height, byte[] Rgba);

/// <summary>A floating point RGBA image: rows top to bottom, 4 floats per pixel.</summary>
public record FloatImage(int Width, int Height, float[] Rgba);
