#ifndef CODEWALKER_GPU_SCAN
#define CODEWALKER_GPU_SCAN

// The sum of all values before each one, for the 256 threads of a group.

groupshared uint GroupSums[256];

// Has to be called by all threads of the group. The total is in GroupSums[255] afterwards.
uint ScanGroup(uint index, uint value)
{
    GroupSums[index] = value;
    [unroll]
    for (uint distance = 1; distance < 256; distance <<= 1)
    {
        GroupMemoryBarrierWithGroupSync();
        uint other = (index >= distance) ? GroupSums[(index - distance) & 255] : 0;
        GroupMemoryBarrierWithGroupSync();
        GroupSums[index] += other;
    }
    GroupMemoryBarrierWithGroupSync();
    return GroupSums[index] - value;
}

#endif
