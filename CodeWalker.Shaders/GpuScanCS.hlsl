#include "GpuScan.hlsli"

// Replaces each of up to 65536 values by the sum of those before it, in three steps: the sum of every 256 values, the
// sums of those before each, and the values themselves.

#define STEP_REDUCE 0
#define STEP_SUMS 1
#define STEP_VALUES 2

cbuffer Draw : register(b0)
{
    uint Step;
    uint Count;
};

RWStructuredBuffer<uint> Values : register(u0);
RWStructuredBuffer<uint> Sums : register(u1); // 256 and the total

[numthreads(256, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    uint value = 0;
    if (Step == STEP_SUMS)
    {
        if (index < ((Count + 255) / 256))
        {
            value = Sums[index];
        }
    }
    else if (id.x < Count)
    {
        value = Values[id.x];
    }
    uint before = ScanGroup(index, value);
    if (Step == STEP_REDUCE)
    {
        if (index == 255)
        {
            Sums[group.x] = GroupSums[255];
        }
    }
    else if (Step == STEP_SUMS)
    {
        Sums[index] = before;
        if (index == 255)
        {
            Sums[256] = GroupSums[255];
        }
    }
    else if (id.x < Count)
    {
        Values[id.x] = before + Sums[group.x];
    }
}
