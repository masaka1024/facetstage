// Draws marker.x with the effect that belongs to its file
texture2D MainDefaultMap : OFFSCREENRENDERTARGET <
    string Description = "Draws marker.x with the effect that belongs to its file";
    int Width = 16; int Height = 16;
    float4 ClearColor = { 0, 0, 0, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=hide; marker.x=main_default; *=hide;";
>;
sampler MapSamp = sampler_state { texture = <MainDefaultMap>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(-0.54, 0.82)
#define VALUE tex2D(MapSamp, uv)
#include "patch.fxsub"
