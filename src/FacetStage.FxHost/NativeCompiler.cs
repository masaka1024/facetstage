using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;

namespace FacetStage.FxHost;

/// <summary>The one place that calls Microsoft's compilers.</summary>
internal static unsafe class NativeCompiler
{
    /// <summary>
    /// The compiler calls itself for each level of nesting and each part of a chain (a + b + c ...), and ends the
    /// program when the stack is full. The main program limits nesting, but the length of a chain only by the size of
    /// the text; the sources of the tests need less than 64 MB. Only what is used becomes real memory.
    /// </summary>
    private const int StackSize = 256 << 20;

    public static CompilerOutput Compile(CompileRequest request) => OnLargeStack(() =>
    {
        // By its full path, so that a file of this name beside the program or an effect is never used.
        var library = NativeLibrary.Load(request.Library);
        var compile = (delegate* unmanaged[Stdcall]<byte*, nint, byte*, void*, void*, byte*, byte*, uint, uint, nint*, nint*, int>)NativeLibrary.GetExport(library, "D3DCompile");
        nint code = 0;
        nint errors = 0;
        try
        {
            int result;
            fixed (byte* source = request.Source, name = Text(request.SourceName), entry = request.Entry is null ? null : Text(request.Entry), profile = Text(request.Profile))
            {
                result = compile(source, request.Source.Length, name, null, null, entry, profile, request.Flags, 0, &code, &errors);
            }

            return new CompilerOutput(result, result >= 0 && code != 0 ? Bytes(code).ToArray() : null, Messages(Bytes(errors)));
        }
        finally
        {
            Release(code);
            Release(errors);
        }
    });

    /// <summary>Expands includes and macros. The compiler can return text and errors at the same time.</summary>
    /// <param name="library">Full path of d3dcompiler_47.dll.</param>
    public static CompilerOutput Preprocess(PreprocessRequest request, string library, Include include) => OnLargeStack(() =>
    {
        // Loaded by its full path first; the call below then finds it by its name.
        NativeLibrary.Load(library);

        // The array ends with an empty entry, as the native function wants.
        ShaderMacro[] macros = [.. request.Macros.Select(macro => new ShaderMacro(macro.Key, macro.Value)), default];
        Blob? code = null;
        Blob? errors = null;
        var result = 0;
        try
        {
            fixed (byte* bytes = request.Source)
            {
                Compiler.Preprocess((nint)bytes, (nuint)request.Source.Length, request.SourceName, macros, include, out code, out errors);
            }
        }
        catch (SharpGenException error)
        {
            result = error.ResultCode.Code;
        }

        using (code)
        using (errors)
        {
            return new CompilerOutput(result, result >= 0 ? code?.AsBytes() : null, errors is null ? "" : Messages(errors.AsSpan()));
        }
    });

    private static CompilerOutput OnLargeStack(Func<CompilerOutput> call)
    {
        CompilerOutput output = default;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    output = call();
                }
                catch (Exception caught)
                {
                    error = ExceptionDispatchInfo.Capture(caught);
                }
            },
            StackSize)
        { IsBackground = true };
        thread.Start();
        thread.Join();
        error?.Throw();
        return output;
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text + '\0');

    private static string Messages(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes).TrimEnd('\0', '\n', ' ');

    /// <summary>What an ID3DBlob holds: its methods are Release (2), GetBufferPointer (3) and GetBufferSize (4).</summary>
    private static ReadOnlySpan<byte> Bytes(nint blob)
    {
        if (blob == 0)
        {
            return [];
        }

        var methods = *(nint**)blob;
        var data = ((delegate* unmanaged[Stdcall]<nint, void*>)methods[3])(blob);
        return new ReadOnlySpan<byte>(data, checked((int)((delegate* unmanaged[Stdcall]<nint, nint>)methods[4])(blob)));
    }

    private static void Release(nint blob)
    {
        if (blob != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)blob)[2])(blob);
        }
    }
}
