#include "GpuShadowCull.hlsli"

// Finds out which of the instances that the CPU has picked cast a shadow into which cascade.

StructuredBuffer<uint> EntityBits : register(t4); // entities picked by the CPU for this frame

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= ItemCount)
    {
        return;
    }
    Item item = Items[id.x];
    if ((item.Entity >= EntityCount) || (item.Mesh >= MeshCount))
    {
        return; // a free row
    }
    if (((EntityBits[item.Entity >> 5] >> (item.Entity & 31)) & 1) == 0)
    {
        return;
    }
    AddToCascades(item, Entities[item.Entity], Meshes[item.Mesh]);
}
