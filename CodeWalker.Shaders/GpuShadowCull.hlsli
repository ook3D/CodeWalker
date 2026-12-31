// Finds out into which cascades an entity casts a shadow: the test of ShaderManager.RenderShadowmap, with the
// operations in the same order, so that both come to the same result.

#include "GpuScene.hlsli"

RWStructuredBuffer<uint> Counts : register(u0);
RWStructuredBuffer<uint> VisibleInstances : register(u1);

void AddToCascades(Item item, Entity entity, Mesh mesh)
{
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
