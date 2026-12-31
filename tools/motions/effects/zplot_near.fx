// Writes a depth nearer to the light than the model is: the whole model lies in its own shadow.
float4x4 LightWorldViewProj : WORLDVIEWPROJECTION < string Object = "Light"; >;

struct Out { float4 Pos : POSITION; float4 Depth : TEXCOORD0; };
Out Vs(float4 p : POSITION)
{
    Out o;
    o.Pos = mul(p, LightWorldViewProj);
    o.Depth = o.Pos;
    return o;
}
float4 Ps(float4 depth : TEXCOORD0) : COLOR0 { return float4(depth.z / depth.w - 0.1, 0, 0, 1); }

technique ZplotTec < string MMDPass = "zplot"; >
{
    pass P { AlphaBlendEnable = false; VertexShader = compile vs_3_0 Vs(); PixelShader = compile ps_3_0 Ps(); }
}
