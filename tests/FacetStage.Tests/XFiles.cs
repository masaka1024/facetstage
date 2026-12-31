using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace FacetStage.Tests;

/// <summary>Writes the binary form of .x from its documented tokens: a number of two bytes says what follows.</summary>
internal sealed class XBinary
{
    private readonly MemoryStream _stream = new();
    private readonly BinaryWriter _writer;
    private readonly bool _isDouble;

    /// <param name="isDouble">Floats of 64 bits, which the header says with "0064".</param>
    public XBinary(bool isDouble = false)
    {
        _isDouble = isDouble;
        _writer = new BinaryWriter(_stream);
        _writer.Write(isDouble ? "xof 0303bin 0064"u8 : "xof 0303bin 0032"u8);
    }

    public byte[] File => _stream.ToArray();

    public XBinary Token(int token)
    {
        _writer.Write((ushort)token);
        return this;
    }

    public XBinary Raw(params byte[] bytes)
    {
        _writer.Write(bytes);
        return this;
    }

    public XBinary Name(string name) => Counted(1, Encoding.GetEncoding(932).GetBytes(name));

    /// <summary>A string and the semicolon behind it.</summary>
    public XBinary Text(string text) => Counted(2, Encoding.GetEncoding(932).GetBytes(text)).Token(20);

    public XBinary Int(int value)
    {
        Token(3);
        _writer.Write(value);
        return this;
    }

    public XBinary Ints(params int[] values)
    {
        Token(6);
        _writer.Write(values.Length);
        Array.ForEach(values, _writer.Write);
        return this;
    }

    public XBinary Floats(params float[] values)
    {
        Token(7);
        _writer.Write(values.Length);
        foreach (var value in values)
        {
            if (_isDouble)
            {
                _writer.Write((double)value);
            }
            else
            {
                _writer.Write(value);
            }
        }

        return this;
    }

    public XBinary Guid() => Token(5).Raw([.. Enumerable.Range(0, 16).Select(i => (byte)i)]);

    public XBinary Open(string type, string? name = null)
    {
        Name(type);
        return (name is null ? this : Name(name)).Token(10);
    }

    public XBinary Close() => Token(11);

    private XBinary Counted(int token, byte[] bytes)
    {
        Token(token);
        _writer.Write(bytes.Length);
        _writer.Write(bytes);
        return this;
    }
}

/// <summary>The compressed forms of .x, and files that Microsoft's own library wrote.</summary>
internal static class XFiles
{
    /// <summary>Packs a text or binary file in blocks of up to 32 KB that do not refer to each other.</summary>
    public static byte[] Compress(byte[] file, int blockSize = 32768)
    {
        var kind = file.AsSpan(8, 4).SequenceEqual("txt "u8) ? "tzip"u8 : "bzip"u8;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(file.AsSpan(0, 8));
        writer.Write(kind);
        writer.Write(file.AsSpan(12, 4));
        writer.Write(file.Length);
        for (var at = 16; at < file.Length; at += blockSize)
        {
            var size = Math.Min(blockSize, file.Length - at);
            Block(writer, size, Deflate(file.AsSpan(at, size)));
        }

        return stream.ToArray();
    }

    /// <summary>A few hundred kilobytes that unpack to as many blocks of 32 KB of spaces as wanted.</summary>
    public static byte[] Bomb(int blocks, int declared)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("xof 0303tzip0032"u8);
        writer.Write(declared);
        var block = Deflate(Enumerable.Repeat((byte)' ', 32768).ToArray());
        for (var i = 0; i < blocks; i++)
        {
            Block(writer, 32768, block);
        }

        return stream.ToArray();
    }

    /// <summary>What the header of a compressed file says about its size.</summary>
    public static byte[] Declare(byte[] file, int size)
    {
        var copy = (byte[])file.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(16), size);
        return copy;
    }

    public static void Block(BinaryWriter writer, int size, byte[] packed)
    {
        writer.Write((ushort)size);
        writer.Write((ushort)(packed.Length + 2));
        writer.Write("CK"u8);
        writer.Write(packed);
    }

    public static byte[] Deflate(ReadOnlySpan<byte> bytes)
    {
        var stream = new MemoryStream();
        using (var deflate = new DeflateStream(stream, CompressionLevel.Optimal, true))
        {
            deflate.Write(bytes);
        }

        return stream.ToArray();
    }

    // Two triangles of my own, loaded and saved with D3DXSaveMeshToX of d3dx9_43.dll. "Long" has them 1300 times: more than one
    // block, and the later blocks refer to the earlier ones.
    public const string QuadBinary = """
        eG9mIDAzMDNiemlwMDAzMh0IAAANCL8CQ0udVb9vEzEUdtKStA1cGpSBjW4oDEilZGAgSduoKBItUoGOICdxW0uXu+C7pCliCAxITDDAXwADqAOMbMxMGZBAYqKCv4CBFfz8I+dzLqjClRX7/L3vfX
        7v+fU8SqEMQmiHtEKfLaBT6O7R42vfmqPC0VW09O7+z5WLHJHiiEER6eVhtHxQRDkEJHN8s0mC/Q3cIkBzz6IpccxZjvEAsENYSAYNr01bJCiiKwhOC/x01z50pprlkXY9q1yD23qC23mwB1vtzbyy
        VN5Xp44NBy8lZSA0KALzuinuV0oX9hEUjB0uH/7ySmxOGW75rIPdADSvV3/9ftIfFZ5to9pK+cWrkuL3FGZSchZO5aFjgbXg01pFjCQuO6dkb0VUtlkUZTBd933WDi63RaQt1boielFx9LVtQbm9TQ
        ZhjxFJAyS1hKs7ICGGjLRrASl0hu9CE+Qkmkb654W567Pt62ur4Pt7/U/5oRu/wAwHMdKWV4Cs7jFCPLmFMmu6PRIdYre7j+PxkfxA/8g7/lwe/A+98aBwSBjFLvBtWpVt3UhuIZviU+Si6x8Qvo0L
        lPELuqTVczFTFkkQ0qFBQPua1K7mRZVYLfQGDUIQu5aQ1wVIjgYGVpXyR00GUS/Qlak+OwlQ+bjicZqMkhaa5yhVGBvUJR7uiC51/PzC60UjScuKcFdhdDLOiccH3afe67q0hUPqe6oRAU/jzpcPn7
        6+bDwd3Xr75v3yj/ETHvc43eG8m4zuUQ+7ZkOCQ3jTNGp6prUsYrPRZcT7gn1WBMYYVfkzrMr1UM+K+gajkhHVkuZzRn1KWXu9TuhY050PP55kfXLnuem9wxQxh+wxrManpEqu1oxgSaup5dgPMCvi
        YMRQx3pVxhbWNdhX0JglsejSItN4qXmp2elCXnNTfZn+Yn4nhmT5d5VmxL+QWTXtsAPDXw==
        """;

    public const string QuadText = """
        eG9mIDAzMDN0emlwMDAzMmsKAABbCsMCQ0u1VE1vozAQvUfKf0A9h8jYfCqrlbobtarUbaVu1T1EPRgwLRKByJBuuqv892LsGBucJoddDsj2vJn3Zjye6aQh602BG2I9kaSpqPV3OrG+oDSEOPaI7c
        MU246TZDaOUWQDAAHOAoe4CH1tgVe395eP1m4hl+/98k+73E8nCsMPUr9e4YRoHNkpjuWv+4elVTLHJ0Ibsrsp0zwhNWPClOJ3gciGgNXY59moSdXjumfqYXF1GaKAb8KwkhDGqqah+MiSMPVCMcev
        5vP5s0ntXUXXuKi56MzPIMpcZAd+6HPRYebBVrQLEEJe5GJVtPAdaS75+eoAGCoe+Wm67w7eCnRc6e9VRdMapppw95Rw3kvbvq3ejFf4SHbNlhLOoTGAM0ujRegTlaob1b7S4aZki4o+XH+7FL3lZW
        2uBNh+EiQns6Uk7fN9oYSU/TYutqTf4WLzio+Sc+4UEccnoWMHIfL+Bfeg+u2P5rjQHlF66hH19WEN1O16nk31m3RbmUi9Icm2wFQCpYWs87rO3/oQR9/NQehtXjdah8AzO+QQoB48jna2kJ15HgnT
        SsXx1y3Ldl7JRhmJ/rvKC1LitRip2IVBBAi7agd8ktDPx4ebu2srE86jO+Uzc7ndFHmCm7wqxfjkLHGY+p7nRnYaJJHtRpFnh1FL5SEc4TAGyCFq2ZRxLU7uaf6Sl7gYj1AOyA/zezi1pxM5rl3mBO
        ag+xbKwuOLmWp2jGbHYIbe2KwEdzr7gnFD9kMLMHNmsMOzNZwhZmx3w0nNBRsU25Jn9v8BnYZOuSZd1W7tpf7xUD2ahc6sC3JOHANVXc8+eq9COP8DHoMXWx9ClvHqhh3QRbHCw3m3k/cvUWAeeApc
        dgAwie8gpofZfhfYiufxenPBA+3Zf28Ub+ra4clCR+o7o7YzAHtZ/k/fv+gBV72G7g9FK/Ew+w8=
        """;

    public const string LongBinary = """
        eG9mIDAzMDNiemlwMDAzMjLRAAAAgJ4CQ0vt0zFv00AUwPELhZa2kBKUgQ3Glg1KBgbaUiJQJSqkAh1BbnK0llwn2E4IiKEwIDGxwAdALKAOMPIVmDoggcQEgk/AwAr3fD7smLCw8m9V1effu3fvzv
        eOq4oaV0qt61bSiabUAXVj9+G5Txt7td2z6sTr29/mT5qIiokY1JV7vJs/3quraSVJDprBqo63LnotLWlultLMmZijJiaUgHUdJXqwErb9lo7r6owSrRm9VcbqX6fNKLf0/mxpWbY5YtlJmS9z3WrF
        LdvK+5lWy+Gyylw2Ia0hS1DcbsWsa0tP5+ehMrlqypffmcI5Xeh0onZ8up0WvPj9x6P+Xu3Jmlqabzx94Q62l59x3220li16TQ+SXqRtGkmyVEoiFVeljKHIvHJXQEUdNqOkGFQdOTU/7Ml0etCJ1i
        4tn5e1Pzd/Nu4HwxsYM0GRbtstyOFsRlqHdihfayPo6Ry9oLvl1YfOx+aX9A/CL+8bg39JX7iXXqIj3wsk32rpgpR2ZIfyLdNX+RLdzh1thsMF2vOLu7rVC7womzEqRG/7cez3XdLypTiSfVhX6GU/
        TqTY5RHfdUo+jguM7e085K6c6Q09yFtqOttL9ro6ItTe0eFz+vOUXKHH0r6RLmz2uoHf8hK/E2YNKQWvXP/w9t3HZyuP966+evnm1Ne5LHP4u9ddp4dXIn/TD72g2JiCEwb9vPmLs+0tLDb8eNogMp
        5Id1b4WbT/dhbt8477W8jeyc/CuHo+q9SsOdOx7JXk26fysXvGcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzHcRzH
        cRzHcRzHcRzHcRzHcRzH/wv/BSJR1QBDS+3asUrDUBSA4VMoraSLbj6C+BIddBHsJu6hvWCgNJLcQkcf3ZumARU3Hb8Pbgj5k5tkP/5f13Vd13Vd13Vd13Vd13Vd13Vd13Vd13Vd13Vd1//QZ3FTjp
        vUv72kUz526aFtu11fxeL8yLysZVzFTx/r7ytiVe6/vmy1qXPqmnr/3PR52Om+Gj/grgoAAAAAAAAAAACAfzeLYdpxmmCsYhmrMay/rMlv18r9wyzkbTl7TV1Op8fj+77Z1rlpD0+HXbNN5+nKRenz
        yxrfGzENZQ47fAI=
        """;

    public const string LongText = """
        eG9mIDAzMDN0emlwMDAzMoe+AAAAgIUCQ0vt1Mtum0AUgOG9Jb+DH8BYwAAGuaqUJkpVKZWlKEoWVhZjGBIkYizArtOq714wmIvtyll0Vf1ZOMM3l3POMMxwkKu3dSxzNXpUfp6ko1/DweiTCFxTLm
        2lOWYgNcPwQ00uhafpuqnLcGooS4jPxcDbu/nVw2g3a5rvbfNn0fw9HHQifFfZ6630VS9GeCnGzdP8/ma0Kic+qjRXu2+rIPJVVkaSaSrf6xHh8YDF6Zznszl187GsD+ZTrttPo97Abd2xaIaUUbtl
        dOY0W1JmX2dcjV9MJpPn42yvkyQNMjOoMg6d0BRhkfHUcZ0qYze0zSJjSxdC2J4lO29p076a7dlteFC7fJOqKkYvgn4pQl1cb4W2yCbrvNu/6A8/fTXXSZyk91+/XNXvxw6LWpWuOf7Uv1htqoK23p
        dUqVX7uIw3qn2S8fpV/jV4FTsQynCUa2hTV9j/IvbR7hc/aSTj3kEMLh3Edn/Kw7N/auOskx9q/9gUkq2Vv4ll2gxsetRblGXRtl3i7Nkrj8gh0bsoy3snxPzgCTkskB19EsX3qXbnv+m6a9EdV30h
        zbZ9bMtOKqquhpvNOo58mUfJqr4lqsqWbuDYtuVpwdT3NMvzbM31ioVtIT3pLnVhqG5lnVuplnkavUQrGZ/eFNWA6HBNHV9Ow0FzK1nlJH2i7/9mnYZdNcbdbuNst3Gm27RPuzuLG/v+WRnbdIpG8V
        /M9LExNvdTyrY5Fk0bx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3Ecx3H8P/I/dz60AENL
        7d1NCoJAGIDhq8wBIpx+Vm3bdIH2YS6EsAiDNt49GlO0jHatns2DfDgOHuDlS/+1ea6c/rICvt1APbGCejYax9E4/hj3x57fbvrbP7aLh5gu73ZQh2xGkiRJkiRJkiRJkiRJkiRJkiRJkiRJkn+3bb
        JDl0SHlEOHbL7uCurPh0FTPSizf517ez2bbLRD04fa++JaF/ft7XIq80NdnqtddSzzYlSLrwa1dkwukstX7908AA==
        """;
}
