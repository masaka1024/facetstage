// The outline and the ground shadow show the values that MMD gives for them. The body is drawn by MMD itself.
float4x4 WorldViewProj : WORLDVIEWPROJECTION;
float4 EdgeColor : EDGECOLOR;
float4 GroundShadowColor : GROUNDSHADOWCOLOR;

float4 Vs(float4 p : POSITION) : POSITION { return mul(p, WorldViewProj); }
float4 EdgePs() : COLOR0 { return float4(EdgeColor.rgb, 1); }
// Red: the strength of the colour. Green: its alpha. Blue tells the shadow from MMD's own grey one.
float4 ShadowPs() : COLOR0 { return float4(GroundShadowColor.r, GroundShadowColor.a, 1, 1); }

technique Edge < string MMDPass = "edge"; >
{
    pass P { AlphaBlendEnable = false; AlphaTestEnable = false; VertexShader = compile vs_3_0 Vs(); PixelShader = compile ps_3_0 EdgePs(); }
}
technique Shadow < string MMDPass = "shadow"; >
{
    pass P { AlphaBlendEnable = false; AlphaTestEnable = false; VertexShader = compile vs_3_0 Vs(); PixelShader = compile ps_3_0 ShadowPs(); }
}
