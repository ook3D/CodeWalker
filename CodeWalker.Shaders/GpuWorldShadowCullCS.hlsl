#include "GpuShadowCull.hlsli"
#include "GpuShadowBounds.hlsli"

// As GpuShadowCullCS, for what the GPU has picked. Also finds the box around all casters.

struct Node // see GpuWorld.hlsli
{
    float LodDist;
    float ChildLodDist;
    uint Parent;
    uint Archetype;
    float3 BoxMin;
    uint Flags;
    float3 BoxMax;
    uint Pad;
};

struct Choice
{
    float3 CameraPosition;
    float MaximumDistance;
    float MapViewDist; // of everything, or below zero if it is not the map view
    uint ItemCapacity;
    uint TotalPlace; // of the number of items, in Counters
    uint Pad;
};

StructuredBuffer<Node> Nodes : register(t4);
StructuredBuffer<Choice> Choices : register(t5);
StructuredBuffer<uint> Counters : register(t6);
RWStructuredBuffer<uint> Bounds : register(u2);

#define CASTS_SHADOW 0x80000000

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    Choice choice = Choices[0];
    if (id.x >= min(Counters[choice.TotalPlace], choice.ItemCapacity))
    {
        return;
    }
    Item item = Items[id.x];
    if (!(item.Mesh & CASTS_SHADOW))
    {
        return;
    }
    item.Mesh &= ~CASTS_SHADOW;
    if ((item.Entity >= EntityCount) || (item.Mesh >= MeshCount))
    {
        return;
    }
    Entity entity = Entities[item.Entity];
    precise float3 d = entity.Position - choice.CameraPosition;
    precise float square = ((d.x * d.x) + (d.y * d.y)) + (d.z * d.z);
    precise float distance = (choice.MapViewDist >= 0) ? choice.MapViewDist : sqrt(square);
    precise float nearest = distance - entity.Radius;
    if (nearest > choice.MaximumDistance)
    {
        return;
    }
    Node node = Nodes[item.Entity];
    InterlockedMin(Bounds[0], GetSortable(node.BoxMin.x));
    InterlockedMin(Bounds[1], GetSortable(node.BoxMin.y));
    InterlockedMin(Bounds[2], GetSortable(node.BoxMin.z));
    InterlockedMax(Bounds[3], GetSortable(node.BoxMax.x));
    InterlockedMax(Bounds[4], GetSortable(node.BoxMax.y));
    InterlockedMax(Bounds[5], GetSortable(node.BoxMax.z));
    AddToCascades(item, entity, Meshes[item.Mesh]);
}
