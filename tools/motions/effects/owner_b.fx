// Shows what owner_inner.fx reads from its owner
texture2D OwnerMapB : OFFSCREENRENDERTARGET <
    string Description = "Shows what owner_inner.fx reads from its owner";
    int Width = 16; int Height = 16;
    float4 ClearColor = { 0, 0, 0, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=hide; marker.x=owner_inner.fx; *=hide;";
>;
sampler MapSamp = sampler_state { texture = <OwnerMapB>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(-0.72, 0.82)
#define VALUE tex2D(MapSamp, uv)
#include "patch.fxsub"
