// Red, green, blue, yellow, half a second each.

texture2D Anime : ANIMATEDTEXTURE < string ResourceName = "colors.gif";  >;
sampler AnimeSamp = sampler_state { texture = <Anime>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(0.54, -0.82)
#define VALUE tex2D(AnimeSamp, uv)
#include "patch.fxsub"
