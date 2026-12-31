// One operation per technique. Input values come from a float texture, so both sides get the same bits.
texture In; sampler S = sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; AddressU = CLAMP; AddressV = CLAMP; };
texture NoTexture; sampler N = sampler_state { texture = <NoTexture>; };
float2 ViewportSize : VIEWPORTPIXELSIZE;
float2 Zero : TIME; // set to 0, 1
void VS(float4 p : POSITION, float2 uv : TEXCOORD0, out float4 op : POSITION, out float2 ouv : TEXCOORD0) { op = p; ouv = uv + 0.5 / ViewportSize; }
#define OP(name, code) float4 PS_##name(float2 uv : TEXCOORD0) : COLOR { float4 v = tex2Dlod(S, float4(uv, 0, 0)); float x = v.x, y = v.y; code } \
 technique name { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PS_##name(); } }
OP(Unbound, return tex2Dlod(N, float4(uv, 0, 0)) + v * 1e-30;)
OP(Sin, return float4(sin(x), cos(x), sin(y), cos(y));)
OP(Noise, return float4(frac(sin(x) * 43758.5453), frac(sin(x) * 29156.4765), 0, 1);)
OP(FracMul, return float4(frac(x * 43758.5453), frac(y * 100), 0, 1);)
OP(Pow, return float4(pow(x, y), pow(abs(x), y), sqrt(x), 1);)
OP(RcpLog, return float4(1 / x, rsqrt(x), log2(x), exp2(x));)
OP(ZeroInf, float i = 1 / (x - x * v.z * Zero.y); float z = x * Zero.x; return float4(z * i, z / z, z * (1 / z), 1);)
OP(MinMax, return float4(max(x, y), min(x, y), saturate(x), x > y);)
OP(Normalize, return float4(normalize(v.xyz), 1);)
OP(NormalizeZero, return float4(normalize(v.xyz * Zero.x), dot(normalize(v.xyz * Zero.x), float3(1, 2, 3)));)
OP(Lerp, return float4(lerp(x, y, v.z), smoothstep(0.1, 0.9, v.z), saturate(x), x / y);)
OP(ZeroInfAdd, float z = v.z * Zero.x; float i = 1 / z; return float4(z * i + 5, (z * v.x) * i + v.y, max(z * i, 0.5) + 2, 1);)
OP(NormalizeZeroAdd, float3 n = normalize(v.xyz * Zero.x); return float4(n + 5, dot(n, float3(1, 2, 3)) + 0.25);)
OP(PowNegAdd, return float4(pow(-v.z, 0.5) + 1, sqrt(-v.z) + 1, log2(-v.z - 0.1) + 1, 1);)
OP(PowLiteral, float n = -v.z; return float4(pow(n, 2.0), pow(n, 3.0), pow(n, 5.0), pow(n, 2.5));)
OP(Arith, return float4(x - y, x * y, x + y, x * y + 1);)
OP(Compare, return float4(x >= y, x < y, x == y, x != y);)
OP(MoreExp, return float4(exp2(v.z * 200), saturate(x * y), frac(x), x > 0 ? y : 7);)
OP(Reciprocal, return float4(1 / x, rsqrt(x), sqrt(x), 1 / sqrt(x));)
OP(WholeNumbers, int a = x; int b = y; return float4(a / 2, a % 3, (int)(x * 0.3), a / (b + 1));)
OP(Select, return float4(step(x, y), sign(x), clamp(x, 0, y), lerp(x, y, 0.5));)
int Count; float4 Table[8]; bool Flag;
OP(LoopCount, float s = 0; [loop] for (int i = 0; i < Count; i++) s += x * i + 1; return float4(s, Count, Flag ? 3 : 4, 1);)
OP(LoopBreak, float s = 0; [loop] for (int i = 0; i < 20; i++) { s += v.z; if (s > y) break; } return float4(s, x, 0, 1);)
OP(Grad, return tex2Dgrad(S, uv, ddx(uv), ddy(uv)) + tex2Dproj(S, float4(uv, 0, 1)) + tex2Dbias(S, float4(uv, 0, 0));)
OP(PsArray, return Table[(int)(v.z * 7.9)] + v.z;)
float4 PSf(float2 uv : TEXCOORD0, float4 c : TEXCOORD1, float f : VFACE, float2 pos : VPOS) : COLOR { return c + float4(0, 0, f, pos.x); }
void VSr(float4 p : POSITION, float2 uv : TEXCOORD0, out float4 op : POSITION, out float2 ouv : TEXCOORD0, out float4 c : TEXCOORD1) { op = p; ouv = uv; c = Table[(int)(uv.x * 3 + uv.y * 4)]; [loop] for (int i = 0; i < Count; i++) c += Table[i + (int)uv.x] * 0.25; }
technique VsArray { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 VSr(); PixelShader = compile ps_3_0 PSf(); } }
OP(MaxOp, return float4(max(x, 0.5), min(x, 0.5), max(0.25, y * v.z), min(0.75, x * v.z));)
