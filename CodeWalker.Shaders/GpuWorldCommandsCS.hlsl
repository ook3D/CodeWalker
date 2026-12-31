#include "GpuCommands.hlsli"

// Turns the sorted keys into draw commands. Each list has a fixed place for its commands.

cbuffer Draw : register(b0)
{
    uint TotalPlace; // of the number of items, in Counters
    uint ListCount;
};

cbuffer WorldFrame : register(b1)
{
    float4 PagePlanes[5]; // see GpuWorld.hlsli
    float4 PagePad[4];
    uint2 Materials;
    uint MaterialSize;
    uint MeshCount;
};

struct List
{
    uint First;
    uint Capacity;
};

StructuredBuffer<Item> Items : register(t0);
StructuredBuffer<uint> Keys : register(t1);
StructuredBuffer<uint> Counters : register(t2);
StructuredBuffer<uint> ListStarts : register(t3);
StructuredBuffer<List> Lists : register(t4);
StructuredBuffer<EntityDraw> EntityDraws : register(t5);
StructuredBuffer<Mesh> Meshes : register(t6);

RWStructuredBuffer<DrawCommand> Commands : register(u0);
RWStructuredBuffer<uint> Results : register(u1);

#define RESULT_LOST 0
#define RESULT_DRAWS 1

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Counters[TotalPlace])
    {
        return;
    }
    uint key = Keys[id.x];
    uint number = key >> 20;
    if (number >= ListCount)
    {
        return; // counted as lost already
    }
    List list = Lists[number];
    uint place = id.x - ListStarts[number];
    if (place >= list.Capacity)
    {
        InterlockedAdd(Results[RESULT_LOST], 1);
        return;
    }
    Item item = Items[key & 0xFFFFF];
    item.Mesh &= 0x7FFFFFFF;
    DrawCommand command = (DrawCommand)0;
    if (item.Mesh < MeshCount)
    {
        command = GetCommand(item, EntityDraws[item.Entity], Meshes[item.Mesh], Materials, MaterialSize, true);
        InterlockedAdd(Results[RESULT_DRAWS], 1);
    }
    Commands[list.First + place] = command;
}
