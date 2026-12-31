#include "GpuCommands.hlsli"

// Turns the list of what the CPU enqueued into draw commands, one for each entry and in the same order. Something outside
// of the frustum keeps its command, with no instances.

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

#include "GpuView.hlsli"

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
        bool visible = (entity.Boxes == 0) || IsInFrustum(entity.BoxCentre, entity.BoxExtent)
            || ((entity.Boxes > 1) && IsInFrustum(entity.LightsCentre, entity.LightsExtent));
        command = GetCommand(draw, entity, Meshes[draw.Mesh], Materials, MaterialSize, visible);
    }
    Commands[id.x] = command;
}
