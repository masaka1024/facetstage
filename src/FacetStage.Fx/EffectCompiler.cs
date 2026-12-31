using System.Diagnostics;
using FacetStage.FxHost;

namespace FacetStage.Fx;

/// <summary>
/// The compiler for Direct3D 9 effects ("fx_2_0"). d3dcompiler_43.dll gives the same bytecode as the D3DX9 that MME
/// uses. It comes with the old DirectX runtime, which MMD needs too, but not with Windows itself; without it
/// d3dcompiler_47.dll does the work, whose calculations can differ in the last bits.
/// </summary>
internal sealed class EffectCompiler
{
    /// <summary>D3DCOMPILE_ENABLE_BACKWARDS_COMPATIBILITY, as MME compiles: gives the bytecode recorded in MMD.</summary>
    private const uint Flags = 0x1000;

    private static readonly Lazy<EffectCompiler> LazyDefault = new(() => Best(ShaderHostClient.Default));

    private readonly string _path;

    private EffectCompiler(string path, ShaderHostClient hosts)
    {
        _path = path;
        Hosts = hosts;
        Version = $"{Path.GetFileName(path).ToUpperInvariant()} {FileVersionInfo.GetVersionInfo(path).FileVersion}";
    }

    public static EffectCompiler Default => LazyDefault.Value;

    /// <summary>Where it runs.</summary>
    public ShaderHostClient Hosts { get; }

    /// <summary>Identifies the library: another one may give other bytecode.</summary>
    public string Version { get; }

    /// <summary>The older library, or the one of Windows.</summary>
    /// <param name="hosts">Where it runs.</param>
    public static EffectCompiler Best(ShaderHostClient hosts) =>
        Find("D3DCompiler_43.dll", hosts) ?? Find("d3dcompiler_47.dll", hosts) ?? throw new DllNotFoundException("d3dcompiler_47.dll がWindowsにありません。");

    /// <summary>The library of this name from the system folder, or null.</summary>
    /// <param name="hosts">Where it runs; by default the hosts of the program.</param>
    public static EffectCompiler? Find(string name, ShaderHostClient? hosts = null)
    {
        var path = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(path) ? new EffectCompiler(path, hosts ?? ShaderHostClient.Default) : null;
    }

    /// <summary>The source is UTF-8 and expanded; its places are those of its #line directives.</summary>
    /// <exception cref="ShaderHostException">The compiler crashed or reached a limit.</exception>
    /// <exception cref="OperationCanceledException"/>
    public CompilerOutput Compile(byte[] source, CancellationToken cancel = default) =>
        Hosts.Compile(new CompileRequest(_path, source, "facetstage", null, "fx_2_0", Flags), cancel);
}
