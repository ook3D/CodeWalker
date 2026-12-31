#ifndef CODEWALKER_GPU_CULL
#define CODEWALKER_GPU_CULL

// Leaves out grass and lights that cannot be seen, without changing the order of the others. Each batch of grass and each
// buffer of lights is a job, cut into groups of 64. The rows are those in GpuCuller.cs.

struct CullJob
{
    uint FirstGroup;
    uint Count;    // of the instances or lights
    uint Kind;     // of the lights, as LightType
    uint HourMask; // the hour it is
    // of grass
    float3 BoxMinimum; // which the positions of the instances are parts of
    float Radius;      // of the mesh, around its origin
    float3 BoxSize;
    float Wind;        // how far it moves a vertex at a height of one
    float3 ScaleRange;
    uint Pad;
};

struct CullGroup
{
    uint2 Seen; // a bit for each that is drawn
    uint Job;
};

cbuffer CullFrame : register(b1)
{
    float4x4 ViewProj;
    float4 Planes[5]; // of the view, around the camera: the four sides and the one near it
    float3 CameraPosition;
    float DepthMargin;
    float2 ViewSize; // in pixels
    uint LevelCount; // zero if nobody knows what is in front
    uint GroupCount; // of all jobs
};

#include "GpuPyramid.hlsli"

// min leaves out what is not a number, so that counts as in the view.
bool IsInView(float3 centre, float3x3 axes)
{
    float least = 0;
    [unroll]
    for (uint i = 0; i < 5; i++)
    {
        float3 reach = abs(mul(axes, Planes[i].xyz));
        least = min(least, dot(Planes[i].xyz, centre) + Planes[i].w + (reach.x + reach.y + reach.z));
    }
    return least >= 0;
}

bool IsInView(float3 centre, float radius)
{
    float least = 0;
    [unroll]
    for (uint i = 0; i < 5; i++)
    {
        least = min(least, dot(Planes[i].xyz, centre) + Planes[i].w + radius);
    }
    return least >= 0;
}

// For a box with these half axes around the centre, relative to the camera.
bool IsHidden(float3 centre, float3x3 axes, StructuredBuffer<float> pyramid, StructuredBuffer<DepthLevel> levels)
{
    bool result = false;
    [branch]
    if (LevelCount > 0)
    {
        ScreenBox box = BeginBox();
        [unroll]
        for (uint i = 0; i < 8; i++)
        {
            AddCorner(box, centre + mul(float3((i & 1) ? 1 : -1, (i & 2) ? 1 : -1, (i & 4) ? 1 : -1), axes));
        }
        EndBox(box);
        result = IsBehind(box, pyramid, levels);
    }
    return result;
}

#ifdef CULL_MARK

RWStructuredBuffer<CullGroup> Groups : register(u0);
RWStructuredBuffer<uint> Counts : register(u1); // for each group. There is room for one more, which gets the sum of all

groupshared uint SeenLow;
groupshared uint SeenHigh;

void BeginGroup(uint index)
{
    if (index == 0)
    {
        SeenLow = 0;
        SeenHigh = 0;
    }
    GroupMemoryBarrierWithGroupSync();
}

void MarkSeen(uint index)
{
    if (index < 32)
    {
        InterlockedOr(SeenLow, 1u << index);
    }
    else
    {
        InterlockedOr(SeenHigh, 1u << (index - 32));
    }
}

void EndGroup(uint index, uint number, uint job)
{
    GroupMemoryBarrierWithGroupSync();
    if ((index == 0) && (number < GroupCount))
    {
        CullGroup row;
        row.Seen = uint2(SeenLow, SeenHigh);
        row.Job = job;
        Groups[number] = row;
        Counts[number] = countbits(SeenLow) + countbits(SeenHigh);
    }
}

#else

bool IsSeen(uint2 seen, uint index)
{
    return (((index < 32) ? (seen.x >> index) : (seen.y >> (index - 32))) & 1) != 0;
}

// Of a group, how many are drawn before this one.
uint CountBefore(uint2 seen, uint index)
{
    uint low = (index < 32) ? (seen.x & ((1u << index) - 1)) : seen.x;
    uint high = (index < 32) ? 0 : (seen.y & ((1u << (index - 32)) - 1));
    return countbits(low) + countbits(high);
}

#endif

#endif
