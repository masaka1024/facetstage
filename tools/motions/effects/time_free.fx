// The time as green: goes on by the clock while MMD is stopped.
float Time : TIME;
#define PLACE float2(0.18, -0.82)
#define VALUE float4(0, frac(Time / 10), 0, 1)
#include "patch.fxsub"
