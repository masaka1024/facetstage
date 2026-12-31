// Panel values Rx, Ry, Rz: 180 degrees are full red, green, blue.
float3 Rxyz : CONTROLOBJECT < string name = "(self)"; string item = "Rxyz"; >;
#define PLACE float2(-0.36, -0.82)
#define VALUE float4(Rxyz / 3.14159265, 1)
#include "patch.fxsub"
