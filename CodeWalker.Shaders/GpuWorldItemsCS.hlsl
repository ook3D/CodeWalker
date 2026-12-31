#include "GpuWorld.hlsli"
#include "GpuScan.hlsli"

// Lists the meshes of all that is shown, in the drawing order: first how many there are in each page, and when these
// numbers were summed up, the meshes with a key that says which list of draws they belong to.

#define STEP_COUNT 0
#define STEP_WRITE 1

StructuredBuffer<Part> Parts : register(t6);
StructuredBuffer<Batch> Batches : register(t7);
StructuredBuffer<uint> Splits : register(t8); // of each batch: the keys of what the CPU draws, see WorldKey in GpuWorld.cs

RWStructuredBuffer<uint> PageCounts : register(u2); // and the total
RWStructuredBuffer<Item> Items : register(u3);
RWStructuredBuffer<uint> Keys : register(u4);
RWStructuredBuffer<uint> ListCounts : register(u5);
RWStructuredBuffer<uint> ListStarts : register(u6);
RWStructuredBuffer<uint> Results : register(u7);

uint GetParts(Node node, out uint first)
{
    uint count = 0;
    first = 0;
    [branch]
    if ((node.Archetype != NONE) && !(node.Flags & (NODE_MLO | NODE_HIDDEN | NODE_OLD)))
    {
        Archetype archetype = Archetypes[node.Archetype];
        first = archetype.FirstPart;
        count = (archetype.Flags & ARCHETYPE_READY) ? archetype.PartCount : 0;
    }
    return count;
}

void Write(uint entity, uint first, uint count, uint item, uint key)
{
    [loop]
    for (uint i = 0; i < count; i++)
    {
        Part mesh = Parts[first + i];
        Batch batch = Batches[mesh.Batch];
        // the list between the last split before the key and the next one
        uint low = 0;
        uint high = batch.Splits;
        [loop]
        while (low < high)
        {
            uint middle = (low + high) / 2;
            if (Splits[batch.FirstSplit + middle] <= key)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        uint list = batch.FirstList + low;
        uint place = item + i;
        if ((place < ItemCapacity) && (list < ListCount))
        {
            Item entry;
            entry.Entity = entity;
            entry.Mesh = mesh.Mesh;
            Items[place] = entry;
            Keys[place] = (list << 20) | place;
            InterlockedAdd(ListCounts[list], 1);
            InterlockedAdd(ListStarts[list], 1);
        }
        else
        {
            if (place < ItemCapacity)
            {
                Keys[place] = 0xFFFFFFFF; // comes last, and is in no list
            }
            InterlockedAdd(Results[RESULT_LOST], 1);
        }
    }
}

[numthreads(256, 1, 1)]
void main(uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    uint number = NONE;
    if (group.x < PageCount)
    {
        number = Pages[PageList[group.x]].Nodes[index];
    }
    uint place = (group.x * 256) + index;
    uint parent = NONE;
    uint first = 0;
    uint count = 0;
    uint parentFirst = 0;
    uint parentCount = 0;
    if (number < NodeCount)
    {
        Node node = Nodes[number];
        if ((node.Flags & NODE_USED) && (State[number] & STATE_SHOWN))
        {
            count = GetParts(node, first);
            parent = node.Parent;
        }
    }
    [branch]
    if (parent != NONE)
    {
        // It is still shown while something that takes its place is not loaded.
        if ((FirstChild[parent] == place) && (State[parent] & STATE_MISSING_CHILD))
        {
            parentCount = GetParts(Nodes[parent], parentFirst);
        }
    }
    uint before = ScanGroup(index, count + parentCount);
    if (Step == STEP_COUNT)
    {
        if ((index == 0) && (group.x <= PageCount))
        {
            PageCounts[group.x] = GroupSums[255];
        }
        return;
    }
    if (count + parentCount > 0)
    {
        before += PageCounts[group.x];
        Write(number, first, count, before, place * 4);
        Write(parent, parentFirst, parentCount, before + count, (place * 4) + 2);
    }
}
