using System.Text;
using FacetStage.Fx;

namespace FacetStage.Tests;

/// <summary>A folder with effect files written by a test, and a shader cache in it, away from the user's own.</summary>
internal sealed class FxFiles : IDisposable
{
    private readonly TempFolder _folder = new();

    public FxFiles() => Cache = new ShaderCache(Path.Combine(_folder.Path, "cache"));

    public string Folder => _folder.Path;

    public ShaderCache Cache { get; }

    public string Write(string name, string text, Encoding? encoding = null) =>
        _folder.Write(name, (encoding ?? new UTF8Encoding(false)).GetBytes(text));

    public FxEffect Load(string text) => FxEffect.Load(Write("test.fx", text));

    public ShaderPair Compile(string text) => Compile(text, EffectCompiler.Default);

    public ShaderPair Compile(string text, EffectCompiler compiler)
    {
        var effect = Load(text);
        return PassBridge.Compile(effect, effect.Techniques[0].Passes[0], Cache, compiler);
    }

    public void Dispose() => _folder.Dispose();
}
