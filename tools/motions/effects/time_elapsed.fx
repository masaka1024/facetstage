// The time since the last drawing as blue, 0.1 seconds are full.
float Elapsed : ELAPSEDTIME;
#define PLACE float2(0.36, -0.82)
#define VALUE float4(0, 0, saturate(Elapsed * 10), 1)
#include "patch.fxsub"
