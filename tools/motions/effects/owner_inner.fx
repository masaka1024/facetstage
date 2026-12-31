// Fills the target of an owner with the owner's panel values: X as red, Y as green.
float3 XYZ : CONTROLOBJECT < string name = "(OffscreenOwner)"; string item = "XYZ"; >;

float4 Vs(float4 p : POSITION) : POSITION { return float4(p.xy, 0.5, 1); }
float4 Ps() : COLOR0 { return float4(XYZ.xy, 1, 1); }

#define FILL pass P { ZEnable = false; AlphaBlendEnable = false; AlphaTestEnable = false; CullMode = NONE; \
    VertexShader = compile vs_3_0 Vs(); PixelShader = compile ps_3_0 Ps(); }

technique Fill < string MMDPass = "object"; > { FILL }
technique FillSs < string MMDPass = "object_ss"; > { FILL }
