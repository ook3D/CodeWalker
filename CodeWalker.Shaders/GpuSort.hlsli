#ifndef CODEWALKER_GPU_SORT
#define CODEWALKER_GPU_SORT

// One step of a radix sort that keeps the order of equal keys. It looks at four bits of each key. The keys are taken in
// blocks of 256.

cbuffer Draw : register(b0)
{
    uint Shift;
    uint Blocks; // there is room for
};

cbuffer DrawPass : register(b2)
{
    uint CountPlace; // of the number of keys, in Counters
};

StructuredBuffer<uint> Keys : register(t0);
StructuredBuffer<uint> Counters : register(t1);

uint GetKeyCount()
{
    return min(Counters[CountPlace], Blocks * 256);
}

uint GetDigit(uint key)
{
    return (key >> Shift) & 15;
}

#endif
