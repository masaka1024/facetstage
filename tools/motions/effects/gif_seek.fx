// Picked by the panel value X: seconds in the animation.
float Seek : CONTROLOBJECT < string name = "(self)"; string item = "X"; >;
texture2D Anime : ANIMATEDTEXTURE < string ResourceName = "colors.gif"; string SeekVariable = "Seek"; >;
sampler AnimeSamp = sampler_state { texture = <Anime>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(0.9, -0.82)
#define VALUE tex2D(AnimeSamp, uv)
#include "patch.fxsub"
