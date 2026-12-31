namespace FacetStage.Formats;

/// <summary>
/// Reads a .x file (an MMD accessory) as one triangle mesh, keeping its left-handed coordinates. All four forms: text, binary
/// and both compressed.
/// </summary>
public static class XReader
{
    private const int HeaderSize = 16;

    public static ModelData Read(Stream stream)
    {
        var bytes = ByteReader.ReadAll(stream, "X");
        if (bytes.Length < HeaderSize || !bytes.AsSpan(0, 4).SequenceEqual("xof "u8))
        {
            throw XTokens.Error("xファイルではありません");
        }

        var form = bytes.AsSpan(8, 4);
        var isPacked = form.SequenceEqual("tzip"u8) || form.SequenceEqual("bzip"u8);
        var isBinary = form.SequenceEqual("bin "u8) || form.SequenceEqual("bzip"u8);
        if (!isPacked && !isBinary && !form.SequenceEqual("txt "u8))
        {
            throw XTokens.Error("対応していない形式のxファイルです");
        }

        var hasDeclaredSize = true;
        if (isPacked)
        {
            bytes = XPacked.Unpack(bytes, out hasDeclaredSize);
        }

        var tokens = isBinary ? new XBinaryTokens(bytes, HeaderSize, IsDouble(bytes.AsSpan(12, 4))) : (XTokens)new XTextTokens(Cp932.Encoding.GetString(bytes), HeaderSize);
        var model = new XMeshBuilder(XDocument.Parse(tokens)).Build();
        if (!hasDeclaredSize)
        {
            model.Warnings.Add("X: 圧縮を解いた大きさが、ファイルに書かれた大きさと違います。");
        }

        return model;
    }

    /// <summary>The bits of a float, which only matter in binary files.</summary>
    private static bool IsDouble(ReadOnlySpan<byte> bits) =>
        bits.SequenceEqual("0064"u8) || (bits.SequenceEqual("0032"u8) ? false : throw XTokens.Error("対応していない形式のxファイルです"));
}
