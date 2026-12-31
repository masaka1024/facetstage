// Panel value Si as red, the size without an item as green: both are ten times the value of the panel.
float Si : CONTROLOBJECT < string name = "(self)"; string item = "Si"; >;
float Size : CONTROLOBJECT < string name = "(self)"; >;
#define PLACE float2(-0.54, -0.82)
#define VALUE float4(Si / 10, Size / 10, 0, 1)
#include "patch.fxsub"
