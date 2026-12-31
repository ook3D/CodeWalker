#define CULL_MARK
#include "GpuCull.hlsli"

// Finds the grass of a batch that can be seen: GetGrassInstancePosition in BasicVS.hlsli moves no vertex out of the sphere
// that is tested here.

cbuffer Draw : register(b0)
{
    uint JobNumber;
    uint DrawPad;
};

struct GrassInstance
{
    uint PositionXY;
    uint PositionZNormal;
    uint ColourScale;
    uint Ambient;
};

StructuredBuffer<GrassInstance> Instances : register(t0);
StructuredBuffer<CullJob> Jobs : register(t1);
StructuredBuffer<float> Pyramid : register(t2);
StructuredBuffer<DepthLevel> Levels : register(t3);

#define PUSH 0.5 // by the camera, sideways

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    BeginGroup(index);
    CullJob job = Jobs[JobNumber];
    if (id.x < job.Count)
    {
        GrassInstance instance = Instances[id.x];
        float3 part = float3(instance.PositionXY & 0xFFFF, instance.PositionXY >> 16, instance.PositionZNormal & 0xFFFF);
        float3 centre = ((part * job.BoxSize) / 65535 + job.BoxMinimum) - CameraPosition;
        float scale = lerp(job.ScaleRange.x, job.ScaleRange.y, (instance.ColourScale >> 24) / 255.0) + (job.ScaleRange.y * job.ScaleRange.z);
        float size = job.Radius * max(scale, 0);
        float2 normal = float2((instance.PositionZNormal >> 16) & 0xFF, instance.PositionZNormal >> 24) * 0.0078431373 - 1;
        // the ground tilts a vertex, but leaves it at the side where it was
        float reach = size * (1.001 + min(length(normal), 1) + job.Wind) + PUSH;
        reach += 0.01 + (length(centre) * 1e-5) + (reach * 0.001);
        if (IsInView(centre, reach) && !IsHidden(centre, float3x3(reach, 0, 0, 0, reach, 0, 0, 0, reach), Pyramid, Levels))
        {
            MarkSeen(index);
        }
    }
    EndGroup(index, job.FirstGroup + group.x, JobNumber);
}
