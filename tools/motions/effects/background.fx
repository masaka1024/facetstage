// Runs before all objects: fills the background, from blue on the left to green on the right.
float Script : STANDARDSGLOBAL < string ScriptOutput = "color"; string ScriptClass = "scene"; string ScriptOrder = "preprocess"; > = 0.8;

void Vs(float4 p : POSITION, float2 uv : TEXCOORD0, out float4 o : POSITION, out float2 t : TEXCOORD0) { o = p; t = uv; }
float4 Ps(float2 uv : TEXCOORD0) : COLOR0 { return float4(0.2, 0.2 + 0.6 * uv.x, 0.8 - 0.6 * uv.x, 1); }

technique Background < string Script = "RenderColorTarget0=; RenderDepthStencilTarget=; Pass=P;"; >
{
    pass P < string Script = "Draw=Buffer;"; >
    {
        ZEnable = false; ZWriteEnable = false; AlphaBlendEnable = false; AlphaTestEnable = false; CullMode = NONE;
        VertexShader = compile vs_3_0 Vs();
        PixelShader = compile ps_3_0 Ps();
    }
}
