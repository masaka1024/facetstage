// Panel values X, Y, Z as red, green, blue.
float3 XYZ : CONTROLOBJECT < string name = "(self)"; string item = "XYZ"; >;
#define PLACE float2(-0.72, -0.82)
#define VALUE float4(XYZ, 1)
#include "patch.fxsub"
