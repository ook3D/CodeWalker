#include "GpuShadowBounds.hlsli"

// Fits the near and far planes of the cascades to the box around all casters, as Shadowmap.ComputeNearAndFar does, and
// writes them into the constants that the CPU has made without knowing this box. The rest of the matrices does not
// depend on it.

struct Range // RangeRow in WorldRows.cs
{
    float4x4 LightView; // rows
    float3 SceneOrigin;
    uint CascadeCount;
    float4 Edges[8]; // of each cascade in light space: least x and y, greatest x and y
    uint4 Places[8]; // where the constants have the third column of the matrix twice, and the scale and offset of the depth
};

StructuredBuffer<Range> Ranges : register(t0);
RWStructuredBuffer<uint> Bounds : register(u0);
RWStructuredBuffer<float> Constants : register(u1);

#define MAX_POINTS 8

static const uint Corners[24] = // of the sides of a box. The bits are for the greatest x, y and z
{
    0, 1, 3, 2,
    4, 5, 7, 6,
    0, 1, 5, 4,
    2, 3, 7, 6,
    0, 2, 6, 4,
    1, 3, 7, 5,
};

float3 ToLight(float3 position, float4x4 view)
{
    return float3(
        (((position.x * view[0].x) + (position.y * view[1].x)) + (position.z * view[2].x)) + view[3].x,
        (((position.x * view[0].y) + (position.y * view[1].y)) + (position.z * view[2].y)) + view[3].y,
        (((position.x * view[0].z) + (position.y * view[1].z)) + (position.z * view[2].z)) + view[3].z);
}

[numthreads(8, 1, 1)]
void main(uint index : SV_GroupIndex)
{
    Range range = Ranges[0];
    if (index >= range.CascadeCount)
    {
        return;
    }
    float3 least = float3(GetValue(Bounds[0]), GetValue(Bounds[1]), GetValue(Bounds[2]));
    float3 greatest = float3(GetValue(Bounds[3]), GetValue(Bounds[4]), GetValue(Bounds[5]));
    float scale = 0;
    float offset = 0;
    if (least.x <= greatest.x)
    {
        // some room, as on the CPU
        precise float3 low = (least - 100.0) - range.SceneOrigin;
        precise float3 high = (greatest + 100.0) - range.SceneOrigin;
        float4 edges = range.Edges[index];
        float nearest = 3.402823466e+38;
        float farthest = -3.402823466e+38;
        for (uint side = 0; side < 6; side++)
        {
            float3 points[MAX_POINTS];
            float3 clipped[MAX_POINTS];
            uint count = 4;
            uint i;
            for (i = 0; i < MAX_POINTS; i++)
            {
                uint corner = Corners[(side * 4) + min(i, 3)];
                points[i] = ToLight(float3((corner & 1) ? high.x : low.x, (corner & 2) ? high.y : low.y, (corner & 4) ? high.z : low.z), range.LightView);
                clipped[i] = 0;
            }
            for (uint plane = 0; plane < 4; plane++)
            {
                uint kept = 0;
                for (i = 0; i < count; i++)
                {
                    float3 a = points[i];
                    float3 b = points[(i + 1 < count) ? (i + 1) : 0];
                    float edge = edges[plane];
                    float along0 = (plane & 1) ? a.y : a.x;
                    float along1 = (plane & 1) ? b.y : b.x;
                    bool inside0 = (plane < 2) ? (along0 > edge) : (along0 < edge);
                    bool inside1 = (plane < 2) ? (along1 > edge) : (along1 < edge);
                    if (inside0 && (kept < MAX_POINTS))
                    {
                        clipped[kept++] = a;
                    }
                    if ((inside0 != inside1) && (kept < MAX_POINTS))
                    {
                        float3 from = inside0 ? a : b; // the same point for both sides that share the edge
                        float3 to = inside0 ? b : a;
                        float t = (edge - (inside0 ? along0 : along1)) / ((inside0 ? along1 : along0) - (inside0 ? along0 : along1));
                        clipped[kept++] = from + ((to - from) * t);
                    }
                }
                count = kept;
                for (i = 0; i < MAX_POINTS; i++)
                {
                    points[i] = clipped[i];
                }
            }
            for (i = 0; i < count; i++)
            {
                nearest = min(nearest, points[i].z);
                farthest = max(farthest, points[i].z);
            }
        }
        if (nearest <= farthest)
        {
            scale = 1.0 / (farthest - nearest);
            offset = -nearest * scale;
        }
    }
    float4 column = float4(range.LightView[0].z * scale, range.LightView[1].z * scale, range.LightView[2].z * scale, (range.LightView[3].z * scale) + offset);
    uint4 places = range.Places[index];
    for (uint part = 0; part < 4; part++)
    {
        Constants[places.x + part] = column[part];
        Constants[places.y + part] = column[part];
    }
    Constants[places.z] = scale;
    Constants[places.w] = offset;
}
