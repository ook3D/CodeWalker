#include "GpuScene.hlsli"

// Turns the number of visible instances of each mesh into a draw command, and sets the number back to zero.

struct DrawCommand // IndirectCommands.DrawStride
{
    uint2 VertexAddress;
    uint VertexSize;
    uint VertexStride;
    uint2 IndexAddress;
    uint IndexSize;
    uint IndexFormat;
    uint FirstInstance;
    uint Mesh;
    uint IndexCount;
    uint InstanceCount;
    uint StartIndex;
    int BaseVertex;
    uint StartInstance;
};

#define FORMAT_R16_UINT 57
#define DRAWN (MAX_CASCADES * MAX_GROUPS)
#define OVERFLOW (DRAWN + 1)

RWStructuredBuffer<uint> Counts : register(u0);
RWStructuredBuffer<DrawCommand> Commands : register(u2);
RWStructuredBuffer<uint> GroupCounts : register(u3); // commands per cascade and group, then instances drawn and lost

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= MeshCount)
    {
        return;
    }
    Mesh mesh = Meshes[id.x];
    for (uint c = 0; c < CascadeCount; c++)
    {
        uint row = c * MeshStride + id.x;
        uint count = Counts[row];
        if (count == 0)
        {
            continue;
        }
        Counts[row] = 0;
        uint drawn = min(count, mesh.Capacity);
        uint place;
        InterlockedAdd(GroupCounts[c * MAX_GROUPS + mesh.Group], 1, place);
        if (place >= Groups[mesh.Group].y)
        {
            drawn = 0;
        }
        else
        {
            DrawCommand command;
            command.VertexAddress = mesh.VertexAddress;
            command.VertexSize = mesh.VertexSize;
            command.VertexStride = mesh.VertexStride;
            command.IndexAddress = mesh.IndexAddress;
            command.IndexSize = mesh.IndexSize;
            command.IndexFormat = FORMAT_R16_UINT;
            command.FirstInstance = c * VisibleStride + mesh.FirstInstance;
            command.Mesh = id.x;
            command.IndexCount = mesh.IndexCount;
            command.InstanceCount = drawn;
            command.StartIndex = 0;
            command.BaseVertex = 0;
            command.StartInstance = 0;
            Commands[c * MeshStride + Groups[mesh.Group].x + place] = command;
        }
        InterlockedAdd(GroupCounts[DRAWN], drawn);
        InterlockedAdd(GroupCounts[OVERFLOW], count - drawn);
    }
}
