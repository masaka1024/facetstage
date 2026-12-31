// Instructions the HLSL compiler did not write in any shader seen so far, or not in every form. Results of
// Microsoft's Direct3D 9: RulesAsm.txt. Drawn like Rules.fx.
float4 P;
float4 Place; // where the input is in the texture
texture In;
sampler S = sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
VertexShader Plain = asm { vs_3_0
 dcl_position v0
 dcl_position o0
 mov o0, v0 };
#define TECHNIQUE(name) technique name { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Plain>; PixelShader = <name##_ps>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
#define VERTEX(name) technique name { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <name##_vs>; PixelShader = <Pass_ps>; VertexShaderConstant[0] = <P>; } }

PixelShader Pass_ps = asm { ps_3_0
 dcl_texcoord v0
 mov oC0, v0 };
PixelShader Subtract_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 sub oC0, r0, r0.yxwz };
TECHNIQUE(Subtract)
PixelShader AbsoluteOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 abs oC0, r0 };
TECHNIQUE(AbsoluteOp)
PixelShader CrossOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1.w, c0.x
 mov r2, r0.wzyx
 crs r1.xyz, r0, r2
 mov oC0, r1 };
TECHNIQUE(CrossOp)
PixelShader LerpOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 lrp oC0, r0.zwxy, r0, r0.yxwz };
TECHNIQUE(LerpOp)
PixelShader Dot2AddOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 dp2add oC0, r0, r0.zwzw, r0.y };
TECHNIQUE(Dot2AddOp)
PixelShader NormalizeOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 nrm r1, r0
 mov oC0, r1 };
TECHNIQUE(NormalizeOp)
PixelShader NormalizeTinyOp_ps = asm { ps_3_0
 def c1, 1e-30, 1e-19, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mul r0, r0, c1.x
 nrm r1, r0
 mov oC0, r1 };
TECHNIQUE(NormalizeTinyOp)
PixelShader NormalizeSmallOp_ps = asm { ps_3_0
 def c1, 1e-30, 1e-19, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mul r0, r0, c1.y
 nrm r1, r0
 mov oC0, r1 };
TECHNIQUE(NormalizeSmallOp)
// The larger of something negative and an absolute value: with NaN it is negative all the same. What takes an
// absolute value of that is not here: the driver of Direct3D 9 leaves it out itself and gives something negative.
PixelShader KnownSignCompare_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 cmp oC0, r1, c1.x, c1.y };
TECHNIQUE(KnownSignCompare)
PixelShader KnownSignSaturate_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 mov_sat oC0, r1 };
TECHNIQUE(KnownSignSaturate)
PixelShader KnownSignLargest_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 max oC0, r1, c1.z };
TECHNIQUE(KnownSignLargest)
PixelShader KnownSignPredicate_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 mov r2, c1.y
 setp_ge p0, r1, c1.z
 (p0) mov r2, c1.x
 mov oC0, r2 };
TECHNIQUE(KnownSignPredicate)
PixelShader KnownSignLess_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 mov r2, c1.y
 setp_lt p0, r1, c1.z
 (p0) mov r2, c1.x
 mov oC0, r2 };
TECHNIQUE(KnownSignLess)
PixelShader KnownSignSmallest_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 min r2, r1, c1.x
 max oC0, r2, c1.z };
TECHNIQUE(KnownSignSmallest)
PixelShader KnownSignFlow_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 mov r2, c1.y
 if_ge r1.x, c1.z
  mov r2.x, c1.x
 endif
 if_lt r1.x, c1.z
  mov r2.y, c1.x
 endif
 if_ge r1.y, c1.z
  mov r2.z, c1.x
 endif
 if_ne r1.y, r1.y
  mov r2.w, c1.x
 endif
 mov oC0, r2 };
TECHNIQUE(KnownSignFlow)
PixelShader PlainSmallest_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 min r2, r0, c1.x
 max r2, r2, c1.z
 add oC0, r2, c1.x };
TECHNIQUE(PlainSmallest)
PixelShader PlainLargest_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1, -r0_abs.yxwz, r0_abs
 max r2, r0, c1.z
 min r2, r2, c1.x
 add oC0, r2, c1.x };
TECHNIQUE(PlainLargest)
// Products with a sign on a factor, with r1 = 1 / r0, so 0 meets infinity.
PixelShader NegativeTimes_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mul oC0, -r0, r1 };
TECHNIQUE(NegativeTimes)
PixelShader TimesNegative_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mul oC0, r0.yxwz, -r1.yxwz };
TECHNIQUE(TimesNegative)
PixelShader NegativeTimesOne_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mul oC0, -r0, r1.x };
TECHNIQUE(NegativeTimesOne)
PixelShader NegativeSquare_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mul r1, -r1, r1.x
 mul oC0, r1, r0 };
TECHNIQUE(NegativeSquare)
PixelShader NegativeAdd_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mad oC0, -r0, r1.xxzz, c1.x };
TECHNIQUE(NegativeAdd)
PixelShader NegativeAbsoluteAdd_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mad oC0, -r0_abs, r1, r0 };
TECHNIQUE(NegativeAbsoluteAdd)
PixelShader NegativeAbsoluteTimes_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 mul oC0, r1, -r0_abs };
TECHNIQUE(NegativeAbsoluteTimes)
PixelShader NegativeDot_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 dp3 r2.x, -r0.x, r1
 dp4 r2.y, -r0, r1
 dp3 r2.z, r0, -r1.x
 dp2add r2.w, -r0, r1, c1.x
 mov oC0, r2 };
TECHNIQUE(NegativeDot)
PixelShader DotOneEachOp_ps = asm { ps_3_0
 def c1, 2e18, 1e-30, 1e-19, 2e38
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mov r1.y, c1.y
 dp4 r2.x, r1.x, r1.y
 dp4 r2.y, r1.y, r1.x
 dp3 r2.z, r1.x, r1.y
 dp3 r2.w, r1.y, r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneEachOp)
PixelShader DotOneEachMinus_ps = asm { ps_3_0
 def c1, 2e18, 1e-30, 1e-19, 2e38
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mov r1.y, c1.y
 dp4 r2.x, -r1.x, r1.y
 dp4 r2.y, r1.y, r1_abs.x
 dp3 r2.z, r1.x, -r1_abs.y
 dp3 r2.w, -r1.y, -r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneEachMinus)
PixelShader DotOneEachConstant_ps = asm { ps_3_0
 def c1, 2e18, 1e-30, 1e-19, 2e38
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mov r3.x, c1.w
 dp4 r2.x, r3.x, c1.y
 dp4 r2.y, c1.y, r3.x
 dp4 r2.z, r1.y, c1.w
 dp4 r2.w, c1.w, r1.y
 mov oC0, r2 };
TECHNIQUE(DotOneEachConstant)
PixelShader DotOneEachRegisters_ps = asm { ps_3_0
 def c1, 2e18, 1e-30, 1e-19, 2e38
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mov r3, c1.y
 dp4 r2.x, r1.x, r3.x
 dp4 r2.y, r3.x, r1.x
 dp3 r2.z, r1.x, r3.x
 dp3 r2.w, r3.x, r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneEachRegisters)
PixelShader DotOneEachSquare_ps = asm { ps_3_0
 def c1, 2e18, 1e-30, 1e-19, 2e38
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mul r1.x, r0.x, c1.z
 mul r3.x, r0.x, c1.x
 dp4 r2.x, r1.x, r1.x
 dp3 r2.y, r1.x, r1.x
 dp4 r2.z, r3.x, -r3.x
 dp3 r2.w, r1_abs.x, r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneEachSquare)
PixelShader DotOneEachUnderflow_ps = asm { ps_3_0
 def c1, 1e-19, 2e18, 1e-30, 0
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1.x
 mul r3, r0_abs.x, c1.x
 dp4 r2.x, r1.x, r3.x
 dp4 r2.y, r3.x, r1.x
 dp3 r2.z, r1.x, r3.x
 dp3 r2.w, -r3.x, r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneEachUnderflow)
PixelShader Dot2AddOneEach_ps = asm { ps_3_0
 def c1, 1e-19, 2e18, 1e-30, 0
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1
 mov r3.x, c1.z
 dp2add r2.x, r1.y, r3.x, r0.w
 dp2add r2.y, r3.x, r1.y, r0.w
 dp2add r2.z, r1.x, r1.x, c1.w
 dp2add r2.w, r1.x, r1.x, r0.x
 mov oC0, r2 };
TECHNIQUE(Dot2AddOneEach)
PixelShader DotOneUnderflow_ps = asm { ps_3_0
 def c1, 1e-19, 2e18, 1e-30, 0
 dcl_2d s0
 texldl r0, c7, s0
 mul r1, r0.x, c1.x
 mul r3, r0, c1.x
 dp4 r2.x, r1.x, r3.xxxy
 dp4 r2.y, r3.xxxw, r1.x
 dp3 r2.z, r1.x, r3.xxy
 dp3 r2.w, r3.xxz, r1.x
 mov oC0, r2 };
TECHNIQUE(DotOneUnderflow)
PixelShader NegativeSum_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 dp4 r2.x, r0_abs.y, -c1.z
 dp4 r2.y, r1.y, -r0.y
 dp3 r2.z, -r1.z, -r0.zzww
 dp3 r2.w, -r1.x, -r0_abs.x
 mov oC0, r2 };
TECHNIQUE(NegativeSum)
PixelShader NegativeDot2_ps = asm { ps_3_0
 def c1, 1, 2, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 rcp r1.y, r0.y
 rcp r1.z, r0.z
 rcp r1.w, r0.w
 dp3 r2.x, -r0.x, r0
 dp3 r2.y, -r1.x, r0
 dp4 r2.z, r1, -r0_abs
 dp2add r2.w, r1_abs, -r0.x, -r0.y
 mov oC0, r2 };
TECHNIQUE(NegativeDot2)
PixelShader PowerOp_ps = asm { ps_3_0
 dcl_2d s0
 texldl r0, c7, s0
 pow r1.x, r0.x, r0.y
 pow r1.y, r0.y, r0.x
 mov r1.zw, c0
 mov oC0, r1 };
TECHNIQUE(PowerOp)
PixelShader Predicate_ps = asm { ps_3_0
 def c1, 1, 2, 3, 4
 def c2, 10, 20, 30, 40
 mov r0, c1
 mov r1, c0
 setp_gt p0, r1, r1.yxwz
 (p0) add r0, r0, c2
 (!p0.x) mov r0.w, c2.x
 mov oC0, r0 };
TECHNIQUE(Predicate)
PixelShader PredicateBranch_ps = asm { ps_3_0
 def c1, 1, 2, 3, 0
 defi i0, 6, 0, 1, 0
 mov r0, c1
 mov r1, c0
 setp_le p0, r1.x, r1.y
 if p0.x
  add r0.x, r0, c1.y
 else
  add r0.y, r0, c1.z
 endif
 rep i0
  add r0.z, r0, c1.x
  setp_gt p0, r0.z, c0.w
  breakp p0.y
 endrep
 mov oC0, r0 };
TECHNIQUE(PredicateBranch)
PixelShader CompareAll_ps = asm { ps_3_0
 def c1, 0, 1, 2, 4
 def c2, 8, 16, 32, 64
 mov r1, c0
 mov r0, c1.x
 if_gt r1.x, r1.y
  add r0.x, r0.x, c1.y
 endif
 if_eq r1.x, r1.y
  add r0.x, r0.x, c1.z
 endif
 if_ge r1.x, r1.y
  add r0.x, r0.x, c1.w
 endif
 if_lt r1.x, r1.y
  add r0.x, r0.x, c2.x
 endif
 if_ne r1.x, r1.y
  add r0.x, r0.x, c2.y
 endif
 if_le r1.x, r1.y
  add r0.x, r0.x, c2.z
 endif
 mov oC0, r0 };
TECHNIQUE(CompareAll)
PixelShader Relative_ps = asm { ps_3_0
 defi i0, 3, 1, 2, 0
 def c1, 0, 1, 2, 4
 dcl_texcoord0 v0
 dcl_texcoord1 v1
 dcl_texcoord2 v2
 dcl_texcoord3 v3
 dcl_texcoord4 v4
 dcl_texcoord5 v5
 mov r0, c1.x
 loop aL, i0
  add r0, r0, v0[aL]
 endloop
 mov oC0, r0 };
VertexShader Relative_vs = asm { vs_3_0
 def c1, 1, 2, 3, 4
 def c2, 10, 20, 30, 40
 def c3, 100, 200, 300, 400
 def c5, 0.25, 1, 0, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 dcl_texcoord1 o2
 dcl_texcoord2 o3
 dcl_texcoord3 o4
 dcl_texcoord4 o5
 dcl_texcoord5 o6
 mov o0, v0
 mov o1, c1
 mov o2, c2
 mov o3, c3
 mov o4, c1.wzyx
 mov o5, c2.wzyx
 mov o6, c3.wzyx };
technique RelativeInput { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Relative_vs>; PixelShader = <Relative_ps>; } }
VertexShader RelativeOutput_vs = asm { vs_3_0
 def c1, 1, 2, 3, 4
 def c2, 10, 20, 30, 40
 defi i0, 3, 2, 2, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 dcl_texcoord1 o2
 dcl_texcoord2 o3
 dcl_texcoord3 o4
 dcl_texcoord4 o5
 dcl_texcoord5 o6
 mov o0, v0
 mov o1, c1
 mov o2, c1
 mov o3, c1
 mov o4, c1
 mov o5, c1
 mov o6, c1
 loop aL, i0
  mov o0[aL], c2
 endloop };
technique RelativeOutput { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <RelativeOutput_vs>; PixelShader = <Relative_ps>; } }
VertexShader Address_vs = asm { vs_3_0
 def c1, 1, 2, 3, 4
 def c2, 10, 20, 30, 40
 def c3, 100, 200, 300, 400
 def c4, 5, 6, 7, 8
 def c5, 0, 0, 4, 0
 def c6, 9, 11, 12, 13
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 mov o0, v0
 mov r0, c0
 max r0, r0, -c5.z
 min r0, r0, c5.z
 mova a0, r0
 mov r1.x, c2[a0.x].x
 mov r1.y, c2[a0.y].y
 mov r1.z, c2[a0.z].z
 mov r1.w, c2[a0.w].w
 mov o1, r1 };
VERTEX(Address)
VertexShader VsNormalizeOp_vs = asm { vs_3_0
 def c1, 1e-30, 1e-19, 1e10, -1e10
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov r0, c0
 min r0, r0, c1.z
 max r0, r0, c1.w
 mul r0, r0, v0.x
 nrm r1, r0
 mov o1, r1
 mov o0, v0 };
VERTEX(VsNormalizeOp)
VertexShader VsNormalizeTinyOp_vs = asm { vs_3_0
 def c1, 1e-30, 1e-19, 1e10, -1e10
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov r0, c0
 min r0, r0, c1.z
 max r0, r0, c1.w
 mul r0, r0, c1.x
 nrm r1, r0
 mov o1, r1
 mov o0, v0 };
VERTEX(VsNormalizeTinyOp)
VertexShader VsNormalizeSmallOp_vs = asm { vs_3_0
 def c1, 1e-30, 1e-19, 1e10, -1e10
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov r0, c0
 min r0, r0, c1.z
 max r0, r0, c1.w
 mul r0, r0, c1.y
 nrm r1, r0
 mov o1, r1
 mov o0, v0 };
VERTEX(VsNormalizeSmallOp)
VertexShader SignOp_vs = asm { vs_3_0
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 mov o0, v0
 mov r0, c0
 sgn r1, r0, r2, r3
 mov o1, r1 };
VERTEX(SignOp)
VertexShader SetOp_vs = asm { vs_3_0
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 mov o0, v0
 mov r0, c0
 slt r1.x, r0.x, r0.y
 sge r1.y, r0.x, r0.y
 slt r1.z, r0.y, r0.x
 sge r1.w, r0.y, r0.x
 mov o1, r1 };
VERTEX(SetOp)
VertexShader LoopRegister_vs = asm { vs_3_0
 def c1, 0, 1, 2, 4
 def c2, 3, 5, 0, 0
 def c4, 7, 9, 0, 0
 defi i0, 5, 3, -2, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord0 o1
 mov o0, v0
 mov r1, c1.x
 loop aL, i0
  add r1.x, r1.x, c1[aL].y
  add r1.y, r1.y, c1.y
  mov r2.x, c1[aL].x
  mad r1.z, r1.z, c1.z, r2.x
 endloop
 mov o1, r1 };
VERTEX(LoopRegister)
// One instruction reads a component that it writes itself: what is infinite moves on to the next one.
PixelShader MoveOverlap_ps = asm { ps_3_0
 def c1, 2, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 rcp r1.x, r0.x
 mov r1.y, c1.x
 mov r1.xz, r1.yyxx
 mul oC0, r1.z, r0 };
TECHNIQUE(MoveOverlap)
// An absolute value of what is known to be negative.
VertexShader Handed_vs = asm { vs_3_0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov o1, c0 };
PixelShader HandedAbsolute1_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.x, -v0_abs.y
 mov r1.z, v0.x
 mov r1.xz, -r1_abs
 mov r1.y, c0.z
 dp3 oC0, c1.x, r1 };
technique HandedAbsolute1 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute1_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute2_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.x, -v0_abs.y
 mov r1.z, v0.x
 mov r1.xz, -r1_abs
 mov oC0, r1.xzxz };
technique HandedAbsolute2 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute2_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute3_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.x, -v0_abs.y
 mov r1.x, -r1_abs.x
 add oC0, r1.x, c0 };
technique HandedAbsolute3 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute3_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute4_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.x, -v0_abs.y
 mov r1.x, r1_abs.x
 add oC0, r1.x, c0 };
technique HandedAbsolute4 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute4_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute5_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.x, -v0_abs.y
 add oC0, -r1_abs.x, c0 };
technique HandedAbsolute5 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute5_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute6_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1, -v0_abs
 add oC0, -r1_abs, c0.yzwx };
technique HandedAbsolute6 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute6_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute7_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1, -v0_abs
 add oC0, r1_abs, c0.yzwx };
technique HandedAbsolute7 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute7_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute8_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1, -v0_abs
 mov r1, -r1_abs
 mov r1.y, c1.x
 mov oC0, r1 };
technique HandedAbsolute8 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute8_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader HandedAbsolute9_ps = asm { ps_3_0
 def c1, 2, 0, -3, 0
 dcl_texcoord v0
 mov r1.xy, -v0_abs
 mov r1.zw, v0
 mov oC0, -r1_abs };
technique HandedAbsolute9 { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedAbsolute9_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
// Every instruction that compares, with the condition that left the loop asked for again.
PixelShader LoopGtNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_gt -r0.x, c1.x
 endrep
 if_gt -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGtNegative)
PixelShader LoopGtPair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_gt r0.x, -r0.x
 endrep
 if_gt r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGtPair)
PixelShader LoopGtAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_gt r0_abs.x, c1.y
 endrep
 if_gt r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGtAbsolute)
PixelShader LoopGtNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_gt -r0_abs.x, -c1.y
 endrep
 if_gt -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGtNegativeAbsolute)
PixelShader LoopPredicateGt_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_gt p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_gt p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateGt)
PixelShader LoopEqNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_eq -r0.x, c1.x
 endrep
 if_eq -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopEqNegative)
PixelShader LoopEqPair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_eq r0.x, -r0.x
 endrep
 if_eq r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopEqPair)
PixelShader LoopEqAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_eq r0_abs.x, c1.y
 endrep
 if_eq r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopEqAbsolute)
PixelShader LoopEqNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_eq -r0_abs.x, -c1.y
 endrep
 if_eq -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopEqNegativeAbsolute)
PixelShader LoopPredicateEq_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_eq p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_eq p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateEq)
PixelShader LoopGeNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ge -r0.x, c1.x
 endrep
 if_ge -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGeNegative)
PixelShader LoopGePair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ge r0.x, -r0.x
 endrep
 if_ge r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGePair)
PixelShader LoopGeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ge r0_abs.x, c1.y
 endrep
 if_ge r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGeAbsolute)
PixelShader LoopGeNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ge -r0_abs.x, -c1.y
 endrep
 if_ge -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopGeNegativeAbsolute)
PixelShader LoopPredicateGe_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_ge p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_ge p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateGe)
PixelShader LoopLtNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_lt -r0.x, c1.x
 endrep
 if_lt -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLtNegative)
PixelShader LoopLtPair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_lt r0.x, -r0.x
 endrep
 if_lt r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLtPair)
PixelShader LoopLtAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_lt r0_abs.x, c1.y
 endrep
 if_lt r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLtAbsolute)
PixelShader LoopLtNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_lt -r0_abs.x, -c1.y
 endrep
 if_lt -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLtNegativeAbsolute)
PixelShader LoopPredicateLt_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_lt p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_lt p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateLt)
PixelShader LoopNeNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ne -r0.x, c1.x
 endrep
 if_ne -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopNeNegative)
PixelShader LoopNePair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ne r0.x, -r0.x
 endrep
 if_ne r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopNePair)
PixelShader LoopNeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ne r0_abs.x, c1.y
 endrep
 if_ne r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopNeAbsolute)
PixelShader LoopNeNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ne -r0_abs.x, -c1.y
 endrep
 if_ne -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopNeNegativeAbsolute)
PixelShader LoopPredicateNe_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_ne p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_ne p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateNe)
PixelShader LoopLeNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_le -r0.x, c1.x
 endrep
 if_le -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLeNegative)
PixelShader LoopLePair_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_le r0.x, -r0.x
 endrep
 if_le r0.x, -r0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLePair)
PixelShader LoopLeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_le r0_abs.x, c1.y
 endrep
 if_le r0_abs.x, c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLeAbsolute)
PixelShader LoopLeNegativeAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_le -r0_abs.x, -c1.y
 endrep
 if_le -r0_abs.x, -c1.y
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopLeNegativeAbsolute)
PixelShader LoopPredicateLe_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  setp_le p0, -r0, r0_abs.yxwz
  breakp p0.x
 endrep
 setp_le p0, -r0, r0_abs.yxwz
 (p0) mov r2, r1
 mov oC0, r2 };
TECHNIQUE(LoopPredicateLe)
PixelShader LoopCmpNegative_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_ge -r0.x, c1.x
 endrep
 cmp oC0, -r0.x, r1, r2 };
TECHNIQUE(LoopCmpNegative)
PixelShader LoopCmpAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_le r0_abs.x, c1.x
 endrep
 cmp oC0, -r0_abs.x, r1, r2 };
TECHNIQUE(LoopCmpAbsolute)
PixelShader LoopCmpRegister_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 mov r3, -r0
 rep i0
  add r1, r1, c1.y
  break_ge r3.x, c1.x
 endrep
 cmp oC0, r3.x, r1, r2 };
TECHNIQUE(LoopCmpRegister)
PixelShader HandedLoopPredicateBreak_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_texcoord v0
 mov r0, v0
 mov r1, c1.y
 mov r2, c1.w
 setp_ge p0, -r0.x, c1.x
 rep i0
  add r1, r1, c1.y
  if p0.x
   break
  endif
 endrep
 (p0) mov r2, r1
 mov oC0, r2 };
technique HandedLoopPredicateBreak { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedLoopPredicateBreak_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
PixelShader LoopPredicateNot_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 max r0, r0, -c1.w // without NaN: the compiler turns !(a >= b) into a < b
 setp_ge p0, -r0.x, c1.x
 rep i0
  add r1, r1, c1.y
  breakp !p0.x
 endrep
 if !p0.x
  mov r2, r1
 endif
 mov oC0, r2 };
TECHNIQUE(LoopPredicateNot)
PixelShader LoopTexKill_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  break_lt -r0.x, c1.x
 endrep
 mov r2, -r0.x
 texkill r2
 mov oC0, r1 };
TECHNIQUE(LoopTexKill)
PixelShader HandedLoopInsideIf_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_texcoord v0
 mov r0, v0
 mov r1, c1.y
 mov r2, c1.w
 rep i0
  add r1, r1, c1.y
  if_ge -r0.x, c1.x
   add r1, r1, c1.z
   break
  endif
 endrep
 if_ge -r0.x, c1.x
  mov r2, r1
 endif
 mov oC0, r2 };
technique HandedLoopInsideIf { pass P { AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = <Handed_vs>; PixelShader = <HandedLoopInsideIf_ps>; VertexShaderConstant[0] = <P>; PixelShaderConstant[0] = <P>; PixelShaderConstant[7] = <Place>; Sampler[0] = <S>; } }
VertexShader VsLoopSlt_vs = asm { vs_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r1, c0
 mov r2, c1.y
 rep i0
  add r2, r2, c1.y
  break_lt -r1.x, c1.x
 endrep
 slt r3, -r1.x, c1.x
 mad o1, r2, r3, c1.z };
VERTEX(VsLoopSlt)
VertexShader VsLoopSge_vs = asm { vs_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r1, c0
 mov r2, c1.y
 rep i0
  add r2, r2, c1.y
  break_ge -r1.x, c1.x
 endrep
 sge r3, -r1.x, c1.x
 mad o1, r2, r3, c1.z };
VERTEX(VsLoopSge)
VertexShader VsLoopSgeAbsolute_vs = asm { vs_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r1, c0
 mov r2, c1.y
 rep i0
  add r2, r2, c1.y
  break_ge -r1_abs.x, -c1.y
 endrep
 sge r3, -r1_abs.x, -c1.y
 mad o1, r2, r3, c1.z };
VERTEX(VsLoopSgeAbsolute)
VertexShader VsLoopSltPair_vs = asm { vs_3_0
 def c1, 0, 1, 2, 100
 defi i0, 3, 0, 0, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r1, c0
 mov r2, c1.y
 rep i0
  add r2, r2, c1.y
  break_lt r1.x, -r1.x
 endrep
 slt r3, r1.x, -r1.x
 mad o1, r2, r3, c1.z };
VERTEX(VsLoopSltPair)
VertexShader VsLoopCounter_vs = asm { vs_3_0
 def c1, 0, 1, 2, 100
 def c2, 3, 4, 5, 6
 def c3, 7, 8, 9, 10
 def c4, 11, 12, 13, 14
 defi i0, 4, 1, 1, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r1, c0
 mov r2, c1.y
 loop aL, i0
  add r2, r2, c0[aL]
  break_ge -r1.x, c1.x
  add r2, r2, c1.y
 endloop
 sge r3, -r1.x, c1.x
 mad o1, r2, r3, r2 };
VERTEX(VsLoopCounter)
// Equal to the literal 0, for the negative of an absolute value. (With a constant the D3D9 driver errs too, so it cannot
// be the judge there: "parity asm" with Microsoft's reference rasterizer is.)
PixelShader ZeroEqTextureAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 dcl_2d s0
 texldl r0, c7, s0
 mov r3, c0
 mov r2, c1.y
 setp_eq p0, -r0_abs, c1.x
 (p0) mov r2, c1.z
 if_eq -r0_abs.y, c1.x
  add r2, r2, c1.w
 endif
 mov oC0, r2 };
TECHNIQUE(ZeroEqTextureAbsolute)
PixelShader ZeroEqMixed_ps = asm { ps_3_0
 def c1, 0, 1, 2, 3
 mov r3, c0
 mov r2, c1.y
 setp_eq p0, c1.xyxw, -r3
 (p0) mov r2, c1.z
 mov oC0, r2 };
TECHNIQUE(ZeroEqMixed)
PixelShader ZeroNeTextureAbsolute_ps = asm { ps_3_0
 def c1, 0, 1, 2, 100
 dcl_2d s0
 texldl r0, c7, s0
 mov r3, c0
 mov r2, c1.y
 setp_ne p0, -r0_abs, c1.x
 (p0) mov r2, c1.z
 if_ne -r0_abs.y, c1.x
  add r2, r2, c1.w
 endif
 mov oC0, r2 };
TECHNIQUE(ZeroNeTextureAbsolute)
PixelShader ZeroNeMixed_ps = asm { ps_3_0
 def c1, 0, 1, 2, 3
 mov r3, c0
 mov r2, c1.y
 setp_ne p0, c1.xyxw, -r3
 (p0) mov r2, c1.z
 mov oC0, r2 };
TECHNIQUE(ZeroNeMixed)
// The same with predicates and other limits.
PixelShader LimitHalfGe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.w
 mov r2.x, c2.x
 setp_ge p0, r1.x, c1.w
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.w
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitHalfGe)
PixelShader LimitHalfLe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.w
 mov r2.x, c2.x
 setp_le p0, c1.w, r1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.w
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitHalfLe)
PixelShader LimitZeroGe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.x
 mov r2.x, c2.x
 setp_ge p0, r1.x, c1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.x
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitZeroGe)
PixelShader LimitZeroLe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.x
 mov r2.x, c2.x
 setp_le p0, c1.x, r1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.x
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitZeroLe)
PixelShader LimitMinusGe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.z
 mov r2.x, c2.x
 setp_ge p0, r1.x, c1.z
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.z
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitMinusGe)
PixelShader LimitMinusLe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 min r1.x, r0.x, c1.z
 mov r2.x, c2.x
 setp_le p0, c1.z, r1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.z
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitMinusLe)
PixelShader LimitMostZeroGe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1.x, r0.x, c1.x
 mov r2.x, c2.x
 setp_ge p0, r1.x, c1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.x
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitMostZeroGe)
PixelShader LimitMostZeroLe_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 100, 0, 0
 dcl_2d s0
 texldl r0, c7, s0
 max r1.x, r0.x, c1.x
 mov r2.x, c2.x
 setp_le p0, c1.x, r1.x
 (p0.x) mov r2.x, r0.y
 setp_ge p0, r2.x, c1.x
 mov r3, r0.z
 (p0.x) mov r3, c2.y
 mov oC0, r3 };
TECHNIQUE(LimitMostZeroLe)
VertexShader VsLimitSge_vs = asm { vs_3_0
 def c1, 0, 1, -1, 0.5
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r0, c0
 min r1, r0, c1.w
 sge r2, r1, c1.w
 lrp r3, r2, r0.yzwx, c1.z
 sge o1, r3, c1.x };
VERTEX(VsLimitSge)
// A register that starts with a literal, is changed only by literals and decides in the loop: the compiler gave up.
PixelShader StartEmpty_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 2, 3, 0
 defi i0, 4, 0, 1, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, r0
 mov r2, c1.y
 rep i0
 if_ge r2.x, c1.x
 add r2, r2, c2.y
 break_gt r0.z, c1.x
 endif
 endrep
 mov r3, r2
 add r3, r3, r0
 mov oC0, r3 };
TECHNIQUE(StartEmpty)
PixelShader StartOther_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 2, 3, 0
 defi i0, 4, 0, 1, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, r0
 mov r2, c1.y
 rep i0
 if_lt r2.x, c1.x
 add r1, r1, r0
 else
 add r2, r2, c2.y
 break_gt r0.z, c1.x
 endif
 endrep
 mov r3, r1
 add r3, r3, r0
 mov oC0, r3 };
TECHNIQUE(StartOther)
PixelShader StartAfter_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 2, 3, 0
 defi i0, 4, 0, 1, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, r0
 mov r2, c1.y
 rep i0
 if_lt r2.x, c1.x
 else
 add r2, r2, c2.y
 endif
 break_gt r0.z, c1.x
 endrep
 mov r3, r2
 add r3, r3, r0
 mov oC0, r3 };
TECHNIQUE(StartAfter)
PixelShader StartStep_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 2, 3, 0
 defi i0, 4, 0, 1, 0
 dcl_2d s0
 texldl r0, c7, s0
 mov r1, r0
 mov r2, c1.y
 rep i0
 if_lt r2.x, c2.z
 add r1, r1, r0
 else
 mul r1, r1, r0
 endif
 add r2, r2, c1.y
 break_lt r0.x, c1.x
 endrep
 mov r3, r1
 add r3, r3, r0
 mov oC0, r3 };
TECHNIQUE(StartStep)
VertexShader VsStartStep_vs = asm { vs_3_0
 def c1, 0, 1, -1, 0.5
 def c2, -100, 2, 3, 0
 defi i0, 4, 0, 1, 0
 dcl_position v0
 dcl_position o0
 dcl_texcoord o1
 mov o0, v0
 mov r0, c0
 mov r1, r0
 mov r2, c1.y
 rep i0
 if_lt r2.x, c2.z
 add r1, r1, r0
 else
 mul r1, r1, r0
 endif
 add r2, r2, c1.y
 break_lt r0.x, c1.x
 endrep
 add o1, r1, r0 };
VERTEX(VsStartStep)
// A choice between 0 and the number itself: the compiler makes min or max of some, which lose NaN.
PixelShader ChoiceSame_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, r0, c1.x, r0
 mov oC0, r1 };
TECHNIQUE(ChoiceSame)
PixelShader ChoiceTurned_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, r0, c1.x, -r0
 mov oC0, r1 };
TECHNIQUE(ChoiceTurned)
PixelShader ChoiceNegativeSame_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, -r0, c1.x, -r0
 mov oC0, r1 };
TECHNIQUE(ChoiceNegativeSame)
PixelShader ChoiceNegativeTurned_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, -r0, c1.x, r0
 mov oC0, r1 };
TECHNIQUE(ChoiceNegativeTurned)
PixelShader ChoiceFirst_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, r0, r0, c1.x
 mov oC0, r1 };
TECHNIQUE(ChoiceFirst)
PixelShader ChoiceFirstTurned_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, -r0, r0, c1.x
 mov oC0, r1 };
TECHNIQUE(ChoiceFirstTurned)
PixelShader ChoiceLanes_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 cmp r1, r0, c1.x, -r0.xyzx
 mov oC0, r1 };
TECHNIQUE(ChoiceLanes)
PixelShader ChoiceTwice_ps = asm { ps_3_0
 def c1, 0, 1, -1, 0.5
 dcl_2d s0
 texldl r0, c7, s0
 mov_sat r2, r0
 add r2, r2, -c1.y
 cmp r1, r2, c1.z, -r2
 cmp r1, r1, r0.yzwx, -r1
 mov oC0, r1 };
TECHNIQUE(ChoiceTwice)
