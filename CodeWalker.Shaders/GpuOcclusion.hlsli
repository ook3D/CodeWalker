#ifndef CODEWALKER_GPU_OCCLUSION
#define CODEWALKER_GPU_OCCLUSION

// Where a mesh is on the screen at most, and what is in front of it. The rows are those of OcclusionRow, BoundsRow and
// DepthLevelRow in WorldRows.cs.

#include "GpuSceneRows.hlsli"
#include "Quaternion.hlsli"

// The box around the vertices of a mesh, as they are in its buffer. Has the same row number.
struct MeshBounds
{
    float3 Centre;
    uint Flags;
    float3 Extent;
    float Flutter; // how far the leaves of a tree move at most
    float4 Wind;   // see GetReach
};

#define BOUNDS_UNKNOWN 1  // always drawn
#define BOUNDS_OCCLUDER 2 // fills all that it covers, so that nothing shines through
#define BOUNDS_TERRAIN 4

struct DepthLevel
{
    uint First;
    uint Width;
    uint Height;
    uint Pad;
};

cbuffer OcclusionFrame : register(b1)
{
    float4x4 ViewProj;
    float3 CameraPosition;
    float DepthMargin;
    float4 WindVector;
    float2 ViewSize; // in pixels
    uint LevelCount;
    uint KeepsTerrain; // terrain is hidden by nothing
    uint2 Materials;
    uint MaterialSize;
    uint MeshCount;
    uint TotalPlace; // of the number of items, in Counters
    uint ListCount;
    uint NodeCount;
    uint OccluderCapacity; // for each vertex shader
    float MinimumArea;     // of an occluder, in pixels
    uint3 OcclusionPad;
};

struct ScreenBox
{
    bool Known;   // false if it reaches the plane of the camera, and may be anywhere
    float2 Low;   // in pixels, with some to spare
    float2 High;
    float Nearest; // the greatest depth
};

// How far the wind moves a vertex at most, along the axes of the world: GeomWindMotion in Common.hlsli and
// TreeModelTransform in TreeVS.hlsli.
float3 GetReach(MeshBounds bounds, float4 orientation)
{
    float2 wind = abs(WindVector.xy) * bounds.Wind.xy;
    float scale = dot(orientation, orientation); // of mulvq
    // a tree bends no more than its limit, and is stretched to its old length afterwards
    float bend = min(bounds.Wind.w, length(WindVector.xyz) * scale * bounds.Wind.z);
    float tree = (bounds.Wind.w + bounds.Flutter > 0) ? ((2 * bend) + 0.003 + bounds.Flutter) * scale : 0;
    return float3(wind.xx, wind.y) + tree;
}

ScreenBox GetScreenBox(Entity entity, Mesh mesh, MeshBounds bounds)
{
    float3 camrel = entity.Position - CameraPosition;
    float3 corners[8];
    float3 low = 0;
    float3 high = 0;
    uint i;
    [unroll]
    for (i = 0; i < 8; i++)
    {
        // the same way as a vertex
        float3 position = bounds.Centre + (bounds.Extent * float3((i & 1) ? 1 : -1, (i & 2) ? 1 : -1, (i & 4) ? 1 : -1));
        if (mesh.HasTransform)
        {
            float4 local = float4(position, 1);
            position = float3(dot(local, mesh.Transform[0]), dot(local, mesh.Transform[1]), dot(local, mesh.Transform[2]));
        }
        corners[i] = camrel + mulvq(position * entity.Scale, entity.Orientation);
        low = (i == 0) ? corners[i] : min(low, corners[i]);
        high = (i == 0) ? corners[i] : max(high, corners[i]);
    }
    float3 reach = GetReach(bounds, entity.Orientation);
    bool moves = any(reach > 0);

    ScreenBox box;
    box.Known = true;
    box.Low = 1e30;
    box.High = -1e30;
    box.Nearest = -1e30;
    [unroll]
    for (i = 0; i < 8; i++)
    {
        float3 position = corners[i];
        if (moves)
        {
            position = float3((i & 1) ? (high.x + reach.x) : (low.x - reach.x), (i & 2) ? (high.y + reach.y) : (low.y - reach.y), (i & 4) ? (high.z + reach.z) : (low.z - reach.z));
        }
        float4 projected = mul(float4(position, 1), ViewProj);
        if (!((projected.w > 0) && (projected.z <= projected.w))) // so that what is not a number counts as well
        {
            box.Known = false;
        }
        float3 place = projected.xyz / projected.w;
        float2 pixel = float2((place.x * 0.5) + 0.5, 0.5 - (place.y * 0.5)) * ViewSize;
        box.Low = min(box.Low, pixel);
        box.High = max(box.High, pixel);
        box.Nearest = max(box.Nearest, place.z);
    }
    box.Low -= 1;
    box.High += 1;
    box.Nearest += (abs(box.Nearest) * 1e-5) + DepthMargin;
    return box;
}

bool IsOutside(ScreenBox box)
{
    return box.Known && (any(box.High < 0) || any(box.Low > ViewSize));
}

float GetArea(ScreenBox box)
{
    float2 size = clamp(box.High, 0, ViewSize) - clamp(box.Low, 0, ViewSize);
    return box.Known ? (size.x * size.y) : (ViewSize.x * ViewSize.y);
}

#endif
