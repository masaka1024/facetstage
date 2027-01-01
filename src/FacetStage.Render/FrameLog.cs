using System.Text.Json;
using System.Text.Json.Nodes;
using System.Numerics;
using System.Runtime.InteropServices;
using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>What a frame drew, in order, for comparing it with a frame.json recorded from MMD.</summary>
public sealed class FrameLog
{
    /// <summary>D3D9 has this many float registers in the recordings.</summary>
    private const int LoggedRegisters = 32;

    private readonly List<LogEvent> _events = [];

    public IReadOnlyList<LogEvent> Events => _events;

    public IEnumerable<LogDraw> Draws => _events.OfType<LogDraw>();

    internal void Clear() => _events.Clear();

    internal void Add(LogEvent entry) => _events.Add(entry);

    /// <summary>
    /// In the form of tools/recorder. Additional fields are "effect", "technique" and "pass"; fields that have no
    /// meaning here (vertex declaration, shader hashes, d3dMaterial) are missing. Constants are those of the
    /// registers the shader has; the ones after that are not listed, where a recording shows what an earlier draw left.
    /// </summary>
    /// <param name="dumps">What <see cref="FrameRenderer.Render"/> gave for the same frame, to be listed too.</param>
    public string ToJson(IReadOnlyList<TargetDump>? dumps = null)
    {
        var ids = new Dictionary<GpuTexture, int>();
        var events = new JsonArray();
        var draw = 0;
        foreach (var entry in _events)
        {
            var node = new JsonObject
            {
                ["event"] = events.Count,
                ["kind"] = entry is LogDraw ? "Draw" : "Clear",
                ["renderTargets"] = new JsonArray([.. entry.Targets.Select(Surface)]),
                ["depthStencil"] = Surface(entry.Depth),
                ["viewport"] = new JsonObject
                {
                    ["x"] = 0, ["y"] = 0, ["width"] = entry.Targets[0]?.Width ?? 0, ["height"] = entry.Targets[0]?.Height ?? 0, ["minZ"] = 0f, ["maxZ"] = 1f,
                },
            };
            switch (entry)
            {
                case LogClear clear:
                    node["flags"] = (int)clear.Parts;
                    node["color"] = PackColor(clear.Color);
                    node["z"] = clear.Z;
                    node["stencil"] = clear.Stencil;
                    break;
                case LogDraw item:
                    Describe(node, item, draw++);
                    break;
            }

            events.Add((JsonNode)node);
        }

        var result = new JsonObject { ["version"] = 1, ["events"] = events };
        if (dumps is not null)
        {
            result["dumps"] = new JsonArray([.. dumps.Select((dump, i) => new JsonObject
            {
                ["file"] = TargetDump.FileName(i), ["beforeEvent"] = dump.BeforeEvent, ["target"] = Surface(dump.Target),
            })]);
        }

        return result.ToJsonString(new JsonSerializerOptions
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        });

        JsonNode? Surface(GpuTexture? texture)
        {
            if (texture is null)
            {
                return null;
            }

            return new JsonObject
            {
                ["id"] = Id(texture), ["format"] = FormatNumber(texture.Format), ["width"] = texture.Width, ["height"] = texture.Height,
                ["multisample"] = texture.Samples > 1 ? texture.Samples : 0,
            };
        }

        int Id(GpuTexture texture)
        {
            if (!ids.TryGetValue(texture, out var id))
            {
                ids.Add(texture, id = ids.Count + 1);
            }

            return id;
        }

        void Describe(JsonObject node, LogDraw item, int number)
        {
            node["draw"] = number;
            node["call"] = item.IsBuffer ? "DrawPrimitiveUP" : "DrawIndexedPrimitive";
            node["object"] = item.Object;
            node["material"] = item.Material;
            node["technic"] = item.Technic;
            node["effect"] = item.Effect;
            node["technique"] = item.Technique;
            node["pass"] = item.Pass;
            node["primitiveType"] = item.IsBuffer ? 6 : 4;
            node["primitiveCount"] = item.Primitives;
            node["vertexCount"] = item.Vertices;
            node["startIndex"] = item.StartIndex;
            node["states"] = States(item.States);
            node["vsConstants"] = Registers(item.VsConstants);
            node["psConstants"] = Registers(item.PsConstants);
            var textures = new JsonArray([.. new JsonNode?[16]]);
            foreach (var (register, texture, sampler) in item.Textures)
            {
                textures[register] = texture is null ? null : new JsonObject
                {
                    ["id"] = Id(texture), ["format"] = FormatNumber(texture.Format), ["width"] = texture.Width, ["height"] = texture.Height,
                    ["levels"] = texture.Levels, ["sampler"] = Sampler(sampler),
                };
            }

            node["textures"] = textures;
        }
    }

    private static uint PackColor(Vector4 color) => (Byte(color.W) << 24) | (Byte(color.X) << 16) | (Byte(color.Y) << 8) | Byte(color.Z);

    private static uint Byte(float value) => (uint)((Math.Clamp(value, 0, 1) * 255) + 0.5f);

    private static JsonArray Registers(byte[] constants)
    {
        var numbers = MemoryMarshal.Cast<byte, float>(constants);
        var result = new JsonArray();
        for (var i = 0; i + 3 < numbers.Length && i < LoggedRegisters * 4; i += 4)
        {
            result.Add((JsonNode)new JsonArray(numbers[i], numbers[i + 1], numbers[i + 2], numbers[i + 3]));
        }

        return result;
    }

    private static JsonObject States(RenderStates states) => new()
    {
        ["CULLMODE"] = (int)states.CullMode, ["FILLMODE"] = (int)states.FillMode,
        ["ZENABLE"] = Flag(states.ZEnable), ["ZWRITEENABLE"] = Flag(states.ZWriteEnable), ["ZFUNC"] = (int)states.ZFunc,
        ["DEPTHBIAS"] = states.DepthBias, ["SLOPESCALEDEPTHBIAS"] = states.SlopeScaleDepthBias,
        ["ALPHABLENDENABLE"] = Flag(states.AlphaBlendEnable), ["SRCBLEND"] = (int)states.SrcBlend, ["DESTBLEND"] = (int)states.DestBlend, ["BLENDOP"] = (int)states.BlendOp,
        ["SEPARATEALPHABLENDENABLE"] = Flag(states.SeparateAlphaBlendEnable),
        ["SRCBLENDALPHA"] = (int)states.SrcBlendAlpha, ["DESTBLENDALPHA"] = (int)states.DestBlendAlpha, ["BLENDOPALPHA"] = (int)states.BlendOpAlpha,
        ["ALPHATESTENABLE"] = Flag(states.AlphaTestEnable), ["ALPHAREF"] = states.AlphaRef, ["ALPHAFUNC"] = (int)states.AlphaFunc,
        ["STENCILENABLE"] = Flag(states.StencilEnable), ["STENCILFAIL"] = (int)states.StencilFail, ["STENCILZFAIL"] = (int)states.StencilZFail,
        ["STENCILPASS"] = (int)states.StencilPass, ["STENCILFUNC"] = (int)states.StencilFunc, ["STENCILREF"] = states.StencilRef,
        ["STENCILMASK"] = states.StencilMask, ["STENCILWRITEMASK"] = states.StencilWriteMask,
        ["TWOSIDEDSTENCILMODE"] = Flag(states.TwoSidedStencilMode), ["CCW_STENCILFAIL"] = (int)states.CcwStencilFail,
        ["CCW_STENCILZFAIL"] = (int)states.CcwStencilZFail, ["CCW_STENCILPASS"] = (int)states.CcwStencilPass, ["CCW_STENCILFUNC"] = (int)states.CcwStencilFunc,
        ["COLORWRITEENABLE"] = states.ColorWriteEnable, ["COLORWRITEENABLE1"] = states.ColorWriteEnable1,
        ["COLORWRITEENABLE2"] = states.ColorWriteEnable2, ["COLORWRITEENABLE3"] = states.ColorWriteEnable3,
        ["SRGBWRITEENABLE"] = Flag(states.SrgbWriteEnable), ["MULTISAMPLEANTIALIAS"] = Flag(states.MultisampleAntialias),
        ["SCISSORTESTENABLE"] = Flag(states.ScissorTestEnable),
    };

    private static JsonObject Sampler(SamplerStates states) => new()
    {
        ["ADDRESSU"] = (int)states.AddressU, ["ADDRESSV"] = (int)states.AddressV, ["ADDRESSW"] = (int)states.AddressW, ["BORDERCOLOR"] = states.BorderColor,
        ["MAGFILTER"] = (int)states.MagFilter, ["MINFILTER"] = (int)states.MinFilter, ["MIPFILTER"] = (int)states.MipFilter,
        ["SRGBTEXTURE"] = Flag(states.SrgbTexture), ["MAXANISOTROPY"] = states.MaxAnisotropy ?? 1, ["MIPMAPLODBIAS"] = states.MipMapLodBias, ["MAXMIPLEVEL"] = states.MaxMipLevel,
    };

    private static int Flag(bool value) => value ? 1 : 0;

    /// <summary>D3DFORMAT.</summary>
    internal static int FormatNumber(D3D9Format format) => format switch
    {
        D3D9Format.A8R8G8B8 => 21,
        D3D9Format.X8R8G8B8 => 22,
        D3D9Format.A8 => 28,
        D3D9Format.A2B10G10R10 => 31,
        D3D9Format.G16R16 => 34,
        D3D9Format.A16B16G16R16 => 36,
        D3D9Format.A8B8G8R8 => 32,
        D3D9Format.L8 => 50,
        D3D9Format.A8L8 => 51,
        D3D9Format.D24S8 => 75,
        D3D9Format.D24X8 => 77,
        D3D9Format.R16F => 111,
        D3D9Format.G16R16F => 112,
        D3D9Format.A16B16G16R16F => 113,
        D3D9Format.R32F => 114,
        D3D9Format.G32R32F => 115,
        D3D9Format.A32B32G32R32F => 116,
        _ => BitConverter.ToInt32(System.Text.Encoding.ASCII.GetBytes(format.ToString())), // the four letters DXT1 to DXT5
    };
}

/// <summary>Something that was done to the current targets.</summary>
public abstract record LogEvent(GpuTexture?[] Targets, GpuTexture? Depth);

public sealed record LogClear(GpuTexture?[] Targets, GpuTexture? Depth, ClearParts Parts, Vector4 Color, float Z, int Stencil) : LogEvent(Targets, Depth);

/// <param name="IsBuffer">Draw=Buffer: a rectangle over the whole target instead of a material.</param>
/// <param name="Object">Number in the draw order counted from 1; 0 while a post effect draws.</param>
/// <param name="Material">-1 while a post effect draws.</param>
/// <param name="Technic">As ExpGetCurrentTechnic of MMD: 1 object, 2 with self shadow, 3 ground shadow, 4 outline, 5 shadow map, 0 none.</param>
/// <param name="Shaders">Knows which of the constants the shaders use.</param>
/// <param name="Textures">By sampler register of the pixel shader.</param>
public sealed record LogDraw(
    GpuTexture?[] Targets, GpuTexture? Depth, bool IsBuffer, int Object, int Material, int Technic, string Effect, string Technique, string Pass,
    int Primitives, int Vertices, int StartIndex, RenderStates States, ShaderPair Shaders, byte[] VsConstants, byte[] PsConstants,
    (int Register, GpuTexture? Texture, SamplerStates Sampler)[] Textures) : LogEvent(Targets, Depth);
