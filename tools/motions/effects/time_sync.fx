// The time as red, 10 seconds are full: follows the frame also while MMD is stopped.
float Time : TIME < bool SyncInEditMode = true; >;
#define PLACE float2(0.0, -0.82)
#define VALUE float4(Time / 10, 0, 0, 1)
#include "patch.fxsub"
