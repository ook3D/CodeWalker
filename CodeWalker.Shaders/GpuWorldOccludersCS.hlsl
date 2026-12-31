#include "GpuCommands.hlsli"
#include "GpuOcclusion.hlsli"

// Draw commands for what was visible in the last frame, is drawn in this one, and hides what is behind it. Which of them are
// taken only matters for the speed.

StructuredBuffer<Entity> Entities : register(t0);
StructuredBuffer<EntityDraw> EntityDraws : register(t1);
StructuredBuffer<Mesh> Meshes : register(t2);
StructuredBuffer<MeshBounds> Bounds : register(t3);
StructuredBuffer<Item> Items : register(t4);
StructuredBuffer<uint> Keys : register(t5);
StructuredBuffer<uint> Counters : register(t6);
StructuredBuffer<uint> Seen : register(t8); // of each node: a bit for the meshes with the same number modulo 32

RWStructuredBuffer<DrawCommand> Commands : register(u0);
RWStructuredBuffer<uint> CommandCounts : register(u1); // may be more than there is room for
RWStructuredBuffer<uint> Results : register(u2);

#define RESULT_OCCLUDERS 3

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Counters[TotalPlace])
    {
        return;
    }
    if ((Keys[id.x] >> 20) >= ListCount)
    {
        return;
    }
    Item item = Items[id.x];
    item.Mesh &= 0x7FFFFFFF;
    if ((item.Mesh >= MeshCount) || (item.Entity >= NodeCount))
    {
        return;
    }
    if (!(Seen[item.Entity] & (1u << (item.Mesh & 31))))
    {
        return;
    }
    MeshBounds bounds = Bounds[item.Mesh];
    if (!(bounds.Flags & BOUNDS_OCCLUDER))
    {
        return;
    }
    Mesh mesh = Meshes[item.Mesh];
    ScreenBox box = GetScreenBox(Entities[item.Entity], mesh, bounds);
    float area = GetArea(box);
    if ((area < MinimumArea) || (area < (mesh.IndexCount * (2.0 / 3.0)))) // two pixels for each triangle
    {
        return;
    }
    uint shader = (bounds.Flags & BOUNDS_TERRAIN) ? 1 : 0;
    uint place;
    InterlockedAdd(CommandCounts[shader], 1, place);
    if (place < OccluderCapacity)
    {
        Commands[(shader * OccluderCapacity) + place] = GetCommand(item, EntityDraws[item.Entity], mesh, Materials, MaterialSize, true);
        InterlockedAdd(Results[RESULT_OCCLUDERS], 1);
    }
}
