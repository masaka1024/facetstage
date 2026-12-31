// Has one offscreen target, which comes first by its name and last by its owner.
texture2D MapA : OFFSCREENRENDERTARGET <
    string Description = "MapA: target of tabs_second.fx, no effects";
    int Width = 128; int Height = 128;
    float4 ClearColor = { 0, 0, 0, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=hide; *=none;";
>;
sampler SampA = sampler_state { texture = <MapA>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(0.78, 0.7)
#define VALUE tex2D(SampA, uv)
#include "window.fxsub"
