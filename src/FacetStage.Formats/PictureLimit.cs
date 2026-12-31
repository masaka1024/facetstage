namespace FacetStage.Formats;

/// <summary>How large one level of a picture may be, whatever file it comes from.</summary>
public static class PictureLimit
{
    /// <summary>DX12 wants every row to start at a multiple of this.</summary>
    private const int RowAlignment = 256;

    /// <summary>
    /// Whether the level, with its rows as DX12 wants them, stays just below 2 GB: more fits neither into an array nor into one
    /// upload. Only pictures with floats reach this: 16384x8192 is too large with 16 bytes per pixel.
    /// </summary>
    public static bool Allows(long rowBytes, long rows) =>
        ((rowBytes + RowAlignment - 1) / RowAlignment * RowAlignment * (rows - 1)) + rowBytes <= Array.MaxLength;
}
