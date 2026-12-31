#include "GpuCull.hlsli"

// Lists the grass of all batches that is drawn. Each batch has a place of its own, with room for all of it.

StructuredBuffer<CullGroup> Groups : register(t0);
StructuredBuffer<CullJob> Jobs : register(t1);
StructuredBuffer<uint> Starts : register(t2);

RWStructuredBuffer<uint> List : register(u0);

[numthreads(64, 1, 1)]
void main(uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    CullGroup row = Groups[group.x];
    if (IsSeen(row.Seen, index))
    {
        uint first = Jobs[row.Job].FirstGroup;
        List[(first * 64) + (Starts[group.x] - Starts[first]) + CountBefore(row.Seen, index)] = ((group.x - first) * 64) + index;
    }
}
