#include "GpuSceneRows.hlsli"

// Turns the list of what the CPU enqueued into draw commands, one for each entry and in the same order. Something outside
// of the frustum keeps its command, with no instances: the test of RenderLodManager.EntityInFrustum, with the operations
// in the same order, so that both come to the same result.

struct EntityDraw // EntityDrawRow in SceneRows.cs
{
    uint Tint; // row of the palette; the highest bit is set inside an interior
    uint Boxes; // how many of the boxes count. With none it is always drawn
    float2 Ambient;
    float3 BoxCentre;
    uint Pad0;
    float3 BoxExtent;
    uint Pad1;
    float3 LightsCentre;
    uint Pad2;
    float3 LightsExtent;
    uint Pad3;
};

struct DrawCommand // IndirectCommands.MaterialDrawStride
{
    uint2 VertexAddress;
    uint VertexSize;
    uint VertexStride;
    uint2 IndexAddress;
    uint IndexSize;
    uint IndexFormat;
    uint2 MaterialAddress;
    uint Entity;
    uint Tint;
    float2 Ambient;
    uint IndexCount;
    uint InstanceCount;
    uint StartIndex;
    int BaseVertex;
    uint StartInstance;
};

cbuffer DrawFrame : register(b1)
{
    float4 Planes[5];
    float3 FrustumPosition;
    uint DrawCount;
    uint2 Materials;
    uint MaterialSize;
    uint EntityCount;
    uint MeshCount;
};

StructuredBuffer<Item> Draws : register(t0);
StructuredBuffer<EntityDraw> EntityDraws : register(t1);
StructuredBuffer<Mesh> Meshes : register(t2);
RWStructuredBuffer<DrawCommand> Commands : register(u0);

#define FORMAT_R16_UINT 57

bool IsInFrustum(float3 centre, float3 e)
{
    precise float3 c = centre - FrustumPosition;
    bool result = true;
    [unroll]
    for (uint i = 0; i < 5; i++)
    {
        float3 pn = Planes[i].xyz;
        precise float d = ((c.x * pn.x) + (c.y * pn.y)) + (c.z * pn.z);
        precise float r = ((e.x * abs(pn.x)) + (e.y * abs(pn.y))) + (e.z * abs(pn.z));
        precise float s = d + r;
        if (s < 0)
        {
            result = false;
        }
    }
    return result;
}

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= DrawCount)
    {
        return;
    }
    Item draw = Draws[id.x];
    DrawCommand command = (DrawCommand)0;
    if ((draw.Entity < EntityCount) && (draw.Mesh < MeshCount))
    {
        EntityDraw entity = EntityDraws[draw.Entity];
        Mesh mesh = Meshes[draw.Mesh];
        bool visible = (entity.Boxes == 0) || IsInFrustum(entity.BoxCentre, entity.BoxExtent)
            || ((entity.Boxes > 1) && IsInFrustum(entity.LightsCentre, entity.LightsExtent));
        uint low = Materials.x + (draw.Mesh * MaterialSize);
        command.VertexAddress = mesh.VertexAddress;
        command.VertexSize = mesh.VertexSize;
        command.VertexStride = mesh.VertexStride;
        command.IndexAddress = mesh.IndexAddress;
        command.IndexSize = mesh.IndexSize;
        command.IndexFormat = FORMAT_R16_UINT;
        command.MaterialAddress = uint2(low, Materials.y + ((low < Materials.x) ? 1 : 0));
        command.Entity = draw.Entity;
        command.Tint = entity.Tint;
        command.Ambient = entity.Ambient;
        command.IndexCount = mesh.IndexCount;
        command.InstanceCount = visible ? 1 : 0;
    }
    Commands[id.x] = command;
}
