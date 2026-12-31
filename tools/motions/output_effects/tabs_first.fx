// Has two offscreen targets, whose names go against the alphabet: is it the names or the places that order the tabs?
texture2D MapZ : OFFSCREENRENDERTARGET <
    string Description = "MapZ: first target of tabs_first.fx, all blue";
    int Width = 128; int Height = 128;
    float4 ClearColor = { 0, 0, 0, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=hide; *=blue.fx;";
>;
texture2D MapM : OFFSCREENRENDERTARGET <
    string Description = "MapM: second target of tabs_first.fx, as on the main screen by default";
    int Width = 128; int Height = 128;
    float4 ClearColor = { 0, 0, 0, 1 };
    float ClearDepth = 1.0;
    string DefaultEffect = "self=hide; *=main_default;";
>;
sampler SampZ = sampler_state { texture = <MapZ>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
sampler SampM = sampler_state { texture = <MapM>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };
#define PLACE float2(-0.78, 0.7)
#define VALUE (uv.y < 0.5 ? tex2D(SampZ, float2(uv.x, uv.y * 2)) : tex2D(SampM, float2(uv.x, uv.y * 2 - 1)))
#include "window.fxsub"
