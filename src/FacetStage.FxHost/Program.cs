using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;

namespace FacetStage.FxHost;

/// <summary>
/// Compiles what the main program sends, one request after the other, until standard input ends. Reads no files except
/// the compilers. When a compiler crashes, this program ends with it and the main program starts another one.
/// </summary>
internal static partial class Program
{
    private const uint NoCriticalErrorBox = 1;
    private const uint NoCrashBox = 2;

    private static int Main()
    {
        // The main program tells the user; Windows must not wait for a click.
        SetErrorMode(NoCriticalErrorBox | NoCrashBox);
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        try
        {
            while (HostProtocol.Read(input) is { } request)
            {
                var result = Answer(request.Kind, request.Contents, new Includes(input, output));
                HostProtocol.Write(output, MessageKind.Done, writer => HostProtocol.Write(writer, result));
            }

            return 0;
        }
        catch (IOException)
        {
            // The main program is gone.
            return 1;
        }
    }

    private static CompilerOutput Answer(MessageKind kind, BinaryReader contents, Includes includes)
    {
        try
        {
            using (includes)
            {
                return kind switch
                {
                    MessageKind.Compile => NativeCompiler.Compile(HostProtocol.ReadCompileRequest(contents)),
                    MessageKind.Preprocess => NativeCompiler.Preprocess(
                        HostProtocol.ReadPreprocessRequest(contents), Path.Combine(Environment.SystemDirectory, "d3dcompiler_47.dll"), includes),
                    _ => throw new InvalidDataException(),
                };
            }
        }
        catch (OutOfMemoryException)
        {
            return new CompilerOutput(CompilerOutput.OutOfMemory, null, "");
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetErrorMode(uint mode);

    /// <summary>Asks the main program for each file: only it knows which ones may be read.</summary>
    private sealed class Includes(Stream input, Stream output) : SharpGen.Runtime.CallbackBase, Include
    {
        public Stream Open(IncludeType type, string fileName, Stream? parentStream)
        {
            HostProtocol.Write(output, MessageKind.Open, writer => writer.Write(fileName));
            return HostProtocol.Read(input) switch
            {
                (MessageKind.IncludeText, var contents) => new MemoryStream(HostProtocol.ReadBytes(contents), false),
                (MessageKind.IncludeMissing, _) => throw new FileNotFoundException(fileName),
                _ => throw new EndOfStreamException(),
            };
        }

        public void Close(Stream stream)
        {
            stream.Dispose();
            HostProtocol.Write(output, MessageKind.Close);
        }
    }
}
