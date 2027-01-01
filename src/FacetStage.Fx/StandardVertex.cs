namespace FacetStage.Fx;

/// <summary>
/// The vertex shader for a pass that only has a pixel shader. In Direct3D 9 the one of MMD is still set there and hands over what it does for its own pixel shader.
/// It is added to the text of the effect, so that it has its parameters, its cache and its errors as any other.
/// </summary>
internal static class StandardVertex
{
    public const string Entry = "FacetStage_VS";

    /// <summary>
    /// Written anew, after what arrives in a pixel shader (recorded: ps_t0 to ps_c1 with self shadow, pn_t0 to pn_c1 without). With self shadow the place in the picture from the light comes first, and then, without gaps, the place in the
    /// texture, the normal as the camera sees it for the sphere map, the normal and the way to the camera; a material has only those of its own. An accessory has the colour too.
    /// Without self shadow MMD draws as Direct3D 9 does without shaders: the place in the texture, once more, the normal as the camera sees it as a place in the sphere map, and the two colours of the light. While self shadow is on, an accessory
    /// without a shadow has only the first of these and the colours. FacetStage_Kind has 1 or 0 for: has a texture, has a sphere map, is an accessory, and at last 1 for self shadow, 0 for none of its own, -1 for none at all. No comments in the text: they are taken out before. ASSUMED, as the recorded colours have no sign: that no number is turned round.
    /// </summary>
    private const string Text = """

        float4x4 FacetStage_WorldViewProjection : WORLDVIEWPROJECTION;
        float4x4 FacetStage_World : WORLD;
        float4x4 FacetStage_WorldView : WORLDVIEW;
        float4x4 FacetStage_Light : WORLDVIEWPROJECTION < string Object = "Light"; >;
        float3 FacetStage_LightDirection : DIRECTION < string Object = "Light"; >;
        float3 FacetStage_Camera : POSITION < string Object = "Camera"; >;
        float4 FacetStage_Diffuse : DIFFUSE < string Object = "Geometry"; >;
        float3 FacetStage_Ambient : AMBIENT < string Object = "Geometry"; >;
        float3 FacetStage_Emissive : EMISSIVE < string Object = "Geometry"; >;
        float3 FacetStage_LightAmbient : AMBIENT < string Object = "Light"; >;
        float3 FacetStage_LightDiffuse : DIFFUSE < string Object = "Light"; >;
        float3 FacetStage_Specular : SPECULAR < string Object = "Geometry"; >;
        float3 FacetStage_LightSpecular : SPECULAR < string Object = "Light"; >;
        float FacetStage_Power : SPECULARPOWER < string Object = "Geometry"; >;
        float4 FacetStage_Kind : FACETSTAGE_VERTEXKIND;
        void FacetStage_VS(float4 position : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0,
            out float4 place : POSITION, out float4 first : TEXCOORD0, out float4 second : TEXCOORD1, out float4 third : TEXCOORD2, out float4 fourth : TEXCOORD3, out float4 fifth : TEXCOORD4,
            out float4 color : COLOR0, out float4 shine : COLOR1)
        {
            place = mul(position, FacetStage_WorldViewProjection);
            float3 facing = mul(normal, (float3x3)FacetStage_World);
            float4 texel = float4(uv, 0, 1);
            float4 sphere = float4(normalize(mul(normal, (float3x3)FacetStage_WorldView)).xy, 0, 1);
            float4 side = float4(facing, 1);
            float4 eye = float4(FacetStage_Camera - mul(position, FacetStage_World).xyz, 1);
            bool hasTexture = FacetStage_Kind.x > 0, hasSphere = FacetStage_Kind.y > 0;
            first = mul(position, FacetStage_Light);
            second = hasTexture ? texel : hasSphere ? sphere : side;
            third = hasTexture ? (hasSphere ? sphere : side) : hasSphere ? side : eye;
            fourth = hasTexture && hasSphere ? side : hasTexture || hasSphere ? eye : 0;
            fifth = hasTexture && hasSphere ? eye : 0;
            color = shine = 0;
            float3 upright = normalize(facing);
            if (FacetStage_Kind.z > 0 || FacetStage_Kind.w < 1)
            {
                color = saturate(float4(FacetStage_Ambient * (FacetStage_LightAmbient + FacetStage_LightDiffuse * saturate(dot(upright, -FacetStage_LightDirection))) + FacetStage_Emissive, FacetStage_Diffuse.a));
            }

            if (FacetStage_Kind.w < 1)
            {
                first = float4(uv, 0, 0);
                second = third = fourth = fifth = 0;
                if (FacetStage_Kind.w < 0)
                {
                    second = first;
                    third = float4(sphere.x * 0.5 + 0.5, 0.5 - sphere.y * 0.5, 0, 0);
                }

                float shining = saturate(dot(upright, normalize(normalize(eye.xyz) - FacetStage_LightDirection)));
                shine = float4(dot(upright, FacetStage_LightDirection) < 0 ? saturate(FacetStage_Specular * FacetStage_LightSpecular * pow(shining, FacetStage_Power)) : 0, 0);
            }
        }

        """;

    /// <summary>Whether a pass needs it.</summary>
    public static bool IsMissingIn(FxTechnique[] techniques) => Array.Exists(techniques, technique => Array.Exists(technique.Passes, IsMissing));

    /// <summary>The effect with it. Nothing else changes its place.</summary>
    public static ExpandedSource AddTo(ExpandedSource source) => source with { Text = source.Text + Text };

    public static FxTechnique Complete(FxTechnique technique) => Array.Exists(technique.Passes, IsMissing)
        ? new FxTechnique { Name = technique.Name, Annotations = technique.Annotations, Passes = [.. technique.Passes.Select(Complete)] }
        : technique;

    private static bool IsMissing(FxPass pass) => pass is { VertexShader: null, PixelShader: not null };

    private static FxPass Complete(FxPass pass) => !IsMissing(pass) ? pass : new FxPass
    {
        Name = pass.Name,
        Annotations = pass.Annotations,
        VertexShader = new ShaderCall(pass.PixelShader!.Profile.Replace("ps_", "vs_", StringComparison.OrdinalIgnoreCase), Entry, [], pass.PixelShader.File, pass.PixelShader.Line),
        PixelShader = pass.PixelShader,
        RenderStates = pass.RenderStates,
        File = pass.File,
        Line = pass.Line,
    };
}
