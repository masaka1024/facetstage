// ELAPSEDTIME as MME gives it without anything else, in 100000 parts of a second.
float Value : ELAPSEDTIME;
#define SOURCE Value
#define PARTS 100000
#define PLACE float2(0.5, 0.94)
#include "timecode.fxsub"
