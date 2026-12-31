// For a model: draws it in magenta, and owns an offscreen target itself.
texture2D MapOwn : OFFSCREENRENDERTARGET <
    string Description = "MapOwn: target of own_target.fx";
    int Width = 16; int Height = 16;
    float4 ClearColor = { 1, 0, 1, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=red.fx; *=hide;";
>;
sampler SampOwn = sampler_state { texture = <MapOwn>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
float4x4 ToScreen : WORLDVIEWPROJECTION;
float4 OwnVs(float4 p : POSITION) : POSITION { return mul(p, ToScreen); }
float4 OwnPs() : COLOR0 { return tex2D(SampOwn, float2(0.01, 0.01)); }

#define OWN_PASS pass P { AlphaBlendEnable = false; AlphaTestEnable = false; VertexShader = compile vs_3_0 OwnVs(); PixelShader = compile ps_3_0 OwnPs(); }

technique Plain < string MMDPass = "object"; > { OWN_PASS }
technique PlainSs < string MMDPass = "object_ss"; > { OWN_PASS }
technique NoEdge < string MMDPass = "edge"; > { }
technique NoShadow < string MMDPass = "shadow"; > { }
