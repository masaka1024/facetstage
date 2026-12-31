// 標準の描画。エフェクトの無いオブジェクトと、エフェクトが使えないオブジェクトに使う。
//
// 式の出どころ:
//   本体        FacetGL の src/mmdShading.ts
//                 saturate(拡散×光 + 環境) × テクスチャ × (または+) スフィア、× トゥーン(N・L) + 鏡面
//   影の形      MMEの説明書（REFERENCE.txt）と、公開されているエフェクトで広く使われている書き方
// 計算はガンマ補正なし。MMDの中のシェーダーは写していない。

float4x4 WorldViewProjMatrix : WORLDVIEWPROJECTION;
float4x4 WorldMatrix : WORLD;
float4x4 WorldViewMatrix : WORLDVIEW;
float4x4 LightWorldViewProjMatrix : WORLDVIEWPROJECTION < string Object = "Light"; >;
float3 LightDirection : DIRECTION < string Object = "Light"; >;
float3 CameraPosition : POSITION < string Object = "Camera"; >;

// MMDはモデルの拡散色を「環境」、環境色を「放射」として渡す。
float4 MaterialDiffuse : DIFFUSE < string Object = "Geometry"; >;
float3 MaterialAmbient : AMBIENT < string Object = "Geometry"; >;
float3 MaterialEmissive : EMISSIVE < string Object = "Geometry"; >;
float3 MaterialSpecular : SPECULAR < string Object = "Geometry"; >;
float SpecularPower : SPECULARPOWER < string Object = "Geometry"; >;
float3 ToonColor : TOONCOLOR;
float4 EdgeColor : EDGECOLOR;
float4 GroundShadowColor : GROUNDSHADOWCOLOR;
float3 LightDiffuse : DIFFUSE < string Object = "Light"; >;
float3 LightAmbient : AMBIENT < string Object = "Light"; >;
float3 LightSpecular : SPECULAR < string Object = "Light"; >;

float4 TextureAdd : ADDINGTEXTURE;
float4 TextureMultiply : MULTIPLYINGTEXTURE;
float4 SphereAdd : ADDINGSPHERETEXTURE;
float4 SphereMultiply : MULTIPLYINGSPHERETEXTURE;

bool use_toon;
bool use_subtexture;
bool spadd;
bool parthf;  // セルフシャドウのモード2
bool HasSelfShadow : FACETSTAGE_HASSELFSHADOW;
float ModelOpacity : FACETSTAGE_MODELOPACITY;
float GroundShadowStrength : FACETSTAGE_GROUNDSHADOWSTRENGTH;

texture ObjectTexture : MATERIALTEXTURE;
sampler TextureSampler : register(s1) = sampler_state {
    texture = <ObjectTexture>;
    MINFILTER = ANISOTROPIC; MAGFILTER = ANISOTROPIC; MIPFILTER = ANISOTROPIC; ADDRESSU = WRAP; ADDRESSV = WRAP;
};
texture ObjectSphereMap : MATERIALSPHEREMAP;
sampler SphereSampler : register(s2) = sampler_state {
    texture = <ObjectSphereMap>;
    MINFILTER = ANISOTROPIC; MAGFILTER = ANISOTROPIC; MIPFILTER = ANISOTROPIC; ADDRESSU = WRAP; ADDRESSV = WRAP;
};
texture ObjectToonTexture : MATERIALTOONTEXTURE;
sampler ToonSampler : register(s3) = sampler_state {
    texture = <ObjectToonTexture>;
    MINFILTER = ANISOTROPIC; MAGFILTER = ANISOTROPIC; MIPFILTER = ANISOTROPIC; MAXANISOTROPY = 16; ADDRESSU = CLAMP; ADDRESSV = CLAMP;
};

// 光から見た奥行き。MMD自身が、s0に置く。フィルターは記録のとおり。
sampler ShadowMap : register(s0) = sampler_state {
    MINFILTER = LINEAR; MAGFILTER = LINEAR; MIPFILTER = NONE; ADDRESSU = CLAMP; ADDRESSV = CLAMP; ADDRESSW = CLAMP;
};

// セルフシャドウの値。公開されているエフェクトの書き方にある値から始めて、scene1とscene1_aaの基準画像で確かめた。
// どれも少し動かすだけで差が増える（モデル部分の平均差。使った値では0.003）:
//   ShadowSlope  1450 で 0.033、1550 で 0.031
//   ShadowBias   0.25 で 0.059、0.35 で 0.057
//   ShadeSlope   2.95 で 0.060、3.05 で 0.057
// 影の色はトゥーンの影の色（ToonColor）を掛けたもので、鏡面は入らない。基準画像の影の髪は (0,106,106)、光の当たる髪は (0,177,177)。
static const float ShadowSlope = 1500;  // 奥行きの差から影の濃さへ
static const float ShadowSlopeMode2 = 8000;  // モード2。影の画像の縦の位置をかける: 近くは細かく、遠くは粗いので
static const float ShadowBias = 0.3;    // 差がこれだけ（濃さで）あるまでは影にしない
static const float ShadeSlope = 3;      // N・L が 0 から 1/3 までで、影から明るい色へ変わる

struct ObjectOutput {
    float4 Position : POSITION;
    float2 Uv : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float3 ToCamera : TEXCOORD2;
    float2 SphereUv : TEXCOORD3;
    float4 LightPosition : TEXCOORD4;
    float3 Light : COLOR0;
    float3 Specular : COLOR1;
    float2 ToonUv : TEXCOORD5;
    float3 Shade : TEXCOORD6;
};

// アクセサリの光。MMDはアクセサリをシェーダーなしで（D3D9の固定機能で）描くので、頂点ごとに計算して0〜1に収める。
// 値は check_stage_ss0 の基準画像から測った（光の色が 0.7, 0.6, 0.5 のとき、環境の光は 0.4, 0.3, 0.2。向きで変わる光は光の色によらず 1）。
static const float AccessoryAmbient = -0.3;  // 光の色に足すと、環境の光になる
static const float AccessorySpecular = 0.1;

// アクセサリの、向きによらない光。MMDの「地面影の明るさ」は、環境の光と材質の光る色にもかかる（look_ground_half: 0.5で、影の中は 98→49、光の中は 158→109）。
// 記録があるのは、地面影を出し、アクセサリの影も入れて、0.5にしたときだけ。掛け算であること、地面影を消したときや影を入れないアクセサリでも同じであることは、推測。
float3 AccessoryShade() { return (MaterialAmbient * (LightAmbient + AccessoryAmbient) + MaterialEmissive) * GroundShadowStrength; }

float3 SpecularLight(float3 normal, float3 toCamera) {
    float3 halfway = normalize(normalize(toCamera) - LightDirection);
    return pow(max(dot(halfway, normal), 0), max(SpecularPower, 0.0001)) * MaterialSpecular;
}

ObjectOutput ObjectVS(float4 position : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0, float2 uv1 : TEXCOORD1) {
    ObjectOutput output;
    output.Position = mul(position, WorldViewProjMatrix);
    output.Uv = uv;
    output.Normal = normalize(mul(normal, (float3x3)WorldMatrix));
    output.ToCamera = CameraPosition - mul(position, WorldMatrix).xyz;
    float2 seen = normalize(mul(normal, (float3x3)WorldViewMatrix)).xy;
    output.SphereUv = use_subtexture ? uv1 : seen * float2(0.5, -0.5) + 0.5;
    output.LightPosition = mul(position, LightWorldViewProjMatrix);
    float facing = dot(output.Normal, -LightDirection);
    output.Light = saturate(use_toon ? MaterialAmbient * LightAmbient + MaterialEmissive : AccessoryShade() + MaterialAmbient * saturate(facing));
    output.Specular = facing > 0 ? saturate(SpecularLight(output.Normal, output.ToCamera) * LightSpecular * (use_toon ? 1 : AccessorySpecular)) : 0;
    output.ToonUv = float2(0, 0.5 - facing * 0.5);
    output.Shade = use_toon ? output.Light : saturate(AccessoryShade());
    return output;
}

// 光の当たった色 light に、テクスチャとスフィアを重ねる。
float4 WithTextures(ObjectOutput input, float3 light, uniform bool useTexture, uniform bool useSphere) {
    float4 color = float4(light, MaterialDiffuse.a);
    if (useTexture) {
        float4 texel = tex2D(TextureSampler, input.Uv);
        color *= float4(lerp(1, texel.rgb * TextureMultiply.rgb + TextureAdd.rgb, TextureMultiply.a + TextureAdd.a), texel.a);
    }

    if (useSphere) {
        float4 texel = tex2D(SphereSampler, input.SphereUv);
        float3 sphere = lerp(spadd ? 0 : 1, texel.rgb * SphereMultiply.rgb + SphereAdd.rgb, SphereMultiply.a + SphereAdd.a);
        color.rgb = spadd ? color.rgb + sphere : color.rgb * sphere;
        color.a *= texel.a;
    }

    return color;
}

// セルフシャドウのないとき。MMDは固定機能で描く: 鏡面もトゥーンの位置も頂点ごとに計算し、トゥーンは足すスフィアを暗くしない。
float4 ObjectPS(ObjectOutput input, uniform bool useTexture, uniform bool useSphere) : COLOR0 {
    float3 light = input.Light * (use_toon ? tex2D(ToonSampler, input.ToonUv).rgb : 1);
    float4 color = WithTextures(input, light, useTexture, useSphere);
    color.rgb = saturate(color.rgb) + input.Specular;
    return color;
}

// セルフシャドウのあるとき。トゥーン画像は使わず、影の色との間を N・L と影の濃さで変える。
// アクセサリは、設定の「影」を入れたものだけをこれで描く。影の中では平行光だけがなくなり、周りの光と材質の光る色が残る（サンプル3つの床と壁の色で確認）。
// 光に背を向けた面は、頂点の計算でもうその色なので、アクセサリに N・L は使わない。
float4 ObjectWithShadowPS(ObjectOutput input, uniform bool useTexture, uniform bool useSphere) : COLOR0 {
    input.Normal = normalize(input.Normal);
    float4 color = WithTextures(input, input.Light, useTexture, useSphere);
    float4 shade = float4(use_toon ? color.rgb * ToonColor : WithTextures(input, input.Shade, useTexture, useSphere).rgb, color.a);
    color.rgb += SpecularLight(input.Normal, input.ToCamera) * LightSpecular * (use_toon ? 1 : AccessorySpecular);

    float3 place = input.LightPosition.xyz / input.LightPosition.w;
    float2 uv = place.xy * float2(0.5, -0.5) + 0.5;
    if (any(saturate(uv) != uv)) {
        return color;
    }

    float slope = parthf ? ShadowSlopeMode2 * uv.y : ShadowSlope;
    float bright = 1 - saturate(max(place.z - tex2D(ShadowMap, uv).r, 0) * slope - ShadowBias);
    bright = use_toon ? min(saturate(dot(input.Normal, -LightDirection) * ShadeSlope), bright) : bright;
    return lerp(shade, color, bright);
}

#define OBJECT(name, mmdPass, shader, hasTexture, hasSphere) \
    technique name < string MMDPass = mmdPass; bool UseTexture = hasTexture; bool UseSphereMap = hasSphere; > { \
        pass Draw { VertexShader = compile vs_3_0 ObjectVS(); PixelShader = compile ps_3_0 shader(hasTexture, hasSphere); } \
    }

OBJECT(Object, "object", ObjectPS, false, false)
OBJECT(ObjectTextured, "object", ObjectPS, true, false)
OBJECT(ObjectSphere, "object", ObjectPS, false, true)
OBJECT(ObjectTexturedSphere, "object", ObjectPS, true, true)
OBJECT(ObjectSs, "object_ss", ObjectWithShadowPS, false, false)
OBJECT(ObjectSsTextured, "object_ss", ObjectWithShadowPS, true, false)
OBJECT(ObjectSsSphere, "object_ss", ObjectWithShadowPS, false, true)
OBJECT(ObjectSsTexturedSphere, "object_ss", ObjectWithShadowPS, true, true)

// 輪郭線と地面影は、CPUで動かした頂点を1色で塗る。
float4 FlatVS(float4 position : POSITION) : POSITION { return mul(position, WorldViewProjMatrix); }
float4 FlatPS(uniform float4 color) : COLOR0 { return color; }

// セルフシャドウのないとき、MMDは輪郭線の不透明度を使わない（check_ia_ss0 の基準画像）。
float4 EdgePS() : COLOR0 { return float4(EdgeColor.rgb, HasSelfShadow ? EdgeColor.a : ModelOpacity); }

technique Edge < string MMDPass = "edge"; > {
    pass Draw { VertexShader = compile vs_3_0 FlatVS(); PixelShader = compile ps_3_0 EdgePS(); }
}

technique GroundShadow < string MMDPass = "shadow"; > {
    pass Draw { VertexShader = compile vs_3_0 FlatVS(); PixelShader = compile ps_3_0 FlatPS(GroundShadowColor); }
}

void ShadowDepthVS(float4 position : POSITION, out float4 result : POSITION, out float2 depth : TEXCOORD0) {
    result = mul(position, LightWorldViewProjMatrix);
    depth = result.zw;
}

float4 ShadowDepthPS(float2 depth : TEXCOORD0) : COLOR0 { return float4(depth.x / depth.y, 0, 0, 1); }

technique ShadowDepth < string MMDPass = "zplot"; > {
    pass Draw { VertexShader = compile vs_3_0 ShadowDepthVS(); PixelShader = compile ps_3_0 ShadowDepthPS(); }
}
