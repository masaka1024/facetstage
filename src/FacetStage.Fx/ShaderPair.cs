using System.Buffers.Binary;
using System.Security.Cryptography;

namespace FacetStage.Fx;

public enum ShaderStage { Vertex, Pixel }

public enum TextureKind { Texture2D, Cube, Volume }

/// <summary>One texture a shader reads, with the sampler it reads it through.</summary>
/// <param name="TextureRegister">n of tn in the stage.</param>
/// <param name="SamplerRegister">n of sn in the stage; not always the same number.</param>
/// <param name="Sampler">Name of the sampler variable, with "[n]" for an array element.</param>
/// <param name="Texture">Name of the texture parameter; null when the application chooses the texture.</param>
/// <param name="ApplicationRegister">When the application chooses: n of "register(sn)" in the effect, or -1.</param>
/// <param name="Said">Which of the states the effect names.</param>
public sealed record TextureSlot(
    ShaderStage Stage, int TextureRegister, int SamplerRegister, string Sampler, string? Texture, SamplerStates States,
    TextureKind Kind = TextureKind.Texture2D, int ApplicationRegister = -1, SamplerParts Said = SamplerParts.None);

/// <summary>
/// A vertex and a pixel shader as SM5.0 bytecode (DXBC from d3dcompiler_47), and what they need to be bound. An
/// empty <see cref="Ps"/> writes depth and stencil only.
/// </summary>
public sealed class ShaderPair
{
    public ShaderPair(byte[] vs, byte[] ps)
    {
        Vs = vs;
        Ps = ps;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, vs.Length);
        hash.AppendData(length);
        hash.AppendData(vs);
        hash.AppendData(ps);
        Identity = Convert.ToHexString(hash.GetHashAndReset());
    }

    public byte[] Vs { get; }

    public byte[] Ps { get; }

    /// <summary>The struct Varyings in HLSL that goes from one to the other, for a shader in between; null when nobody said.</summary>
    public string? Varyings { get; init; }

    /// <summary>A hash of both bytecodes: the same shaders have the same identity in every run.</summary>
    public string Identity { get; }

    public ConstantLayout VsConstants { get; init; } = ConstantLayout.Empty;

    public ConstantLayout PsConstants { get; init; } = ConstantLayout.Empty;

    /// <summary>The textures of both stages.</summary>
    public TextureSlot[] Textures { get; init; } = [];

    /// <summary>
    /// Whether the pixel shader does the alpha test. It then needs <see cref="PassBridge.AlphaTestConstants"/> in
    /// register <see cref="PassBridge.AlphaTestRegister"/>.
    /// </summary>
    public bool HasAlphaTest { get; init; }
}
