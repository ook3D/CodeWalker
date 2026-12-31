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

bool IsBehind(ScreenBox box)
{
    float farthest = -1e30;
    [branch]
    if (box.Known)
    {
        uint2 low = (uint2)clamp(floor(box.Low), 0, ViewSize - 1);
        uint2 high = (uint2)clamp(floor(box.High), 0, ViewSize - 1);
        // the finest level in which it covers four cells in each direction at most
        uint number = 0;
        [loop]
        while (((number + 1) < LevelCount) && any(((high >> (number + 2)) - (low >> (number + 2))) > 3))
        {
            number++;
        }
        DepthLevel level = Levels[number];
        low >>= number + 2;
        high >>= number + 2;
        farthest = 1;
        [loop]
        for (uint y = low.y; y <= high.y; y++)
        {
            [loop]
            for (uint x = low.x; x <= high.x; x++)
            {
                farthest = min(farthest, Pyramid[level.First + (y * level.Width) + x]);
            }
        }
    }
    return box.Nearest < farthest;
}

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
            hidden = IsBehind(box);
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
