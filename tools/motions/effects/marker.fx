// The effect that belongs to marker.x by its name: fills the whole target with purple. On the screen marker_main.fx replaces it.
float4 Vs(float4 p : POSITION) : POSITION { return float4(p.xy, 0.5, 1); }
float4 Ps() : COLOR0 { return float4(0.6, 0, 0.8, 1); }

#define FILL pass P { ZEnable = false; AlphaBlendEnable = false; AlphaTestEnable = false; CullMode = NONE; \
    VertexShader = compile vs_3_0 Vs(); PixelShader = compile ps_3_0 Ps(); }

technique Fill < string MMDPass = "object"; > { FILL }
technique FillSs < string MMDPass = "object_ss"; > { FILL }
