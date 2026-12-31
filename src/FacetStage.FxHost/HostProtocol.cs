namespace FacetStage.FxHost;

/// <summary>One call of D3DCompile, without macros and includes. All text goes in and out of the compilers as UTF-8.</summary>
/// <param name="Library">Full path of the compiler.</param>
/// <param name="Entry">Null for a whole effect.</param>
internal sealed record CompileRequest(string Library, byte[] Source, string SourceName, string? Entry, string Profile, uint Flags);

/// <summary>One call of D3DPreprocess. What it includes is asked back.</summary>
internal sealed record PreprocessRequest(byte[] Source, string SourceName, KeyValuePair<string, string>[] Macros);

/// <summary>What a compiler returned: its HRESULT, the result or null when it failed, and all it had to say.</summary>
internal readonly record struct CompilerOutput(int Result, byte[]? Code, string Messages)
{
    /// <summary>E_OUTOFMEMORY</summary>
    public const int OutOfMemory = unchecked((int)0x8007000E);
}

internal enum MessageKind : byte
{
    // From the main program.
    Compile = 1,
    Preprocess,
    IncludeText,
    IncludeMissing,

    // From the host.
    Open = 0x81,
    Close,
    Done,
}

/// <summary>
/// The messages on standard input and output of the host: the number of bytes (4 bytes), then the <see cref="MessageKind"/>
/// and its contents. A request is followed by any number of Open, which the main program answers, and Close, and then Done.
/// </summary>
internal static class HostProtocol
{
    /// <summary>More than any source or result needs. A larger number, such as four letters, means that this is no message.</summary>
    private const int MaxLength = 1 << 28;

    public static void Write(Stream stream, MessageKind kind, Action<BinaryWriter>? contents = null)
    {
        using var message = new MemoryStream();
        using var writer = new BinaryWriter(message);
        writer.Write(0);
        writer.Write((byte)kind);
        contents?.Invoke(writer);
        writer.Flush();
        message.Position = 0;
        writer.Write(checked((int)message.Length) - sizeof(int));
        writer.Flush();
        stream.Write(message.GetBuffer(), 0, (int)message.Length);
        stream.Flush();
    }

    /// <summary>Null when the other side has closed the stream between two messages.</summary>
    /// <exception cref="InvalidDataException">This is no message.</exception>
    /// <exception cref="IOException">The stream ends inside a message, or cannot be read.</exception>
    public static (MessageKind Kind, BinaryReader Contents)? Read(Stream stream)
    {
        var head = new byte[sizeof(int)];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (read == 0)
        {
            return null;
        }

        var length = read == head.Length ? BitConverter.ToInt32(head) : throw new EndOfStreamException();
        if (length is < 1 or > MaxLength)
        {
            throw new InvalidDataException();
        }

        var message = new byte[length];
        stream.ReadExactly(message);
        var reader = new BinaryReader(new MemoryStream(message));
        var kind = (MessageKind)reader.ReadByte();
        return Enum.IsDefined(kind) ? (kind, reader) : throw new InvalidDataException();
    }

    public static void Write(BinaryWriter writer, CompileRequest request)
    {
        writer.Write(request.Library);
        WriteBytes(writer, request.Source);
        writer.Write(request.SourceName);
        writer.Write(request.Entry is not null);
        writer.Write(request.Entry ?? "");
        writer.Write(request.Profile);
        writer.Write(request.Flags);
    }

    public static CompileRequest ReadCompileRequest(BinaryReader reader)
    {
        var (library, source, name) = (reader.ReadString(), ReadBytes(reader), reader.ReadString());
        var (hasEntry, entry) = (reader.ReadBoolean(), reader.ReadString());
        return new CompileRequest(library, source, name, hasEntry ? entry : null, reader.ReadString(), reader.ReadUInt32());
    }

    public static void Write(BinaryWriter writer, PreprocessRequest request)
    {
        WriteBytes(writer, request.Source);
        writer.Write(request.SourceName);
        writer.Write(request.Macros.Length);
        foreach (var (name, value) in request.Macros)
        {
            writer.Write(name);
            writer.Write(value);
        }
    }

    public static PreprocessRequest ReadPreprocessRequest(BinaryReader reader)
    {
        var (source, name) = (ReadBytes(reader), reader.ReadString());
        var macros = new KeyValuePair<string, string>[reader.ReadInt32()];
        for (var i = 0; i < macros.Length; i++)
        {
            macros[i] = new(reader.ReadString(), reader.ReadString());
        }

        return new PreprocessRequest(source, name, macros);
    }

    public static void Write(BinaryWriter writer, CompilerOutput output)
    {
        writer.Write(output.Result);
        writer.Write(output.Code is not null);
        WriteBytes(writer, output.Code ?? []);
        writer.Write(output.Messages);
    }

    public static CompilerOutput ReadOutput(BinaryReader reader)
    {
        var (result, hasCode, code) = (reader.ReadInt32(), reader.ReadBoolean(), ReadBytes(reader));
        return new CompilerOutput(result, hasCode ? code : null, reader.ReadString());
    }

    public static void WriteBytes(BinaryWriter writer, byte[] bytes)
    {
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    public static byte[] ReadBytes(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        var rest = reader.BaseStream.Length - reader.BaseStream.Position;
        return length >= 0 && length <= rest ? reader.ReadBytes(length) : throw new InvalidDataException();
    }
}
