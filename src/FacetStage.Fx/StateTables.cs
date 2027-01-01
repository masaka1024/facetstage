namespace FacetStage.Fx;

/// <param name="Value">The number of a word such as TRUE or SRCALPHA; null when it is not one for this state.</param>
/// <param name="Accepts">Whether a number is a possible value.</param>
internal sealed record RenderStateDefinition(
    string Name, Func<string, double?> Value, Func<double, bool> Accepts, Func<RenderStates, double, RenderStates> Set);

/// <param name="Set">Gets one number, or four for a colour; null when they mean nothing.</param>
internal sealed record SamplerStateDefinition(string Name, Func<string, double?> Value, Func<SamplerStates, double[], SamplerStates?> Set);

internal static class StateValues
{
    public static double? NoWords(string word) => null;

    /// <summary>The names in the enums are those of Direct3D 9.</summary>
    public static double? Word<T>(string word) where T : struct, Enum =>
        !char.IsAsciiDigit(word[0]) && Enum.TryParse<T>(word, true, out var value) ? Convert.ToInt32(value) : null;

    public static bool Known<T>(double value) where T : struct, Enum =>
        value == Math.Truncate(value) && Math.Abs(value) < 1000 && Enum.IsDefined(typeof(T), (int)value);

    public static T To<T>(double value) where T : struct, Enum => (T)Enum.ToObject(typeof(T), (int)value);

    /// <summary>D3D9 states are 32-bit patterns: -1 is 0xFFFFFFFF.</summary>
    public static uint Bits(double value) => unchecked((uint)(long)Math.Clamp(value, int.MinValue, uint.MaxValue));
}

/// <summary>The render states of Direct3D 9 that DX12 can follow.</summary>
internal static class RenderStateTable
{
    private static readonly Dictionary<string, RenderStateDefinition> Definitions = new RenderStateDefinition[]
    {
        Choice<D3D9Cull>("CULLMODE", (states, value) => states with { CullMode = value }),
        Choice<D3D9Fill>("FILLMODE", (states, value) => states with { FillMode = value }),
        new("ZENABLE", word => word.Equals("USEW", StringComparison.OrdinalIgnoreCase) ? 2 : null, _ => true, (states, value) => states with { ZEnable = value != 0 }),
        Switch("ZWRITEENABLE", (states, value) => states with { ZWriteEnable = value }),
        Choice<D3D9Compare>("ZFUNC", (states, value) => states with { ZFunc = value }),
        Number("DEPTHBIAS", (states, value) => states with { DepthBias = value }),
        Number("SLOPESCALEDEPTHBIAS", (states, value) => states with { SlopeScaleDepthBias = value }),
        Switch("STENCILENABLE", (states, value) => states with { StencilEnable = value }),
        Choice<D3D9StencilOp>("STENCILFAIL", (states, value) => states with { StencilFail = value }),
        Choice<D3D9StencilOp>("STENCILZFAIL", (states, value) => states with { StencilZFail = value }),
        Choice<D3D9StencilOp>("STENCILPASS", (states, value) => states with { StencilPass = value }),
        Choice<D3D9Compare>("STENCILFUNC", (states, value) => states with { StencilFunc = value }),
        Bits("STENCILREF", (states, value) => states with { StencilRef = value }),
        Bits("STENCILMASK", (states, value) => states with { StencilMask = value }),
        Bits("STENCILWRITEMASK", (states, value) => states with { StencilWriteMask = value }),
        Switch("TWOSIDEDSTENCILMODE", (states, value) => states with { TwoSidedStencilMode = value }),
        Choice<D3D9StencilOp>("CCW_STENCILFAIL", (states, value) => states with { CcwStencilFail = value }),
        Choice<D3D9StencilOp>("CCW_STENCILZFAIL", (states, value) => states with { CcwStencilZFail = value }),
        Choice<D3D9StencilOp>("CCW_STENCILPASS", (states, value) => states with { CcwStencilPass = value }),
        Choice<D3D9Compare>("CCW_STENCILFUNC", (states, value) => states with { CcwStencilFunc = value }),
        Switch("ALPHABLENDENABLE", (states, value) => states with { AlphaBlendEnable = value }),
        Choice<D3D9Blend>("SRCBLEND", (states, value) => states with { SrcBlend = value }),
        Choice<D3D9Blend>("DESTBLEND", (states, value) => states with { DestBlend = value }),
        Choice<D3D9BlendOp>("BLENDOP", (states, value) => states with { BlendOp = value }),
        Switch("SEPARATEALPHABLENDENABLE", (states, value) => states with { SeparateAlphaBlendEnable = value }),
        Choice<D3D9Blend>("SRCBLENDALPHA", (states, value) => states with { SrcBlendAlpha = value }),
        Choice<D3D9Blend>("DESTBLENDALPHA", (states, value) => states with { DestBlendAlpha = value }),
        Choice<D3D9BlendOp>("BLENDOPALPHA", (states, value) => states with { BlendOpAlpha = value }),
        Bits("BLENDFACTOR", (states, value) => states with { BlendFactor = value }),
        ColorWrite("COLORWRITEENABLE", (states, value) => states with { ColorWriteEnable = value }),
        ColorWrite("COLORWRITEENABLE1", (states, value) => states with { ColorWriteEnable1 = value }),
        ColorWrite("COLORWRITEENABLE2", (states, value) => states with { ColorWriteEnable2 = value }),
        ColorWrite("COLORWRITEENABLE3", (states, value) => states with { ColorWriteEnable3 = value }),
        Switch("ALPHATESTENABLE", (states, value) => states with { AlphaTestEnable = value }),
        Bits("ALPHAREF", (states, value) => states with { AlphaRef = value }),
        Choice<D3D9Compare>("ALPHAFUNC", (states, value) => states with { AlphaFunc = value }),
        Switch("SRGBWRITEENABLE", (states, value) => states with { SrgbWriteEnable = value }),
        Switch("SCISSORTESTENABLE", (states, value) => states with { ScissorTestEnable = value }),
        Switch("MULTISAMPLEANTIALIAS", (states, value) => states with { MultisampleAntialias = value }),
        Bits("MULTISAMPLEMASK", (states, value) => states with { MultisampleMask = value }),
    }.ToDictionary(definition => definition.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>States that change nothing when a pass has its own shaders, so nobody needs to hear about them.</summary>
    private static readonly HashSet<string> NoEffect = new(StringComparer.OrdinalIgnoreCase)
    {
        "LIGHTING", "SPECULARENABLE", "DITHERENABLE", "LASTPIXEL", "CLIPPING", "COLORVERTEX", "LOCALVIEWER",
        "NORMALIZENORMALS", "AMBIENT", "TEXTUREFACTOR", "VERTEXBLEND", "INDEXEDVERTEXBLENDENABLE",
    };

    public static RenderStateDefinition? Find(string name) => Definitions.GetValueOrDefault(name);

    public static bool HasNoEffect(string name) => NoEffect.Contains(name);

    private static RenderStateDefinition Switch(string name, Func<RenderStates, bool, RenderStates> set) =>
        new(name, StateValues.NoWords, _ => true, (states, value) => set(states, value != 0));

    private static RenderStateDefinition Number(string name, Func<RenderStates, float, RenderStates> set) =>
        new(name, StateValues.NoWords, double.IsFinite, (states, value) => set(states, (float)value));

    private static RenderStateDefinition Bits(string name, Func<RenderStates, uint, RenderStates> set) =>
        new(name, StateValues.NoWords, double.IsFinite, (states, value) => set(states, StateValues.Bits(value)));

    private static RenderStateDefinition Choice<T>(string name, Func<RenderStates, T, RenderStates> set) where T : struct, Enum =>
        new(name, StateValues.Word<T>, StateValues.Known<T>, (states, value) => set(states, StateValues.To<T>(value)));

    private static RenderStateDefinition ColorWrite(string name, Func<RenderStates, uint, RenderStates> set) =>
        new(
            name,
            word => word.ToUpperInvariant() switch { "RED" => 1, "GREEN" => 2, "BLUE" => 4, "ALPHA" => 8, _ => null },
            double.IsFinite,
            (states, value) => set(states, StateValues.Bits(value) & 0xF));
}

/// <summary>The sampler states of Direct3D 9.</summary>
internal static class SamplerStateTable
{
    private static readonly Dictionary<string, SamplerStateDefinition> Definitions = new SamplerStateDefinition[]
    {
        Choice<D3D9Address>("ADDRESSU", (states, value) => states with { AddressU = value }),
        Choice<D3D9Address>("ADDRESSV", (states, value) => states with { AddressV = value }),
        Choice<D3D9Address>("ADDRESSW", (states, value) => states with { AddressW = value }),
        Choice<D3D9Filter>("MAGFILTER", (states, value) => states with { MagFilter = value }),
        Choice<D3D9Filter>("MINFILTER", (states, value) => states with { MinFilter = value }),
        Choice<D3D9Filter>("MIPFILTER", (states, value) => states with { MipFilter = value }),
        // Not a state of Direct3D 9: the effect compiler makes the three above of it.
        Choice<D3D9Filter>("FILTER", (states, value) => states with { MagFilter = value, MinFilter = value, MipFilter = value }),
        One("MIPMAPLODBIAS", (states, value) => states with { MipMapLodBias = (float)value }),
        One("MAXMIPLEVEL", (states, value) => states with { MaxMipLevel = (int)value }),
        One("MAXANISOTROPY", (states, value) => states with { MaxAnisotropy = (int)value }),
        One("SRGBTEXTURE", (states, value) => states with { SrgbTexture = value != 0 }),
        new("BORDERCOLOR", StateValues.NoWords, (states, values) => Color(values) is { } color ? states with { BorderColor = color } : null),
    }.ToDictionary(definition => definition.Name, StringComparer.OrdinalIgnoreCase);

    public static SamplerStateDefinition? Find(string name) => Definitions.GetValueOrDefault(name);

    private static SamplerStateDefinition One(string name, Func<SamplerStates, double, SamplerStates> set) =>
        new(name, StateValues.NoWords, (states, values) => values is [>= int.MinValue and <= int.MaxValue and var value] ? set(states, value) : null);

    private static SamplerStateDefinition Choice<T>(string name, Func<SamplerStates, T, SamplerStates> set) where T : struct, Enum =>
        new(name, StateValues.Word<T>, (states, values) => values is [var value] && StateValues.Known<T>(value) ? set(states, StateValues.To<T>(value)) : null);

    /// <summary>0xAARRGGBB as one number, or red, green, blue and alpha from 0 to 1.</summary>
    private static uint? Color(double[] values) => values switch
    {
        [var bits] => StateValues.Bits(bits),
        [var red, var green, var blue, var alpha] => (Channel(alpha) << 24) | (Channel(red) << 16) | (Channel(green) << 8) | Channel(blue),
        _ => null,
    };

    private static uint Channel(double value) => (uint)Math.Round(Math.Clamp(value, 0, 1) * 255);
}
