#include "GpuCull.hlsli"
#include "GpuCullLight.hlsli"

// Copies the lights of a buffer that are drawn.

cbuffer Draw : register(b0)
{
    uint JobNumber;
    uint DrawPad;
};

StructuredBuffer<LODLight> Lights : register(t0);
StructuredBuffer<CullJob> Jobs : register(t1);
StructuredBuffer<CullGroup> Groups : register(t2);
StructuredBuffer<uint> Starts : register(t3);

RWStructuredBuffer<LODLight> Seen : register(u0);

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    CullJob job = Jobs[JobNumber];
    uint2 seen = Groups[job.FirstGroup + group.x].Seen;
    if ((id.x < job.Count) && IsSeen(seen, index))
    {
        Seen[(Starts[job.FirstGroup + group.x] - Starts[job.FirstGroup]) + CountBefore(seen, index)] = Lights[id.x];
    }
}
