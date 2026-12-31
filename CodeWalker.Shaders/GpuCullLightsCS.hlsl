#define CULL_MARK
#include "GpuCull.hlsli"
#include "GpuCullLight.hlsli"

// Finds the lights of a buffer that shine on something that can be seen. Around the volumes that are tested here, DeferredLODLight
// in LightPS.hlsli gives nothing at all.

cbuffer Draw : register(b0)
{
    uint JobNumber;
    uint DrawPad;
};

StructuredBuffer<LODLight> Lights : register(t0);
StructuredBuffer<CullJob> Jobs : register(t1);
StructuredBuffer<float> Pyramid : register(t2);
StructuredBuffer<DepthLevel> Levels : register(t3);

#define KIND_SPOT 2
#define KIND_CAPSULE 4

// The half axes of a box around all that a light reaches.
float3x3 GetVolume(LODLight light, uint kind, inout float3 centre)
{
    float extent = abs(light.Falloff);
    float margin = 0.01 + (extent * 0.001) + (length(centre) * 1e-5);
    float3 size = extent + margin;
    float3x3 axes = float3x3(size.x, 0, 0, 0, size.y, 0, 0, 0, size.z);
    float3 x = light.TangentX.xyz;
    float3 y = light.TangentY.xyz;
    float3 z = light.Direction;
    if (kind == KIND_SPOT)
    {
        float side = extent * sin(light.OuterAngleOrCapExt);
        bool isSquare = all(abs(float3(dot(x, x), dot(y, y), dot(z, z)) - 1) < 0.001) && all(abs(float3(dot(x, y), dot(y, z), dot(z, x))) < 0.001);
        if (isSquare && (cos(light.OuterAngleOrCapExt) > 0.01) && (light.OuterAngleOrCapExt >= 0))
        {
            centre += z * (extent * 0.5);
            axes = float3x3(x * (side + margin), y * (side + margin), z * ((extent * 0.5) + margin));
        }
    }
    else if (kind == KIND_CAPSULE)
    {
        size += abs(z * light.OuterAngleOrCapExt) * 1.001;
        axes = float3x3(size.x, 0, 0, 0, size.y, 0, 0, 0, size.z);
    }
    return axes;
}

[numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint index : SV_GroupIndex)
{
    BeginGroup(index);
    CullJob job = Jobs[JobNumber];
    if (id.x < job.Count)
    {
        LODLight light = Lights[id.x];
        if ((light.TimeAndStateFlags & job.HourMask) != 0)
        {
            float3 centre = light.Position - CameraPosition;
            float3x3 axes = GetVolume(light, job.Kind, centre);
            if (IsInView(centre, axes) && !IsHidden(centre, axes, Pyramid, Levels))
            {
                MarkSeen(index);
            }
        }
    }
    EndGroup(index, job.FirstGroup + group.x, JobNumber);
}
