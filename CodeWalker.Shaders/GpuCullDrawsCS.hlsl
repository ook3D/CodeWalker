#include "GpuCull.hlsli"

// Writes the arguments of the draws, once it is known how many instances they have.

cbuffer Draw : register(b0)
{
    uint DrawCount;
    uint DrawPad;
};

struct CullDraw
{
    uint IndexCount;
    uint Job;
};

struct DrawArguments
{
    uint IndexCount;
    uint InstanceCount;
    uint FirstIndex;
    int BaseVertex;
    uint FirstInstance;
};

StructuredBuffer<CullDraw> Draws : register(t0);
StructuredBuffer<CullJob> Jobs : register(t1);
StructuredBuffer<uint> Starts : register(t2);

RWStructuredBuffer<DrawArguments> Arguments : register(u0);

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x < DrawCount)
    {
        CullDraw draw = Draws[id.x];
        CullJob job = Jobs[draw.Job];
        DrawArguments arguments = (DrawArguments)0;
        arguments.IndexCount = draw.IndexCount;
        arguments.InstanceCount = Starts[job.FirstGroup + ((job.Count + 63) / 64)] - Starts[job.FirstGroup];
        Arguments[id.x] = arguments;
    }
}
