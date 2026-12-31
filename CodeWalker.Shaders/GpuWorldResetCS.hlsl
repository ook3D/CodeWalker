#include "GpuWorld.hlsli"

// Clears what the frame counts, and then writes down what the CPU has decided already.

#define STEP_CLEAR 0
#define STEP_DECIDED 1

StructuredBuffer<uint2> Decided : register(t6);

RWStructuredBuffer<uint> ListCounts : register(u2);
RWStructuredBuffer<uint> ListStarts : register(u3);
RWStructuredBuffer<uint> Results : register(u4);

[numthreads(256, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (Step == STEP_DECIDED)
    {
        if (id.x < StepCount)
        {
            uint2 decided = Decided[id.x];
            if (decided.x < NodeCount)
            {
                State[decided.x] = decided.y;
            }
        }
        return;
    }
    if (id.x < NodeCount)
    {
        State[id.x] = 0;
        FirstChild[id.x] = NONE;
    }
    if (id.x < ListCount)
    {
        ListCounts[id.x] = 0;
        ListStarts[id.x] = 0;
    }
    if (id.x < RESULT_COUNT)
    {
        Results[id.x] = 0;
    }
}
