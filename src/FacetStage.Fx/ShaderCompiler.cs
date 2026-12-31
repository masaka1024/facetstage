using System.Diagnostics;
using System.Text;
using FacetStage.FxHost;
using Vortice.D3DCompiler;

namespace FacetStage.Fx;

/// <summary>d3dcompiler_47.dll, which is part of Windows, run by <see cref="ShaderHostClient"/>. All text goes in and out as UTF-8.</summary>
internal static class ShaderCompiler
{
    /// <summary>
    /// The compatibility flag makes the compiler accept shader model 3 source. The optimisation level is the
    /// default, as in D3DX. Level 0 brought nothing with ray-mmd: 4.8 instead of 4.9 seconds for all its passes, and
    /// SSDO, SSR and lighting equally fast on the GPU.
    /// </summary>
    public const ShaderFlags Flags = ShaderFlags.EnableBackwardsCompatibility;

    private static readonly string Library = Path.Combine(Environment.SystemDirectory, "d3dcompiler_47.dll");

    private static readonly Lazy<string> LazyVersion = new(() => FileVersionInfo.GetVersionInfo(Library).FileVersion ?? "");

    /// <summary>Identifies the compiler itself: another version may give other bytecode. Read from the file, without loading it.</summary>
    public static string Version => LazyVersion.Value;

    /// <param name="hosts">Where it runs; by default the hosts of the program.</param>
    /// <exception cref="ShaderHostException">The compiler crashed or reached a limit.</exception>
    /// <exception cref="OperationCanceledException"/>
    public static CompilerOutput Compile(byte[] source, string sourceName, string entry, string profile, ShaderFlags flags = Flags, ShaderHostClient? hosts = null, CancellationToken cancel = default) =>
        (hosts ?? ShaderHostClient.Default).Compile(new CompileRequest(Library, source, sourceName, entry, profile, (uint)flags), cancel);

    /// <summary>Where the program's own shaders are kept. Only a test takes another place, so that it does not write into that of the user.</summary>
    internal static ShaderCache OwnCache { get; set; } = ShaderCache.Default;

    /// <summary>For the program's own shaders, where a failure is a bug.</summary>
    public static byte[] CompileOwn(string source, string entry, string profile)
    {
        const string name = "FacetStage.hlsl";
        try
        {
            return OwnCache.Get(ShaderCache.Key(source, entry, profile, Version, $"{(uint)Flags}"), () =>
            {
                var output = Compile(Encoding.UTF8.GetBytes(source), name, entry, profile);
                return output.Code ?? throw new InvalidOperationException($"内蔵シェーダーを変換できません。{output.Messages}");
            });
        }
        catch (ShaderHostException error)
        {
            throw new FxException(name, 0, $"内蔵シェーダーを変換できません（{error.Message}）。", error);
        }
    }
}
