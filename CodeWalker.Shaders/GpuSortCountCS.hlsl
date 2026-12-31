#include "GpuSort.hlsli"

// How often each digit is in a block. The numbers of a digit follow each other, so that the sum of those before is the place
// of the first key with the digit in the block.

RWStructuredBuffer<uint> DigitCounts : register(u0);

groupshared uint Digits[16];

[numthreads(256, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    if (index < 16)
    {
        Digits[index] = 0;
    }
    GroupMemoryBarrierWithGroupSync();
    if (id.x < GetKeyCount())
    {
        InterlockedAdd(Digits[GetDigit(Keys[id.x])], 1);
    }
    GroupMemoryBarrierWithGroupSync();
    if ((index < 16) && (group.x < Blocks))
    {
        DigitCounts[(index * Blocks) + group.x] = Digits[index];
    }
}
