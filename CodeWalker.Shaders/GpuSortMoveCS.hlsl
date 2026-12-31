#include "GpuSort.hlsli"

// Moves the keys of a block to their places.

RWStructuredBuffer<uint> Sorted : register(u0);
RWStructuredBuffer<uint> DigitPlaces : register(u1);

groupshared uint Members[128]; // for each digit a bit for each key that has it

[numthreads(256, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    if (index < 128)
    {
        Members[index] = 0;
    }
    GroupMemoryBarrierWithGroupSync();
    uint count = GetKeyCount();
    bool valid = id.x < count;
    uint key = 0;
    if (valid)
    {
        key = Keys[id.x];
        InterlockedOr(Members[(GetDigit(key) * 8) + (index >> 5)], 1u << (index & 31));
    }
    GroupMemoryBarrierWithGroupSync();
    if (valid)
    {
        uint first = GetDigit(key) * 8;
        uint before = 0;
        for (uint word = 0; word < 8; word++)
        {
            uint members = Members[(first + word) & 127];
            if (word < (index >> 5))
            {
                before += countbits(members);
            }
            else if (word == (index >> 5))
            {
                before += countbits(members & ((1u << (index & 31)) - 1));
            }
        }
        uint place = DigitPlaces[(GetDigit(key) * Blocks) + group.x] + before;
        if (place < count)
        {
            Sorted[place] = key;
        }
    }
}
