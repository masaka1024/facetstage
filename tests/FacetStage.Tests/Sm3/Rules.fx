// One rule of Direct3D 9 per technique. Every technique is drawn once per input, into one pixel each; the
// results Microsoft's Direct3D 9 gave are in Rules.txt. "tools\parity rules" writes that file again.
// V: the input from a texture, so that the GPU computes. P: the same input as a constant, so that D3DX computes
// it on the CPU (the "preshader").
float4 P;
float4 One = 1;
float Index;
float Nought; // 0, which the compiler does not know
float4 Table[8];
float4 After = float4(77, 78, 79, 80);
int Whole;
int3 Three = { 3, 4, 5 };
bool3 Bits = { 0, 1, 1 };
int3 Wholes[2] = { 1, 2, 3, 4, 5, 6 };
bool Flag;
bool Flags[3];
bool BigFlag = 5;
float4x4 Square;
row_major float4x4 Rows;
float2x3 Small[2];
struct Inner { float2 a; int n; };
struct Outer { float first; Inner inner[2]; float3 last; bool on; } Record;
texture In;
texture NoTexture;
sampler S = sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; AddressU = CLAMP; AddressV = CLAMP; };
sampler Nothing = sampler_state { texture = <NoTexture>; };
sampler Pair[2] = { sampler_state { texture = <NoTexture>; }, sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; } };

float4 Input() { return tex2Dlod(S, float4((Index + 0.5) / 32, 0.5, 0, 0)); }
void VS(float4 p : POSITION, out float4 o : POSITION) { o = p; }
#define STATES AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE;
#define PASS(vs, ps) { pass P { STATES VertexShader = compile vs_3_0 vs; PixelShader = compile ps_3_0 ps; } }
#define GPU(name, code) float4 name##_ps() : COLOR { float4 V = Input(); float x = V.x, y = V.y, z = V.z, w = V.w; code } technique name PASS(VS(), name##_ps())
#define CPU(name, code) float4 name##_ps() : COLOR { float x = P.x, y = P.y, z = P.z, w = P.w; code } technique name PASS(VS(), name##_ps())

// Single operations.
GPU(Move, return V;)
GPU(Negate, return -V * One;)
GPU(Add, return float4(x + y, x - y, y - x, x + z);)
GPU(Multiply, return float4(x * y, y * z, x * x, x * w);)
GPU(MultiplyAdd, return float4(x * y + z, z * x + y, x * x + 1, y * w - 1);)
GPU(Reciprocal, return float4(1 / x, 1 / y, x / y, y / x);)
GPU(Root, return float4(sqrt(x), sqrt(y), rsqrt(x), rsqrt(y));)
GPU(Logarithm, return float4(log2(x), log2(y), log(x), log10(y));)
GPU(Exponent, return float4(exp2(x), exp2(y), exp(z), exp2(x * 100));)
GPU(Power, return float4(pow(x, y), pow(y, x), pow(x, 2.5), pow(2, x));)
GPU(PowerWhole, return float4(pow(x, 2), pow(x, 3), pow(y, 5), pow(x, 0.5));)
GPU(Smallest, return float4(min(x, y), min(y, x), min(x, 0.5), min(z, x));)
GPU(Largest, return float4(max(x, y), max(y, x), max(x, 0.5), max(z, x));)
GPU(Saturate, return float4(saturate(x), saturate(y), saturate(x * y), saturate(x + y));)
GPU(Fraction, return float4(frac(x), frac(y), floor(x), ceil(y));)
GPU(Rounding, return float4(x % 3, fmod(y, 2), round(x), trunc(y));)
GPU(SineCosine, return float4(sin(x), cos(x), sin(y), cos(y));)
GPU(Absolute, return float4(abs(x), abs(y), -abs(x), abs(x - y));)
GPU(Sign, return float4(sign(x), sign(y), sign(x - y), sign(-x));)
GPU(Dot2, return float4(dot(V.xy, V.yx), dot(V.xy, V.zw), dot(V.xy, float2(1, 0)), dot(V.xy, V.xy));)
GPU(Dot3, return float4(dot(V.xyz, V.yzx), dot(V.xyz, V.wzy), dot(V.xyz, float3(0, 0, 1)), dot(V.xyz, V.xyz));)
GPU(Dot4, return float4(dot(V, V.yzwx), dot(V, V.wzyx), dot(V, float4(0, 0, 0, 1)), dot(V, V));)
GPU(Cross, return float4(cross(V.xyz, V.wzy), 1);)
GPU(Normalize, return float4(normalize(V.xyz), length(V.xyz));)
GPU(SaturateAbsolute, return saturate(abs(V));)
GPU(SaturateSquare, return float4(saturate(x * x), saturate(y * y + 0.5), saturate(dot(V.xy, V.xy)), saturate(abs(x) * abs(y)));)
GPU(SaturateRoot, return float4(saturate(sqrt(abs(x))), saturate(exp2(y)), saturate(rsqrt(abs(x))), saturate(length(V.xy)));)
GPU(SaturateLargest, return float4(saturate(max(x, 0)), saturate(min(y, 1)), saturate(max(abs(x), abs(y))), saturate(min(abs(x), 0.5)));)
GPU(SaturateSum, return float4(saturate(abs(x) + abs(y)), saturate(abs(x) + 0.25), saturate(frac(x)), saturate(abs(sin(y))));)
GPU(ClampAbsolute, return float4(clamp(abs(x), 0, 1), min(abs(x), 1), max(abs(y), 0), 1 - saturate(1 - abs(y)));)
GPU(SignOfZero, return float4(1 / (x * y), 1 / (x * abs(y)), 1 / (x * Nought), 1 / (Nought * -abs(y)));)
GPU(SignOfZeroSum, return float4(1 / (x + 0), 1 / (Nought - x), 1 / (x - x * One.x), 1 / (-x + 0));)
GPU(SignOfZeroDot, return float4(1 / dot(V.xy, V.zw), 1 / dot(V.xyz, -abs(V.yzx)), 1 / (x * y - 0 * z), 1 / mad(-abs(x), abs(z), -Nought));)
GPU(SignOfZeroStep, return smoothstep(x, float4(0, 1, 0, 2), V * One);)
GPU(SignOfZeroRange, return float4(y / (0 - x), (x - y) / (0 - y), saturate(3 / (0 - x)), saturate(3 / mad(x, One.x, 0)));)
GPU(SignOfZeroRest, return float4(1 / (x - y * z), 1 / (y - (x * z + y)), 1 / (z - x * w), 1 / (w * z - x));)
GPU(SignOfMinusZero, return float4(smoothstep(0, 0.3, x), smoothstep(0, 2, V.yzw));)
GPU(SignOfZeroSquare, return float4(1 / (-x * z), 1 / (x * -2), 1 / x, 1 / -abs(y));)
GPU(NormalizeNothing, float3 n = normalize(V.zzz * Nought); return float4(n + 5, dot(n, float3(1, 2, 3)) + 0.25);)
GPU(NormalizeTiny, return float4(normalize(V.xyz * 1e-30), length(V.xyz * 1e-30));)
GPU(Lerp, return float4(lerp(x, y, z), lerp(y, x, w), lerp(z, w, x), lerp(x, y, 0.25));)
GPU(Smooth, return float4(smoothstep(0, 1, x), smoothstep(x, y, z), step(x, y), clamp(x, 0, y));)
GPU(Compare, return float4(x >= y, x < y, x == y, x != y);)
GPU(CompareNothing, return float4(x >= 0, x < 0, x == 0, x > 0 ? y : 7);)
GPU(Branch, float r = 0; [branch] if (x > y) r += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z + 1; else r += 2; [branch] if (x <= 0) r += tex2Dlod(S, float4(0.5, 0.5, 0, 0)).w * 4 + 4; [branch] if (x == y) r += 8; [branch] if (x != 0) r += 16; return r;)
GPU(Light, return lit(x, y, z);)
GPU(ZeroTimes, float o = z * Nought; return float4(o / o + 5, (1 / o) * o + 1, o * (1 / x), (1 / x) * o + y);)
GPU(RootOfRoot, float r = rsqrt(x); return float4(1 / r, r * x, (1 / r) * y, r * r);)
GPU(Discard, clip(x); return 3;)
GPU(DiscardSome, clip(float3(y, 1, x - 1)); return 4;)
GPU(ZeroTimesConstant, return float4(x * (1 / Nought), y * (1 / Nought), dot(V, float4(1 / Nought, 1 / Index, 2, 1 / Nought)), x * (1 / Index));)
GPU(DotOneConstant, float k = 1 / Nought; return float4(dot(V, k), dot(V.xyz, k), dot(V.yx, k), dot(V, -k));)
// Large numbers that cancel show which are added first.
GPU(DotOneOrder, float4 a = float4(1e10, -1e10, 1 + y * y, 0.5) * (1 + z * z); float k = w * w + 1; return float4(dot(a.xyzw, k), dot(a.xzyw, k), dot(a.zxyw, k), dot(a.zwxy, k));)
GPU(DotOneOrder3, float4 a = float4(1e10, -1e10, 1 + y * y, 0.5) * (1 + z * z); float k = w * w + 1; return float4(dot(a.xyz, k), dot(a.xzy, k), dot(a.zxy, k), 0);)
GPU(DotOneNumber, float k = 1 / x; return float4(dot(V, k), dot(V.xyz, k), dot(V.yz, k), dot(V.zyw, k));)
GPU(DotLiteralsCancel, float k = 1 / x; return float4(dot(k.xxx, float3(1, -2, 1)), dot(k.xxxx, float4(1, 1, -1, -1)), dot(k.xxx, float3(1, 2, 1)), dot(k.xxxx, float4(3, 1, -1, -1)));)
GPU(LogarithmTimes, float o = saturate(y); return float4(log2(saturate(x)) * 3 * o, log(saturate(x)) * 3 * o, (log2(o) + log2(saturate(x))) * z, exp2(log2(saturate(x)) * 3 * o));)
GPU(LogarithmTimesThree, return log2(saturate(x)) * 3 * saturate(y);)
GPU(LogarithmGrows, float l = log2(saturate(V.xyz)).x; l = l * (abs(w) + 2); return float4(l * saturate(y), l * z, max(l, -3e38) * 2 * saturate(y), 0);)
// Large numbers that cancel show which are added first here too.
GPU(Dot2AddOrder, float2 a = float2(1e10, -1e10) * (1 + z * z); float2 b = 1 + w * w; return float4(dot(a, b) + 1, dot(a.yx, b) + 1, dot(a, float2(1, 1 + z * z)) + w, dot(float2(1, 3) * z, b) - 1);)
GPU(Dot2AddHash, float2 u = float2(Index * 0.37 + z, w + 0.1); return float4(frac(sin(dot(u, float2(12.9898, 78.233)) + w) * 43758.5453), dot(u, float2(12.9898, 78.233)) + w, dot(u, V.zw) + 0.3, dot(u.yx, u) - 7.7);)
GPU(Dot2AddGuard, float k = 1 / x; return float4(dot(float2(k, w), float2(y, z)) + 1, dot(float2(w, k), float2(z, y)) + 1, dot(float2(k, k), V.yz) + z, 0);)
GPU(NormalizeOnly, return float4(normalize(abs(V.xyz) * 1e-30), 0);)
GPU(NormalizeOne, float3 n = normalize(float3(0, 0, x * x * 1e-30)); return float4(max(n.z, n.yxz), max(n.z, z));)
GPU(PowerZero, float o = z * Nought; return float4(pow(o, o), pow(x, o), pow(o, y), log2(o) * o);)

// Registers, constants and flow.
GPU(UnboundTexture, return tex2D(Nothing, x) + tex2Dlod(Nothing, 0) + V * 1e-30;)
GPU(SamplerArray, return tex2Dlod(Pair[1], float4((Index + 0.5) / 32, 0.5, 0, 0)) + tex2Dlod(Pair[0], 0);)
GPU(LoopCount, float s = 0; [loop] for (int i = 0; i < Whole; i++) s += z * i + 1; return float4(s, Whole, Flag ? 3 : 4, 1);)
GPU(LoopBreak, float s = 0; [loop] for (int i = 0; i < 20; i++) { s += 1.5; if (s > x) break; } return float4(s, 0, 0, 1);)
GPU(LoopInLoop, float s = 0; [loop] for (int i = 0; i < 5; i++) { [loop] for (int k = 0; k < 3; k++) { s += i * k + 0.5; if (s > w * 10) break; } s *= 0.75; } return s;)
GPU(FlagBranch, float s = 1; [branch] if (Flag) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z; [branch] if (Flags[1]) s += 10; [branch] if (Flags[2]) s += 100; return float4(s, Flag, Flags[2], BigFlag);)
GPU(LoopVector, float s = 0; [loop] for (int i = 0; i < Three.x; i++) s += z * i + 1; return s;)
GPU(FlagVector, float s = 0; [branch] if (Three.y) s = 0.5; [branch] if (Bits.x) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z + 1; [branch] if (Bits.y) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z + 10; [branch] if (Bits.z) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z + 100; return s;)
GPU(ArrayInPixelShader, return Table[(int)clamp(x, 0, 7)] + Table[(int)clamp(Index / 4, 0, 7)];)
GPU(Matrices, return mul(V.wzyx > 0 ? 1 : 2, Square) + mul(Rows, float4(1, 2, 3, 4)) + float4(mul(float2(1, 2), Small[1]), Square[1][2]);)
GPU(Struct, return float4(Record.first, Record.inner[1].a.y, Record.inner[1].n, Record.last.z + (Record.on ? 100 : 0));)
GPU(WholeConstants, return float4(Wholes[1].y, Wholes[0].z, Whole, Whole / 2);)

void VsRelative_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = Table[(int)Index - 12]; }
float4 Pass_ps(float4 t : TEXCOORD0) : COLOR { return t; }
technique VsRelative PASS(VsRelative_vs(), Pass_ps())
// Nothing here names a register but the index.
void VsRelativeOnly_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = Table[(int)(p.x * p.x * 2.5)]; }
technique VsRelativeOnly PASS(VsRelativeOnly_vs(), Pass_ps())
void VsRelativeFar_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = Table[(int)(Index * Index * 4 - 1000)] + After * 1e-20; }
technique VsRelativeFar PASS(VsRelativeFar_vs(), Pass_ps())
void VsRelativeLoop_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = 0; [loop] for (int i = 0; i < Whole; i++) t += Table[i] + Table[i + 2].wzyx; }
technique VsRelativeLoop PASS(VsRelativeLoop_vs(), Pass_ps())
void VsRelativeGpu_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = Table[(int)(p.x * p.x * (Index % 12 - 4))] + After * 1e-20; }
technique VsRelativeGpu PASS(VsRelativeGpu_vs(), Pass_ps())
void VsRelativeGpuFar_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = Table[(int)(p.x * p.x * (Index * Index * 20 - 1000))] + After * 1e-20; }
technique VsRelativeGpuFar PASS(VsRelativeGpuFar_vs(), Pass_ps())
void VsRules_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; float x = Input().x, y = Input().y; t = float4(x * y, x < y, x >= y, min(x, y)); }
technique VsRules PASS(VsRules_vs(), Pass_ps())
void VsMore_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; float x = Input().x, y = Input().y; t = float4(sqrt(x), log2(y), exp2(x), sign(y)); }
technique VsMore PASS(VsMore_vs(), Pass_ps())
void VsLight_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0) { o = p; t = lit(Input().x, Input().y, 2) + dst(p, p); }
technique VsLight PASS(VsLight_vs(), Pass_ps())
// The same operations in the vertex shader, which Direct3D 9 may treat in another way.
#define VERTEX(name, code) void name##_vs(float4 p : POSITION, out float4 o : POSITION, out float4 r : TEXCOORD0) { o = p; float4 V = Input(); float x = V.x, y = V.y, z = V.z, w = V.w; code } technique name PASS(name##_vs(), Pass_ps())
VERTEX(VsNormalize, r = float4(normalize(V.xyz), length(V.xyz));)
VERTEX(VsNormalizeTiny, r = float4(normalize(V.xyz * 1e-30), length(V.xyz * 1e-30));)
VERTEX(VsNormalizeSmall, r = float4(normalize(V.xyz * 1e-18), normalize(V.zwz * 1e-19).x);)
VERTEX(VsNormalizeOnly, r = float4(normalize(abs(V.xyz) * 1e-30), 0);)
VERTEX(VsNormalizeOne, r = normalize(float3(0, 0, Index * 1e-30)).zzxy;)
VERTEX(VsNormalizeLargest, float3 n = normalize(float3(0, 0, x * x * 1e-30)); r = float4(max(n.z, n.yxz), max(n.z, z));)
VERTEX(VsSignOfZero, r = float4(1 / (x * y), 1 / (x * -2), 1 / (Nought * -abs(y)), 1 / -(x * w));)
VERTEX(VsSaturateNothing, r = float4(saturate(abs(x)), saturate(abs(y) + 0.25), saturate(min(y, 1)), saturate(exp2(x)));)
VERTEX(VsNormalizeNothing, float3 n = normalize(V.zzz * Nought); r = float4(n + 5, dot(n, float3(1, 2, 3)) + 0.25);)
VERTEX(VsReciprocal, r = float4(1 / x, 1 / y, x / y, y / x);)
VERTEX(VsRoot, r = float4(sqrt(x), sqrt(y), rsqrt(x), rsqrt(y));)
VERTEX(VsRootOfRoot, float k = rsqrt(x); r = float4(1 / k, k * x, (1 / k) * y, k * k);)
VERTEX(VsPower, r = float4(pow(x, y), pow(y, x), pow(x, 2.5), pow(2, x));)
VERTEX(VsLerp, r = float4(lerp(x, y, z), lerp(y, x, w), lerp(z, w, x), lerp(x, y, 0.25));)
VERTEX(VsFraction, r = float4(frac(x), frac(y), floor(x), ceil(y));)
VERTEX(VsSineCosine, r = float4(sin(x), cos(x), sin(y), cos(y));)
VERTEX(VsZeroTimes, float k = z * Nought; r = float4(k / k + 5, (1 / k) * k + 1, k * (1 / x), (1 / x) * k + y);)
VERTEX(VsLargest, r = float4(max(x, y), min(y, x), saturate(x), clamp(x, 0, y));)
VERTEX(VsCross, r = float4(cross(V.xyz, V.wzy), 1);)
VERTEX(VsDot2AddOrder, float2 a = float2(1e10, -1e10) * (1 + z * z); float2 b = 1 + w * w; r = float4(dot(a, b) + 1, dot(a.yx, b) + 1, dot(a, float2(1, 1 + z * z)) + w, dot(float2(1, 3) * z, b) - 1);)
VERTEX(VsDotOneOrder, float4 a = float4(1e10, -1e10, 1 + y * y, 0.5) * (1 + z * z); float k = w * w + 1; r = float4(dot(a.xyzw, k), dot(a.xzyw, k), dot(a.zxyw, k), dot(a.xzy, k));)
VERTEX(VsDotLiteralsCancel, float k = 1 / x; r = float4(dot(k.xxx, float3(1, -2, 1)), dot(k.xxxx, float4(1, 1, -1, -1)), dot(V, k), dot(V.xyz, -k));)
VERTEX(VsLogarithmTimesThree, r = float4(log2(saturate(x)) * 3 * saturate(y), log2(x), log2(y * 1e-30), log2(x) * z);)
void VsColorNothing_vs(float4 p : POSITION, out float4 o : POSITION, out float4 c : COLOR0) { o = p; float4 V = Input(); c = abs(V); }
float4 PsColorNothing_ps(float4 c : COLOR0) : COLOR { return c; }
technique VsColorNothing PASS(VsColorNothing_vs(), PsColorNothing_ps())
// What the vertex shader hands on can be infinite too.
void VsInfinite_vs(float4 p : POSITION, out float4 o : POSITION, out float2 t : TEXCOORD0, out float4 n : NORMAL, out float4 c : COLOR0) { o = p; float4 V = Input(); t = float2(1 / V.x, V.y); n = float4(1 / V.y, V.xzw); c = V; }
float4 PsInfinite_ps(float2 t : TEXCOORD0, float4 n : NORMAL, float4 c : COLOR0) : COLOR { return float4(t.x * t.y, n.x * n.y, c.x * c.y, t.x * c.z); }
technique VsInfinite PASS(VsInfinite_vs(), PsInfinite_ps())
void VsArrays_vs(float4 p : POSITION, out float4 o : POSITION, out float4 a[4] : TEXCOORD2) { o = p; for (int i = 0; i < 4; i++) a[i] = P * i + 1; }
float4 PsArrays_ps(float4 a[4] : TEXCOORD2) : COLOR { float4 s = 0; [loop] for (int i = 0; i < 4; i++) s += a[i] * (i + 1); return s; }
technique VaryingArray PASS(VsArrays_vs(), PsArrays_ps())
void VsPart_vs(float4 p : POSITION, out float4 o : POSITION, out float2 t : TEXCOORD0, out float3 n : NORMAL0, out float4 c : COLOR0) { o = p; t = float2(3, 4); n = float3(5, 6, 7); c = float4(-1, 2, 3, 0.5); }
float4 PsNamed_ps(float3 n : NORMAL0, float4 c : COLOR0, float2 t : TEXCOORD0) : COLOR { return c + float4(n, 0) + float4(t, t) * 10; }
technique NamedVaryings PASS(VsPart_vs(), PsNamed_ps())
void VsColor_vs(float4 p : POSITION, out float4 o : POSITION, out float4 c : COLOR0, out float4 d : COLOR1, out float4 t : TEXCOORD0) { o = p; c = P; d = P * 0.5; t = P.zwzw; }
float4 PsColor_ps(float4 c : COLOR0, float4 d : COLOR1, float4 t : TEXCOORD0) : COLOR { return c + d * 10 + t * 0.001; }
technique ColorsModel3 PASS(VsColor_vs(), PsColor_ps())
technique ColorsModel2 { pass P { STATES VertexShader = compile vs_2_0 VsColor_vs(); PixelShader = compile ps_2_0 PsColor_ps(); } }
technique ColorsModel1 { pass P { STATES VertexShader = compile vs_1_1 VsColor_vs(); PixelShader = compile ps_2_0 PsColor_ps(); } }
float4 PsMissing_ps(float4 a : TEXCOORD3, float4 b : COLOR1, float2 c : TEXCOORD0) : COLOR { return a + b * 10 + float4(c, 0, 1); }
technique MissingVaryings PASS(VsPart_vs(), PsMissing_ps())
#define ALPHAPASS(function) { pass P { AlphaBlendEnable = false; ZEnable = false; CullMode = NONE; AlphaTestEnable = true; AlphaRef = 128; AlphaFunc = function; VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PsAlpha_ps(); } }
float4 PsAlpha_ps() : COLOR { return float4(1, 2, 3, Input().x); }
technique AlphaGreater ALPHAPASS(GREATER)
technique AlphaGreaterEqual ALPHAPASS(GREATEREQUAL)
technique AlphaLess ALPHAPASS(LESS)
technique AlphaLessEqual ALPHAPASS(LESSEQUAL)
technique AlphaNotEqual ALPHAPASS(NOTEQUAL)
technique AlphaEqual ALPHAPASS(EQUAL)
float4 PsPlace_ps(float2 pos : VPOS, float face : VFACE) : COLOR { return float4(pos, face, 1); }
technique Place PASS(VS(), PsPlace_ps())
void VsFlip_vs(float4 p : POSITION, out float4 o : POSITION) { o = float4(p.x, -p.y, p.zw); }
technique PlaceFlipped PASS(VsFlip_vs(), PsPlace_ps())
float4 PsDerivative_ps(float2 pos : VPOS) : COLOR { return float4(ddx(pos.x * 3), ddy(pos.y * 2), ddx(pos.y), fwidth(pos.x)); }
technique Derivative PASS(VS(), PsDerivative_ps())

float4 PsDepth_ps(out float d : DEPTH) : COLOR { d = P.x; return 1; }
void VsHalf_vs(float4 p : POSITION, out float4 o : POSITION) { o = float4(p.xy, 0.5, 1); }
float4 PsTwo_ps() : COLOR { return 2; }
technique Depth
{
    pass Write { STATES ZEnable = true; ZWriteEnable = true; ZFunc = ALWAYS; VertexShader = compile vs_3_0 VS(); PixelShader = compile ps_3_0 PsDepth_ps(); }
    pass Test { STATES ZEnable = true; ZWriteEnable = false; ZFunc = LESS; VertexShader = compile vs_3_0 VsHalf_vs(); PixelShader = compile ps_3_0 PsTwo_ps(); }
}

// Expressions of constants, which D3DX computes.
CPU(CpuArithmetic, return float4(x + y, x - y, x * y, -x);)
CPU(CpuDivide, return float4(x / y, 1 / x, rcp(y), y / z);)
CPU(CpuRoot, return float4(sqrt(x), rsqrt(x), sqrt(y), rsqrt(y));)
CPU(CpuLogarithm, return float4(log2(x), log(y), log10(x), log2(abs(y)));)
CPU(CpuExponent, return float4(exp2(x), exp(y), pow(x, y), pow(y, x));)
CPU(CpuSmallest, return float4(min(x, y), min(y, x), max(x, y), max(y, x));)
CPU(CpuSmallestZero, return float4(1 / max(-x, x), 1 / max(x, -x), 1 / min(-x, x), 1 / min(x, -x));)
CPU(CpuSignOfZero, return float4(1 / -x, 1 / (x * y), 1 / (x - x * One.x), 1 / (x * -Nought));)
// Four numbers at once, which D3DX may calculate in another way than one.
CPU(CpuFourLargest, return 1 / max(-P, P);)
CPU(CpuFourLargest2, return 1 / max(P, -P);)
CPU(CpuFourLargest3, return max(P, P.yzwx);)
CPU(CpuFourSmallest, return 1 / min(-P, P);)
CPU(CpuFourSmallest2, return min(P, P.yzwx);)
CPU(CpuFourAbsoluteAdd, return 1 / (-w * Nought + abs(P) * Nought);)
CPU(CpuFourStep, return smoothstep(-Nought, abs(P) * Nought, -1);)
CPU(CpuFourNegate, return 1 / (-P * Nought);)
CPU(CpuFourArithmetic, return (P * P.yzwx + P.zwxy) - P.wxyz;)
CPU(CpuFourRoot, return sqrt(abs(P)) + rsqrt(P);)
CPU(CpuFourFraction, return frac(P) + floor(P.yzwx);)
CPU(CpuFourCompare, return (P < P.yzwx) + (P >= P.zwxy) * 2 + (P > 0 ? P.yzwx : 7);)
CPU(CpuFourLogarithm, return log2(P) + exp2(P.yzwx);)
CPU(CpuThreeLargest, return float4(1 / max(-P.xyz, P.xyz), 1);)
CPU(CpuTwoLargest, return float4(1 / max(-P.xy, P.xy), 1 / max(-P.zw, P.zw));)
CPU(CpuCompare, return float4(x < y, x >= y, x == y, x > 0 ? y : 7);)
CPU(CpuFraction, return float4(frac(x), floor(y), ceil(x), saturate(y));)
CPU(CpuWhole, return float4((int)x, x % 3, round(x), sign(y));)
CPU(CpuSineCosine, return float4(sin(x), cos(x), tan(y), sin(y));)
CPU(CpuArcus, return float4(asin(x), acos(x), atan(x), atan2(x, y));)
CPU(CpuDot, return float4(dot(P, P.yzwx), dot(P.xyz, P.zyx), length(P.xy), distance(P.x, P.y));)
CPU(CpuNormalize, return float4(normalize(P.xyz), smoothstep(0, 1, x));)
CPU(CpuLerp, return float4(lerp(x, y, z), clamp(x, 0, 1), abs(x), step(x, y));)
CPU(CpuMatrix, return mul(mul(P, Square), Rows);)
CPU(CpuRelative, return Table[(int)Index - 12];)
CPU(CpuRelativeFar, return Table[(int)(Index * Index * 4 - 1000)];)
// A local array with a computed index: the compiler makes a table of literals of it, read with an index.
VERTEX(CpuArray, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)Index - 12];)
VERTEX(CpuArrayFar, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)(Index * Index * 4 - 1000)];)
VERTEX(CpuArrayFour, float4 a[4] = { P, -P.wzyx, abs(P), (float4)7 }; r = a[(int)Index - 12];)
VERTEX(CpuArrayFive, float4 a[5] = { P, -P.wzyx, abs(P), (float4)7, P + 1 }; r = a[(int)Index - 12];)
VERTEX(CpuArrayFraction, float4 a[5] = { P, -P.wzyx, abs(P), (float4)7, P + 1 }; r = a[Index * 0.37 - 3];)
VERTEX(CpuArrayTwo, float4 a[2] = { P, (float4)7 }; r = a[(int)Index - 12];)
VERTEX(CpuArrayScalar, float a[7] = { 1, 2, 3, 4, 5, 6, 7 }; r = a[(int)Index - 12] * P;)
VERTEX(CpuArraySeven, float4 a[7] = { (float4)1, (float4)2, (float4)3, (float4)4, float4(1,2,3,4), (float4)6, (float4)7 }; r = a[(int)Index - 12] * P;)
VERTEX(CpuArrayInside, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)Index % 3] + 0.123;)
VERTEX(CpuArrayLiteral, static const float c[4] = { 0.5, 1.5, -2.5, 7 }; r = c[(int)Index % 4] * P;)
VERTEX(CpuArrayLiteralFive, static const float4 c[5] = { (float4)1, (float4)2, float4(1,2,3,4), (float4)4, (float4)5 }; r = c[(int)Index - 9] + P;)
VERTEX(CpuArrayHuge, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)(P.x * 1e30)];)
VERTEX(CpuArrayDot, static const float4 c[5] = { (float4)1, (float4)2, float4(1,2,3,4), (float4)4, (float4)5 }; r = dot(c[(int)Index - 9], P);)
VERTEX(CpuArrayPair, static const float4 c[3] = { (float4)1, (float4)2, float4(1,2,3,4) }; r = Table[(int)Index % 3] * c[(int)Index % 3].wzyx;)
VERTEX(CpuArrayTwice, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)Table[(int)Index % 5].x + 1];)
VERTEX(CpuArrayComponent, r = P[(int)Index % 4];)
VERTEX(CpuArrayComponents, r = float4(P[(int)Index % 4], Table[(int)Index % 8][(int)Index % 3], mul(P, Rows)[(int)Index % 4], Rows[1][(int)Index % 4] * 3);)
VERTEX(CpuArrayMove, static const float4 c[3] = { (float4)1, (float4)2, float4(1,2,3,4) }; r = c[(int)Index - 12];)
VERTEX(CpuArrayBoth, static const float4 c[3] = { (float4)1, (float4)2, float4(1,2,3,4) }; r = c[(int)Index % 3] * c[(int)Index % 2].wzyx;)
VERTEX(CpuArrayOperations, static const float4 c[3] = { (float4)1, (float4)-2, float4(1,2,3,4) }; float4 a = c[(int)Index % 3]; r = float4(max(x * 0 + P.x, a.x), a.y < P.y ? 1 : 0, exp2(a.z), frac(a.w * 0.3) - sin(a.x));)
// An index that comes from a parameter or a table without a computation, step by step; D3DX cuts each step off
// toward zero. Outside the parameters and the literals it goes on as measured, at each step.
static const int Order[4] = { 2, 0, 3, 1 };
static const int Again[4] = { 1, 3, 2, 0 };
static const int Far[8] = { -1, 4, 9, -7, 100, 8, 7, -8 };
static const float4 Lines[3] = { { 1, 2, 3, 4 }, { 5, 6, 7, 8 }, { 9, 10, 11, 12 } };
VERTEX(CpuIndexParameter, r = Table[Whole];)
VERTEX(CpuIndexComponent, r = Table[Three.y] + Table[Whole + 1].wzyx;)
VERTEX(CpuIndexNumber, r = float4(Table[Whole].y, Table[Whole][Three.x - 2], P[Whole], Wholes[Flag].z);)
VERTEX(CpuIndexFloat, r = Table[Index];)
VERTEX(CpuIndexFloatHuge, r = Table[P.x] + Table[P.y];)
VERTEX(CpuIndexNegative, r = Table[-Whole];)
VERTEX(CpuIndexMatrix, r = Rows[Whole] + Square[Whole];)
VERTEX(CpuIndexLiterals, r = Lines[Whole];)
VERTEX(CpuIndexTable, r = Table[Order[Whole]];)
VERTEX(CpuIndexTableComputed, r = Table[Order[(int)Index % 4]];)
VERTEX(CpuIndexTableFar, r = Table[Far[Whole]];)
VERTEX(CpuIndexTableOfLiterals, r = Lines[Far[Whole]] + Lines[Order[Whole]] * 100;)
VERTEX(CpuIndexTableTwice, r = Table[Order[Again[Whole]]];)
VERTEX(CpuIndexTableFourTimes, r = Table[Order[Again[Order[Again[Whole]]]]];)
VERTEX(CpuIndexParameters, r = Table[Record.inner[Flag].n] + Table[Wholes[Flag].y];)
VERTEX(CpuIndexParametersTwice, r = Lines[Order[Wholes[Wholes[Flag].x].y]];)
VERTEX(CpuIndexFloatTable, r = Table[Table[Whole].x] + Table[Table[Whole].y * 3];)
VERTEX(CpuIndexOperations, r = max(Table[Whole], P) + dot(Table[Order[Whole]], Lines[Whole]) + Table[Whole] * Table[Three.x];)
VERTEX(CpuIndexLerp, r = lerp(Table[Whole], Table[Whole + 1], Index);)
VERTEX(CpuIndexCut, r = Lines[Index * 1.0001 + 3] + Lines[Index * 1.1 - 7] * 100;)
VERTEX(CpuIndexBig, float4 a[3] = { P, -P.wzyx, abs(P) }; r = a[(int)(Index * 1e8)];)
VERTEX(CpuIndexBigger, r = Lines[(int)(Index * 1e9)] + Lines[(int)(Index * -3e8)] * 100;)
VERTEX(CpuIndexBiggest, r = Lines[(int)(exp2(Index * 2 + 3) * 1.0001)] + Lines[(int)(exp2(Index * 2 + 3) * -1.0001)] * 100;)
VERTEX(CpuIndexEndless, r = Lines[P.x] + Lines[P.y * 1e30] * 100;)
// The last bits of the functions of the CPU, which a float does not show: as whole numbers, as an index, and alone (LAST).
#define LAST(value) frac((value) * 35184372088832.0)
CPU(CpuLogWhole, return float4(floor(log2(Index + 1)), floor(log2(Index * 8)), floor(log2(1 / (Index + 1))), frac(log2(Index * 4 + 4)));)
CPU(CpuPowWhole, return float4(floor(pow(Index, 3)), floor(pow(Index + 1, 5)), floor(pow(Index, 2.0 * One.x)), floor(pow(Index * Index, 0.5)));)
CPU(CpuLogSpecial, return float4(floor(log2(x * 8)), floor(log2(-y)), log2(x * 1e-30) * One.x, pow(abs(x), y));)
VERTEX(CpuLogIndex, r = Table[log2(Index + 1)] + Lines[pow(Whole, 3)];)
CPU(CpuLogLast, return float4(LAST(log2(Index + 1)), LAST(log2(Index * 0.37 + 0.1)), LAST(log(Index + 2)), LAST(log10(Index + 2)));)
CPU(CpuPowLast, return float4(LAST(pow(Index + 1, 0.3)), LAST(pow(Index * 0.03125, 2.2)), LAST(pow(Index + 1, -1.5)), LAST(exp(Index * -0.03125)));)
CPU(CpuExpLast, return float4(LAST(exp2(Index * 0.0224609375)), LAST(exp2(Index * 0.0263671875)), LAST(exp2(Index * 0.03369140625)), LAST(exp2(Index * -0.0224609375)));)
CPU(CpuSineLast, return float4(LAST(sin(Index * 26.59375)), LAST(sin(Index * 2.234375)), LAST(cos(Index * 25.109375)), LAST(cos(Index * 1.2265625)));)
CPU(CpuArcLast, return float4(LAST(asin(Index * 0.01971435546875)), LAST(asin(Index * 0.02384185791015625)), LAST(acos(Index * 0.018280029296875)), LAST(acos(Index * 0.0223846435546875)));)
CPU(CpuTangentLast, return float4(LAST(atan(Index * 0.03125)), LAST(atan(Index * 0.75)), LAST(atan2(Index, 3)), LAST(tan(Index * 1.59375)));)
CPU(CpuRootLast, return float4(LAST(sqrt(Index)), LAST(rsqrt(Index + 1)), LAST(1 / (Index + 1)), LAST(Index / 7));)
// Temporaries of the computation lie beside each other: a scalar product must not hide what is infinite in the next.
GPU(CpuDotBeside, float w0 = 1 / (Index - 4); float w1 = 1 / (Index - 9); float w2 = rsqrt(Index - 2); float d0 = dot(Table[0] * Index + 1, Square[0]); float d1 = dot(Table[1] * 3 + Index, Square[2]); float d2 = dot(Table[2].xyz + Index, Square[1].xyz); return float4(sin(d1) * V.y + 1, (d1 * 2 + w2) + V.x, w2 * V.x + 2, w2 * d0 * V.z * V.x + 3) + float4(w0 * V.x, w1 * V.y, d2 * V.z, w1 * V.w);)
GPU(CpuDotBeside2, float w0 = rsqrt(Index); float w1 = 1 / (Index - 5); float w2 = 1 / (Index - 2); float d0 = dot(Table[0] * Index + 1, Square[0]); float d1 = dot(Table[2].xyz * Index, Square[1].xyz); float d2 = dot(Table[1].xyz + Index, Rows[1].xyz); return float4(w1 * V.y + 1, w2 * d2 + V.x, (d0 * 2 + w2) * V.x + 2, w0 * d0 * V.z * V.x + 3);)
CPU(CpuPrecise, return float4((x + 16777216) - 16777216, frac(x * 43758.5453), (x * 1e30) * 1e30 * 1e-30 * 1e-30, sin(x * 1000));)
CPU(CpuStruct, return float4(Record.first * x, Record.inner[1].a.y + 1, Record.inner[0].n * 2, Record.on ? y : 3);)
// A signed weight that is 0, times something infinite. One number per shader: a driver of DX12 got them wrong only so.
GPU(LerpSigned, float r = lerp(abs(z), 1 / x, -z); return -r;)
GPU(LerpSignedRoot, float r = lerp(abs(z), rsqrt(x), -z); return -r;)
GPU(LerpSignedTwice, float r = lerp(abs(z), abs(1 / x), -z) * 2; return r;)
GPU(LerpSignedTexture, float r = lerp(abs(z), x, -z); return -r;)
GPU(LerpSignedMinus, float r = lerp(-abs(z), 1 / x, z); return r;)
GPU(LerpSignedNegate, float r = lerp(-z, 1 / x, abs(z)); return r;)
GPU(LerpSignedFour, return lerp(abs(V.zzxy), 1 / V.xyzx, -V.zzxy);)
VERTEX(VsLerpSigned, float k = lerp(abs(z), 1 / x, -z); r = -k;)
GPU(CrossSigned, return float4(-cross(-abs(V.zxw), 1 / V.xzw), 1);)
GPU(CrossSigned2, return float4(cross(abs(1 / V.xzy), -V.zyz), 1);)
VERTEX(VsNormalizeSigned, r = float4(normalize(-abs(V.zzz)), normalize(-V.zxz).x);)
GPU(NormalizeSigned, return float4(normalize(-abs(V.zxz)), normalize(-V.zzz).x);)
GPU(PowerSigned, float r = pow(abs(1 / x), -abs(z)); return r;)
GPU(PowerSigned2, float r = pow(rsqrt(x), -z); return -r;)
GPU(DotSigned, float r = dot(-abs(V.zzz), 1 / V.xxx); return -r;)
GPU(DotSigned2, float r = dot(-abs(V.zz), 1 / V.xx) - abs(z); return r;)
// One number on each side: the products come first, so nothing is infinite where only the sum of a side would be.
GPU(DotOneEach, float a = x * 2e18; float b = 1e-30 * (1 + w * w); return float4(dot(a.xxxx, b.xxxx), dot(b.xxxx, a.xxxx), dot(a.xxx, b.xxx), dot(b.xxx, a.xxx));)
GPU(DotOneEachLogarithm, float a = log2(abs(x)); float b = y * 1e-3; return float4(dot(a.xxxx, b.xxxx), dot(b.xxxx, a.xxxx), dot(-a.xxx, b.xxx), dot(b.xxx, abs(a).xxx));)
GPU(DotOneEachTexture, return float4(dot(V.yyyy, log2(abs(V.xxxx))), dot(log2(abs(V.xxxx)), V.yyyy), dot(V.yyy, log2(abs(V.xxx))), dot(log2(abs(V.xxx)), V.yyy));)
GPU(DotOneEachWild, float k = 1 / x; return float4(dot(k.xxxx, V.yyyy), dot(V.yyyy, k.xxxx), dot(k.xxx, V.yyy), dot(V.yyy, -k.xxx));)
VERTEX(VsDotOneEach, float a = x * 2e18; float b = 1e-30 * (1 + w * w); r = float4(dot(a.xxxx, b.xxxx), dot(b.xxxx, a.xxxx), dot(a.xxx, b.xxx), dot(b.xxx, a.xxx));)
VERTEX(VsDotOneEachLogarithm, float a = log2(abs(x)); float b = y * 1e-3; r = float4(dot(a.xxxx, b.xxxx), dot(b.xxxx, a.xxxx), dot(-a.xxx, b.xxx), dot(b.xxx, abs(a).xxx));)
GPU(CpuBranch, float s = 1; [branch] if (P.x > 1) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z; return s;)
GPU(CpuBranches, float s = 1; [branch] if (P.x > 1) s += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).z; [branch] if (P.y >= P.x) s += tex2Dlod(S, float4(0.1, 0.5, 0, 0)).w; return s;)
GPU(CpuLoopCount, float s = 0; [loop] for (int i = 0; i < (int)P.x; i++) { s += 1 + V.z * 0; if (s > 40) break; } return s;)
// The same signs, but on their way through a register: a vector of parts, a branch, a loop, a choice. The driver follows them there.
GPU(MovedDivide, float2 a = float2(-abs(z), y); return float4(a / V.xy, 0, 1);)
GPU(MovedMultiply, float2 a = float2(-abs(z), y); return float4(a * (1 / x), 0, 1);)
GPU(MovedRoot, float2 a = float2(-abs(z), y); return float4(a * rsqrt(x), 0, 1);)
GPU(MovedPower, float2 a = float2(-abs(z), y); return float4(pow(abs(1 / x), a), 0, 1);)
GPU(MovedThree, float3 a = float3(-abs(z), V.xy); return float4(a * (1 / x), 1);)
GPU(MovedTexture, float2 a = float2(-abs(z), y); return float4(a * V.xx, 0, 1);)
GPU(MovedDot, float3 a = float3(-abs(z), y, -y); return dot(a, 1 / V.xyw);)
GPU(MovedLerp, float2 a = float2(-abs(z), y); return float4(lerp(1 / V.xx, abs(a), a), 0, 1);)
GPU(MovedMatrix, float3 a = float3(-abs(z), y, 1); return float4(mul(a, float3x3(1 / V.xyz, V.yzw, V.zwx)), 1);)
VERTEX(VsMovedMultiply, float2 a = float2(-abs(z), y); r = float4(a * (1 / x), 0, 1);)
VERTEX(VsMovedDot, float3 a = float3(-abs(z), y, -y); r = dot(a, 1 / V.xyw);)
GPU(BranchedMultiply, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return a * (1 / x);)
GPU(BranchedMinus, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return -a * (1 / x);)
GPU(BranchedAdd, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return a * (1 / x) + w;)
GPU(BranchedDot, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return dot(a.xxx, 1 / V.xyx);)
GPU(BranchedDot2, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return dot(float3(a, V.yz), 1 / V.xyw);)
GPU(BranchedPower, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return pow(abs(1 / x), a);)
GPU(BranchedLerp, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return lerp(1 / x, abs(a), a);)
GPU(BranchedLerp2, float a = -abs(z); [branch] if (P.w > -100) a += tex2Dlod(S, float4(0.9, 0.5, 0, 0)).x * 0; return -lerp(w, 1 / x, a);)
GPU(ChosenMultiply, float a = x > 1 ? y : -abs(z); return a * (1 / x);)
GPU(LoopedMultiply, float4 a = float4(-abs(z), y, 1 / x, z); [loop] for (int i = 0; i < Three.x; i++) a = -a.yzwx; return a * (1 / x);)
GPU(LoopedDot, float4 a = float4(abs(z), saturate(-abs(y)), -z, x); [loop] for (int i = 0; i < Three.x; i++) a = -a.yzwx; float4 b = x; [loop] for (int j = 0; j < Three.x; j++) b = -b.yzwx; return dot(b.yyyy, -a.zzzz);)

// A condition that leaves a loop and is asked for again behind it, in every form a comparison can have.
GPU(BreakSaturated, float b = 1; float s = saturate(x); [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (s <= 0) break; } return s <= 0 ? b : 100;)
GPU(BreakNotAbove, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } return x <= 0 ? b : 100;)
GPU(BreakNotAboveBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } [branch] if (x <= 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakNotBelow, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x >= 0) break; } return x >= 0 ? b : 100;)
GPU(BreakNotBelowBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x >= 0) break; } [branch] if (x >= 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakBelow, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x < 0) break; } return x < 0 ? b : 100;)
GPU(BreakBelowBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x < 0) break; } [branch] if (x < 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakAbove, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x > 0) break; } return x > 0 ? b : 100;)
GPU(BreakAboveBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x > 0) break; } [branch] if (x > 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakEqual, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x == 0) break; } return x == 0 ? b : 100;)
GPU(BreakEqualBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x == 0) break; } [branch] if (x == 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakNotEqual, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x != 0) break; } return x != 0 ? b : 100;)
GPU(BreakNotEqualBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x != 0) break; } [branch] if (x != 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakNegative, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x >= y) break; } return -x >= y ? b : 100;)
GPU(BreakNegativeBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x >= y) break; } [branch] if (-x >= y) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakNegativeOne, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x > 1) break; } return -x > 1 ? b : 100;)
GPU(BreakNegativeOneBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x > 1) break; } [branch] if (-x > 1) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakAbsolute, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (abs(x) <= abs(y)) break; } return abs(x) <= abs(y) ? b : 100;)
GPU(BreakAbsoluteBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (abs(x) <= abs(y)) break; } [branch] if (abs(x) <= abs(y)) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakAbsoluteOne, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (abs(x) < 1) break; } return abs(x) < 1 ? b : 100;)
GPU(BreakAbsoluteOneBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (abs(x) < 1) break; } [branch] if (abs(x) < 1) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakNegativeAbsolute, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-abs(x) >= -1) break; } return -abs(x) >= -1 ? b : 100;)
GPU(BreakNegativeAbsoluteBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-abs(x) >= -1) break; } [branch] if (-abs(x) >= -1) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakParameter, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x >= P.y) break; } return -x >= P.y ? b : 100;)
GPU(BreakParameterBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x >= P.y) break; } [branch] if (-x >= P.y) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakBoth, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0 && y <= 0) break; } return x <= 0 && y <= 0 ? b : 100;)
GPU(BreakBothBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0 && y <= 0) break; } [branch] if (x <= 0 && y <= 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakEither, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0 || y > 1) break; } return x <= 0 || y > 1 ? b : 100;)
GPU(BreakEitherBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0 || y > 1) break; } [branch] if (x <= 0 || y > 1) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakThroughRegister, float2 a = float2(-x, y); float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (a.x >= 0) break; } [branch] if (a.x >= 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakThroughRegister2, float2 a = float2(abs(x), y); float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (a.x > 1) break; } [branch] if (a.x > 1) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakThroughRegister3, float2 a = float2(-abs(x), y); float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (a.x >= -1) break; } return a.x >= -1 ? b : 100;)
GPU(BreakOther, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } return x > 0 ? b : 100;)
GPU(BreakProduct, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } return b * (x <= 0);)
GPU(BreakLiteralCount, float b = 1; [loop] for (int i = 0; i < 4; i++) { b = b + 1; if (x <= 0) break; } [branch] if (x <= 0) b += tex2Dlod(S, 0) * 0 + 7; return b;)
GPU(BreakTwice, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } [loop] for (int k = 0; k < Three.x; k++) { b = b + 2; if (x <= 0) break; } return x <= 0 ? b : -b;)
GPU(BreakBeforeEnd, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; b = b + 0.25; if (b > 3) break; } return x <= 0 ? b : b > 3 ? -b : 100;)
GPU(BreakSelected, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; [branch] if (x <= 0) { b = b * 2; break; } } return x <= 0 ? b : 100;)
GPU(BreakContinue, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) continue; b = b + 2; if (y <= 0) break; } return x <= 0 ? b : y <= 0 ? -b : 100;)
VERTEX(VsBreakSaturated, float b = 1; float s = saturate(x); [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (s <= 0) break; } r = s <= 0 ? b : 100;)
VERTEX(VsBreakNotAbove, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x <= 0) break; } r = x <= 0 ? b : 100;)
VERTEX(VsBreakNotEqual, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (x != 0) break; } r = x != 0 ? b : 100;)
VERTEX(VsBreakNegativeBranch, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (-x >= y) break; } [branch] if (-x >= y) b += tex2Dlod(S, 0).x * 0 + 7; r = b;)
VERTEX(VsBreakAbsolute, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (abs(x) <= abs(y)) break; } r = abs(x) <= abs(y) ? b : 100;)
VERTEX(VsBreakThroughRegister2, float2 a = float2(abs(x), y); float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; if (a.x > 1) break; } [branch] if (a.x > 1) b += tex2Dlod(S, 0).x * 0 + 7; r = b;)
VERTEX(VsBreakSelected, float b = 1; [loop] for (int i = 0; i < Whole; i++) { b = b + 1; [branch] if (x <= 0) { b = b * 2; break; } } r = x <= 0 ? b : 100;)

// A choice by a number with a known upper limit, itself compared: the compiler takes the two comparisons for one.
GPU(LimitSaturate, float b = saturate(x) <= 0 ? y : -1; return b >= 0 ? 100 : z;)
GPU(LimitSaturateOne, float b = saturate(x) >= 1 ? -y : -1; return b >= 0 ? 100 : z;)
GPU(LimitSmallest, float b = min(x, 0) >= 0 ? y : -2; return b >= 0 ? 100 : z;)
GPU(LimitSmallestOne, float b = min(x, 1) >= 1 ? -y : -1; return b < 0 ? z : 100;)
GPU(LimitOther, float b = min(x, 0.5) >= 0.5 ? y : -1; return b >= 0.5 ? 100 : z;)
GPU(LimitFlatten, float s = saturate(x); float b = y; [flatten] if (s != 1) b = z <= 1; else { [loop] for (int i = 0; i < Whole; i++) { s -= 1; if (z <= 0) break; } b = y; } return -b < 0 ? y + 1 : 100;)
GPU(LimitAbsolute, float b = x == 0 ? y : -1; return b >= 0 ? 100 : z;)
GPU(LimitFour, float4 b = saturate(V) <= 0 ? V.yzwx : -1; return b >= 0 ? 100 : V.zwxy;)
VERTEX(VsLimitSaturate, float b = saturate(x) <= 0 ? y : -1; r = b >= 0 ? 100 : z;)
VERTEX(VsLimitSmallest, float b = min(x, 0) >= 0 ? y : -2; r = b >= 0 ? 100 : z;)
VERTEX(VsLimitFour, float4 b = saturate(V) <= 0 ? V.yzwx : -1; r = b >= 0 ? 100 : V.zwxy;)
