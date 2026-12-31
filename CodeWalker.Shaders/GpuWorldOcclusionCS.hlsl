#include "GpuOcclusion.hlsli"

// Takes what is hidden out of the lists of draws, and remembers what is not for the next frame.

#define STEP_FORGET 0
#define STEP_TEST 1

cbuffer Draw : register(b0)
{
    uint Step;
    uint StepPad;
};

StructuredBuffer<Entity> Entities : register(t0);
StructuredBuffer<Mesh> Meshes : register(t2);
StructuredBuffer<MeshBounds> Bounds : register(t3);
StructuredBuffer<Item> Items : register(t4);
StructuredBuffer<float> Pyramid : register(t5);
StructuredBuffer<uint> Counters : register(t6);
StructuredBuffer<DepthLevel> Levels : register(t7);

RWStructuredBuffer<uint> Keys : register(u0); // not sorted yet
RWStructuredBuffer<uint> ListCounts : register(u1);
RWStructuredBuffer<uint> ListStarts : register(u2);
RWStructuredBuffer<uint> Results : register(u3);
RWStructuredBuffer<uint> Seen : register(u4);

#define RESULT_HIDDEN 2

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (Step == STEP_FORGET)
    {
        if (id.x < NodeCount)
        {
            Seen[id.x] = 0;
        }
        return;
    }
    if (id.x >= Counters[TotalPlace])
    {
        return;
    }
    uint list = Keys[id.x] >> 20;
    if (list >= ListCount)
    {
        return;
    }
    Item item = Items[id.x];
    uint number = item.Mesh & 0x7FFFFFFF;
    if ((number >= MeshCount) || (item.Entity >= NodeCount))
    {
        return;
    }
    MeshBounds bounds = Bounds[number];
    bool hidden = false;
    if (!(bounds.Flags & BOUNDS_UNKNOWN))
    {
        ScreenBox box = GetScreenBox(Entities[item.Entity], Meshes[number], bounds);
        hidden = IsOutside(box);
        if (!hidden && !(KeepsTerrain && (bounds.Flags & BOUNDS_TERRAIN)))
        {
            hidden = IsBehind(box, Pyramid, Levels);
        }
    }
    if (hidden)
    {
        Keys[id.x] = 0xFFFFFFFF; // comes last, and is in no list
        InterlockedAdd(ListCounts[list], 0xFFFFFFFF);
        InterlockedAdd(ListStarts[list], 0xFFFFFFFF);
        InterlockedAdd(Results[RESULT_HIDDEN], 1);
    }
    else if (bounds.Flags & BOUNDS_OCCLUDER)
    {
        InterlockedOr(Seen[item.Entity], 1u << (number & 31));
    }
}
