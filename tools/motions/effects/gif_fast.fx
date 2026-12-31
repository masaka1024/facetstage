// Twice as fast, and a quarter of a second later.

texture2D Anime : ANIMATEDTEXTURE < string ResourceName = "colors.gif"; float Offset = 0.25; float Speed = 2.0; >;
sampler AnimeSamp = sampler_state { texture = <Anime>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(0.72, -0.82)
#define VALUE tex2D(AnimeSamp, uv)
#include "patch.fxsub"
