#ifndef CODEWALKER_GPU_COMMANDS
#define CODEWALKER_GPU_COMMANDS

// The commands of the world view.

#include "GpuSceneRows.hlsli"

#define FORMAT_R16_UINT 57
#define VERTEX_SLOTS 7

struct VertexView
{
    uint2 Address;
    uint Size;
    uint Stride;
};

struct DrawCommand // IndirectCommands.MaterialDrawStride
{
    VertexView Vertices[VERTEX_SLOTS];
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

DrawCommand GetCommand(Item draw, EntityDraw entity, Mesh mesh, uint2 materials, uint materialSize, bool visible)
{
    DrawCommand command = (DrawCommand)0;
    uint low = materials.x + (draw.Mesh * materialSize);
    command.Vertices[0].Address = mesh.VertexAddress;
    command.Vertices[0].Size = mesh.VertexSize;
    command.Vertices[0].Stride = mesh.VertexStride;
    [unroll]
    for (uint i = 0; i < VERTEX_SLOTS - 1; i++)
    {
        uint offset = (mesh.Attributes[i / 4] >> ((i % 4) * 8)) & 0xFF;
        uint start = mesh.VertexAddress.x + offset;
        command.Vertices[i + 1].Address = uint2(start, mesh.VertexAddress.y + ((start < mesh.VertexAddress.x) ? 1 : 0));
        command.Vertices[i + 1].Size = mesh.VertexSize - offset;
        command.Vertices[i + 1].Stride = mesh.VertexStride;
    }
    command.IndexAddress = mesh.IndexAddress;
    command.IndexSize = mesh.IndexSize;
    command.IndexFormat = FORMAT_R16_UINT;
    command.MaterialAddress = uint2(low, materials.y + ((low < materials.x) ? 1 : 0));
    command.Entity = draw.Entity;
    command.Tint = entity.Tint;
    command.Ambient = entity.Ambient;
    command.IndexCount = mesh.IndexCount;
    command.InstanceCount = visible ? 1 : 0;
    return command;
}

#endif
