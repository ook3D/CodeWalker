#include "GpuScene.hlsli"

// Finds out which instances cast a shadow into which cascade: the test of ShaderManager.RenderShadowmap, with the
// operations in the same order, so that both come to the same result.

StructuredBuffer<uint> EntityBits : register(t4); // entities picked by the CPU for this frame
RWStructuredBuffer<uint> Counts : register(u0);
RWStructuredBuffer<uint> VisibleInstances : register(u1);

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
    Entity entity = Entities[item.Entity];
    Mesh mesh = Meshes[item.Mesh];
    precise float3 scenepos = entity.Position - SceneOrigin;
    precise float3 centre = scenepos + entity.SphereCentre;
    for (uint c = 0; c < CascadeCount; c++)
    {
        if (entity.Radius <= Cascades[c].MinRadius)
        {
            continue; // don't render little things
        }
        float4x4 m = Cascades[c].ViewProj;
        precise float x = (((m._11 * centre.x) + (m._21 * centre.y)) + (m._31 * centre.z)) + m._41;
        precise float y = (((m._12 * centre.x) + (m._22 * centre.y)) + (m._32 * centre.z)) + m._42;
        precise float radius = entity.Radius * Cascades[c].WorldToCascade;
        precise float minx = x - radius;
        precise float maxx = x + radius;
        precise float miny = y - radius;
        precise float maxy = y + radius;
        if ((maxx > -1.0) && (minx < 1.0) && (maxy > -1.0) && (miny < 1.0))
        {
            uint place;
            InterlockedAdd(Counts[c * MeshStride + item.Mesh], 1, place);
            if (place < mesh.Capacity)
            {
                VisibleInstances[c * VisibleStride + mesh.FirstInstance + place] = item.Entity;
            }
        }
    }
}
